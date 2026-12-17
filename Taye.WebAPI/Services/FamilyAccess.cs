using System.Security.Cryptography;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.HttpOverrides;

namespace Taye.WebAPI.Services;

public sealed class FamilyAccess
{
    private const string Scheme = "TayeFamily";
    private const string Subject = "taye-family";
    private readonly string? _username;
    private const string Login = "/api/auth/login";
    private const string LoginLimiter = "family-login";
    private const int Iterations = 600_000;
    private const int SaltBytes = 16;
    private const int HashBytes = 32;
    private readonly byte[]? _salt;
    private readonly byte[]? _hash;
    private readonly FamilyTokens? _tokens;

    private FamilyAccess(bool enabled, int tokenMinutes, string[] origins, byte[]? salt, byte[]? hash, string? sessions = null, string? username = null)
    {
        Enabled = enabled;
        TokenMinutes = tokenMinutes;
        Origins = origins;
        _username = username;
        _salt = salt;
        _hash = hash;
        _tokens = enabled ? new FamilyTokens(Scheme, Subject, Convert.ToHexString(SHA256.HashData([.. salt!, .. hash!])), sessions) : null;
    }

    public bool Enabled { get; }
    public int TokenMinutes { get; }
    public string[] Origins { get; }

    public static FamilyAccess Read(IConfiguration config)
    {
        var mode = config["FamilyAuth:Mode"] ?? "Secure";
        if (mode == "Legacy")
            return new FamilyAccess(false, 0, [], null, null);
        if (mode != "Secure")
            throw new InvalidOperationException("FamilyAuth:Mode must be Secure or Legacy.");

        var configuredHash = config["FamilyAuth:PasswordHash"]?.Split('$');
        var salt = new byte[SaltBytes];
        var hash = new byte[HashBytes];
        if (configuredHash is not ["pbkdf2-sha256", "600000", _, _] ||
            !Convert.TryFromBase64String(configuredHash[2], salt, out var saltSize) || saltSize != SaltBytes ||
            !Convert.TryFromBase64String(configuredHash[3], hash, out var hashSize) || hashSize != HashBytes)
            throw new InvalidOperationException("Secure mode requires a valid FamilyAuth:PasswordHash.");

        var username = config["FamilyAuth:Username"]?.Trim();
        if (string.IsNullOrEmpty(username) || username.Length > 64 || username.Any(char.IsControl))
            throw new InvalidOperationException("Secure mode requires a valid FamilyAuth:Username.");

        var tokenMinutes = config.GetValue("FamilyAuth:TokenMinutes", 30);
        if (tokenMinutes is < 5 or > 60)
            throw new InvalidOperationException("FamilyAuth:TokenMinutes must be between 5 and 60.");

        var origins = config.GetSection("FamilyAuth:AllowedOrigins").Get<string[]>() ?? [];
        if (origins.Any(origin => !Uri.TryCreate(origin, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length != 0 ||
            uri.GetLeftPart(UriPartial.Authority) != origin))
            throw new InvalidOperationException("FamilyAuth:AllowedOrigins must contain exact HTTPS origins without a trailing slash.");

        return new FamilyAccess(true, tokenMinutes, origins, salt, hash, config["FamilyAuth:SessionDirectory"], username);
    }

    public static string CreatePasswordHash(string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        if (password.Length is < 12 or > 256 || password.All(char.IsDigit))
            throw new ArgumentException("Choose a password with 12 to 256 characters that is not all digits.", nameof(password));
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, HashBytes);
        try { return $"pbkdf2-sha256${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}"; }
        finally { CryptographicOperations.ZeroMemory(hash); }
    }

