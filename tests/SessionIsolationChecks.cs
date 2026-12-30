using System.Diagnostics;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Sufficit.Telephony.Panel.Security;

/// <summary>One person's stuck permission read must not hold up the others, and a single lost request must not deny access.</summary>
static class SessionIsolationChecks
{
    public static async Task Run(Action<bool, string> Check)
    {
        using (var sessions = new PanelSessions(new SilentIdentity("stuck", int.MaxValue), TimeProvider.System))
        {
            var stuck = await SignIn(sessions, "stuck");
            var free = await SignIn(sessions, "free");
            var clock = Stopwatch.StartNew();
            var waiting = sessions.IsManagerAsync(stuck, default);
            Check(await sessions.IsManagerAsync(free, default).WaitAsync(TimeSpan.FromSeconds(1)), "Another session answers while one is stuck");
            Check(!waiting.IsCompleted, "The stuck session is still waiting");
            Check(!await waiting, "An Identity that never answers cannot grant access");
            Check(clock.Elapsed < TimeSpan.FromSeconds(8), "The wait for Identity is bounded");
        }
        using (var sessions = new PanelSessions(new SilentIdentity("lost", 1), TimeProvider.System))
            Check(await sessions.IsManagerAsync(await SignIn(sessions, "lost"), default), "A single lost request is repeated");

        var gate = new KeyedGate();
        using var leave = new CancellationTokenSource();
        var held = await gate.Enter("a", default);
        var abandoned = gate.Enter("a", leave.Token);
        leave.Cancel();
        try { await abandoned; throw new Exception("Cancelled wait entered the gate"); }
        catch (OperationCanceledException) { }
        var next = gate.Enter("a", default);
        Check(!next.IsCompleted, "The same key still waits for its turn");
        held.Dispose();
        (await next.WaitAsync(TimeSpan.FromSeconds(1))).Dispose();
        (await gate.Enter("a", default).WaitAsync(TimeSpan.FromSeconds(1))).Dispose();
        Check(true, "The key is free again after everyone left");
    }

    private static async Task<ClaimsPrincipal> SignIn(PanelSessions sessions, string subject)
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new("sub", subject)], "panel", "name", "role"));
        var properties = new AuthenticationProperties { ExpiresUtc = DateTimeOffset.UtcNow.AddHours(1) };
        // The fixture token is the subject, so the fake Identity knows who asks.
        properties.StoreTokens([new() { Name = "access_token", Value = subject }, new() { Name = "expires_at", Value = DateTimeOffset.UtcNow.AddHours(1).ToString("O") }]);
        await sessions.StoreAsync(new(principal, properties, "panel"));
        return principal;
    }
}
