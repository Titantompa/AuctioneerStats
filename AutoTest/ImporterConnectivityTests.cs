using System.Net;
using System.Text;
using AutoTest.Utils;
using Core.Data;
using Core.Data.Entities;
using Importer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AutoTest;

public sealed class ImporterConnectivityTests
{
    [Theory]
    [InlineData(HttpStatusCode.OK, HttpStatusCode.OK, false, false)]
    [InlineData(HttpStatusCode.Unauthorized, HttpStatusCode.OK, true, false)]
    [InlineData(HttpStatusCode.OK, HttpStatusCode.ServiceUnavailable, true, false)]
    [InlineData(HttpStatusCode.OK, HttpStatusCode.OK, false, true)]
    public async Task WorkerChecksConnectivityAndPersistsAudit(
        HttpStatusCode tokenStatus, HttpStatusCode titlesStatus, bool useExplicitCredentials, bool omitAccessToken)
    {
        var storage = Directory.CreateTempSubdirectory("wowahstats-importer-tests-");
        try
        {
            var connectionString = $"Data Source={Guid.NewGuid():N};Mode=Memory;Cache=Shared;Foreign Keys=True";
            await using var keepAlive = new SqliteConnection(connectionString);
            await keepAlive.OpenAsync();
            var credentials = new Dictionary<string, string?>
            {
                ["ClientID"] = "legacy-client",
                ["ClientSecret"] = "legacy-secret",
                ["BattleNet:ClientId"] = "explicit-client",
                ["BattleNet:ClientSecret"] = useExplicitCredentials ? "explicit-secret" : ""
            };
            using var provider = new SimulatedBattleNet(
                tokenStatus, titlesStatus, useExplicitCredentials, omitAccessToken);
            await using var host = new TestWebApp(storage.FullName, runImporter: true);
            await using var app = host.WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(credentials));
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                    services.AddDbContextFactory<AppDbContext>(options => options.UseSqlite(connectionString));
                    services.AddHttpClient(BattleNetConnectivityWorker.ClientName)
                        .ConfigurePrimaryHttpMessageHandler(() => provider);
                });
            });
            var factory = app.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();

            var expectedMessages = new List<string> { "Requesting a Battle.net application access token." };
            if (tokenStatus != HttpStatusCode.OK)
            {
                expectedMessages.Add("Battle.net token acquisition failed (HTTP 401).");
            }
            else
            {
                expectedMessages.Add(omitAccessToken
                    ? "Battle.net token acquisition failed. The response contained no access token."
                    : "Obtained a Battle.net application access token.");
                if (titlesStatus != HttpStatusCode.OK)
                {
                    expectedMessages.Add("Battle.net Titles Index verification failed (HTTP 503).");
                }
                expectedMessages.Add("Discarded Battle.net token material locally.");
            }

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            List<AuditEvent> entries;
            do
            {
                await using var context = await factory.CreateDbContextAsync(timeout.Token);
                entries = await context.AuditEvents.OrderBy(entry => entry.Id).ToListAsync(timeout.Token);
                if (entries.Count < expectedMessages.Count)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(20), timeout.Token);
                }
            } while (entries.Count < expectedMessages.Count);

            Assert.Equal(expectedMessages, entries.Select(entry => entry.Message));
            Assert.All(entries, entry =>
            {
                Assert.Equal("Importer", entry.Origin);
                Assert.Equal(TimeSpan.Zero, entry.TimestampUtc.Offset);
                Assert.NotEqual(default, entry.TimestampUtc);
            });
            Assert.Equal(1, provider.TokenRequests);
            Assert.Equal(tokenStatus == HttpStatusCode.OK && !omitAccessToken ? 1 : 0, provider.TitlesRequests);
        }
        finally
        {
            storage.Delete(recursive: true);
        }
    }

    private sealed class SimulatedBattleNet(
        HttpStatusCode tokenStatus, HttpStatusCode titlesStatus, bool useExplicitCredentials, bool omitAccessToken)
        : HttpMessageHandler
    {
        public int TokenRequests { get; private set; }
        public int TitlesRequests { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri?.AbsoluteUri == "https://oauth.battle.net/token")
            {
                TokenRequests++;
                Assert.Equal(HttpMethod.Post, request.Method);
                Assert.Equal("Basic", request.Headers.Authorization?.Scheme);
                var expectedCredentials = useExplicitCredentials ? "explicit-client:explicit-secret" : "legacy-client:legacy-secret";
                Assert.Equal(Convert.ToBase64String(Encoding.UTF8.GetBytes(expectedCredentials)),
                    request.Headers.Authorization?.Parameter);
                Assert.Equal("grant_type=client_credentials", await request.Content!.ReadAsStringAsync(cancellationToken));
                var body = omitAccessToken
                    ? """{"refresh_token":"test-refresh-token"}"""
                    : """{"access_token":"test-access-token","refresh_token":"test-refresh-token"}""";
                return new HttpResponseMessage(tokenStatus) { Content = new StringContent(body) };
            }

            TitlesRequests++;
            Assert.Equal("https://eu.api.blizzard.com/data/wow/title/index?namespace=static-forever-eu",
                request.RequestUri?.AbsoluteUri);
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            Assert.Equal("test-access-token", request.Headers.Authorization?.Parameter);
            return new HttpResponseMessage(titlesStatus) { Content = new StringContent("""{"titles":[]}""") };
        }
    }
}
