#nullable enable

using ADB_Explorer.Models;
using ADB_Explorer.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;

namespace ADB_Test;

/// <summary>The settings file that both apps read at startup: a bad one must give defaults, never a crash.</summary>
[TestClass]
public class SettingsStoreTests
{
    private string _folder = "";

    [TestInitialize]
    public void Init()
    {
        _folder = Path.Combine(Path.GetTempPath(), "adbx-settings-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_folder);
    }

    [TestCleanup]
    public void Cleanup()
    {
        try { Directory.Delete(_folder, true); }
        catch (IOException) { }
    }

    private string FilePath => Path.Combine(_folder, "App.json");

    [TestMethod]
    public void MissingFile_GivesDefaults()
        => Assert.IsNotNull(SettingsStore.Read<AppSettingsBase>(FilePath));

    [TestMethod]
    public void CorruptJson_GivesDefaults()
    {
        File.WriteAllText(FilePath, "{ \"truncated\": ");

        Assert.IsNotNull(SettingsStore.Read<AppSettingsBase>(FilePath));
    }

    [TestMethod]
    public void NullJson_GivesDefaults()
    {
        File.WriteAllText(FilePath, "null");

        Assert.IsNotNull(SettingsStore.Read<AppSettingsBase>(FilePath));
    }

    [TestMethod]
    public void Write_CreatesFolderAndRoundTrips()
    {
        var path = Path.Combine(_folder, "nested", "App.json");
        var settings = new AppSettingsBase();

        Assert.IsTrue(SettingsStore.Write(path, settings));
        Assert.IsTrue(File.Exists(path));
        Assert.AreEqual(
            File.ReadAllText(path),
            System.Text.Json.JsonSerializer.Serialize(SettingsStore.Read<AppSettingsBase>(path), new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    }

    [TestMethod]
    public void Write_LockedFile_ReturnsFalse()
    {
        using var locked = new FileStream(FilePath, FileMode.Create, FileAccess.ReadWrite, FileShare.None);

        Assert.IsFalse(SettingsStore.Write(FilePath, new AppSettingsBase()));
    }
}
