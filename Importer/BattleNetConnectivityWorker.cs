using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Core.Data;
using Core.Data.Entities;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Importer;

public sealed class BattleNetImporterOptions
{
    public string? ClientId { get; set; }
    public string? ClientSecret { get; set; }
}

public sealed class BattleNetConnectivityWorker(
    IHttpClientFactory clients,
    IOptions<BattleNetImporterOptions> options,
    IDbContextFactory<AppDbContext> contexts,
    TimeProvider clock,
    ILogger<BattleNetConnectivityWorker> logger) : BackgroundService
{
    public const string ClientName = "BattleNetImporter";
    private const string TokenEndpoint = "https://oauth.battle.net/token";
    private const string TitlesIndex = "https://eu.api.blizzard.com/data/wow/title/index?namespace=static-forever-eu";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5), clock);
        do
        {
            try
            {
                await CheckConnectivityAsync(stoppingToken);
            }
            catch (Exception error) when (error is DbUpdateException or SqliteException)
            {
                logger.LogError("Could not write an importer audit event to SQLite.");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task CheckConnectivityAsync(CancellationToken cancellationToken)
    {
        var credentials = options.Value;
        if (credentials.ClientId is null || credentials.ClientSecret is null)
        {
            await AuditAsync("Battle.net token acquisition failed because OAuth credentials are missing.", cancellationToken);
            return;
        }

        using var client = clients.CreateClient(ClientName);
        await AuditAsync("Requesting a Battle.net application access token.", cancellationToken);

        string? accessToken = null;
        var receivedTokenResponse = false;
        var failureMessage = "Battle.net token acquisition failed";
        try
        {
            using (var request = new HttpRequestMessage(HttpMethod.Post, TokenEndpoint))
            {
                var credentialsBytes = Encoding.UTF8.GetBytes($"{credentials.ClientId}:{credentials.ClientSecret}");
                request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(credentialsBytes));
                request.Content = new FormUrlEncodedContent([new("grant_type", "client_credentials")]);
                using var response = await client.SendAsync(request, cancellationToken);
                response.EnsureSuccessStatusCode();
                receivedTokenResponse = true;
                accessToken = (await response.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken))?.AccessToken;
            }

            if (string.IsNullOrWhiteSpace(accessToken))
            {
                await AuditAsync($"{failureMessage}. The response contained no access token.", cancellationToken);
                return;
            }

            await AuditAsync("Obtained a Battle.net application access token.", cancellationToken);
            failureMessage = "Battle.net Titles Index verification failed";

            using var titlesRequest = new HttpRequestMessage(HttpMethod.Get, TitlesIndex);
            titlesRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            using var titlesResponse = await client.SendAsync(titlesRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            titlesResponse.EnsureSuccessStatusCode();
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or FormatException
            || error is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            var message = error is HttpRequestException { StatusCode: { } status }
                ? $"{failureMessage} (HTTP {(int)status})."
                : $"{failureMessage}.";
            await AuditAsync(message, cancellationToken);
        }
        finally
        {
            accessToken = null;
            if (receivedTokenResponse)
            {
                // The token response is already disposed and refresh tokens are never deserialized.
                await AuditAsync("Discarded Battle.net token material locally.", CancellationToken.None);
            }
        }
    }

    private async Task AuditAsync(string message, CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        context.AuditEvents.Add(new AuditEvent
        {
            TimestampUtc = clock.GetUtcNow(),
            Origin = "Importer",
            Message = message
        });
        await context.SaveChangesAsync(cancellationToken);
    }

    private sealed record TokenResponse([property: JsonPropertyName("access_token")] string? AccessToken);
}
