namespace ADB_Explorer.Services;

/// <summary>Whether a phone's MTP connection can transfer files right now.</summary>
public enum MtpState
{
    /// <summary>No MTP interface for the phone (e.g. USB mode isn't File transfer, or no USB at all).</summary>
    None,

    /// <summary>The MTP interface is there, but lists no storage - the phone is locked, or hasn't allowed access yet.</summary>
    NoStorage,

    Ready,
}
