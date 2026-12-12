using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.SignalR;

namespace WoWAHStats.Authentication;

internal sealed class BattleNetCircuitHandler(
    BattleNetSessions sessions, AuthenticationStateProvider authenticationState) : CircuitHandler
{
    private string? _sessionId;

    public override async Task OnConnectionUpAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        if (!await IsSessionAuthorizedAsync(cancellationToken))
        {
            throw new InvalidOperationException("The circuit's session could not be verified.");
        }
    }

    public override Func<CircuitInboundActivityContext, Task> CreateInboundActivityHandler(
        Func<CircuitInboundActivityContext, Task> next) => async context =>
    {
        if (await IsSessionAuthorizedAsync())
        {
            await next(context);
        }
    };

    private async Task<bool> IsSessionAuthorizedAsync(CancellationToken cancellationToken = default)
    {
        var state = await authenticationState.GetAuthenticationStateAsync();
        var current = BattleNetSessions.GetId(state.User);
        _sessionId ??= current;
        return _sessionId == current
            && await sessions.ValidateAsync(_sessionId, cancellationToken) == SessionAccess.Granted;
    }
}

// Hub methods such as reconnect can run before a circuit dispatches inbound activity.
internal sealed class BattleNetHubFilter(BattleNetSessions sessions) : IHubFilter
{
    private static readonly object RevocationRegistration = new();

    public async Task OnConnectedAsync(HubLifetimeContext context, Func<HubLifetimeContext, Task> next)
    {
        var caller = context.Context;
        if (sessions.GetRevocationToken(BattleNetSessions.GetId(caller.User)) is not { } revocation)
        {
            caller.Abort();
            return;
        }

        caller.Items[RevocationRegistration] = revocation.Register(caller.Abort);
        await next(context);
    }

    public async Task OnDisconnectedAsync(
        HubLifetimeContext context, Exception? exception, Func<HubLifetimeContext, Exception?, Task> next)
    {
        if (context.Context.Items.Remove(RevocationRegistration, out var registration)
            && registration is CancellationTokenRegistration callback)
        {
            await callback.DisposeAsync();
        }

        await next(context, exception);
    }

    public async ValueTask<object?> InvokeMethodAsync(
        HubInvocationContext context, Func<HubInvocationContext, ValueTask<object?>> next)
    {
        var access = await sessions.ValidateAsync(
            BattleNetSessions.GetId(context.Context.User), context.Context.ConnectionAborted);
        return access switch
        {
            SessionAccess.Granted => await next(context),
            SessionAccess.Unavailable => throw new HubException("Battle.net verification is temporarily unavailable."),
            _ => throw new HubException("Sign in again to continue.")
        };
    }
}
