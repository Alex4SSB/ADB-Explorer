namespace ADB_Explorer.Models;

/// <summary>A remembered network device, as saved in the settings.</summary>
public record struct StorageDevice(string DeviceName, string IpAddress, string ConnectPort);
