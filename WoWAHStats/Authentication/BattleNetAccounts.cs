using Core.Data;
using Core.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace WoWAHStats.Authentication;

internal sealed class BattleNetAccounts(IDbContextFactory<AppDbContext> contextFactory, BattleNetSessions sessions)
{
    // Account persistence and session creation share the same ordering as account removal.
    private readonly SemaphoreSlim _accountChanges = new(1);

    public async Task<string?> SignInAsync(
        string userId, string token, DateTimeOffset expiresAt, DateTimeOffset checkedAt, CancellationToken cancellationToken)
    {
        await _accountChanges.WaitAsync(cancellationToken);
        try
        {
            await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
            if (!await db.BattleNetUsers.AnyAsync(user => user.Id == userId, cancellationToken))
            {
                db.BattleNetUsers.Add(new BattleNetUser(userId));
                await db.SaveChangesAsync(cancellationToken);
            }

            return sessions.Create(userId, token, expiresAt, checkedAt);
        }
        finally
        {
            _accountChanges.Release();
        }
    }

    public async Task DeleteAsync(string? sessionId, CancellationToken cancellationToken)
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
}
