namespace ADB_Explorer.Models;

/// <summary>
/// The settings every UI shares, saved as JSON by <see cref="SettingsStore"/>.
/// The Windows app derives its <c>AppSettings</c> from this; other UIs use it as is.
/// </summary>
public partial class AppSettingsBase : ObservableObject, IJsonOnDeserialized, IJsonOnSerializing
{
    /// <summary>What a newly opened Explorer tab starts at.</summary>
    public enum NewTabLocationMode
    {
        DuplicateCurrentTab,
        DriveView,
        NoLocation,
    }

    /// <summary>
    /// Portable-build update policy. Legacy JSON bool values map via
    /// <see cref="CheckForUpdatesJsonConverter"/> (<c>false</c>→<see cref="Off"/>, <c>true</c>→<see cref="Check"/>).
    /// </summary>
    /// <summary>The app's theme; the default follows the OS (Windows, or the desktop's color scheme on Linux).</summary>
    public enum AppTheme
    {
        WindowsDefault,
        Light,
        Dark,
    }

    public enum UpdatesMode
    {
        Off,
        Check,
        Update,
    }

    /// <summary>
    /// Reads legacy <see cref="bool"/> values and current <see cref="UpdatesMode"/> numbers/names.
    /// </summary>
    private sealed class CheckForUpdatesJsonConverter : JsonConverter<UpdatesMode>
    {
        public override UpdatesMode Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            return reader.TokenType switch
            {
                JsonTokenType.False => UpdatesMode.Off,
                JsonTokenType.True => UpdatesMode.Check,
                JsonTokenType.Number when reader.TryGetInt32(out var number)
                    && Enum.IsDefined(typeof(UpdatesMode), number)
                    => (UpdatesMode)number,
                JsonTokenType.String when Enum.TryParse<UpdatesMode>(reader.GetString(), ignoreCase: true, out var named)
                    => named,
                _ => UpdatesMode.Check,
            };
        }

