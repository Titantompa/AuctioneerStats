using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AutoTest.Utils;
using Core.Data;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using WoWAHStats.Authentication;

namespace AutoTest;

public sealed class BattleNetAuthenticationTests : IDisposable
{
    private const string Subject = "synthetic-battle-net-subject";
    private const string Token = "synthetic-access-token";
    private const string HashSecret = "synthetic-key-for-integration-tests";
    private readonly DirectoryInfo _storage = Directory.CreateTempSubdirectory("wowahstats-auth-tests-");

    [Fact]
    public async Task AnonymousRequestsCanOnlyReachSignInAndItsStylesheet()
    {
        await using var app = new AuthTestApp(_storage.FullName);
        using var client = app.CreateHttpsClient();

        foreach (var path in new[] { "/", "/account", "/privacy", "/upload", "/Error", "/_framework/blazor.web.js" })
        {
            using var response = await client.GetAsync(path);
            AssertRedirect(response, "/sign-in");
        }

        using var negotiate = await client.PostAsync("/_blazor/negotiate?negotiateVersion=1", null);
        Assert.Equal(HttpStatusCode.Unauthorized, negotiate.StatusCode);
        var signIn = await client.GetStringAsync("/sign-in");
        Assert.Contains("Sign in with Battle.net", signIn);
        Assert.Contains("<h2 id=\"privacy-policy-title\">Privacy Policy</h2>", signIn);
        Assert.Contains("We keep your Battle.net access token in server memory", signIn);
        Assert.Contains("You can delete your WoW AH Stats account from your account page.", signIn);
        Assert.Contains("color-scheme: dark", await client.GetStringAsync("/css/app.css"));
        using var callback = await client.GetAsync("/oauth2redirect?code=invalid&state=invalid");
        AssertRedirect(callback, "/sign-in?error=failed");
        Assert.Empty(await ReadUsersAsync(app));
    }

    [Fact]
    public async Task CallbackStoresTheDerivedAccountAndVerifiedDomainAndExpiresTheSessionWithTheToken()
    {
        await using var app = new AuthTestApp(_storage.FullName) { Provider = { LifetimeSeconds = 120 } };
        using var client = app.CreateHttpsClient();

        using var callback = await SignInAsync(client);
        AssertRedirect(callback, "/");
        var (ticket, cookie) = ReadTicket(app, callback);
        var expiresAt = app.Clock.GetUtcNow().AddSeconds(120);
        Assert.Equal(expiresAt, ticket.Properties.ExpiresUtc);
        Assert.Contains(expiresAt.ToString("R", CultureInfo.InvariantCulture), cookie);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        var sessionClaim = Assert.Single(ticket.Principal.Claims);
        Assert.Equal(BattleNetSessions.SessionClaim, sessionClaim.Type);
        Assert.All(ticket.Properties.Items.Values, value =>
        {
            Assert.DoesNotContain("synthetic-access-token", value ?? "");
            Assert.DoesNotContain("synthetic-refresh-token", value ?? "");
            Assert.DoesNotContain(Subject, value ?? "");
        });
        var expectedId = Convert.ToHexString(HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(HashSecret), Encoding.UTF8.GetBytes(Subject)));
        Assert.Equal([expectedId], await ReadUsersAsync(app));
        Assert.Equal([("eu", 15)], await ReadDomainsAsync(app));
        Assert.Contains("Tracked Items", await client.GetStringAsync("/"));
        Assert.Contains("We store a pseudonymous key", await client.GetStringAsync("/privacy"));
        Assert.Contains("region and ruleset of each verified guild match", await client.GetStringAsync("/privacy"));
        Assert.Contains("Delete my account", await client.GetStringAsync("/account"));

