namespace ADB_Explorer.Models;

/// <summary>
/// The command log. Entries are added from any thread, one at a time and only at the end;
/// handlers of its events run inside its lock, so they must not wait for another thread.
/// </summary>
public class LogCollection : ObservableCollection<Log>
{
    /// <summary>The most entries a page shows. Each update lays out all of them, so an unlimited log freezes the app.</summary>
    public const int MaxShownEntries = 1000;

    private readonly Lock _lock = new();

    // The index Add took before the lock may be stale by now
    protected override void InsertItem(int index, Log item)
    {
        lock (_lock)
            base.InsertItem(Count, item);
    }

    protected override void ClearItems()
    {
        lock (_lock)
            base.ClearItems();
    }

    /// <summary>The entries after the first <paramref name="readCount"/>, which moves to the end; at most the newest <paramref name="limit"/>.</summary>
    public List<Log> ReadNew(ref int readCount, int limit)
    {
        lock (_lock)
        {
            var entries = this.Skip(Math.Max(readCount, Count - limit)).ToList();
            readCount = Count;

            return entries;
        }
    }

    /// <summary>Runs <paramref name="action"/> while no entry can be added or removed.</summary>
    public void Locked(Action action)
    {
        lock (_lock)
            action();
    }
}
