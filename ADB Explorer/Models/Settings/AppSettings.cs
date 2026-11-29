using Wpf.Ui.Appearance;

namespace ADB_Explorer.Models;

public partial class AppSettings : ObservableObject, IJsonOnDeserialized, IJsonOnSerializing
{
    public enum AppTheme
    {
        WindowsDefault,
        Light,
        Dark,
    }

    public enum ThumbnailMode
    {
        Off,
        IconViewOnly,
        OnPhotoDir,
        OnConnect,
    }

    /// <summary>What a newly opened Explorer tab starts at.</summary>
    public enum NewTabLocationMode
    {
        DuplicateCurrentTab,
        DriveView,
        NoLocation,
    }

    public enum ThumbnailAge
    {
        Disabled,
        OneMonth,
        OneWeek,
        OneDay,
        OneHour,
    }

    public enum FileSizeDisplay
    {
        B,
        K,
        KM,
        KMG,
    }

    /// <summary>
    /// Portable-build update policy. Legacy JSON bool values map via
    /// <see cref="CheckForUpdatesJsonConverter"/> (<c>false</c>→<see cref="Off"/>, <c>true</c>→<see cref="Check"/>).
    /// </summary>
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

    void IJsonOnDeserialized.OnDeserialized()
    {
        _locationThumbSize ??= [];
        _locationSorting ??= [];
        SavedLocations ??= [];
        CustomDeviceNames ??= [];
        SharedStorageFileRates ??= [];

        LocationThumbSize = _locationThumbSize;
        LocationSorting = _locationSorting;

        LocationThumbSize.TryAdd(
            AdbLocation.StringFromLocation(Navigation.SpecialLocation.SearchMode),
            ThumbnailService.ThumbnailSize.Disabled);
    }

