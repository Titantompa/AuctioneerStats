using System.Security.Claims;
using WoWAHStats.Services;

namespace WoWAHStats.Authentication;

internal enum SessionAccess
{
    SignInRequired,
    Granted,
    Unavailable
}

internal sealed class BattleNetSessions(BattleNetApi api, BattleNetAccounts accounts, TimeProvider clock) : IDisposable
{
    public const string SessionClaim = "wowahstats:session";
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan MaximumTimerDelay = TimeSpan.FromDays(30);
    private readonly Lock _lock = new();
    private readonly Dictionary<string, Session> _sessions = [];

    public string? Create(string userId, string token, DateTimeOffset expiresAt, DateTimeOffset checkedAt)
    {
        lock (_lock)
        {
            var remaining = expiresAt - clock.GetUtcNow();
            if (remaining <= TimeSpan.Zero)
            {
                return null;
            }

            var id = Guid.NewGuid().ToString("N");
            var session = new Session(userId, token, expiresAt, checkedAt);
            _sessions.Add(id, session);
            session.StartExpiryTimer(clock.CreateTimer(
                _ => Expire(id), null, TimerDelay(remaining), Timeout.InfiniteTimeSpan));
            return id;
        }
    }

    public IntervalPreferences GetIntervals(string? id)
    {
        lock (_lock)
            return FindActive(id)?.Intervals ?? default;
    }

    public void SetIntervals(string? id, IntervalPreferences preferences)
    {
        lock (_lock)
        {
            if (FindActive(id) is { } session)
                session.Intervals = preferences;
        }
    }

    public string? GetUserId(string? sessionId)
    {
        lock (_lock)
        {
            return FindActive(sessionId)?.UserId;
        }
    }

    public IntradayPreferences GetIntraday(string? id)
    {
        lock (_lock)
            return FindActive(id)?.Intraday ?? default;
    }

    public void SetIntradayLayout(string? id, PlotLayout layout)
    {
        lock (_lock)
        {
            if (FindActive(id) is { } session)
                session.Intraday = session.Intraday with { Layout = layout };
        }
    }

    public void SetIntradayExplanation(string? id, bool collapsed)
    {
        lock (_lock)
        {
            if (FindActive(id) is { } session)
                session.Intraday = session.Intraday with { ExplanationCollapsed = collapsed };
        }
    }

    public CancellationToken? GetRevocationToken(string? sessionId)
    {
        lock (_lock)
        {
            return FindActive(sessionId)?.RevocationToken;
        }
    }

    public async Task<SessionAccess> ValidateAsync(string? sessionId, CancellationToken cancellationToken = default)
    {
        Session session;
        Task<GuildCheck> pending;
        TaskCompletionSource<GuildCheck>? newCheck = null;
        lock (_lock)
        {
            if (FindActive(sessionId) is not { } active)
            {
                return SessionAccess.SignInRequired;
            }

            session = active;
            if (clock.GetUtcNow() - session.CheckedAt < CheckInterval)
            {
                return SessionAccess.Granted;
            }

            if (session.PendingCheck is null)
            {
                newCheck = new(TaskCreationOptions.RunContinuationsAsynchronously);
                session.PendingCheck = newCheck.Task;
            }

            pending = session.PendingCheck;
        }

        if (newCheck is not null)
        {
            _ = RecheckAsync(sessionId!, session, newCheck);
        }

        var result = await pending.WaitAsync(cancellationToken);
        lock (_lock)
        {
            if (FindActive(sessionId) != session)
            {
                return SessionAccess.SignInRequired;
            }

            return result == GuildCheck.Member ? SessionAccess.Granted : SessionAccess.Unavailable;
        }
    }

    public void Revoke(string? id)
    {
        lock (_lock)
        {
            if (id is not null)
            {
                Remove(id);
            }
        }
    }

    public void RevokeAccount(string userId)
    {
        lock (_lock)
        {
            foreach (var id in _sessions.Where(entry => entry.Value.UserId == userId).Select(entry => entry.Key).ToArray())
            {
                Remove(id);
            }
        }
    }

    public static string? GetId(ClaimsPrincipal? user) => user?.FindFirstValue(SessionClaim);

    private async Task RecheckAsync(string id, Session session, TaskCompletionSource<GuildCheck> completion)
    {
        GuildCheck result;
        try
        {
            // Only session revocation can cancel the shared check.
            var verification = await api.VerifyGuildsAsync(session.Token, session.RevocationToken);
            await accounts.UpdateDomainsAsync(session.UserId, verification, session.RevocationToken);
            result = verification.Result;
        }
        catch (BattleNetRequestException error)
        {
            result = error.Result;
        }
        catch (OperationCanceledException) when (session.RevocationToken.IsCancellationRequested)
        {
            result = GuildCheck.TokenRejected;
        }
        catch (Exception error)
        {
            lock (_lock)
            {
                session.PendingCheck = null;
                completion.SetException(error);
            }
            return;
        }

        lock (_lock)
        {
            if (FindActive(id) == session)
            {
                if (result == GuildCheck.Member)
                {
                    session.CheckedAt = clock.GetUtcNow();
                }
                else if (result is GuildCheck.NotMember or GuildCheck.TokenRejected)
                {
                    Remove(id);
                }
            }

            session.PendingCheck = null;
            completion.SetResult(result);
        }
    }

    private Session? FindActive(string? id)
    {
        if (id is null || !_sessions.TryGetValue(id, out var session))
        {
            return null;
        }

        if (session.ExpiresAt > clock.GetUtcNow())
        {
            return session;
        }

        Remove(id);
        return null;
    }

    private void Expire(string id)
    {
        lock (_lock)
        {
            if (FindActive(id) is { } session)
            {
                session.ExpiryTimer!.Change(TimerDelay(session.ExpiresAt - clock.GetUtcNow()), Timeout.InfiniteTimeSpan);
            }
        }
    }

    private static TimeSpan TimerDelay(TimeSpan remaining) =>
        TimeSpan.FromTicks(Math.Clamp(remaining.Ticks, 0, MaximumTimerDelay.Ticks));

    private void Remove(string id)
    {
        if (_sessions.Remove(id, out var session))
        {
            session.Revoke();
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            foreach (var session in _sessions.Values)
            {
                session.Revoke();
            }
            _sessions.Clear();
        }
    }

    private sealed class Session(string userId, string token, DateTimeOffset expiresAt, DateTimeOffset checkedAt)
    {
        private readonly CancellationTokenSource _revoked = new();
        public string UserId { get; } = userId;
        public IntervalPreferences Intervals { get; set; }
        public IntradayPreferences Intraday { get; set; }
        public string Token { get; } = token;
        public DateTimeOffset ExpiresAt { get; } = expiresAt;
        public DateTimeOffset CheckedAt { get; set; } = checkedAt;
        public Task<GuildCheck>? PendingCheck { get; set; }
        public ITimer? ExpiryTimer { get; private set; }
        public CancellationToken RevocationToken { get; private set; }

        public void StartExpiryTimer(ITimer timer)
        {
            ExpiryTimer = timer;
            RevocationToken = _revoked.Token;
        }

        public void Revoke()
        {
            ExpiryTimer?.Dispose();
            _ = CancelAsync();
        }

        private async Task CancelAsync()
        {
            using (_revoked)
            {
                await _revoked.CancelAsync();
            }
        }
    }
}
