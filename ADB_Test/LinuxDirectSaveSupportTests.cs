using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ADB_Explorer.Platform.Linux;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ADB_Test;

[TestClass]
public class LinuxDirectSaveSupportTests
{
    private string _root = "";

    [TestInitialize]
    public void CreateRoot()
    {
        _root = Path.Combine(Path.GetTempPath(), "adbx-xds-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [TestCleanup]
    public void DeleteRoot() => Directory.Delete(_root, recursive: true);

    private static Func<string, string?> Env(params (string Key, string Value)[] values)
    {
        Dictionary<string, string> map = [];
        foreach (var (key, value) in values)
            map[key] = value;

        return key => map.GetValueOrDefault(key);
    }

    private string WriteFile(string relativePath, byte[] content)
    {
        var path = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
        return path;
    }

    // Desktop entry values treat backslashes as escapes; a real Exec line has forward slashes
    private void WriteDesktopFile(string id, string exec)
        => WriteFile(Path.Combine("data", "applications", id), Encoding.UTF8.GetBytes($"[Desktop Entry]\nName=Files\nExec={exec}\n"));

    private DirectSaveProbe Probe(Func<string, string?> env, string? desktopId, Func<string, IEnumerable<string>>? libraries = null)
        => DirectSaveSupport.Probe(env, [Path.Combine(_root, "data")], () => desktopId, libraries ?? (_ => []), DirectSaveSupport.FileContains);

    private static readonly (string, string) X11 = ("XDG_SESSION_TYPE", "x11");

    [TestMethod]
    [DataRow("x11", null, null, true)]
    [DataRow("wayland", null, ":0", false)]
    [DataRow(null, null, ":0", true)]
    [DataRow(null, "wayland-0", ":0", false)]
    [DataRow("tty", null, ":0", true)]
    [DataRow(null, null, null, false)]
    public void IsX11Session_FollowsSessionTypeThenDisplays(string? type, string? wayland, string? display, bool expected)
    {
        List<(string, string)> values = [];
        if (type is not null)
            values.Add(("XDG_SESSION_TYPE", type));

        if (wayland is not null)
            values.Add(("WAYLAND_DISPLAY", wayland));

        if (display is not null)
            values.Add(("DISPLAY", display));

        Assert.AreEqual(expected, DirectSaveSupport.IsX11Session(Env([.. values])));
    }

    [TestMethod]
    [DataRow("nemo %U", "nemo")]
    [DataRow("/usr/bin/thunar %F", "/usr/bin/thunar")]
    [DataRow("env GTK_THEME=Adwaita -u FOO caja --no-desktop", "caja")]
    [DataRow("\"/opt/my files/fm\" %U", "/opt/my files/fm")]
    public void ProgramName_SkipsEnvAndArguments(string exec, string expected)
        => Assert.AreEqual(expected, DirectSaveSupport.ProgramName(exec));

    [TestMethod]
    public void ParseLdd_KeepsResolvedPaths()
    {
        const string output = "\tlinux-vdso.so.1 (0x00007ffd)\n\tlibfm-qt6.so.15 => /usr/lib/x86_64-linux-gnu/libfm-qt6.so.15 (0x00007f01)\n\tlibmissing.so => not found\n\t/lib64/ld-linux-x86-64.so.2 (0x00007f02)\n";

        CollectionAssert.AreEqual(new[] { "/usr/lib/x86_64-linux-gnu/libfm-qt6.so.15" }, DirectSaveSupport.ParseLdd(output));
    }

    [TestMethod]
    public void FileContains_FindsMarkerAcrossReadBlocks()
    {
        // The marker straddles the 1 MiB read block boundary
        var bytes = new byte[(1 << 20) + 100];
        Encoding.ASCII.GetBytes(DirectSaveSupport.Marker).CopyTo(bytes, (1 << 20) - 5);

        Assert.IsTrue(DirectSaveSupport.FileContains(WriteFile("straddle.bin", bytes)));
        Assert.IsFalse(DirectSaveSupport.FileContains(WriteFile("none.bin", new byte[(1 << 20) + 100])));
    }

    [TestMethod]
    public void Probe_NotX11_StopsBeforeTheFileManager()
        => Assert.AreEqual(DirectSaveVerdict.NotX11, Probe(Env(("XDG_SESSION_TYPE", "wayland")), "nemo.desktop").Verdict);

    [TestMethod]
    public void Probe_ProgramWithMarker_IsSupported()
    {
        var program = WriteFile(Path.Combine("bin", "fm"), Encoding.ASCII.GetBytes("\0\0XdndDirectSave0\0"));
        WriteDesktopFile("fm.desktop", $"{program.Replace('\\', '/')} %U");

        var probe = Probe(Env(X11), "fm.desktop");

        Assert.AreEqual(DirectSaveVerdict.Supported, probe.Verdict);
        Assert.AreEqual(program.Replace('\\', '/'), probe.MarkerFile);
    }

    [TestMethod]
    public void Probe_MarkerInLinkedLibrary_IsSupported()
    {
        var program = WriteFile(Path.Combine("bin", "fm"), [1, 2, 3]);
        var library = WriteFile(Path.Combine("lib", "libfm.so"), Encoding.ASCII.GetBytes("..XdndDirectSave0.."));
        WriteDesktopFile("fm.desktop", "fm");

        var probe = Probe(Env(X11, ("PATH", Path.Combine(_root, "bin"))), "fm.desktop", _ => [library]);

        Assert.AreEqual(DirectSaveVerdict.Supported, probe.Verdict);
        Assert.AreEqual(library, probe.MarkerFile);
    }

    [TestMethod]
    public void Probe_NoMarkerAnywhere_HasNoDropCode()
    {
        var program = WriteFile(Path.Combine("bin", "fm"), Encoding.ASCII.GetBytes("x-special/gnome-copied-files"));
        WriteDesktopFile("fm.desktop", program.Replace('\\', '/'));

        Assert.AreEqual(DirectSaveVerdict.NoDropCode, Probe(Env(X11), "fm.desktop").Verdict);
    }

    [TestMethod]
    public void Probe_MissingEntryOrProgram()
    {
        Assert.AreEqual(DirectSaveVerdict.NoFileManager, Probe(Env(X11), "absent.desktop").Verdict);
        Assert.AreEqual(DirectSaveVerdict.NoFileManager, Probe(Env(X11), null).Verdict);

        WriteDesktopFile("flatpak.desktop", "/usr/bin/flatpak-not-here run org.example.Files");
        Assert.AreEqual(DirectSaveVerdict.ProgramNotFound, Probe(Env(X11), "flatpak.desktop").Verdict);
    }
}
