namespace Sufficit.Telephony.Panel.Operations;

/// <summary>Registered devices of the members of one company's queues, the same evidence the extension board uses.</summary>
/// <param name="Complete">False when a source did not answer: a missing extension then proves nothing.</param>
public sealed record ExtensionRegistrations(EndpointRegistration[] Rows, bool Complete)
{
    /// <summary>Queue members missing from the company's catalogue: shared by another company, or removed.</summary>
    public IReadOnlySet<Guid> Outside { get; init; } = new HashSet<Guid>();
    /// <summary>False when the user cannot read the owner of the members in <see cref="Outside"/>: their state is unknown.</summary>
    public bool OutsideRead { get; init; }

    /// <summary>Devices of a queue member, which the controller names by endpoint id or by legacy title.</summary>
    public EndpointRegistration[] For(Guid context, string extension) => Guid.TryParse(extension, out var id)
        ? Rows.Where(r => r.EndpointId == id && (r.ContextId == context || Outside.Contains(id))).ToArray()
        : Rows.Where(r => r.ContextId == context && r.Title == extension).ToArray();

    /// <summary>Whether having no device in <see cref="Rows"/> proves that the extension has none.</summary>
    public bool Proves(string extension) => Complete && (OutsideRead || !Guid.TryParse(extension, out var id) || !Outside.Contains(id));
}
