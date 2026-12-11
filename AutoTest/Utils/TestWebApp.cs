using System.Collections.Concurrent;
using System.Security.Claims;
using System.Xml.Linq;
using Core.Data;
using Importer;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.EventLog;
using Microsoft.Extensions.Options;
using WoWAHStats.Authentication;

namespace AutoTest.Utils;

internal class TestWebApp(string dataDirectory, InMemoryKeyRepository? keyRepository = null, bool runImporter = false)
    : WebApplicationFactory<Program>
{
    private readonly InMemoryKeyRepository _keys = keyRepository ?? new();

    public HttpClient CreateHttpsClient() => CreateClient(new()
    {
        BaseAddress = new("https://localhost"),
        AllowAutoRedirect = false
    });

    public async Task SeedSessionAsync(HttpClient client)
    {
        var clock = Services.GetRequiredService<TimeProvider>();
        var now = clock.GetUtcNow();
        var expiresAt = now.AddHours(1);
        var accounts = Services.GetRequiredService<BattleNetAccounts>();
        var sessions = Services.GetRequiredService<BattleNetSessions>();
        var sessionId = await accounts.SignInAsync(sessions, "synthetic-user", "synthetic-token", expiresAt, now, new([], []), default);
        var options = Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(BattleNetAuthentication.CookieScheme);
        var identity = new ClaimsIdentity([new Claim(BattleNetSessions.SessionClaim, sessionId!)],
            BattleNetAuthentication.CookieScheme);
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity),
            new AuthenticationProperties { ExpiresUtc = expiresAt }, BattleNetAuthentication.CookieScheme);
        client.DefaultRequestHeaders.Add("Cookie", $"{options.Cookie.Name}={options.TicketDataFormat.Protect(ticket)}");
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        builder.ConfigureHostConfiguration(configuration =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Storage:DataDirectory"] = dataDirectory
            }));
        return base.CreateHost(builder);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureLogging(logging =>
        {
            if (OperatingSystem.IsWindows())
            {
                logging.AddFilter<EventLogLoggerProvider>(_ => false);
            }
        });
        builder.ConfigureServices(services =>
        {
            services.PostConfigure<KeyManagementOptions>(options => options.XmlRepository = _keys);
            if (!runImporter)
            {
                var importer = services.Single(service => service.ImplementationType == typeof(BattleNetAuctionWorker));
                services.Remove(importer);
            }
        });
    }
}

internal sealed class InMemoryKeyRepository : IXmlRepository
{
    private readonly ConcurrentQueue<XElement> _keys = new();

    public IReadOnlyCollection<XElement> GetAllElements() => _keys.ToArray();

    public void StoreElement(XElement element, string friendlyName) => _keys.Enqueue(new XElement(element));
}
