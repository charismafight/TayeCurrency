using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Taye.WebAPI.Services;
using Xunit;

namespace Taye.WebAPI.Tests;

public sealed class FamilyAccessTests
{
    private const string FixtureUsername = "demo-family-account";
    private const string Password = "synthetic-family-fixture-credential";
    private static readonly Lazy<string> Hash = new(() => FamilyAccess.CreatePasswordHash(Password));

    [Fact]
    public void SecureDefaultFailsClosedWithoutValidSettings()
    {
        Assert.Throws<InvalidOperationException>(() => FamilyAccess.Read(Config()));
        Assert.Throws<InvalidOperationException>(() => FamilyAccess.Read(Config(("FamilyAuth:Mode", "Secure"), ("FamilyAuth:PasswordHash", "invalid"))));
        Assert.Throws<InvalidOperationException>(() => FamilyAccess.Read(Config(("FamilyAuth:PasswordHash", Hash.Value), ("FamilyAuth:Username", FixtureUsername), ("FamilyAuth:TokenMinutes", "61"))));
        Assert.Throws<InvalidOperationException>(() => FamilyAccess.Read(Config(("FamilyAuth:PasswordHash", Hash.Value), ("FamilyAuth:Username", FixtureUsername), ("FamilyAuth:AllowedOrigins:0", "*"))));
        Assert.Throws<InvalidOperationException>(() => FamilyAccess.Read(Config(("FamilyAuth:PasswordHash", Hash.Value))));
        Assert.Throws<InvalidOperationException>(() => FamilyAccess.Read(Config(("FamilyAuth:PasswordHash", Hash.Value), ("FamilyAuth:Username", " "))));
        Assert.False(FamilyAccess.Read(Config(("FamilyAuth:Mode", "Legacy"))).Enabled);
    }

    [Fact]
    public async Task LoginRejectsMissingWrongAndInsecureAndAcceptsFixedAccount()
    {
        await using var fixture = await StartAsync();
        using var noForwardedClient = new HttpClient { BaseAddress = fixture.Client.BaseAddress };
        Assert.Equal(HttpStatusCode.BadRequest, (await noForwardedClient.PostAsJsonAsync("/api/auth/login", new { username = FixtureUsername, password = Password })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.Client.PostAsJsonAsync("/api/auth/login", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.Client.PostAsJsonAsync("/api/auth/login", new { username = FixtureUsername, password = "synthetic-incorrect-fixture-credential" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.Client.PostAsJsonAsync("/api/auth/login", new { password = Password })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.Client.PostAsJsonAsync("/api/auth/login", new { username = "wrong", password = Password })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.Client.PostAsJsonAsync("/api/auth/login", new { username = FixtureUsername })).StatusCode);
        using var response = await fixture.Client.PostAsJsonAsync("/api/auth/login", new { username = " " + FixtureUsername.ToUpperInvariant() + " ", password = Password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl!.NoStore);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Bearer", body.RootElement.GetProperty("tokenType").GetString());
        Assert.False(string.IsNullOrWhiteSpace(body.RootElement.GetProperty("accessToken").GetString()));
        Assert.Equal(300, body.RootElement.GetProperty("expiresIn").GetInt32());
    }

    [Fact]
    public async Task ReadsWritesAndPhotosRequireBearerAndProtectCache()
    {
        await using var fixture = await StartAsync();
        foreach (var path in new[] { "/api/records", "/API/records", "/star-images/fixture.txt", "/STAR-IMAGES/fixture.txt" })
        {
            using var res = await fixture.Client.GetAsync(path);
            Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
            Assert.True(res.Headers.CacheControl!.Private && res.Headers.CacheControl.NoStore);
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.Client.PostAsJsonAsync("/api/records", new { synthetic = true })).StatusCode);
        fixture.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "untrusted-token");
        Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.Client.GetAsync("/api/records")).StatusCode);
        fixture.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync(fixture.Client));
        Assert.Equal("synthetic records", await fixture.Client.GetStringAsync("/api/records"));
        using var authenticatedWrite = await fixture.Client.PostAsJsonAsync("/api/records", new { synthetic = true });
        Assert.Equal(HttpStatusCode.OK, authenticatedWrite.StatusCode);
        using var photo = await fixture.Client.GetAsync("/star-images/fixture.txt");
        Assert.Equal("synthetic protected photo", await photo.Content.ReadAsStringAsync());
        Assert.True(photo.Headers.CacheControl!.Private && photo.Headers.CacheControl.NoStore);

