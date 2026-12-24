namespace ADB_Explorer.Services;

/// <summary>Holds a decoded image it can load again, so <see cref="ImageBudget"/> may take it away.</summary>
public interface IBudgetedImage
{
    /// <summary>Its place in the budget, managed by <see cref="ImageBudget"/>.</summary>
    LinkedListNode<ImageBudget.Entry>? BudgetNode { get; set; }

    /// <summary>Drops the image, or returns <see langword="false"/> while it's on screen.</summary>
    bool TryReleaseImage();
}

/// <summary>
/// Caps the memory of decoded images: over the limit, the ones unused for longest are dropped.
/// Without it, scrolling a folder of thousands of photos kept them all. For the UI thread only.
/// </summary>
public sealed class ImageBudget(long limit)
{
    public readonly record struct Entry(WeakReference<IBudgetedImage> Owner, long Bytes);

    /// <summary>The file lists' thumbnails, over 1,000 large ones.</summary>
    public static ImageBudget Thumbnails { get; } = new(256L << 20);

    private readonly LinkedList<Entry> _entries = new();

    public long TotalBytes { get; private set; }

    /// <summary>Counts the image <paramref name="owner"/> just loaded, in place of its earlier one.</summary>
    public void Add(IBudgetedImage owner, long bytes)
    {
        Remove(owner);
        AddFirst(owner, bytes);
        Trim();
    }

    /// <summary>Marks the image as just used.</summary>
    public void Touch(IBudgetedImage owner)
    {
        if (owner.BudgetNode is not { } node)
            return;

        _entries.Remove(node);
        _entries.AddFirst(node);
    }

    public void Remove(IBudgetedImage owner)
    {
        if (owner.BudgetNode is not { } node)
            return;

        owner.BudgetNode = null;
        _entries.Remove(node);
        TotalBytes -= node.Value.Bytes;
    }

    private void AddFirst(IBudgetedImage owner, long bytes)
    {
        owner.BudgetNode = _entries.AddFirst(new Entry(new(owner), bytes));
        TotalBytes += bytes;
    }

    private void Trim()
    {
        // Each entry gets one chance, as those on screen stay
        for (var left = _entries.Count; left > 0 && TotalBytes > limit; left--)
        {
            var (reference, bytes) = _entries.Last!.Value;
            if (!reference.TryGetTarget(out var owner))
            {
                // Its list is gone, and the image with it
                _entries.RemoveLast();
                TotalBytes -= bytes;
                continue;
            }

            if (owner.TryReleaseImage())
                Remove(owner);
            else
                Touch(owner);
        }
    }
}