        public override void Write(Utf8JsonWriter writer, UpdatesMode value, JsonSerializerOptions options)
            => writer.WriteNumberValue((int)value);
    }

    /// <summary>
    /// Reads legacy <see cref="bool"/> values for the former AllowMultiOp toggle
    /// (<c>false</c>→1, <c>true</c>→32) and clamps numeric values to 1–999.
    /// </summary>
    private sealed class MaxSimultaneousOpsJsonConverter : JsonConverter<int>
    {
        public override int Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            return reader.TokenType switch
            {
                JsonTokenType.False => MaxSimultaneousOpsMin,
                JsonTokenType.True => MaxSimultaneousOpsDefault,
                JsonTokenType.Number when reader.TryGetInt32(out var number)
                    => Math.Clamp(number, MaxSimultaneousOpsMin, MaxSimultaneousOpsMax),
                JsonTokenType.String when int.TryParse(reader.GetString(), out var parsed)
                    => Math.Clamp(parsed, MaxSimultaneousOpsMin, MaxSimultaneousOpsMax),
                _ => MaxSimultaneousOpsDefault,
            };
        }

        public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options)
            => writer.WriteNumberValue(Math.Clamp(value, MaxSimultaneousOpsMin, MaxSimultaneousOpsMax));
    }

    /// <summary>
    /// Reads the legacy flat <c>["path", ...]</c> array (each becomes an unclaimed entry with a
    /// <see langword="null"/> <see cref="SavedLocationEntry.DeviceId"/>) as well as the current
    /// <c>[{"DeviceId":..,"Path":..}, ...]</c> array.
    /// </summary>
    private sealed class SavedLocationsJsonConverter : JsonConverter<ObservableCollection<SavedLocationEntry>>
    {
        public override ObservableCollection<SavedLocationEntry> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var result = new ObservableCollection<SavedLocationEntry>();
            if (reader.TokenType != JsonTokenType.StartArray)
                return result;

            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                if (reader.TokenType == JsonTokenType.String)
                    result.Add(new(null, reader.GetString() ?? ""));
                else if (reader.TokenType == JsonTokenType.StartObject
                    && JsonSerializer.Deserialize<SavedLocationEntry>(ref reader, options) is { } entry)
                    result.Add(entry);
            }

            return result;
        }

        public override void Write(Utf8JsonWriter writer, ObservableCollection<SavedLocationEntry> value, JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            foreach (var entry in value)
                JsonSerializer.Serialize(writer, entry, options);
            writer.WriteEndArray();
        }
    }

    public const int MaxSimultaneousOpsMin = 1;
    public const int MaxSimultaneousOpsMax = 999;
    public const int MaxSimultaneousOpsDefault = 32;

    public const int AutoRetryFailedItemsMax = 10;

    void IJsonOnDeserialized.OnDeserialized()
    {
        SavedLocations ??= [];
        CustomDeviceNames ??= [];
        SharedStorageFileRates ??= [];

        _locationSorting ??= [];
        LocationSorting = _locationSorting;

        _locationThumbSize ??= [];
        LocationThumbSize = _locationThumbSize;
        LocationThumbSize.TryAdd(
            AdbLocation.StringFromLocation(Navigation.SpecialLocation.SearchMode),
            ThumbnailSize.Disabled);

        if (_adbSource is { } adbSource)
            AdbSource = adbSource;
        else if (!string.IsNullOrEmpty(ManualAdbPath))
            AdbSource = AdbSourceMode.CustomPath;

        OnDeserialized();
    }

    void IJsonOnSerializing.OnSerializing()
    {
        // Details is the default and Tiles is the drives view's own, so neither is worth saving
        _locationThumbSize = LocationThumbSize.Where(kv =>
            kv.Value is not ThumbnailSize.Disabled
            and not ThumbnailSize.Tiles).ToDictionary();

        _adbSource = AdbSource;

        // Name ascending is the default, so it isn't worth saving
        _locationSorting = LocationSorting.Where(kv => kv.Value.Property != SortingProperty.Name || kv.Value.Direction != System.ComponentModel.ListSortDirection.Ascending).ToDictionary();

        OnSerializing();
    }

    /// <summary>The sort chosen for each folder, when <see cref="SortingPerLocation"/> is on.</summary>
    [JsonIgnore]
    [ObservableProperty]
    public partial Dictionary<string, DirSortingOption> LocationSorting { get; set; } = [];

    public Dictionary<string, DirSortingOption> _locationSorting { get; set; } = [];

    /// <summary>The view size chosen for each folder, when <see cref="ThumbSizePerLocation"/> is on.</summary>
    [JsonIgnore]
    [ObservableProperty]
    public partial Dictionary<string, ThumbnailSize> LocationThumbSize { get; set; } = [];

    public Dictionary<string, ThumbnailSize> _locationThumbSize { get; set; } = [];

    /// <summary>Runs after the JSON is read, once the base collections are not null.</summary>
    protected virtual void OnDeserialized() { }

    /// <summary>Runs before the settings are written as JSON.</summary>
    protected virtual void OnSerializing() { }

    [JsonConverter(typeof(SavedLocationsJsonConverter))]
    [ObservableProperty]
    public partial ObservableCollection<SavedLocationEntry> SavedLocations { get; set; } = [];

    /// <summary>User-defined device names, keyed by <see cref="LogicalDeviceViewModel.SavedLocationsKey"/>.</summary>
    public Dictionary<string, string> CustomDeviceNames { get; set; } = [];

    /// <summary>Which operations the Operations page shows, by state.</summary>
    [ObservableProperty]
    public partial FileOpFilter.FilterType[] FileOpFilters { get; set; } = [];

    /// <summary>The Operations page's columns: shown, order and width.</summary>
    [ObservableProperty]
    public partial FileOpColumnState[] FileOpColumns { get; set; } = [];

    /// <summary>Files per second each phone creates in shared storage, keyed like <see cref="CustomDeviceNames"/>; see <see cref="Services.SharedStorageRates"/>.</summary>
    public Dictionary<string, double> SharedStorageFileRates { get; set; } = [];

    [ObservableProperty]
    public partial StorageDevice[] StorageDevices { get; set; } = [];

    [ObservableProperty]
    public partial bool SpecialFolderIcons { get; set; } = true;

    [ObservableProperty]
    public partial bool EnableBusyBox { get; set; } = false;

    [ObservableProperty]
    public partial bool EnableWsa { get; set; } = false;

    [ObservableProperty]
    public partial bool EnableEmulatorDiscovery { get; set; } = false;

    [ObservableProperty]
    public partial bool SearchCaseSensitive { get; set; } = false;

    /// <summary>Whether the search box filters the open folder or searches it and every folder below.</summary>
    [ObservableProperty]
    public partial SearchBoxMode SearchBox { get; set; } = SearchBoxMode.CurrentFolder;

    [ObservableProperty]
    public partial bool SearchContents { get; set; } = false;

    [ObservableProperty]
    public partial bool SearchArchives { get; set; } = false;

    [ObservableProperty]
    public partial bool SearchDisplayPathRelative { get; set; } = true;

    [ObservableProperty]
    public partial bool IsDetailsPaneOpen { get; set; } = false;

    [ObservableProperty]
    public partial int DetailsPaneWidth { get; set; } = 300;

    /// <summary>What the side pane shows: the selection's details or a preview of its content.</summary>
    [ObservableProperty]
    public partial SidePaneMode SidePane { get; set; } = SidePaneMode.Details;

    [ObservableProperty]
    public partial int NavigationPaneWidth { get; set; } = 240;

    [ObservableProperty]
    public partial int MaxPreviewFileSize { get; set; } = 300;

    [ObservableProperty]
    public partial bool WindowMaximized { get; set; } = false;

    [ObservableProperty]
    public partial bool ShowMessageOnCrash { get; set; } = true;

    [ObservableProperty]
    public partial FileSizeDisplay FileSizeMode { get; set; } = FileSizeDisplay.KMG;

    [ObservableProperty]
    public partial int FileSizeDecimal { get; set; } = 1;

    #region paths

    private string _defaultFolder = "";
    /// <summary>
    /// Default Folder For Pull On Double-Click And Folder / File Browsers
    /// </summary>
    public string DefaultFolder
    {
        get => _defaultFolder;
        set
        {
            if (SetProperty(ref _defaultFolder, value))
                OnPropertyChanged(nameof(IsPullOnDoubleClickEnabled));
        }
    }

    [JsonIgnore]
    public bool IsPullOnDoubleClickEnabled => !string.IsNullOrEmpty(DefaultFolder);

    public enum AdbSourceMode
    {
        EnvironmentPath,
        CustomPath,
    }

    [ObservableProperty]
    public partial string ManualAdbPath { get; set; } = "";

    /// <summary>Whether adb is looked up on PATH or taken from <see cref="ManualAdbPath"/>, which is kept either way.</summary>
    [JsonIgnore]
    [ObservableProperty]
    public partial AdbSourceMode AdbSource { get; set; }

    /// <summary>The saved <see cref="AdbSource"/>; settings from before it existed have none, and a set path means custom.</summary>
    public AdbSourceMode? _adbSource { get; set; }

    /// <summary>The adb path to use, or empty to look adb up on PATH.</summary>
    [JsonIgnore]
    public string ActiveAdbPath => AdbSource is AdbSourceMode.CustomPath ? ManualAdbPath : "";

    private string _notifiedActiveAdbPath = "";

    partial void OnManualAdbPathChanged(string value) => NotifyActiveAdbPath();

    partial void OnAdbSourceChanged(AdbSourceMode value) => NotifyActiveAdbPath();

    // Only a real change switches adb: a hidden path or a source change that keeps the same adb doesn't
    private void NotifyActiveAdbPath()
    {
        if (ActiveAdbPath == _notifiedActiveAdbPath)
            return;

        _notifiedActiveAdbPath = ActiveAdbPath;
        OnPropertyChanged(nameof(ActiveAdbPath));
    }

    /// <summary>Whether adb's mDNS discovery is checked and its card shown; only the Linux app offers it.</summary>
    [ObservableProperty]
    public partial bool EnableMdns { get; set; } = true;

    /// <summary>Whether the checks on the adb executable's path and signature are off for this session.</summary>
    [JsonIgnore]
    public virtual bool DisableAdbRestrictionsActive => false;

    #endregion

    #region device

    [ObservableProperty]
    public partial bool SaveDevices { get; set; } = true;

    /// <summary>
    /// Automatically Open Device For Browsing
    /// </summary>
    [ObservableProperty]
    public partial bool AutoOpen { get; set; } = false;

    /// <summary>
    /// Automatically Try To Open Devices Using Root Privileges
    /// </summary>
    [ObservableProperty]
    public partial bool AutoRoot { get; set; } = false;

    #endregion

    #region Drives & Features

    [ObservableProperty]
    public partial bool PollDrives { get; set; } = true;

    /// <summary>
    /// Enable moving deleted items to a special folder, instead of permanently deleting them
    /// </summary>
    [ObservableProperty]
    public partial bool EnableRecycle { get; set; } = false;

    [ObservableProperty]
    public partial bool EnableApk { get; set; } = false;

    #endregion

    #region adb

    /// <summary>
    /// <see langword="false"/> - disables polling for both ADB devices and mDNS services. Enables manual refresh button
    /// </summary>
    [ObservableProperty]
    public partial bool PollDevices { get; set; } = true;

    /// <summary>
    /// Enables battery information for all devices (polling and displaying)
    /// </summary>
    [ObservableProperty]
    public partial bool PollBattery { get; set; } = true;

    /// <summary>
    /// <see langword="false"/> - disables logging of commands and command log button
    /// </summary>
    [ObservableProperty]
    public partial bool EnableLog { get; set; } = false;

    [ObservableProperty]
    public partial bool KillAdbOnExit { get; set; } = true;

    #endregion

    #region File Ops

    [ObservableProperty]
    public partial bool StopPollingOnSync { get; set; } = false;

    /// <summary>
    /// Max concurrent file operations (and sync threads). Legacy JSON bool values map via
    /// <see cref="MaxSimultaneousOpsJsonConverter"/> (<c>false</c>→1, <c>true</c>→32).
    /// </summary>
    [JsonPropertyName("AllowMultiOp")]
    [JsonConverter(typeof(MaxSimultaneousOpsJsonConverter))]
    [ObservableProperty]
    public partial int MaxSimultaneousOps { get; set; } = MaxSimultaneousOpsDefault;

    /// <summary>
    /// Concurrent thumbnail pulls and APK icon loads: ⌈<see cref="MaxSimultaneousOps"/> / 6⌉.
    /// Each of those jobs fans out into several adb processes, so the full ops limit is too high.
    /// </summary>
    [JsonIgnore]
    public int ThumbAndIconConcurrency
    {
        get
        {
            var ops = Math.Clamp(MaxSimultaneousOps, MaxSimultaneousOpsMin, MaxSimultaneousOpsMax);
            return Math.Max(1, (ops + 5) / 6);
        }
    }

    /// <summary>
    /// How many more times a file that failed to sync is tried before it is left failed (0 - never).
    /// A lane that disconnects doesn't use these up, its files move to the other lane.
    /// </summary>
    [ObservableProperty]
    public partial int AutoRetryFailedItems { get; set; } = 1;

    /// <summary>Transferred files are compared with their sources, and a move deletes its source only after they matched.</summary>
    [ObservableProperty]
    public partial bool ValidateTransfers { get; set; }

    [ObservableProperty]
    public partial bool RescanOnPush { get; set; } = true;

    [ObservableProperty]
    public partial bool KeepDateModified { get; set; } = true;

    /// <summary>
    /// Files whose names a target doesn't allow (Windows, or a drive with restricted naming) get lookalike characters there,
    /// instead of being refused. Also lets the mount show them on drives that aren't FUSE.
    /// </summary>
    [ObservableProperty]
    public partial bool SubstituteIllegalNames { get; set; } = false;

    #endregion

    #region about

    /// <summary>
    /// Portable builds: whether to check for (or apply) updates from GitHub releases on launch.
    /// </summary>
    [JsonConverter(typeof(CheckForUpdatesJsonConverter))]
    [ObservableProperty]
    public partial UpdatesMode CheckForUpdates { get; set; } = UpdatesMode.Check;

    #endregion

    #region File Behavior

    [ObservableProperty]
    public partial bool ShowExtensions { get; set; } = true;

    [ObservableProperty]
    public partial bool ShowSystemPackages { get; set; } = true;

    [ObservableProperty]
    public partial bool ShowHiddenItems { get; set; } = true;

    [ObservableProperty]
    public partial NewTabLocationMode NewTabLocation { get; set; } = NewTabLocationMode.DriveView;

    #endregion

    #region Double Click

    [ObservableProperty]
    public partial bool DoubleClickToPull { get; set; } = false;

    #endregion

    public string LastVersion { get; set; } = "0.0.0";

    public string? PrivacyCheckAppVersion { get; set; }

    public DateTime? PendingPrivacyUpdate { get; set; }

    public DateTime? LastAcknowledgedPrivacyUpdate { get; set; }

    [ObservableProperty]
    public partial bool ShowLaunchWsaMessage { get; set; } = true;

    public bool? UnrootOnDisconnect { get; set; } = null;

    public string? LastDevice { get; set; } = null;

    #region culture

    [ObservableProperty]
    public partial string UILanguage { get; set; } = "";

    private CultureInfo? _originalCulture = null;
    /// <summary>The OS regional format, used for numbers and dates when no app language is set.</summary>
    [JsonIgnore]
    public CultureInfo OriginalCulture
    {
        get
        {
            if (_originalCulture is null)
            {
                try
                {
                    // Linux desktops keep the region apart from the language; .NET's CurrentCulture only sees the language
                    if (OperatingSystem.IsLinux())
                        _originalCulture = Platform.Linux.LinuxFormatCulture.Current();

                    _originalCulture ??= CultureInfo.CurrentCulture;
                }
                catch
                { }
            }

            return _originalCulture ?? CultureInfo.InvariantCulture;
        }
    }

    private CultureInfo? _originalUICulture = null;
    /// <summary>OS display language, used as the default app UI language.</summary>
    [JsonIgnore]
    public CultureInfo OriginalUICulture
    {
        get
        {
            if (_originalUICulture is null)
            {
                try
                {
                    _originalUICulture = CultureInfo.CurrentUICulture;
                }
                catch
                { }
            }

            return _originalUICulture ?? CultureInfo.InvariantCulture;
        }
    }

    private (string Name, CultureInfo Culture)? _languageCulture;

    /// <summary>The culture <see cref="UILanguage"/> names, or the invariant culture when it's empty or unknown.</summary>
    [JsonIgnore]
    public virtual CultureInfo UICulture
    {
        get
        {
            if (_languageCulture is { } cached && cached.Name == UILanguage)
                return cached.Culture;

            CultureInfo culture;
            try
            {
                culture = string.IsNullOrEmpty(UILanguage) ? CultureInfo.InvariantCulture : new(UILanguage);
            }
            catch (CultureNotFoundException)
            {
                culture = CultureInfo.InvariantCulture;
            }

            _languageCulture = (UILanguage, culture);
            return culture;
        }
        set => UILanguage = value.Name;
    }

    [JsonIgnore]
    public CultureInfo ActualUICulture => UICulture.Equals(CultureInfo.InvariantCulture) ? OriginalUICulture : UICulture;

    /// <summary>Culture for numbers, dates and times: the OS regional format when no explicit app language is set.</summary>
    [JsonIgnore]
    public CultureInfo ActualFormatCulture => UICulture.Equals(CultureInfo.InvariantCulture) ? OriginalCulture : UICulture;

    #endregion

    [ObservableProperty]
    public partial bool ShowLanguageNotification { get; set; } = true;

    [ObservableProperty]
    public partial bool HomeLocationsExpanded { get; set; } = false;

    [ObservableProperty]
    public partial AppTheme Theme { get; set; } = AppTheme.WindowsDefault;

    [ObservableProperty]
    public partial bool UseCustomAccent { get; set; } = false;

    /// <summary>The custom accent as #RRGGBB; null follows the system accent.</summary>
    [ObservableProperty]
    public partial string? AccentColorHex { get; set; } = null;

    public enum ThumbnailMode
    {
        Off,
        IconViewOnly,
        OnPhotoDir,
        OnConnect,
    }

    public enum ThumbnailAge
    {
        Disabled,
        OneMonth,
        OneWeek,
        OneDay,
        OneHour,
    }

    [ObservableProperty]
    public partial ThumbnailAge ThumbsAge { get; set; } = ThumbnailAge.Disabled;

    [ObservableProperty]
    public partial ThumbnailMode ThumbsMode { get; set; } = ThumbnailMode.Off;

    [ObservableProperty]
    public partial bool MovieThumbsEnabled { get; set; } = false;

    [ObservableProperty]
    public partial bool PersistThumbs { get; set; } = true;

    [ObservableProperty]
    public partial bool ThumbSizePerLocation { get; set; } = true;

    [ObservableProperty]
    public partial int MaxCustomThumbWeight { get; set; } = 0;

    [ObservableProperty]
    public partial bool SortingPerLocation { get; set; } = true;

    /// <summary>Draws without the GPU; read at startup, so a change applies after a restart.</summary>
    [ObservableProperty]
    public partial bool SwRender { get; set; } = false;

    /// <summary>Turns off the app's animations; only the cross-platform app offers it, the Windows one animates as its controls do.</summary>
    [ObservableProperty]
    public partial bool DisableAnimation { get; set; } = false;
}
