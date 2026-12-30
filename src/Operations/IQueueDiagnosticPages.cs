namespace Sufficit.Telephony.Panel.Operations;

/// <summary>Pages of the Queue controller diagnostics. Callers authorize the company first.</summary>
public interface IQueueDiagnosticPages
{
    Task<T> Read<T>(Guid context, Guid node, string endpoint, CancellationToken ct) where T : class;
}
