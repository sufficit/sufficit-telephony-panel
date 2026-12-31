namespace Sufficit.Telephony.Panel.Operations;

public sealed partial class OperationsAccess
{
    /// <summary>
    /// Registered devices of one company and of <paramref name="members"/> of its queues that belong to another one. Only
    /// managers read the other company; for everyone else those members are reported as unknown, never as unregistered.
    /// Does not touch the state of the extension board.
    /// </summary>
    public async Task<ExtensionRegistrations> ExtensionRegistrations(Guid context, IReadOnlyCollection<string> members, CancellationToken ct)
    {
        var permissions = await Permissions(ct);
        if (!permissions.CanRead(context)) throw new UnauthorizedAccessException();
        var (rows, complete) = await DevicesOf(context, ct);
        var outside = new HashSet<Guid>();
        try
        {
            var own = (await Catalogue(context, ct)).SelectMany(c => c.Channels).Select(EndpointContactTarget.CanonicalId).ToHashSet();
            outside = members.Select(m => Guid.TryParse(m, out var id) ? id : Guid.Empty).Where(id => id != Guid.Empty && !own.Contains(id)).ToHashSet();
        }
        // Without the catalogue nobody can tell whose member it is.
        catch (Exception e) when (SourceUnavailable(e, ct) || e is InvalidOperationException) { complete = false; }
        if (outside.Count > 0 && permissions.Manager)
        {
            var (everyone, answered) = await DevicesOf(null, ct);
            rows = [.. rows, .. everyone.Where(r => r.ContextId != context && outside.Contains(r.EndpointId))];
            complete &= answered;
        }
        var legacy = await LegacySip(ct);
        if (legacy?.Current(DateTimeOffset.UtcNow) == true)
            rows = [.. rows, .. legacy.Registrations(r => r.ContextId == context || permissions.Manager && outside.Contains(r.EndpointId))];
        else if (configuration is not null) complete = false;
        permissions = await Permissions(ct);
        if (!permissions.CanRead(context)) throw new UnauthorizedAccessException();
        return new(rows.Where(r => permissions.CanRead(r.ContextId)).ToArray(), complete) { Outside = outside, OutsideRead = permissions.Manager };
    }

    /// <summary>Registrations complement the queues: a malformed answer must not take the queue numbers down.</summary>
    private async Task<(EndpointRegistration[] Rows, bool Complete)> DevicesOf(Guid? context, CancellationToken ct)
    {
        try { return await ReadRegistrations(context, ct); }
        catch (InvalidDataException) { return ([], false); }
    }
}
