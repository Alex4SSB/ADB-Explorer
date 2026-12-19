namespace ADB_Explorer.Services;

/// <summary>Why adb doesn't list a phone that Windows sees on USB.</summary>
public enum UnlistedPhoneProblem
{
    /// <summary>No adb interface: USB debugging is off.</summary>
    DebuggingOff,

    /// <summary>The adb interface has no working driver.</summary>
    DriverMissing,

    /// <summary>The adb interface works, but adb hasn't listed the phone.</summary>
    NotListed,
}

public sealed record UnlistedPhone(string Name, PhoneMaker Maker, UnlistedPhoneProblem Problem);

/// <summary>
/// Compares the phones Windows sees on USB with adb's devices, to tell why a plugged-in phone is missing.
/// Rescans on USB arrival and removal, and whenever adb's list changes.
/// </summary>
public partial class UsbPhoneWatcher : ObservableObject
{
    // adb lists a phone a moment after Windows does, so a rescan waits for it
    private static readonly TimeSpan SettleDelay = TimeSpan.FromSeconds(2.5);

    private CancellationTokenSource? _pending;
    private bool _attached;

    public static UsbPhoneWatcher Instance { get; } = new();

    /// <summary>The first phone on USB that adb doesn't list, or <see langword="null"/>.</summary>
    [ObservableProperty]
    public partial UnlistedPhone? Phone { get; private set; }

    /// <summary>The maker of a phone on USB, listed or not, for the setup guide; <see langword="null"/> if none is plugged in.</summary>
    [ObservableProperty]
    public partial PhoneMaker? PluggedInMaker { get; private set; }

    private UsbPhoneWatcher()
    {
    }

    public void Start()
    {
        Data.DevicesObjectCreated += (_, _) => App.SafeInvoke(AttachToDevices);
        AttachToDevices();
        RequestScan();
    }

    private void AttachToDevices()
    {
        if (_attached || Data.DevicesObject is null)
            return;

        _attached = true;
        Data.DevicesObject.UIList.CollectionChanged += (_, _) => RequestScan();
    }

    /// <summary>Scans once things settle; repeated requests restart the wait.</summary>
    public void RequestScan()
    {
        _pending?.Cancel();
        var cts = _pending = new CancellationTokenSource();

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(SettleDelay, cts.Token);
            }
            catch (TaskCanceledException)
            {
                return;
            }

            var phones = NativeMethods.ListUsbPhones(PhoneMakers.IsAndroidVendor);
            App.SafeBeginInvoke(() =>
            {
                if (!cts.IsCancellationRequested)
                    Update(phones);
            });
        });
    }

    private void Update(List<UsbPhone> phones)
    {
        PluggedInMaker = phones.Count > 0 ? PhoneMakers.FromVendorId(phones[0].VendorId) : null;

        if (Data.DevicesObject is null)
        {
            Phone = null;
            return;
        }

        var usbConnections = Data.DevicesObject.LogicalDeviceViewModels
            .SelectMany(d => d.Connections)
            .Where(c => c.IsUsb)
            .Select(c => c.ID)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var unlisted = phones.FirstOrDefault(p => !IsListed(p, usbConnections));
        Phone = unlisted is null ? null : ToUnlisted(unlisted);
    }

    // Without a serial the phone can't be matched, so any USB device adb lists may be it
    private static bool IsListed(UsbPhone phone, HashSet<string> usbConnections)
        => phone.Serial is null ? usbConnections.Count > 0 : usbConnections.Contains(phone.Serial);

    private static UnlistedPhone ToUnlisted(UsbPhone phone)
    {
        var maker = PhoneMakers.FromVendorId(phone.VendorId);

        UnlistedPhoneProblem problem;
        if (!phone.HasAdbInterface)
            problem = UnlistedPhoneProblem.DebuggingOff;
        else if (phone.AdbDriverProblem)
            problem = UnlistedPhoneProblem.DriverMissing;
        else
            problem = UnlistedPhoneProblem.NotListed;

        var name = phone.Name;
        if (string.IsNullOrEmpty(name))
            name = maker is PhoneMaker.Other ? Strings.Resources.S_SETUP_UNNAMED_PHONE : PhoneMakers.DisplayName(maker);

        return new(name, maker, problem);
    }
}
