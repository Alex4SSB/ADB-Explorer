namespace ADB_Explorer.Services;

/// <summary>The status bar's thumbnail message: what is being loaded now, in the order the work started.</summary>
public sealed partial class ThumbnailProgress : ObservableObject
{
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(5);

    private readonly TimeSpan _idleTimeout;
    private readonly Func<bool> _isIconPullInProgress;
    private readonly Timer _idleTimer;

    // Changed on the UI thread only, like Text
    private readonly List<string> _running = [];

    private long _idleSince;

    internal ThumbnailProgress(TimeSpan idleTimeout, Func<bool> isIconPullInProgress)
    {
        _idleTimeout = idleTimeout;
        _isIconPullInProgress = isIconPullInProgress;
        _idleTimer = new(_ => PlatformServices.Dispatcher.Post(OnIdle));
    }

    public static ThumbnailProgress Current { get; } = CreateCurrent();

    /// <summary>The newest running step, or empty when nothing is loading.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsActive))]
    public partial string Text { get; private set; } = "";

    public bool IsActive => Text.Length > 0;

    private static ThumbnailProgress CreateCurrent()
    {
        ThumbnailProgress progress = new(IdleTimeout, () => ApkIconService.IsIconPullInProgress);

        // Posted, not invoked: the thumbnail store reports while holding a lock the UI thread may be waiting for
        ThumbnailStore.ThumbnailProgressChanged += (step, isStarting) => PlatformServices.Dispatcher.Post(() => progress.SetStep(step, isStarting));
        ThumbnailStore.ThumbnailPullingProgressUpdated += (_, _) => PlatformServices.Dispatcher.Post(progress.Tick);

        // Icon pulls only: labels are also loaded while scrolling, and must not show the message
        ApkIconService.IconPullProgressChanged += isStarting => PlatformServices.Dispatcher.Post(() => progress.SetIconPull(isStarting));
        ApkIconService.IconLoadProgressTick += () => PlatformServices.Dispatcher.Post(progress.Tick);

        if (ApkIconService.IsIconPullInProgress)
            PlatformServices.Dispatcher.Post(() => progress.SetIconPull(true));

        return progress;
    }

    internal void SetStep(ThumbnailStep step, bool isStarting)
        => Set(TextOf(step), isStarting, isTimed: step is ThumbnailStep.Pulling);

    internal void SetIconPull(bool isStarting)
        => Set(Strings.Resources.S_THUMB_SNACKBAR_APK_ICONS, isStarting, isTimed: true);

    /// <summary>Something arrived, so the pulls aren't stuck.</summary>
    internal void Tick() => _idleSince = Environment.TickCount64;

    private static string TextOf(ThumbnailStep step) => step switch
    {
        ThumbnailStep.ReadingDatabase => Strings.Resources.S_THUMB_SNACKBAR_READING,
        ThumbnailStep.CheckingUpdates => Strings.Resources.S_THUMB_SNACKBAR_CHECKING,
        ThumbnailStep.Pulling => Strings.Resources.S_THUMB_SNACKBAR_PULLING,
        _ => "",
    };

    private void Set(string text, bool isStarting, bool isTimed)
    {
        _running.Remove(text);

        if (isStarting)
            _running.Add(text);

        if (isStarting && isTimed)
        {
            Tick();
            _idleTimer.Change(_idleTimeout, Timeout.InfiniteTimeSpan);
        }

        UpdateText();
    }

    private void UpdateText() => Text = _running.LastOrDefault() ?? "";

    /// <summary>Hides pulls that went quiet, whose end may never be reported.</summary>
    private void OnIdle()
    {
        var left = _idleTimeout - TimeSpan.FromMilliseconds(Environment.TickCount64 - _idleSince);
        if (left > TimeSpan.Zero)
        {
            _idleTimer.Change(left, Timeout.InfiniteTimeSpan);
            return;
        }

        _running.Remove(Strings.Resources.S_THUMB_SNACKBAR_PULLING);

        // One app's icon may take longer than the timeout, so these stay for as long as the queue works
        if (_isIconPullInProgress())
            _idleTimer.Change(_idleTimeout, Timeout.InfiniteTimeSpan);
        else
            _running.Remove(Strings.Resources.S_THUMB_SNACKBAR_APK_ICONS);

        UpdateText();
    }
}
