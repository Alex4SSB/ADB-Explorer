#nullable enable

using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Threading;

namespace ADB_Test;

/// <summary>
/// Device files handed to Windows' shell: dropped on a folder, and pasted into one as File Explorer does.
/// The paste tests replace the clipboard's contents.
/// </summary>
public partial class WpfDeviceUiTests
{
    // A few small files; the shell's copy engine starts in about a second
    private static readonly TimeSpan ShellTimeout = TimeSpan.FromSeconds(20);

    [TestMethod]
    public void Drag_FileAndFolderToWindowsFolder()
    {
        var target = NewLocalFolder();
        try
        {
            Select($"{FileA}|{FolderName}");
            var reply = App.Send($"dragto {target}");
            Assert.IsTrue(reply.StartsWith("ok"), reply);

            AssertLocalFile(Path.Combine(target, FileA), "a");
            AssertLocalFile(Path.Combine(target, FolderName, DeepFile), "n");
        }
        finally
        {
            Directory.Delete(target, true);
        }
    }

    [TestMethod]
    public void Copy_PasteIntoWindowsFolder()
    {
        var target = NewLocalFolder();
        try
        {
            Focus("list");
            Select(FileB);
            App.Send("key Ctrl+C");
            WaitTransferReady();

            PasteInShell(target, Path.Combine(target, FileB));

            AssertLocalFile(Path.Combine(target, FileB), "b");
            Assert.AreEqual(FileB, Shell($"ls '{_root}/{FileB}'").Trim().Split('/')[^1], "Copy removed the device file");
        }
        finally
        {
            Directory.Delete(target, true);
        }
    }

    /// <summary>Only the shell knows where it put the file, so validating transfers doesn't keep it from being moved.</summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Cut_PasteIntoWindowsFolderMovesFile(bool validates)
    {
        App.Send($"setting ValidateTransfers {validates}");
        const string cutFile = "cut_me.txt";
        var target = NewLocalFolder();
        Shell($"echo c > '{_root}/{cutFile}'");
        try
        {
            GoTo(_root, TopCount + 1);
            Focus("list");
            Select(cutFile);
            App.Send("key Ctrl+X");
            WaitTransferReady();

            PasteInShell(target, Path.Combine(target, cutFile));

            AssertLocalFile(Path.Combine(target, cutFile), "c");

            var deadline = DateTime.UtcNow + ActionTimeout;
            while (Shell($"ls '{_root}/{cutFile}' 2>/dev/null").Trim().Length > 0 && DateTime.UtcNow < deadline)
            {
                Thread.Sleep(250);
            }

            Assert.AreEqual("", Shell($"ls '{_root}/{cutFile}' 2>/dev/null").Trim(), "Cut didn't remove the device file");
            Assert.AreEqual("False:", App.Send("validations").Split('|')[^1], "The files are the shell's to check");
        }
        finally
        {
            App.Send("setting ValidateTransfers False");
            Shell($"rm -f '{_root}/{cutFile}'");
            Directory.Delete(target, true);
        }
    }

    /// <summary>The descriptors are prepared in the background after a copy; a user takes longer to paste.</summary>
    private static void WaitTransferReady()
    {
        var reply = App.SendUntil("transfer", r => int.TryParse(r, out var n) && n > 0, ActionTimeout);

        Assert.IsTrue(int.TryParse(reply, out var count) && count > 0, $"The copied files weren't prepared: {reply}");
    }

    private static string NewLocalFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"adbx-ui-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);

        return folder;
    }

    private static void AssertLocalFile(string path, string content)
    {
        var deadline = DateTime.UtcNow + ShellTimeout;
        while (!(File.Exists(path) && new FileInfo(path).Length > 0) && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(250);
        }

        Assert.IsTrue(File.Exists(path), $"{Path.GetFileName(path)} didn't arrive");

        // The shell may still hold the file while it finishes
        string? text = null;
        while (text is null && DateTime.UtcNow < deadline)
        {
            try
            {
                text = File.ReadAllText(path);
            }
            catch (IOException)
            {
                Thread.Sleep(250);
            }
        }

        Assert.AreEqual(content, text?.Trim());
    }

    /// <summary>
    /// File Explorer's Paste on <paramref name="folder"/>, in a PowerShell on the app's hidden desktop, which waits for
    /// <paramref name="expectedFile"/> as the shell's copy runs in the calling process.
    /// </summary>
    private static void PasteInShell(string folder, string expectedFile)
    {
        var script = Path.Combine(Path.GetTempPath(), $"adbx-ui-test-paste-{Guid.NewGuid():N}.ps1");
        var log = Path.ChangeExtension(script, ".log");

        // The copy calls back into this STA thread for the clipboard's data, so the waits pump messages
        File.WriteAllText(script, """
            param([string]$Folder, [string]$Expected, [string]$Log)
            Add-Type -AssemblyName System.Windows.Forms
            function Wait-Pumping([double]$Seconds, [scriptblock]$Until = { $false }) {
                $deadline = (Get-Date).AddSeconds($Seconds)
                while (-not (& $Until) -and (Get-Date) -lt $deadline) {
                    [System.Windows.Forms.Application]::DoEvents()
                    Start-Sleep -Milliseconds 20
                }
            }
            try {
                $formats =[System.Windows.Forms.Clipboard]::GetDataObject().GetFormats() -join ','
                "clipboard: $formats" | Out-File -LiteralPath $Log
                $shell = New-Object -ComObject Shell.Application
                $shell.NameSpace($Folder).Self.InvokeVerb('Paste')
                Wait-Pumping 20 { Test-Path -LiteralPath $Expected }
                # Lets the copy engine finish and report the paste
                Wait-Pumping 2
                "arrived: $(Test-Path -LiteralPath $Expected)" | Out-File -LiteralPath $Log -Append
            } catch {
                "error: $_" | Out-File -LiteralPath $Log -Append
            }
            """);

        try
        {
            var powershell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
            // A hidden desktop has no foreground to hand to the paste's window, and the app refuses its content
            // to the shell while it's active; minimized, it's inactive as when the user switches to File Explorer
            Assert.AreEqual("ok", App.Send("window min"));
            StringAssert.Contains(App.SendUntil("state", r => r.Contains("windowActive=False"), ActionTimeout), "windowActive=False");
            using var process = App.StartOnDesktop(powershell, $"-NoProfile -STA -ExecutionPolicy Bypass -File \"{script}\" -Folder \"{folder}\" -Expected \"{expectedFile}\" -Log \"{log}\"");

            Assert.IsTrue(process.WaitForExit(ShellTimeout + TimeSpan.FromSeconds(5)), "The shell paste didn't finish");

            if (!File.Exists(expectedFile) && File.Exists(log))
                Assert.Fail($"Nothing pasted. {File.ReadAllText(log).ReplaceLineEndings(" ")}");
        }
        finally
        {
            App.Send("window restore");
            File.Delete(script);
            File.Delete(log);
        }
    }
}
