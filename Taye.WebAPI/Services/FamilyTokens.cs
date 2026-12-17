using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;

namespace Taye.WebAPI.Services;

internal sealed class FamilyTokens(string scheme, string subject, string revision, string? sessionDirectory)
{
    public const string RefreshPath = "/api/auth/refresh";
    public const string LogoutPath = "/api/auth/logout";
    private const string DeviceClaim = "taye.device";
    private const string RevisionClaim = "taye.revision";
    private readonly RememberedFamilySessions? _sessions =
        string.IsNullOrEmpty(sessionDirectory) ? null : new RememberedFamilySessions(sessionDirectory);

    public void ConfigureDataProtection(IServiceCollection services)
    {
        var protection = services.AddDataProtection().SetApplicationName("Taye.FamilyAccess.v1");
        if (_sessions is null)
            protection.UseEphemeralDataProtectionProvider();
        else
            protection.PersistKeysToFileSystem(new DirectoryInfo(_sessions.KeyDirectory));
    }

    public bool IsActive(HttpContext context) => ValidPrincipal(context.User) &&
        (context.User.FindFirstValue(DeviceClaim) is not string device || _sessions?.IsActive(device, Now(Options(context))) == true);

    public IResult Login(HttpContext context, bool remember)
    {
        var options = Options(context);
        var now = Now(options);
        if (!remember)
            return Issue(options, now, null, null);

        if (_sessions is null)
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        var id = Guid.NewGuid().ToString("N");
        var expires = now.AddDays(30);
        var token = Protect(options.RefreshTokenProtector, Principal(id), now, expires);
        if (!_sessions.Create(id, token, expires, now))
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        return Issue(options, now, id, token);
    }

    public IResult Refresh(HttpContext context, string? token)
    {
        var options = Options(context);
        var now = Now(options);
        var (id, expires) = ReadRefresh(options, token, now);
        if (_sessions is null || id is null || expires is null || token is null)
            return Results.Unauthorized();
        var replacement = Protect(options.RefreshTokenProtector, Principal(id), now, expires.Value);
        if (!_sessions.Rotate(id, token, replacement, now))
            return Results.Unauthorized();
        return Issue(options, now, id, replacement);
    }

    public IResult Logout(HttpContext context, string? token)
    {
        if (_sessions is null) return Results.NoContent();
        var options = Options(context);
        var now = Now(options);
        if (ValidPrincipal(context.User) && context.User.FindFirstValue(DeviceClaim) is string accessSession)
        {
            _sessions.Revoke(accessSession, null);
        }
        else
        {
            var (refreshSession, _) = ReadRefresh(options, token, now);
            if (refreshSession is not null)
                _sessions.Revoke(refreshSession, token!);
        }
        return Results.NoContent();
    }

    private BearerTokenOptions Options(HttpContext context) =>
        context.RequestServices.GetRequiredService<IOptionsMonitor<BearerTokenOptions>>().Get(scheme);

    private static DateTimeOffset Now(BearerTokenOptions options) =>
        (options.TimeProvider ?? TimeProvider.System).GetUtcNow();

    private ClaimsPrincipal Principal(string? device)
    {
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, subject), new Claim(RevisionClaim, revision)], scheme);
        if (device is not null) identity.AddClaim(new Claim(DeviceClaim, device));
        return new ClaimsPrincipal(identity);
    }

    private bool ValidPrincipal(ClaimsPrincipal principal) =>
        principal.Identity?.IsAuthenticated == true && principal.FindFirstValue(ClaimTypes.NameIdentifier) == subject &&
        principal.FindFirstValue(RevisionClaim) == revision;

    private string Protect(ISecureDataFormat<AuthenticationTicket> protector, ClaimsPrincipal principal, DateTimeOffset now, DateTimeOffset expires) =>
        protector.Protect(new AuthenticationTicket(principal, new AuthenticationProperties { IssuedUtc = now, ExpiresUtc = expires }, scheme));

    private IResult Issue(BearerTokenOptions options, DateTimeOffset now, string? id, string? refreshToken)
    {
        var access = Protect(options.BearerTokenProtector, Principal(id), now, now + options.BearerTokenExpiration);
        return refreshToken is null
            ? Results.Json(new { tokenType = "Bearer", accessToken = access, expiresIn = (long)options.BearerTokenExpiration.TotalSeconds })
            : Results.Json(new { tokenType = "Bearer", accessToken = access, expiresIn = (long)options.BearerTokenExpiration.TotalSeconds, refreshToken });
    }

    private (string? Id, DateTimeOffset? Expires) ReadRefresh(BearerTokenOptions options, string? token, DateTimeOffset now)
    {
        if (token is null || token.Length is < 32 or > 4096 ||
            token.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')))
            return default;
        var ticket = options.RefreshTokenProtector.Unprotect(token);
        if (ticket?.Properties.ExpiresUtc is not DateTimeOffset expires || expires <= now || !ValidPrincipal(ticket.Principal))
            return default;
        var id = ticket.Principal.FindFirstValue(DeviceClaim);
        return Guid.TryParseExact(id, "N", out _) ? (id, expires) : default;
    }
}
