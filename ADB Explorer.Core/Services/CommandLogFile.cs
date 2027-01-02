namespace ADB_Explorer.Services;

/// <summary>
/// Writes the command log to a file: the entries already in the log, then each new one.
/// New entries wait in memory and are written together every few seconds, and when writing stops.
/// </summary>
public sealed class CommandLogFile(LogCollection log, TimeSpan? flushInterval = null)
{
    /// <summary>The name offered for a new file.</summary>
    public static string DefaultFileName => $"ADB Explorer {DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.log";

    private readonly TimeSpan _flushInterval = flushInterval ?? TimeSpan.FromSeconds(5);

    // Taken before the log's own lock, never while holding it
    private readonly Lock _fileLock = new();

    private readonly ConcurrentQueue<Log> _pending = new();

    private StreamWriter? _writer;
    private Timer? _timer;

    // Writing to the same file again continues after this entry
    private string? _lastPath;
    private Log? _lastEntry;

    /// <summary>The file being written, or <see langword="null"/>.</summary>
    public string? FilePath { get; private set; }

    public bool IsActive => FilePath is not null;

    /// <summary>Writing started or stopped; raised on the thread that caused it.</summary>
    public event Action? Changed;

    /// <summary>The file couldn't be written, so writing stopped; raised on a pool thread, or by <see cref="Stop"/>.</summary>
    public event Action<Exception>? Failed;

    /// <summary>Creates the file, or continues at the end of an existing one. Throws when it can't be written.</summary>
    public void Start(string path)
    {
        Stop();

        lock (_fileLock)
        {
            // Other programs may read, move or delete the file meanwhile
            var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            _writer = new(stream);

            // An empty file was deleted or emptied since, so it gets the whole log again
            if (path != _lastPath || stream.Length == 0)
                _lastEntry = null;

            _lastPath = path;

            log.Locked(() =>
            {
                var written = _lastEntry is null ? 0 : log.IndexOf(_lastEntry) + 1;
                foreach (var entry in log.Skip(written))
                    _pending.Enqueue(entry);

                log.CollectionChanged += OnLogChanged;
            });

            try
            {
                WritePending();
            }
            catch
            {
                Close();
                throw;
            }

            FilePath = path;
            _timer = new(_ => Flush(), null, _flushInterval, _flushInterval);
        }

        Changed?.Invoke();
    }

    /// <summary>Writes what's waiting and closes the file. Does nothing when no file is being written.</summary>
    public void Stop() => Flush(stop: true);

    private void Flush(bool stop = false)
    {
        Exception? error = null;

        lock (_fileLock)
        {
            if (!IsActive)
                return;

            try
            {
                WritePending();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                error = e;
            }

            if (!stop && error is null)
                return;

            Close();
        }

        Changed?.Invoke();

        if (error is not null)
            Failed?.Invoke(error);
    }

    private void WritePending()
    {
        Log? last = null;
        while (_pending.TryDequeue(out var entry))
        {
            _writer!.WriteLine(Format(entry));
            last = entry;
        }

        if (last is null)
            return;

        _writer!.Flush();

        // Only once it's in the file, so that starting again after a failed write repeats what was lost
        _lastEntry = last;
    }

    private void Close()
    {
        log.Locked(() => log.CollectionChanged -= OnLogChanged);

        // Entries added between the last write and here
        try
        {
            WritePending();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Reported by the write before it, or the disk failed in this instant
        }

        _pending.Clear();
        _timer?.Dispose();
        _timer = null;
        FilePath = null;

        try
        {
            _writer?.Dispose();
        }
        catch (IOException)
        {
            // Disposing writes what the failed write left in the buffer
        }

        _writer = null;
    }

    private void OnLogChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action is not NotifyCollectionChangedAction.Add || e.NewItems is null)
            return;

        foreach (Log entry in e.NewItems)
            _pending.Enqueue(entry);
    }

    /// <summary>As the log page shows it, with the date: a file can span days.</summary>
    private static string Format(Log entry)
        => $"{entry.TimeStamp.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} {Log.Printable(entry.ToString())}";
}
