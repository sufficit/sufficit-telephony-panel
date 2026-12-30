namespace Sufficit.Telephony.Panel.Operations;

/// <summary>Registered devices of one company, the same evidence the extension board uses.</summary>
/// <param name="Complete">False when a source did not answer: a missing extension then proves nothing.</param>
public sealed record ExtensionRegistrations(EndpointRegistration[] Rows, bool Complete)
{
    /// <summary>Devices of a queue member, which the controller names by endpoint id or by legacy title.</summary>
    public EndpointRegistration[] For(Guid context, string extension) => Rows.Where(r => r.ContextId == context
        && (Guid.TryParse(extension, out var id) ? r.EndpointId == id : r.Title == extension)).ToArray();
}