        using var direct = new HttpClient { BaseAddress = fixture.Client.BaseAddress };
        Assert.Equal(HttpStatusCode.BadRequest, (await direct.GetAsync("/star-images/fixture.txt")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await direct.GetAsync("/api/records")).StatusCode);
    }

    [Fact]
    public async Task OnlyConfiguredCorsOriginCanPreflightWithoutBearer()
    {
        await using var fixture = await StartAsync();
        foreach (var origin in new[] { "https://localhost", "https://untrusted.example.invalid" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Options, "/star-images/fixture.txt");
            request.Headers.Add("Origin", origin);
            request.Headers.Add("Access-Control-Request-Method", "GET");
            request.Headers.Add("Access-Control-Request-Headers", "authorization");
            using var response = await fixture.Client.SendAsync(request);
            Assert.Equal(origin == "https://localhost", response.Headers.Contains("Access-Control-Allow-Origin"));
            Assert.False(response.Headers.Contains("Access-Control-Allow-Credentials"));
            if (origin == "https://localhost")
                Assert.Equal(origin, Assert.Single(response.Headers.GetValues("Access-Control-Allow-Origin")));
        }
    }

    [Fact]
    public async Task ExpiredTokensCannotBeUsedEvenThoughStillWellFormed()
    {
        await using var fixture = await StartAsync();
        fixture.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync(fixture.Client));
        Assert.Equal(HttpStatusCode.OK, (await fixture.Client.GetAsync("/api/records")).StatusCode);
        fixture.Clock.Offset = TimeSpan.FromMinutes(6);
        Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.Client.GetAsync("/api/records")).StatusCode);
    }

    [Fact]
    public async Task LoginRejectsOversizedBodiesAndUntrustedForwardedScheme()
    {
        await using var fixture = await StartAsync();
        using var oversized = await fixture.Client.PostAsJsonAsync("/api/auth/login", new { password = new string('x', 8192) });
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, oversized.StatusCode);

        using var spoofed = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { username = FixtureUsername, password = Password }),
        };
        spoofed.Headers.Add("X-Test-Untrusted-Peer", "1");
        using var response = await fixture.Client.SendAsync(spoofed);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
    [Fact]
    public async Task LoginIsRateLimited()
    {
        await using var fixture = await StartAsync();
        for (var i = 0; i < 12; ++i)
            Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.Client.PostAsJsonAsync("/api/auth/login", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await fixture.Client.PostAsJsonAsync("/api/auth/login", new { })).StatusCode);
    }

    [Fact]
    public async Task WebDoesNotReceiveRefreshAndUnconfiguredDeviceFailsClosed()
    {
        await using var fixture = await StartAsync();
        using var ordinary = await fixture.Client.PostAsJsonAsync("/api/auth/login", new { username = FixtureUsername, password = Password });
        using var body = JsonDocument.Parse(await ordinary.Content.ReadAsStringAsync());
        Assert.False(body.RootElement.TryGetProperty("refreshToken", out _));
        using var remember = await fixture.Client.PostAsJsonAsync("/api/auth/login", new { username = FixtureUsername, password = Password, rememberDevice = true });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, remember.StatusCode);
    }

    [Fact]
    public async Task RememberedTokenPersistsAcrossRestartButOnlyOneRefreshMayWin()
    {
        using var state = new DeviceDirectory();
        string refresh;
        await using (var initial = await StartAsync(state.Path))
        {
            var tokens = await RememberAsync(initial.Client);
            refresh = tokens.Refresh;
            Assert.DoesNotContain(refresh, await File.ReadAllTextAsync(Path.Combine(state.Path, "sessions.json")));
            Assert.DoesNotContain(Password, await File.ReadAllTextAsync(Path.Combine(state.Path, "sessions.json")));
        }
        await using var restarted = await StartAsync(state.Path);
        var results = await Task.WhenAll(RefreshAsync(restarted.Client, refresh), RefreshAsync(restarted.Client, refresh));
        try
        {
            Assert.Single(results, response => response.StatusCode == HttpStatusCode.OK);
            Assert.Single(results, response => response.StatusCode == HttpStatusCode.Unauthorized);
            var winner = await ReadTokensAsync(results.Single(response => response.IsSuccessStatusCode));
            Assert.NotEqual(refresh, winner.Refresh);
            using var rotated = await RefreshAsync(restarted.Client, winner.Refresh);
            Assert.Equal(HttpStatusCode.OK, rotated.StatusCode);
        }
        finally
        {
            foreach (var response in results) response.Dispose();
        }
    }

    [Fact]
    public async Task LogoutWithRefreshRevokesDeviceEvenForUnexpiredAccessToken()
    {
        using var state = new DeviceDirectory();
        await using var fixture = await StartAsync(state.Path);
        var token = await RememberAsync(fixture.Client);
        using (var logout = await fixture.Client.PostAsJsonAsync("/api/auth/logout", new { refreshToken = token.Refresh }))
            Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        fixture.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Access);
        using var data = await fixture.Client.GetAsync("/api/records");
        Assert.Equal(HttpStatusCode.Unauthorized, data.StatusCode);
        using var refresh = await RefreshAsync(fixture.Client, token.Refresh);
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
        using var again = await fixture.Client.PostAsJsonAsync("/api/auth/logout", new { refreshToken = token.Refresh });
        Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);
    }

    [Fact]
    public async Task RotationCannotExtendAbsoluteLifetimeAndPasswordChangeRevokesTokens()
    {
        using var state = new DeviceDirectory();
        string staleRefresh;
        await using (var fixture = await StartAsync(state.Path))
        {
            var token = await RememberAsync(fixture.Client);
            fixture.Clock.Offset = TimeSpan.FromDays(29);
            using var renewed = await RefreshAsync(fixture.Client, token.Refresh);
            var current = await ReadTokensAsync(renewed);
            staleRefresh = current.Refresh;
            fixture.Clock.Offset = TimeSpan.FromDays(31);
            using var tooLate = await RefreshAsync(fixture.Client, current.Refresh);
            Assert.Equal(HttpStatusCode.Unauthorized, tooLate.StatusCode);
        }
        // Same device directory and Data Protection keys; only the password hash changed.
        await using var changed = await StartAsync(state.Path, FamilyAccess.CreatePasswordHash("new-distinct-synthetic-test-password"));
        using var rejected = await RefreshAsync(changed.Client, staleRefresh);
        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
    }

    [Fact]
    public async Task RefreshRejectsWrongOriginPlainHttpAndAccessTokenWithoutConsumingValidToken()
    {
        using var state = new DeviceDirectory();
        await using var fixture = await StartAsync(state.Path);
        var token = await RememberAsync(fixture.Client);
        using var attack = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh") { Content = JsonContent.Create(new { refreshToken = token.Refresh }) };
        attack.Headers.Add("Origin", "https://untrusted.example.invalid");
        using var forbidden = await fixture.Client.SendAsync(attack);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        using var direct = new HttpClient { BaseAddress = fixture.Client.BaseAddress };
        using var insecure = await RefreshAsync(direct, token.Refresh);
        Assert.Equal(HttpStatusCode.BadRequest, insecure.StatusCode);
        using var wrongKind = await RefreshAsync(fixture.Client, token.Access);
        Assert.Equal(HttpStatusCode.Unauthorized, wrongKind.StatusCode);
        fixture.Client.DefaultRequestHeaders.Add("Origin", "https://localhost");
        using var verified = await RefreshAsync(fixture.Client, token.Refresh);
        Assert.Equal(HttpStatusCode.OK, verified.StatusCode);
        Assert.Equal("https://localhost", Assert.Single(verified.Headers.GetValues("Access-Control-Allow-Origin")));
    }

    private static async Task<(string Access, string Refresh)> RememberAsync(HttpClient client)
    {
        using var response = await client.PostAsJsonAsync("/api/auth/login", new { username = FixtureUsername, password = Password, rememberDevice = true });
        return await ReadTokensAsync(response);
    }

    private static Task<HttpResponseMessage> RefreshAsync(HttpClient client, string token) =>
        client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = token });

    private static async Task<(string Access, string Refresh)> ReadTokensAsync(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return (body.RootElement.GetProperty("accessToken").GetString()!, body.RootElement.GetProperty("refreshToken").GetString()!);
    }

    private sealed class DeviceDirectory : IDisposable
    {
        private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("taye-device-test-");
        public string Path => _directory.FullName;
        public void Dispose() => _directory.Delete(recursive: true);
    }

    [Fact]
    public async Task ProvisioningAcceptsTwelveCharactersButNotAllDigits()
    {
        const string synthetic = "f!xture-kit!";
        Assert.Equal(12, synthetic.Length);
        Assert.Throws<ArgumentException>(() => FamilyAccess.CreatePasswordHash("short-value"));
        Assert.Throws<ArgumentException>(() => FamilyAccess.CreatePasswordHash(new string('3', 12)));
        await using var fixture = await StartAsync(passwordHash: FamilyAccess.CreatePasswordHash(synthetic));
        using var response = await fixture.Client.PostAsJsonAsync("/api/auth/login", new { username = FixtureUsername, password = synthetic });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
    private static async Task<string> TokenAsync(HttpClient client)
    {
        using var response = await client.PostAsJsonAsync("/api/auth/login", new { username = FixtureUsername, password = Password });
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("accessToken").GetString()!;
    }

    private static IConfiguration Config(params (string Key, string Value)[] items) =>
        new ConfigurationBuilder().AddInMemoryCollection(items.Select(pair => new KeyValuePair<string, string?>(pair.Key, pair.Value))).Build();

    // Independent loopback-only in-process host. No production config, database, upload storage or startup migration.
    private static async Task<Fixture> StartAsync(string? sessionDirectory = null, string? passwordHash = null)
    {
        var root = Directory.CreateTempSubdirectory("taye-auth-test-");
        var folder = root.CreateSubdirectory("star-images");
        await File.WriteAllTextAsync(Path.Combine(folder.FullName, "fixture.txt"), "synthetic protected photo");
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Testing",
            ContentRootPath = root.FullName,
            Args = [],
        });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var config = Config(("FamilyAuth:PasswordHash", passwordHash ?? Hash.Value), ("FamilyAuth:Username", FixtureUsername), ("FamilyAuth:TokenMinutes", "5"), ("FamilyAuth:AllowedOrigins:0", "https://localhost"));
        if (sessionDirectory is not null)
            config["FamilyAuth:SessionDirectory"] = sessionDirectory;
        var access = FamilyAccess.Read(config);
        var clock = new AdjustableClock();
        access.AddServices(builder.Services);
        builder.Services.ConfigureAll<BearerTokenOptions>(options => options.TimeProvider = clock);
        var app = builder.Build();
        // Inject an untrusted source only in this isolated fixture, never in application code.
        app.Use(async (context, next) =>
        {
            if (context.Request.Headers.ContainsKey("X-Test-Untrusted-Peer"))
                context.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.10");
            await next(context);
        });
        access.UseRequestPipeline(app);
        var provider = new PhysicalFileProvider(root.FullName);
        app.UseStaticFiles(new StaticFileOptions { FileProvider = provider });
        app.MapGet("/api/records", () => "synthetic records");
        app.MapPost("/api/records", () => Results.Ok());
        await app.StartAsync();
        var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        client.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");
        return new Fixture(app, client, clock, root, provider);
    }

    private sealed class AdjustableClock : TimeProvider
    {
        public TimeSpan Offset { get; set; }
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + Offset;
    }

    private sealed record Fixture(WebApplication App, HttpClient Client, AdjustableClock Clock, DirectoryInfo Root, PhysicalFileProvider Provider) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await App.DisposeAsync();
            Provider.Dispose();
            Root.Delete(recursive: true);
        }
    }
}
