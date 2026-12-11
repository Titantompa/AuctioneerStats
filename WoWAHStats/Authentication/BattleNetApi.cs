using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace WoWAHStats.Authentication;

internal sealed class BattleNetSettings
{
    public string UserIdHashSecret { get; set; } = "";
    public AllowedGuild[] AllowedGuilds { get; set; } = [];
}

internal sealed record AllowedGuild(string Region, int RulesetId, string Slug);

internal enum GuildCheck
{
    Member,
    NotMember,
    TokenRejected,
    Unavailable
}

internal readonly record struct GuildDomain(string Region, int Ruleset);

internal sealed record GuildVerification(HashSet<GuildDomain> Matches, HashSet<GuildDomain> Unresolved, bool TokenRejected = false)
{
    public GuildCheck Result => Matches.Count > 0 ? GuildCheck.Member
        : TokenRejected ? GuildCheck.TokenRejected
        : Unresolved.Count > 0 ? GuildCheck.Unavailable : GuildCheck.NotMember;
}

internal sealed class BattleNetApi(IHttpClientFactory clients, IOptions<BattleNetSettings> settings)
{
    public const string ClientName = "BattleNet";

    public async Task<string?> GetSubjectAsync(string token, CancellationToken cancellationToken)
    {
        using var client = clients.CreateClient(ClientName);
        var user = await GetAsync<UserInfo>(client, "https://oauth.battle.net/userinfo", token, cancellationToken);
        return user?.Subject;
    }

    public async Task<GuildVerification> VerifyGuildsAsync(string token, CancellationToken cancellationToken)
    {
        using var client = clients.CreateClient(ClientName);
        var matches = new HashSet<GuildDomain>();
        var unresolved = new HashSet<GuildDomain>();
        var tokenRejected = false;
        foreach (var region in settings.Value.AllowedGuilds.GroupBy(guild => guild.Region))
        {
            var origin = $"https://{region.Key}.api.blizzard.com";
            var profileNamespace = $"?namespace=profile-forever-{region.Key}";
            HashSet<long> characterIds;
            try
            {
                var account = await GetAsync<AccountProfile>(
                    client, $"{origin}/profile/user/wow{profileNamespace}", token, cancellationToken);
                if (account?.Accounts is null)
                {
                    throw new BattleNetRequestException(GuildCheck.Unavailable);
                }

                characterIds = account.Accounts
                    .SelectMany(account => account?.Characters ?? [])
                    .Select(character => character?.Id ?? 0)
                    .Where(id => id > 0)
                    .ToHashSet();
            }
            catch (BattleNetRequestException error)
            {
                tokenRejected |= error.Result == GuildCheck.TokenRejected;
                unresolved.UnionWith(region.Select(guild => new GuildDomain(region.Key, guild.RulesetId)));
                continue;
            }

            if (characterIds.Count == 0)
            {
                continue;
            }

            foreach (var allowed in region)
            {
                var domain = new GuildDomain(region.Key, allowed.RulesetId);
                if (matches.Contains(domain))
                {
                    continue;
                }

                try
                {
                    var path = $"{origin}/data/wow/guild/{Uri.EscapeDataString(allowed.Slug)}";
                    var guild = await GetAsync<GuildProfile>(client, path + profileNamespace, token, cancellationToken);
                    if (guild is null || guild.Slug != allowed.Slug)
                    {
                        continue;
                    }

                    if (guild.Ruleset is null || guild.Ruleset.Id <= 0 || guild.Id <= 0)
                    {
                        unresolved.Add(domain);
                        continue;
                    }

                    if (guild.Ruleset.Id != allowed.RulesetId)
                    {
                        continue;
                    }

                    var roster = await GetAsync<GuildRoster>(
                        client, $"{path}/roster{profileNamespace}", token, cancellationToken);
                    if (roster?.Guild?.Id != guild.Id || roster.Guild.Slug != allowed.Slug || roster.Members is null)
                    {
                        unresolved.Add(domain);
                        continue;
                    }

                    if (roster.Members.Any(member => member?.Character is { } character && characterIds.Contains(character.Id)))
                    {
                        matches.Add(domain);
                        unresolved.Remove(domain);
                    }
                }
                catch (BattleNetRequestException error)
                {
                    tokenRejected |= error.Result == GuildCheck.TokenRejected;
                    unresolved.Add(domain);
                }
            }
        }

        return new GuildVerification(matches, unresolved, tokenRejected);
    }

    private static async Task<T?> GetAsync<T>(
        HttpClient client, string uri, string token, CancellationToken cancellationToken) where T : class
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        try
        {
            using var response = await client.SendAsync(request, cancellationToken);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                throw new BattleNetRequestException(GuildCheck.TokenRejected);
            }

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<T>(cancellationToken)
                ?? throw new BattleNetRequestException(GuildCheck.Unavailable);
        }
        catch (Exception error) when (error is HttpRequestException or JsonException
            || error is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw new BattleNetRequestException(GuildCheck.Unavailable);
        }
    }

    private sealed record UserInfo([property: JsonPropertyName("sub")] string Subject);
    private sealed record AccountProfile([property: JsonPropertyName("wow_accounts")] WowAccount[]? Accounts);
    private sealed record WowAccount(Character[]? Characters);
    private sealed record Character([property: JsonRequired] long Id);
    private sealed record GuildProfile(
        [property: JsonRequired] long Id,
        [property: JsonRequired] string Slug,
        [property: JsonRequired] Ruleset Ruleset);
    private sealed record Ruleset([property: JsonRequired] int Id);
    private sealed record GuildRoster(
        [property: JsonRequired] GuildReference Guild,
        [property: JsonRequired] RosterMember[] Members);
    private sealed record GuildReference([property: JsonRequired] long Id, [property: JsonRequired] string Slug);
    private sealed record RosterMember([property: JsonRequired] Character Character);
}

internal sealed class BattleNetRequestException(GuildCheck result) : Exception("Battle.net request failed.")
{
    public GuildCheck Result { get; } = result;
}
