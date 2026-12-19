namespace ADB_Explorer.Models;

/// <summary>Phone makers whose settings put Developer options somewhere other than stock Android.</summary>
public enum PhoneMaker
{
    Other,
    Google,
    Samsung,
    Xiaomi,
    OnePlusOppo,
    Huawei,
    Motorola,
    Vivo,
}

public static class PhoneMakers
{
    // USB vendor IDs of Android makers; the ones not listed by name use stock Android's settings
    private static readonly Dictionary<ushort, PhoneMaker> Vendors = new()
    {
        [0x18D1] = PhoneMaker.Google,
        [0x04E8] = PhoneMaker.Samsung,
        [0x2717] = PhoneMaker.Xiaomi,
        [0x22D9] = PhoneMaker.OnePlusOppo,
        [0x2A70] = PhoneMaker.OnePlusOppo,
        [0x12D1] = PhoneMaker.Huawei,
        [0x339B] = PhoneMaker.Huawei,
        [0x22B8] = PhoneMaker.Motorola,
        [0x2D95] = PhoneMaker.Vivo,
        [0x0FCE] = PhoneMaker.Other, // Sony
        [0x1004] = PhoneMaker.Other, // LG
        [0x0BB4] = PhoneMaker.Other, // HTC
        [0x17EF] = PhoneMaker.Other, // Lenovo
        [0x0B05] = PhoneMaker.Other, // Asus
        [0x19D2] = PhoneMaker.Other, // ZTE
        [0x2AE5] = PhoneMaker.Other, // Fairphone
        [0x2E04] = PhoneMaker.Other, // HMD (Nokia)
        [0x1BBB] = PhoneMaker.Other, // TCL (Alcatel)
        [0x2A45] = PhoneMaker.Other, // Meizu
    };

    public static bool IsAndroidVendor(ushort vendorId) => Vendors.ContainsKey(vendorId);

    public static PhoneMaker FromVendorId(ushort vendorId) => Vendors.GetValueOrDefault(vendorId);

    public static string DisplayName(PhoneMaker maker) => maker switch
    {
        PhoneMaker.Google => "Google Pixel",
        PhoneMaker.Samsung => "Samsung",
        PhoneMaker.Xiaomi => "Xiaomi / Redmi / POCO",
        PhoneMaker.OnePlusOppo => "OnePlus / OPPO / realme",
        PhoneMaker.Huawei => "Huawei / Honor",
        PhoneMaker.Motorola => "Motorola",
        PhoneMaker.Vivo => "vivo / iQOO",
        _ => Strings.Resources.S_SETUP_MAKER_OTHER,
    };

    /// <summary>Where the build number is, to tap 7 times.</summary>
    public static string BuildNumberPath(PhoneMaker maker) => maker switch
    {
        PhoneMaker.Samsung => Strings.Resources.S_SETUP_BUILD_PATH_SAMSUNG,
        PhoneMaker.Xiaomi => Strings.Resources.S_SETUP_BUILD_PATH_XIAOMI,
        PhoneMaker.OnePlusOppo => Strings.Resources.S_SETUP_BUILD_PATH_ONEPLUS,
        PhoneMaker.Vivo => Strings.Resources.S_SETUP_BUILD_PATH_VIVO,
        _ => Strings.Resources.S_SETUP_BUILD_PATH,
    };

    /// <summary>Where Developer options shows up once enabled.</summary>
    public static string DeveloperOptionsPath(PhoneMaker maker) => maker switch
    {
        PhoneMaker.Samsung => Strings.Resources.S_SETUP_DEV_PATH_SAMSUNG,
        PhoneMaker.Xiaomi => Strings.Resources.S_SETUP_DEV_PATH_XIAOMI,
        PhoneMaker.OnePlusOppo => Strings.Resources.S_SETUP_DEV_PATH_ONEPLUS,
        PhoneMaker.Huawei => Strings.Resources.S_SETUP_DEV_PATH_HUAWEI,
        PhoneMaker.Vivo => Strings.Resources.S_SETUP_DEV_PATH_VIVO,
        _ => Strings.Resources.S_SETUP_DEV_PATH,
    };
}
