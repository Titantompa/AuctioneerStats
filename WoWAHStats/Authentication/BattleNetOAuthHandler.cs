using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.Extensions.Options;

namespace WoWAHStats.Authentication;

internal sealed class BattleNetOAuthHandler(
    IOptionsMonitor<OAuthOptions> options, ILoggerFactory logger, UrlEncoder encoder,
    IHttpClientFactory clients, BattleNetApi api, BattleNetAccounts accounts, BattleNetSessions sessions,
    IOptions<BattleNetSettings> settings) : OAuthHandler<OAuthOptions>(options, logger, encoder)
{
    protected override async Task<OAuthTokenResponse> ExchangeCodeAsync(OAuthCodeExchangeContext context)
    {
        using var client = clients.CreateClient(BattleNetApi.ClientName);
        using var request = new HttpRequestMessage(HttpMethod.Post, Options.TokenEndpoint);
        var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Options.ClientId}:{Options.ClientSecret}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);
        request.Content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["code"] = context.Code,
            ["grant_type"] = "authorization_code",
            ["redirect_uri"] = context.RedirectUri
        });

        try
        {
            using var response = await client.SendAsync(request, Context.RequestAborted);
            if (!response.IsSuccessStatusCode)
            {
                return OAuthTokenResponse.Failed(new BattleNetRequestException(GuildCheck.Unavailable));
            }

            var receivedAt = TimeProvider.GetUtcNow();
            using var payload = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(Context.RequestAborted));
            var token = payload.RootElement.GetProperty("access_token").GetString();
            var lifetime = payload.RootElement.GetProperty("expires_in");
            if (string.IsNullOrWhiteSpace(token)
                || !int.TryParse(lifetime.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
                || seconds <= 0)
            {
                return OAuthTokenResponse.Failed(new BattleNetRequestException(GuildCheck.Unavailable));
            }

            // Cookie ticket timestamps are stored to whole seconds.
            context.Properties.ExpiresUtc = DateTimeOffset.FromUnixTimeSeconds(receivedAt.ToUnixTimeSeconds())
                .AddSeconds(seconds);
            return OAuthTokenResponse.Success(JsonSerializer.SerializeToDocument(new { access_token = token }));
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException
            or HttpRequestException or OperationCanceledException)
        {
            return OAuthTokenResponse.Failed(new BattleNetRequestException(GuildCheck.Unavailable));
        }
    }

    protected override async Task<AuthenticationTicket> CreateTicketAsync(
        ClaimsIdentity identity, AuthenticationProperties properties, OAuthTokenResponse tokens)
    {
        var token = tokens.AccessToken!;
        var cancellationToken = Context.RequestAborted;
        var subject = await api.GetSubjectAsync(token, cancellationToken);
        if (string.IsNullOrWhiteSpace(subject))
        {
            throw new BattleNetRequestException(GuildCheck.Unavailable);
        }

        var userId = Convert.ToHexString(HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(settings.Value.UserIdHashSecret), Encoding.UTF8.GetBytes(subject)));
        var verification = await api.VerifyGuildsAsync(token, cancellationToken);
        if (verification.Result != GuildCheck.Member)
        {
            await accounts.UpdateDomainsAsync(userId, verification, cancellationToken);
            throw new BattleNetRequestException(verification.Result);
        }

        var sessionId = await accounts.SignInAsync(
            sessions, userId, token, properties.ExpiresUtc!.Value, TimeProvider.GetUtcNow(), verification, cancellationToken);
        if (sessionId is null)
        {
            throw new BattleNetRequestException(GuildCheck.TokenRejected);
        }

        var oldTicket = await Context.AuthenticateAsync(BattleNetAuthentication.CookieScheme);
        sessions.Revoke(BattleNetSessions.GetId(oldTicket.Principal));
        identity.AddClaim(new Claim(BattleNetSessions.SessionClaim, sessionId));
        properties.IsPersistent = true;
        return new AuthenticationTicket(new ClaimsPrincipal(identity), properties, Scheme.Name);
    }
}
