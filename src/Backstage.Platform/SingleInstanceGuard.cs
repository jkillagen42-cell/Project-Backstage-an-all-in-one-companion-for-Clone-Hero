namespace Backstage.Platform;

/// <summary>
/// Process-wide single-instance guard. The first Backstage process keeps the named mutex for its
/// lifetime; a second process cannot acquire it and exits with a message instead of opening a
/// duplicate window.
/// </summary>
public static class SingleInstanceGuard
{
    /// <summary>Returns the held mutex, or null when another process already holds it.</summary>
    public static Mutex? TryAcquire(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A mutex name is required.", nameof(name));
        Mutex? mutex = null;
        try
        {
            mutex = new Mutex(initiallyOwned: true, name, out bool createdNew);
            if (createdNew) return mutex;
            mutex.Dispose();
            return null;
        }
        catch
        {
            mutex?.Dispose();
            return null;
        }
    }
}
