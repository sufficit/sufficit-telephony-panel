using Sufficit.Telephony.Panel.Security;

namespace Sufficit.Telephony.Panel.Operations;

public sealed class QueueBoardAccess(PanelAccess access, QueueBoardReader reader, QueueDiagnosticsReader? diagnostics = null)
{
    public bool Configured => reader.Configured;
    public async Task<T> Diagnostic<T>(Guid context, Guid node, string endpoint, CancellationToken ct) where T : class
    {
        var permissions = await access.PermissionsAsync(ct);
        if (!permissions.CanRead(context)) throw new UnauthorizedAccessException("Context is not authorized.");
        if (diagnostics is null) throw new InvalidOperationException("Call diagnostics are not configured.");
        var result = await diagnostics.Read<T>(context, node, endpoint, ct);
        permissions = await access.PermissionsAsync(ct);
        if (!permissions.CanRead(context)) throw new UnauthorizedAccessException("Context access expired.");
        return result;
    }
    public async Task<QueueBoardSample[]> Read(Guid? context, CancellationToken ct, RepresentativePortfolio? portfolio = null)
    {
        var permissions = await access.PermissionsAsync(ct);
        if (portfolio is not null)
        {
            portfolio.Check(permissions);
            var scoped = await reader.ReadContexts(portfolio.Companies.Keys, ct);
            portfolio.Check(await access.PermissionsAsync(ct));
            return scoped.Where(s => portfolio.Companies.ContainsKey(s.ContextId)).ToArray();
        }
        context = permissions.SelectContext(context);
        var result = context is null && !permissions.GlobalPanel
            ? await reader.ReadContexts(permissions.PanelContexts, ct)
            : await reader.Read(context, ct);
        permissions = await access.PermissionsAsync(ct);
        permissions.SelectContext(context);
        return result.Where(s => permissions.CanRead(s.ContextId) || permissions.GlobalPanel && s.ContextId == Guid.Empty).ToArray();
    }
}
