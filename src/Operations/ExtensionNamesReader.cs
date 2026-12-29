using System.Text.Json;

namespace Sufficit.Telephony.Panel.Operations;

/// <summary>
/// Extension names of a company for one user. Names only help reading: a failed read keeps what was known, never raises
/// an error, and is not repeated before the next interval.
/// </summary>
/// <param name="cards">Catalogue of a company, limited to what the user can read.</param>
public sealed class ExtensionNamesReader(Func<Guid, CancellationToken, Task<EventsPanelCardInfo[]>> cards, TimeProvider clock) : IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);
    private readonly Dictionary<Guid, (DateTimeOffset Until, ExtensionNames Names)> known = [];
    private readonly SemaphoreSlim gate = new(1, 1);

    public async Task<ExtensionNames> Read(Guid context, CancellationToken ct)
    {
        // Parts of one page ask for the same company together: the second one uses the first answer.
        await gate.WaitAsync(ct);
        try
        {
            if (known.TryGetValue(context, out var entry) && entry.Until > clock.GetUtcNow()) return entry.Names;
            var names = entry.Names ?? ExtensionNames.Empty;
            try { names = new(await cards(context, ct)); }
            catch (UnauthorizedAccessException) { names = ExtensionNames.Empty; }
            catch (Exception e) when (!ct.IsCancellationRequested && (e is HttpRequestException or IOException or InvalidOperationException or JsonException or OperationCanceledException)) { }
            ct.ThrowIfCancellationRequested();
            known[context] = (clock.GetUtcNow() + Interval, names);
            return names;
        }
        finally { gate.Release(); }
    }

    public void Dispose() => gate.Dispose();
}