    public void AddServices(IServiceCollection services)
    {
        services.AddCors(options => options.AddDefaultPolicy(policy =>
        {
            if (Enabled)
                policy.WithOrigins(Origins).WithHeaders("Authorization", "Content-Type", "X-Timezone")
                    .WithMethods("GET", "HEAD", "POST", "PUT", "DELETE");
            else
                policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod();
        }));
        if (!Enabled) return;
        _tokens!.ConfigureDataProtection(services);
        services.AddAuthentication(Scheme).AddBearerToken(Scheme, options =>
        {
            options.BearerTokenExpiration = TimeSpan.FromMinutes(TokenMinutes);
        });
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            // The only trusted hop is an HTTP reverse proxy on loopback.
            // The framework defaults trust localhost only.
            options.ForwardedHeaders = ForwardedHeaders.XForwardedProto;
            options.ForwardLimit = 1;
        });
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            // A single family password; this also limits distributed guessing.
            options.AddSlidingWindowLimiter(LoginLimiter, limiter =>
            {
                limiter.Window = TimeSpan.FromMinutes(5);
                limiter.SegmentsPerWindow = 5;
                limiter.PermitLimit = 12;
                limiter.QueueLimit = 0;
            });
            options.AddFixedWindowLimiter("family-refresh", limiter =>
            {
                limiter.Window = TimeSpan.FromMinutes(1);
                limiter.PermitLimit = 120;
                limiter.QueueLimit = 0;
            });
        });
    }

    public void UseRequestPipeline(WebApplication app)
    {
        if (Enabled)
            app.UseForwardedHeaders();
        app.UseRouting();
        app.UseCors();
        if (!Enabled) return;
        app.UseAuthentication();
        app.Use(async (context, next) =>
        {
            var path = context.Request.Path;
            // Gate before static files. Refuse ambiguous path spellings rather than depending
            // on the static provider, routing, operating system, or proxy normalizing identically.
            var value = path.Value ?? "";
            if (value.Contains('\\') || value.Contains('%') ||
                value.Contains("//", StringComparison.Ordinal) ||
                value.Split('/').Any(segment => segment is "." or ".." || segment.EndsWith('.') || segment.EndsWith(' ')))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }
            if (!path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase) &&
                !path.StartsWithSegments("/star-images", StringComparison.OrdinalIgnoreCase))
            {
                await next(context);
                return;
            }

            context.Response.Headers.CacheControl = "private, no-store";
            if (!context.Request.IsHttps)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }
            if (HttpMethods.IsPost(context.Request.Method) &&
                (path.Equals(Login, StringComparison.OrdinalIgnoreCase) ||
                 path.Equals(FamilyTokens.RefreshPath, StringComparison.OrdinalIgnoreCase) ||
                 path.Equals(FamilyTokens.LogoutPath, StringComparison.OrdinalIgnoreCase)))
            {
                var origin = context.Request.Headers.Origin;
                var effectiveOrigin = "https://" + context.Request.Host.ToUriComponent();
                if (origin.Count > 0 && (origin.Count != 1 ||
                    (!string.Equals(origin[0], effectiveOrigin, StringComparison.OrdinalIgnoreCase) &&
                     !Origins.Contains(origin[0], StringComparer.Ordinal))))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return;
                }
                await next(context);
                return;
            }
            if (!_tokens!.IsActive(context))
            {
                await context.ChallengeAsync(Scheme);
                return;
            }
            await next(context);
        });

        app.UseRateLimiter();
        app.MapPost(Login, (FamilyLoginRequest? request, HttpContext context) =>
        {
            var validUsername = string.Equals(request?.Username?.Trim(), _username, StringComparison.OrdinalIgnoreCase);
            var validPassword = VerifyPassword(request?.Password);
            if (!validUsername || !validPassword)
                return Results.Unauthorized();
            return _tokens!.Login(context, request?.RememberDevice == true);
        }).RequireRateLimiting(LoginLimiter).Add(builder => builder.Metadata.Add(new RequestSizeLimit(4096)));
        app.MapPost(FamilyTokens.RefreshPath, (DeviceTokenRequest? request, HttpContext context) => _tokens!.Refresh(context, request?.RefreshToken))
           .RequireRateLimiting("family-refresh").Add(builder => builder.Metadata.Add(new RequestSizeLimit(8192)));
        app.MapPost(FamilyTokens.LogoutPath, (DeviceTokenRequest? request, HttpContext context) => _tokens!.Logout(context, request?.RefreshToken))
           .RequireRateLimiting("family-refresh").Add(builder => builder.Metadata.Add(new RequestSizeLimit(8192)));
    }

    private bool VerifyPassword(string? password)
    {
        if (password is null || password.Length is < 12 or > 256) return false;
        var actual = Rfc2898DeriveBytes.Pbkdf2(password, _salt!, Iterations, HashAlgorithmName.SHA256, HashBytes);
        try { return CryptographicOperations.FixedTimeEquals(actual, _hash!); }
        finally { CryptographicOperations.ZeroMemory(actual); }
    }

    private sealed record FamilyLoginRequest(string? Username, string? Password, bool RememberDevice = false);
    private sealed record DeviceTokenRequest(string? RefreshToken);
    private sealed record RequestSizeLimit(long? MaxRequestBodySize) : Microsoft.AspNetCore.Http.Metadata.IRequestSizeLimitMetadata;
}
