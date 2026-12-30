namespace Sufficit.Telephony.Panel.Security;

/// <summary>Serializes work per key, so one slow person never holds up everyone else.</summary>
public sealed class KeyedGate
{
    private readonly Dictionary<string, Slot> slots = [];

    /// <summary>Wait for the key; dispose the result to let the next caller of the same key in.</summary>
    public async Task<IDisposable> Enter(string key, CancellationToken ct)
    {
        Slot slot;
        lock (slots)
        {
            if (!slots.TryGetValue(key, out slot!)) slots[key] = slot = new(this, key);
            slot.Users++;
        }
        try { await slot.Semaphore.WaitAsync(ct); }
        catch { Leave(slot); throw; }
        return slot;
    }

    private void Leave(Slot slot)
    {
        lock (slots)
        {
            if (--slot.Users > 0) return;
            slots.Remove(slot.Key);
            slot.Semaphore.Dispose();
        }
    }

    private sealed class Slot(KeyedGate owner, string key) : IDisposable
    {
        public readonly SemaphoreSlim Semaphore = new(1, 1);
        public readonly string Key = key;
        public int Users;
        public void Dispose() { Semaphore.Release(); owner.Leave(this); }
    }
}
