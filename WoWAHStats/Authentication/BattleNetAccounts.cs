using Core.Data;
using Core.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace WoWAHStats.Authentication;

internal sealed class BattleNetAccounts(IDbContextFactory<AppDbContext> contextFactory)
{
    // Account persistence and session creation share the same ordering as account removal.
    private readonly SemaphoreSlim _accountChanges = new(1);

    public async Task<string?> SignInAsync(
        BattleNetSessions sessions, string userId, string token, DateTimeOffset expiresAt, DateTimeOffset checkedAt,
        GuildVerification verification, CancellationToken cancellationToken)
    {
        await _accountChanges.WaitAsync(cancellationToken);
        try
        {
            await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
            if (!await db.BattleNetUsers.AnyAsync(user => user.Id == userId, cancellationToken))
            {
                db.BattleNetUsers.Add(new BattleNetUser(userId));
            }

            await SaveDomainsAsync(db, userId, verification, cancellationToken);
            return sessions.Create(userId, token, expiresAt, checkedAt);
        }
        finally
        {
            _accountChanges.Release();
        }
    }

    public async Task UpdateDomainsAsync(string userId, GuildVerification verification, CancellationToken cancellationToken)
    {
        await _accountChanges.WaitAsync(cancellationToken);
        try
        {
            await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
            if (await db.BattleNetUsers.AnyAsync(user => user.Id == userId, cancellationToken))
            {
                await SaveDomainsAsync(db, userId, verification, cancellationToken);
            }
        }
        finally
        {
            _accountChanges.Release();
        }
    }

    public async Task DeleteAsync(BattleNetSessions sessions, string? sessionId, CancellationToken cancellationToken)
    {
        await _accountChanges.WaitAsync(cancellationToken);
        try
        {
            if (sessions.GetUserId(sessionId) is { } userId)
            {
                await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
                await db.BattleNetUsers.Where(user => user.Id == userId).ExecuteDeleteAsync(cancellationToken);
                sessions.RevokeAccount(userId);
            }
        }
        finally
        {
            _accountChanges.Release();
        }
    }

    private static async Task SaveDomainsAsync(
        AppDbContext db, string userId, GuildVerification verification, CancellationToken cancellationToken)
    {
        var saved = await db.BattleNetUserDomains.Where(domain => domain.UserId == userId).ToListAsync(cancellationToken);
        foreach (var domain in saved)
        {
            var key = new GuildDomain(domain.Region, domain.Ruleset);
            if (!verification.Matches.Contains(key) && !verification.Unresolved.Contains(key))
            {
                db.BattleNetUserDomains.Remove(domain);
            }
        }

        var existing = saved.Select(domain => new GuildDomain(domain.Region, domain.Ruleset)).ToHashSet();
        db.BattleNetUserDomains.AddRange(verification.Matches.Except(existing)
            .Select(domain => new BattleNetUserDomain(userId, domain.Region, domain.Ruleset)));
        await db.SaveChangesAsync(cancellationToken);
    }
}
