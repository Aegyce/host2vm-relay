namespace Host2VMRelay;

/// <summary>A shared byte ceiling for independently bounded queues. Release only successful reservations.</summary>
internal sealed class ByteBudget(int capacity)
{
    private int used;
    internal int Used => Volatile.Read(ref used);
    internal bool TryReserve(int bytes) => bytes > 0 && TryChange(bytes);
    internal void Release(int bytes)
    {
        if (bytes <= 0 || !TryChange(-bytes)) throw new InvalidOperationException("Unbalanced UDP reply reservation.");
    }
    private bool TryChange(int bytes)
    {
        int current;
        do
        {
            current = Volatile.Read(ref used);
            if (bytes < -current || bytes > capacity - current) return false;
        } while (Interlocked.CompareExchange(ref used, current + bytes, current) != current);
        return true;
    }
}
