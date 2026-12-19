namespace ADB_Explorer.Views.Windows;

using Vanara.PInvoke;
using static Vanara.PInvoke.User32;

public partial class MainWindow
{
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var handle = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(handle).AddHook(WndProc);

        Data.RuntimeSettings.MainWindowScalingFactor = NativeMethods.MonitorInfo.GetScalingFromWindow(handle);
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);

        Data.RuntimeSettings.MainWindowScalingFactor = (float)(1 / newDpi.DpiScaleX);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // Empty title bar space is the window's caption, so WPF never sees a mouse-down there.
        if ((WindowMessage)msg is WindowMessage.WM_NCLBUTTONDOWN && wParam == (nint)HitTestValues.HTCAPTION)
            UnfocusNavigationRow();

        // Sent to every top-level window when a device is plugged in or removed
        if ((WindowMessage)msg is WindowMessage.WM_DEVICECHANGE)
            UsbPhoneWatcher.Instance.RequestScan();

        // A PATH edit is announced as an "Environment" change: look for adb again if it wasn't found
        if ((WindowMessage)msg is WindowMessage.WM_SETTINGCHANGE
            && lParam != IntPtr.Zero
            && Marshal.PtrToStringUni(lParam) == "Environment"
            && AdbHelper.CurrentAdbState.Status is not AdbStatus.Valid
            && string.IsNullOrEmpty(Data.Settings.ActiveAdbPath))
        {
            _ = AdbHelper.CheckAdbVersion();
        }

        return IntPtr.Zero;
    }
}