    void IJsonOnSerializing.OnSerializing()
    {
        _locationThumbSize = LocationThumbSize.Where(kv =>
            kv.Value is not ThumbnailService.ThumbnailSize.Disabled
            and not ThumbnailService.ThumbnailSize.Tiles).ToDictionary();
        _locationSorting = LocationSorting.Where(kv => kv.Value.Property != SortingSelector.SortingProperty.Name || kv.Value.Direction != ListSortDirection.Ascending).ToDictionary();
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

    [JsonIgnore]
    [ObservableProperty]
    public partial Dictionary<string, ThumbnailService.ThumbnailSize> LocationThumbSize { get; set; } = [];

    public Dictionary<string, ThumbnailService.ThumbnailSize> _locationThumbSize { get; set; } = [];

    [ObservableProperty]
    public partial int MaxCustomThumbWeight { get; set; } = 0;

    [ObservableProperty]
    public partial bool SortingPerLocation { get; set; } = true;

    [JsonIgnore]
    [ObservableProperty]
    public partial Dictionary<string, SortingSelector.DirSortingOption> LocationSorting { get; set; } = [];

    public Dictionary<string, SortingSelector.DirSortingOption> _locationSorting { get; set; } = [];

    [JsonConverter(typeof(SavedLocationsJsonConverter))]
    [ObservableProperty]
    public partial ObservableCollection<SavedLocationEntry> SavedLocations { get; set; } = [];

    /// <summary>User-defined device names, keyed by <see cref="LogicalDeviceViewModel.SavedLocationsKey"/>.</summary>
    public Dictionary<string, string> CustomDeviceNames { get; set; } = [];

    /// <summary>Files per second each phone creates in shared storage, keyed like <see cref="CustomDeviceNames"/>; see <see cref="Services.SharedStorageRates"/>.</summary>
    public Dictionary<string, double> SharedStorageFileRates { get; set; } = [];

    [ObservableProperty]
    public partial StorageDevice[] StorageDevices { get; set; }

    [ObservableProperty]
    public partial bool SpecialFolderIcons { get; set; } = true;

    [ObservableProperty]
    public partial bool EnableBusyBox { get; set; } = false;

    [ObservableProperty]
    public partial bool EnableWsa { get; set; } = false;

    [ObservableProperty]
    public partial bool EnableEmulatorDiscovery { get; set; } = false;

    [ObservableProperty]
    public partial SearchBox.SearchBoxMode SearchBox { get; set; } = Controls.SearchBox.SearchBoxMode.CurrentFolder;

    [ObservableProperty]
    public partial bool SearchCaseSensitive { get; set; } = false;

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

    [ObservableProperty]
    public partial string ManualAdbPath { get; set; } = "";

    private bool _disableAdbRestrictionsLoaded;
    private bool _disableAdbRestrictions;
    private bool _disableAdbRestrictionsActive;

    /// <summary>
    /// Whether the Windows Credential Vault responds in time for this app. When false, vault-backed
    /// settings are disabled because their value cannot be persisted. Learned from timed-out or failed
    /// vault I/O and stored in settings.json (not itself vault-backed).
    /// </summary>
    [ObservableProperty]
    public partial bool IsCredentialVaultWritable { get; set; } = true;

    /// <summary>
    /// Whether ADB security restrictions are disabled for this session. Defaults to the safe state
    /// (restrictions enabled) and is set only at launch, once the vault load completes.
    /// </summary>
    [JsonIgnore]
    public bool DisableAdbRestrictionsActive => _disableAdbRestrictionsActive;

    /// <summary>
    /// Loads vault-backed settings on a background thread so a slow or unresponsive Credential Vault
    /// cannot freeze startup (issue #329). Until this completes the app stays in the safe, restricted
    /// state. If the feature turns out to be enabled but ADB was already rejected while the value was
    /// still unknown, ADB verification is re-run so a legitimately-allowed ADB is accepted.
    /// </summary>
    public Task LoadVaultSettingsAsync() => Task.Run(() =>
    {
        if (!IsCredentialVaultWritable)
            return;

        if (!CredentialVaultStore.TryGet(nameof(DisableAdbRestrictions), out var value))
        {
            MarkCredentialVaultUnwritable();
            return;
        }

        bool stored = value == "True";

        // The session ("active") value always reflects what the vault held at launch, even if the user
        // has already toggled the pending setting this session (that change only applies after restart).
        _disableAdbRestrictionsActive = stored;

        // Adopt the stored value as the current setting only if the user has not changed it yet.
        if (!_disableAdbRestrictionsLoaded)
        {
            _disableAdbRestrictions = stored;
            _disableAdbRestrictionsLoaded = true;
            App.SafeInvoke(() => OnPropertyChanged(nameof(DisableAdbRestrictions)));
        }

        // The initial verification may have run under the default restricted state and flagged a
        // user-approved ADB as invalid. Now that the setting is known, re-evaluate.
        if (_disableAdbRestrictionsActive
            && AdbHelper.CurrentAdbState.Status is not AdbHelper.AdbStatus.Valid)
        {
            _ = AdbHelper.CheckAdbVersion();
        }
    });

    public void ClearVaultSettings()
    {
        _disableAdbRestrictions = false;
        _disableAdbRestrictionsActive = false;
        _disableAdbRestrictionsLoaded = true;
    }

    /// <summary>
    /// Persists vault-backed settings. Called on normal app exit; the vault write is timeout-protected
    /// so it cannot hang shutdown even on an unresponsive vault.
    /// </summary>
    public void PersistVaultSettings()
    {
        if (!_disableAdbRestrictionsLoaded || !IsCredentialVaultWritable)
            return;

        if (!CredentialVaultStore.TrySet(nameof(DisableAdbRestrictions), _disableAdbRestrictions ? "True" : "False"))
            MarkCredentialVaultUnwritable();
    }

    private void MarkCredentialVaultUnwritable()
    {
        if (!IsCredentialVaultWritable)
            return;

        App.SafeInvoke(() => IsCredentialVaultWritable = false);
    }

    [JsonIgnore]
    public bool DisableAdbRestrictions
    {
        get => _disableAdbRestrictions;

        set
        {
            if (_disableAdbRestrictionsLoaded && _disableAdbRestrictions == value)
                return;

            _disableAdbRestrictions = value;
            _disableAdbRestrictionsLoaded = true;
            OnPropertyChanged();
        }
    }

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
    public partial FileOpColumnState[] FileOpColumns { get; set; } = [];

    [ObservableProperty]
    public partial FileOpFilter.FilterType[] FileOpFilters { get; set; } = [];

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
    /// How many more times a file that failed to sync is tried before it is left failed (0 - never).
    /// A lane that disconnects doesn't use these up, its files move to the other lane.
    /// </summary>
    [ObservableProperty]
    public partial int AutoRetryFailedItems { get; set; } = 1;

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

    #region graphics

    /// <summary>
    /// Disables HW acceleration
    /// </summary>
    [ObservableProperty]
    public partial bool SwRender { get; set; } = false;

    [ObservableProperty]
    public partial bool UseCustomAccent { get; set; } = false;

    [ObservableProperty]
    public partial string? AccentColorHex { get; set; } = null;

    [JsonIgnore]
    public Color AccentColor
    {
        get
        {
            if (AccentColorHex is { } hex)
                return (Color)ColorConverter.ConvertFromString(hex);
            var sys = ApplicationAccentColorManager.SystemAccent;
            return sys == Colors.Transparent
                ? ApplicationAccentColorManager.GetColorizationColor()
                : sys;
        }
        set => AccentColorHex = $"#{value.R:X2}{value.G:X2}{value.B:X2}";
    }

    partial void OnAccentColorHexChanged(string? value) => OnPropertyChanged(nameof(AccentColor));
    partial void OnUseCustomAccentChanged(bool value) => OnPropertyChanged(nameof(AccentColor));

    #endregion

    [ObservableProperty]
    public partial AppTheme Theme { get; set; } = AppTheme.WindowsDefault;

    public string LastVersion { get; set; } = "0.0.0";

    public string? PrivacyCheckAppVersion { get; set; }

    public DateTime? PendingPrivacyUpdate { get; set; }

    public DateTime? LastAcknowledgedPrivacyUpdate { get; set; }

    [ObservableProperty]
    public partial bool ShowLaunchWsaMessage { get; set; } = true;
    
    public bool? UnrootOnDisconnect { get; set; } = null;

    public string? LastDevice { get; set; } = null;

    [JsonIgnore]
    private CultureInfo? _uiCulture;
    [JsonIgnore]
    public CultureInfo UICulture
    {
        get
        {
            if (_uiCulture is null)
            {
                var uiLanguage = UILanguage;
                _uiCulture = string.IsNullOrEmpty(uiLanguage)
                    ? CultureInfo.InvariantCulture
                    : new(uiLanguage);

                UpdateTranslation();
            }

            return _uiCulture;
        }
        set
        {
            if (SetProperty(ref _uiCulture, value))
            {
                UILanguage = value.Name;
                UpdateTranslation();
            }
        }
    }

    [JsonIgnore]
    public CultureInfo ActualUICulture => UICulture.Equals(CultureInfo.InvariantCulture) ? OriginalUICulture : UICulture;

    /// <summary>Culture used for date, time, and number formatting. Always Windows' regional format when no explicit app language is set.</summary>
    [JsonIgnore]
    public CultureInfo ActualFormatCulture => UICulture.Equals(CultureInfo.InvariantCulture) ? OriginalCulture : UICulture;

    private void UpdateTranslation()
    {
        CultureInfo actual = UICulture.Equals(CultureInfo.InvariantCulture)
            ? OriginalUICulture
            : UICulture;

        // Set the static resource culture so lookups are correct regardless of which
        // thread accesses the resource strings (e.g. context menus outside the visual tree).
        Strings.Resources.Culture = actual;

        AppCulture.ApplyThreadCultures();

        string? percent = actual.Name == "en" || actual.Parent.Name == "en"
                         ? null
                         : $"\u200E{SettingsHelper.GetCurrentPercentageTranslated(actual) * 100:f0}%";

        CultureTranslationProgress.Value = percent;
    }

    [JsonIgnore]
    public ObservableProperty<string> CultureTranslationProgress { get; private set; } = new() { Value = "" };

    [ObservableProperty]
    public partial string UILanguage { get; set; } = "";

    [JsonIgnore]
    private CultureInfo? _originalCulture = null;
    [JsonIgnore]
    public CultureInfo OriginalCulture
    {
        get
        {
            if (_originalCulture is null)
            {
                try
                {
                    _originalCulture = CultureInfo.CurrentCulture;
                }
                catch
                { }
            }
            return _originalCulture;
        }
    }

    [JsonIgnore]
    private CultureInfo? _originalUICulture = null;
    /// <summary>Windows display language, used as the default app UI language.</summary>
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
            return _originalUICulture;
        }
    }

    [ObservableProperty]
    public partial bool ShowLanguageNotification { get; set; } = true;

    [ObservableProperty]
    public partial bool HomeLocationsExpanded { get; set; } = false;
}