        app.Clock.Advance(TimeSpan.FromSeconds(120));
        using var expired = await client.GetAsync("/");
        AssertRedirect(expired, "/sign-in");
        Assert.Null(app.Services.GetRequiredService<BattleNetSessions>().GetUserId(sessionClaim.Value));
        Assert.Equal(1, app.Provider.ProfileRequests);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task RechecksRemoveDisprovedDomainsKeepUnresolvedDomainsAndCascadeOnAccountDeletion(HttpStatusCode failure)
    {
        await using var app = new AuthTestApp(_storage.FullName, includeMoreGuilds: true);
        using var client = app.CreateHttpsClient();

        using var callback = await SignInAsync(client);
        AssertRedirect(callback, "/");
        Assert.Equal([("eu", 2), ("eu", 15)], await ReadDomainsAsync(app));
        Assert.Equal(1, app.Provider.ProfileRequests);

        app.Provider.NormalRosterStatus = failure;
        using var laterSignIn = await SignInAsync(client);
        AssertRedirect(laterSignIn, "/");
        Assert.Equal([("eu", 2), ("eu", 15)], await ReadDomainsAsync(app));

        app.Clock.Advance(TimeSpan.FromMinutes(15));
        app.Provider.IsMember = false;
        app.Provider.NormalRosterStatus = HttpStatusCode.ServiceUnavailable;
        using var unavailable = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
        Assert.Equal([("eu", 2)], await ReadDomainsAsync(app));

        app.Provider.NormalRosterStatus = HttpStatusCode.OK;
        Assert.Contains("Tracked Items", await client.GetStringAsync("/"));
        using var deleted = await PostAccountFormAsync(client, "/account/delete");
        AssertRedirect(deleted, "/sign-in?deleted=true");
        Assert.Empty(await ReadDomainsAsync(app));
    }

