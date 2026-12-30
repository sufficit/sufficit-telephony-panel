namespace Sufficit.Telephony.Panel.Operations;

public sealed partial class OperationsAccess
{
    /// <summary>Registered devices of one company for the queue page. Does not touch the state of the extension board.</summary>
    public async Task<ExtensionRegistrations> ExtensionRegistrations(Guid context, CancellationToken ct)
    {
        if (!(await Permissions(ct)).CanRead(context)) throw new UnauthorizedAccessException();
        EndpointRegistration[] rows; bool complete;
        // Registrations complement the queues: a malformed answer must not take the queue numbers down.
        try { (rows, complete) = await ReadRegistrations(context, ct); }
        catch (InvalidDataException) { (rows, complete) = ([], false); }
        var now = DateTimeOffset.UtcNow;
        var legacy = await LegacySip(ct);
        if (legacy?.Current(now) == true) rows = [.. rows, .. legacy.Registrations(context)];
        else if (configuration is not null) complete = false;
        if (!(await Permissions(ct)).CanRead(context)) throw new UnauthorizedAccessException();
        return new(rows.Where(r => r.ContextId == context).ToArray(), complete);
    }
}
