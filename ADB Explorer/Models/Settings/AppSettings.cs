using Wpf.Ui.Appearance;

namespace ADB_Explorer.Models;

/// <summary>The Windows app's settings: the shared ones plus thumbnails, layout, theme and vault-backed values.</summary>
public partial class AppSettings : AppSettingsBase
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

    public enum ThumbnailAge
    {
        Disabled,
        OneMonth,
        OneWeek,
        OneDay,
        OneHour,
    }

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

    protected override void OnDeserialized()
    {
        _locationThumbSize ??= [];
        _locationSorting ??= [];

        LocationThumbSize = _locationThumbSize;
        LocationSorting = _locationSorting;

        LocationThumbSize.TryAdd(
            AdbLocation.StringFromLocation(Navigation.SpecialLocation.SearchMode),
            ThumbnailService.ThumbnailSize.Disabled);
    }

    protected override void OnSerializing()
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

    [ObservableProperty]
    public partial SearchBox.SearchBoxMode SearchBox { get; set; } = Controls.SearchBox.SearchBoxMode.CurrentFolder;

    [ObservableProperty]
    public partial SidePaneMode SidePane { get; set; } = SidePaneMode.Details;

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
    public override bool DisableAdbRestrictionsActive => _disableAdbRestrictionsActive;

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
            && AdbHelper.CurrentAdbState.Status is not AdbStatus.Valid)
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

    [ObservableProperty]
    public partial FileOpColumnState[] FileOpColumns { get; set; } = [];

    [ObservableProperty]
    public partial FileOpFilter.FilterType[] FileOpFilters { get; set; } = [];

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

    public string? PrivacyCheckAppVersion { get; set; }

    public DateTime? PendingPrivacyUpdate { get; set; }

    public DateTime? LastAcknowledgedPrivacyUpdate { get; set; }

    private bool _translationApplied;

    [JsonIgnore]
    public override CultureInfo UICulture
    {
        get
        {
            var culture = base.UICulture;
            if (!_translationApplied)
            {
                _translationApplied = true;
                UpdateTranslation();
            }

            return culture;
        }
        set
        {
            if (Equals(base.UICulture, value))
                return;

            base.UICulture = value;
            OnPropertyChanged();
            UpdateTranslation();
        }
    }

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
}