    [Fact]
    public async Task ChallengeUsesForwardedHttpsForTheRegisteredCallback()
    {
        await using var app = new AuthTestApp(_storage.FullName);
        var response = await app.Server.SendAsync(context =>
        {
            context.Connection.RemoteIpAddress = IPAddress.Loopback;
            context.Request.Scheme = "http";
            context.Request.Host = new("stats.example.test");
            context.Request.Path = "/sign-in/battle-net";
            context.Request.Method = "GET";
            context.Request.Headers["X-Forwarded-Proto"] = "https";
        });

        Assert.Equal(302, response.Response.StatusCode);
        var destination = new Uri(response.Response.Headers.Location.ToString());
        var query = QueryHelpers.ParseQuery(destination.Query);
        Assert.Equal("https://stats.example.test/oauth2redirect", query["redirect_uri"].ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DevelopmentChallengeSupportsTheLocalHttpCallback(bool usePrefixedCredentials)
    {
        await using var app = new AuthTestApp(_storage.FullName, "Development", usePrefixedCredentials);
        using var client = app.CreateClient(new() { BaseAddress = new("http://localhost:5070"), AllowAutoRedirect = false });
        using var challenge = await client.GetAsync("/sign-in/battle-net");
        var query = QueryHelpers.ParseQuery(challenge.Headers.Location!.Query);
        Assert.Equal("synthetic-client", query["client_id"].ToString());
        Assert.Equal("http://localhost:5070/oauth2redirect", query["redirect_uri"].ToString());
        Assert.All(challenge.Headers.GetValues("Set-Cookie"), cookie =>
            Assert.DoesNotContain("; secure", cookie, StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(true, 3)]
    [InlineData(false, 15)]
    public async Task CallbackRejectsOtherRulesetsAndCharactersOutsideTheRoster(bool member, int ruleset)
    {
        await using var app = new AuthTestApp(_storage.FullName) { Provider = { IsMember = member, Ruleset = ruleset } };
        using var client = app.CreateHttpsClient();
        using var callback = await SignInAsync(client);

        AssertRedirect(callback, "/sign-in?error=membership");
        Assert.Empty(await ReadUsersAsync(app));
        using var dashboard = await client.GetAsync("/");
        AssertRedirect(dashboard, "/sign-in");
    }

    [Fact]
    public async Task MissingAccountProfileDeniesSignInWithoutCreatingAnAccount()
    {
        await using var app = new AuthTestApp(_storage.FullName)
        {
            Provider = { ProfileStatus = HttpStatusCode.NotFound }
        };
        using var client = app.CreateHttpsClient();
        using var callback = await SignInAsync(client);

        AssertRedirect(callback, "/sign-in?error=unavailable");
        var errorPage = await client.GetStringAsync(callback.Headers.Location);
        Assert.Contains("Battle.net verification is temporarily unavailable", errorPage);
        Assert.Empty(await ReadUsersAsync(app));
    }

    [Fact]
    public async Task DueRequestsShareOneGuildCheckAndIdleSessionsDoNotCheck()
    {
        await using var app = new AuthTestApp(_storage.FullName);
        using var client = app.CreateHttpsClient();
        await app.SeedSessionAsync(client);
        app.Clock.Advance(TimeSpan.FromMinutes(14) + TimeSpan.FromSeconds(59));
        Assert.Contains("Tracked Items", await client.GetStringAsync("/"));
        Assert.Equal(0, app.Provider.ProfileRequests);

        app.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Contains("Sign in with Battle.net", await client.GetStringAsync("/sign-in"));
        Assert.Equal(0, app.Provider.ProfileRequests);

        var checking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        app.Provider.OnProfile = async cancellationToken =>
        {
            checking.TrySetResult();
            await release.Task.WaitAsync(cancellationToken);
        };
        var dashboard = client.GetStringAsync("/");
        await checking.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var privacy = client.GetStringAsync("/privacy");
        release.SetResult();

        Assert.Contains("Tracked Items", await dashboard);
        Assert.Contains("Privacy Policy", await privacy);
        Assert.Equal(1, app.Provider.ProfileRequests);
        app.Clock.Advance(TimeSpan.FromMinutes(14));
        Assert.Contains("Tracked Items", await client.GetStringAsync("/"));
        Assert.Equal(1, app.Provider.ProfileRequests);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task UnavailableAccountProfileDeniesAccessAndRetriesWithoutRevokingTheSession(HttpStatusCode status)
    {
        await using var app = new AuthTestApp(_storage.FullName);
        using var client = app.CreateHttpsClient();
        await app.SeedSessionAsync(client);
        app.Clock.Advance(TimeSpan.FromMinutes(15));
        app.Provider.ProfileStatus = status;

        using var unavailable = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
        Assert.Contains("temporarily unavailable", await unavailable.Content.ReadAsStringAsync());
        Assert.False(unavailable.Headers.Contains("Set-Cookie"));

        app.Provider.ProfileStatus = HttpStatusCode.OK;
        Assert.Contains("Tracked Items", await client.GetStringAsync("/"));
        Assert.Equal(2, app.Provider.ProfileRequests);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.Unauthorized)]
    public async Task MembershipLossOrRejectedTokenRevokesTheSession(HttpStatusCode status)
    {
        await using var app = new AuthTestApp(_storage.FullName);
        using var client = app.CreateHttpsClient();
        await app.SeedSessionAsync(client);
        app.Clock.Advance(TimeSpan.FromMinutes(15));
        app.Provider.ProfileStatus = status;
        app.Provider.IsMember = false;

        using var denied = await client.GetAsync("/");
        AssertRedirect(denied, "/sign-in");
        app.Provider.ProfileStatus = HttpStatusCode.OK;
        app.Provider.IsMember = true;
        using var retry = await client.GetAsync("/");
        AssertRedirect(retry, "/sign-in");
        Assert.Equal(1, app.Provider.ProfileRequests);
        Assert.Single(await ReadUsersAsync(app));
    }

    [Fact]
    public async Task AccountDeletionRequiresAntiforgeryRevokesOtherDevicesAndAllowsFreshSignIn()
    {
        await using var app = new AuthTestApp(_storage.FullName);
        using var firstDevice = app.CreateHttpsClient();
        using var secondDevice = app.CreateHttpsClient();
        using var firstLogin = await SignInAsync(firstDevice);
        using var secondLogin = await SignInAsync(secondDevice);
        AssertRedirect(firstLogin, "/");
        AssertRedirect(secondLogin, "/");
        var originalAccount = Assert.Single(await ReadUsersAsync(app));

        using var forgedDelete = await firstDevice.PostAsync("/account/delete", null);
        Assert.Equal(HttpStatusCode.BadRequest, forgedDelete.StatusCode);
        Assert.Single(await ReadUsersAsync(app));
        using var deleted = await PostAccountFormAsync(firstDevice, "/account/delete");
        AssertRedirect(deleted, "/sign-in?deleted=true");
        Assert.Empty(await ReadUsersAsync(app));
        using var stale = await secondDevice.GetAsync("/account");
        AssertRedirect(stale, "/sign-in");

        using var freshLogin = await SignInAsync(firstDevice);
        AssertRedirect(freshLogin, "/");
        Assert.Equal([originalAccount], await ReadUsersAsync(app));
        using var stillStale = await secondDevice.GetAsync("/privacy");
        AssertRedirect(stillStale, "/sign-in");
    }

    [Fact]
    public async Task SigningOutRemovesOnlyTheCurrentSessionEvenDuringAnOutage()
    {
        await using var app = new AuthTestApp(_storage.FullName);
        using var firstDevice = app.CreateHttpsClient();
        using var secondDevice = app.CreateHttpsClient();
        using var firstLogin = await SignInAsync(firstDevice);
        using var secondLogin = await SignInAsync(secondDevice);
        var (ticket, _) = ReadTicket(app, firstLogin);
        using var form = await ReadFormAsync(firstDevice, "/", "/sign-out");
        app.Clock.Advance(TimeSpan.FromMinutes(15));
        app.Provider.ProfileStatus = HttpStatusCode.ServiceUnavailable;

        using var signOut = await firstDevice.PostAsync("/sign-out", form);
        AssertRedirect(signOut, "/sign-in");
        Assert.Null(app.Services.GetRequiredService<BattleNetSessions>()
            .GetUserId(BattleNetSessions.GetId(ticket.Principal)));
        Assert.Single(await ReadUsersAsync(app));
        app.Provider.ProfileStatus = HttpStatusCode.OK;
        Assert.Contains("Tracked Items", await secondDevice.GetStringAsync("/"));
    }

    [Fact]
    public async Task OpenCircuitRetriesAfterAnOutageAndDisconnectsWhenAnotherDeviceDeletesTheAccount()
    {
        await using var app = new AuthTestApp(_storage.FullName);
        using var connectedDevice = app.CreateHttpsClient();
        using var secondDevice = app.CreateHttpsClient();
        using var login = await SignInAsync(connectedDevice);
        using var otherLogin = await SignInAsync(secondDevice);
        var (_, sessionCookie) = ReadTicket(app, login);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var websocketClient = app.Server.CreateWebSocketClient();
        websocketClient.ConfigureRequest = request =>
            request.Headers.Cookie = sessionCookie[..sessionCookie.IndexOf(';')];
        using var socket = await websocketClient.ConnectAsync(new("wss://localhost/_blazor"), timeout.Token);

        await SendFrameAsync(socket, """{"protocol":"json","version":1}""", timeout.Token);
        Assert.Equal("{}", await ReceiveFrameAsync(socket, timeout.Token));
        await SendFrameAsync(socket,
            """{"type":1,"invocationId":"start","target":"StartCircuit","arguments":["https://localhost/","https://localhost/","[]",""]}""",
            timeout.Token);
        var started = await ReadCompletionAsync(socket, "start", timeout.Token);
        Assert.NotEmpty(started.GetProperty("result").GetString()!);

        app.Clock.Advance(TimeSpan.FromMinutes(15));
        app.Provider.ProfileStatus = HttpStatusCode.ServiceUnavailable;
        const string activity =
            """{"type":1,"invocationId":"activity","target":"OnLocationChanging","arguments":[1,"https://localhost/account",null,false]}""";
        await SendFrameAsync(socket, activity, timeout.Token);
        var blocked = await ReadCompletionAsync(socket, "activity", timeout.Token);
        Assert.Contains("temporarily unavailable", blocked.GetProperty("error").GetString());

        app.Provider.ProfileStatus = HttpStatusCode.OK;
        await SendFrameAsync(socket, activity, timeout.Token);
        var retried = await ReadCompletionAsync(socket, "activity", timeout.Token);
        Assert.False(retried.TryGetProperty("error", out _));
        Assert.Equal(4, app.Provider.ProfileRequests);

        using var delete = await PostAccountFormAsync(secondDevice, "/account/delete");
        AssertRedirect(delete, "/sign-in?deleted=true");
        var closingFrame = await ReceiveFrameAsync(socket, timeout.Token);
        if (closingFrame is not null)
        {
            using var close = JsonDocument.Parse(closingFrame);
            Assert.Equal(7, close.RootElement.GetProperty("type").GetInt32());
        }
    }

    private static Task SendFrameAsync(WebSocket socket, string message, CancellationToken cancellationToken) =>
        socket.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(message + "\u001e")),
            WebSocketMessageType.Text, true, cancellationToken);

    private static async Task<string?> ReceiveFrameAsync(WebSocket socket, CancellationToken cancellationToken)
    {
        var buffer = new byte[4096];
        using var frame = new MemoryStream();
        WebSocketReceiveResult message;
        do
        {
            message = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken);
            if (message.MessageType == WebSocketMessageType.Close)
            {
                return null;
            }
            frame.Write(buffer, 0, message.Count);
        } while (!message.EndOfMessage);

        return Encoding.UTF8.GetString(frame.ToArray()).TrimEnd('\u001e');
    }

    private static async Task<JsonElement> ReadCompletionAsync(WebSocket socket, string id, CancellationToken cancellationToken)
    {
        while (await ReceiveFrameAsync(socket, cancellationToken) is { } frame)
        {
            foreach (var record in frame.Split('\u001e', StringSplitOptions.RemoveEmptyEntries))
            {
                using var document = JsonDocument.Parse(record);
                var message = document.RootElement;
                if (message.GetProperty("type").GetInt32() == 3 && message.GetProperty("invocationId").GetString() == id)
                {
                    return message.Clone();
                }
            }
        }

        throw new InvalidOperationException("The circuit closed before the invocation completed.");
    }

    private static async Task<HttpResponseMessage> SignInAsync(HttpClient client)
    {
        using var challenge = await client.GetAsync("/sign-in/battle-net");
        Assert.Equal(HttpStatusCode.Redirect, challenge.StatusCode);
        var destination = challenge.Headers.Location!;
        Assert.Equal("oauth.battle.net", destination.Host);
        var query = QueryHelpers.ParseQuery(destination.Query);
        Assert.Equal("https://localhost/oauth2redirect", query["redirect_uri"].ToString());
        Assert.Contains("wow.profile", query["scope"].ToString().Split(' '));
        return await client.GetAsync(QueryHelpers.AddQueryString("/oauth2redirect",
            new Dictionary<string, string?> { ["state"] = query["state"].ToString(), ["code"] = "synthetic-code" }));
    }

    private static async Task<HttpResponseMessage> PostAccountFormAsync(HttpClient client, string path)
    {
        using var form = await ReadFormAsync(client, "/account", path);
        return await client.PostAsync(path, form);
    }

    private static async Task<FormUrlEncodedContent> ReadFormAsync(HttpClient client, string page, string action)
    {
        var html = await client.GetStringAsync(page);
        var form = Regex.Match(html, $$"""<form\b[^>]*\baction="{{Regex.Escape(action)}}"[^>]*>(.*?)</form>""",
            RegexOptions.Singleline);
        Assert.True(form.Success, $"Expected a form with action {action} on {page}.");
        var token = Regex.Match(form.Groups[1].Value, """name="__RequestVerificationToken" value="([^"]+)""").Groups[1].Value;
        Assert.NotEmpty(token);
        return new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token });
    }

    private static (Microsoft.AspNetCore.Authentication.AuthenticationTicket Ticket, string Header)
        ReadTicket(TestWebApp app, HttpResponseMessage response)
    {
        var options = app.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(BattleNetAuthentication.CookieScheme);
        var prefix = $"{options.Cookie.Name}=";
        var header = Assert.Single(response.Headers.GetValues("Set-Cookie"), value => value.StartsWith(prefix));
        var encoded = header[prefix.Length..header.IndexOf(';')];
        return (options.TicketDataFormat.Unprotect(encoded)!, header);
    }

    private static async Task<string[]> ReadUsersAsync(TestWebApp app)
    {
        var factory = app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using var db = await factory.CreateDbContextAsync();
        return await db.BattleNetUsers.Select(user => user.Id).ToArrayAsync();
    }

    private static async Task<(string Region, int Ruleset)[]> ReadDomainsAsync(TestWebApp app)
    {
        var factory = app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using var db = await factory.CreateDbContextAsync();
        var domains = await db.BattleNetUserDomains.OrderBy(domain => domain.Region)
            .ThenBy(domain => domain.Ruleset).ToListAsync();
        return domains.Select(domain => (domain.Region, domain.Ruleset)).ToArray();
    }

    private static void AssertRedirect(HttpResponseMessage response, string path)
    {
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(path, response.Headers.Location?.OriginalString);
    }

    public void Dispose() => _storage.Delete(recursive: true);

    private sealed class AuthTestApp(
        string dataDirectory, string environment = "Production", bool usePrefixedCredentials = false,
        bool includeMoreGuilds = false) : TestWebApp(dataDirectory)
    {
        private readonly SqliteConnection _keepAlive = new(TestDbContextFactory.CreateConnectionString());
        public TestClock Clock { get; } = new();
        public SimulatedBattleNet Provider { get; } = new();

        protected override IHost CreateHost(IHostBuilder builder)
        {
            _keepAlive.Open();
            var settings = new Dictionary<string, string?>
            {
                [usePrefixedCredentials ? "BattleNet:ClientId" : "ClientID"] = "synthetic-client",
                [usePrefixedCredentials ? "BattleNet:ClientSecret" : "ClientSecret"] = "synthetic-client-secret",
                ["BattleNet:UserIdHashSecret"] = HashSecret
            };
            if (includeMoreGuilds)
            {
                settings["BattleNet:AllowedGuilds:1:Region"] = " EU ";
                settings["BattleNet:AllowedGuilds:1:RulesetId"] = "15";
                settings["BattleNet:AllowedGuilds:1:Slug"] = "another-rp-guild";
                settings["BattleNet:AllowedGuilds:2:Region"] = "EU";
                settings["BattleNet:AllowedGuilds:2:RulesetId"] = "2";
                settings["BattleNet:AllowedGuilds:2:Slug"] = "normal-guild";
            }

            builder.ConfigureHostConfiguration(configuration => configuration.AddInMemoryCollection(settings));
            return base.CreateHost(builder);
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseEnvironment(environment);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.AddDbContextFactory<AppDbContext>(options => options.UseSqlite(_keepAlive.ConnectionString));
                services.AddSingleton<TimeProvider>(Clock);
                services.AddServerSideBlazor().AddHubOptions(options => options.SupportedProtocols!.Add("json"));
                services.AddHttpClient(BattleNetApi.ClientName)
                    .ConfigurePrimaryHttpMessageHandler(() => Provider);
            });
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await _keepAlive.DisposeAsync();
        }
    }

    private sealed class TestClock : TimeProvider
    {
        private long _seconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(Interlocked.Read(ref _seconds));

        public void Advance(TimeSpan interval) => Interlocked.Add(ref _seconds, (long)interval.TotalSeconds);
    }

    private sealed class SimulatedBattleNet : HttpMessageHandler
    {
        private int _profileRequests;
        public int ProfileRequests => Volatile.Read(ref _profileRequests);
        public int LifetimeSeconds { get; set; } = 3600;
        public bool IsMember { get; set; } = true;
        public int Ruleset { get; set; } = 15;
        public HttpStatusCode ProfileStatus { get; set; } = HttpStatusCode.OK;
        public HttpStatusCode NormalRosterStatus { get; set; } = HttpStatusCode.OK;
        public Func<CancellationToken, Task>? OnProfile { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            if (uri.Host == "oauth.battle.net")
            {
                if (uri.AbsolutePath == "/token")
                {
                    Assert.Equal(HttpMethod.Post, request.Method);
                    Assert.Equal("Basic", request.Headers.Authorization?.Scheme);
                    Assert.Equal(Convert.ToBase64String(Encoding.UTF8.GetBytes("synthetic-client:synthetic-client-secret")),
                        request.Headers.Authorization?.Parameter);
                    var form = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(cancellationToken));
                    Assert.Equal("authorization_code", form["grant_type"].ToString());
                    Assert.Equal("synthetic-code", form["code"].ToString());
                    Assert.Equal("https://localhost/oauth2redirect", form["redirect_uri"].ToString());
                    return Json(new { access_token = Token, refresh_token = "synthetic-refresh-token", expires_in = LifetimeSeconds });
                }

                Assert.Equal("/userinfo", uri.AbsolutePath);
                Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
                Assert.Equal(Token, request.Headers.Authorization?.Parameter);
                return Json(new { sub = Subject, battletag = "Synthetic#1234" });
            }

            Assert.Equal("eu.api.blizzard.com", uri.Host);
            Assert.Equal("?namespace=profile-forever-eu", uri.Query);
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            Assert.Contains(request.Headers.Authorization?.Parameter, new[] { Token, "synthetic-token" });
            switch (uri.AbsolutePath)
            {
                case "/profile/user/wow":
                    Interlocked.Increment(ref _profileRequests);
                    if (OnProfile is { } onProfile)
                    {
                        await onProfile(cancellationToken);
                    }
                    return ProfileStatus == HttpStatusCode.OK
                        ? Json(new { wow_accounts = new[] { new { characters = new[] { new { id = 42 } } } } })
                        : new HttpResponseMessage(ProfileStatus);
                case "/data/wow/guild/moonglade-tea-co":
                    return Json(new { id = 100, slug = "moonglade-tea-co", ruleset = new { id = Ruleset } });
                case "/data/wow/guild/moonglade-tea-co/roster":
                    return Json(new
                    {
                        guild = new { id = 100, slug = "moonglade-tea-co" },
                        members = new[] { new { character = new { id = IsMember ? 42 : 43 } } }
                    });
                case "/data/wow/guild/another-rp-guild":
                    return Json(new { id = 101, slug = "another-rp-guild", ruleset = new { id = 15 } });
                case "/data/wow/guild/another-rp-guild/roster":
                    return Json(new
                    {
                        guild = new { id = 101, slug = "another-rp-guild" },
                        members = new[] { new { character = new { id = IsMember ? 42 : 43 } } }
                    });
                case "/data/wow/guild/normal-guild":
                    return Json(new { id = 102, slug = "normal-guild", ruleset = new { id = 2 } });
                case "/data/wow/guild/normal-guild/roster":
                    return NormalRosterStatus == HttpStatusCode.OK
                        ? Json(new
                        {
                            guild = new { id = 102, slug = "normal-guild" },
                            members = new[] { new { character = new { id = 42 } } }
                        })
                        : new HttpResponseMessage(NormalRosterStatus);
                default:
                    throw new InvalidOperationException($"Unexpected Battle.net request to {uri.AbsolutePath}");
            }
        }

        private static HttpResponseMessage Json<T>(T body) => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };
    }
}
