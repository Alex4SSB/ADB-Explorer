#nullable enable

using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Threading;

namespace ADB_Test;

/// <summary>The "Validate completed transfers" setting, and the Operations page's Validate button.</summary>
public partial class WpfDeviceUiTests
{
    /// <summary>With the setting on, runs an operation and gives what validating it showed, as validated:message.</summary>
    private static string Validated(Action operation, bool isOn = true)
    {
        string[] Results() => App.Send("validations").Split('|', StringSplitOptions.RemoveEmptyEntries);

        App.Send($"setting ValidateTransfers {isOn}");
        var before = Results().Length;
        try
        {
            operation();
            App.SendUntil("operations", r => r.Split('|', StringSplitOptions.RemoveEmptyEntries) is { } all && all.Length > before && all[^1].Contains(":Completed:"), ShellTimeout);
            Assert.IsGreaterThan(before, Results().Length, "No operation ran");
            var last = "";
            for (var deadline = DateTime.UtcNow + ActionTimeout; DateTime.UtcNow < deadline && last is "" or "False:" or "False:Completed"; Thread.Sleep(100))
            {
                last = Results()[^1];
            }

            return last;
        }
        finally
        {
            App.Send("setting ValidateTransfers False");
        }
    }

    /// <summary>A folder with two names that are one in the shared storage, where one of the files is lost.</summary>
    private static void WithTwins(Action<string> test)
    {
        var folder = $"/data/local/tmp/{_root[(_root.LastIndexOf('/') + 1)..]}-twins";
        Shell($"mkdir -p '{folder}/twins' && cd '{folder}/twins' && echo one > twin.txt && echo two > TWIN.txt");
        try
        {
            test(folder);
        }
        finally
        {
            Shell($"rm -rf '{folder}'");
        }
    }

    private static string Twins(string folder) => FilesIn(Shell, $"{folder}/twins");

    private const string BothTwins = "TWIN.txt=two, twin.txt=one";

    [TestMethod]
    public void Validate_CopiedFolder() => WithSeveralFolders(() =>
    {
        var result = Validated(() =>
        {
            GoTo($"{Several}/src/two é/deep er", 2);
            Select("mf_dir");
            Focus("list");
            TakeSelected(isCut: false);
            GoTo($"{Several}/dst", 1);
            Focus("list");
            PressKey("Ctrl+V");
        });

        StringAssert.StartsWith(result, "True:");
        WaitFiles(() => DeviceFiles("dst"), "mf_dir/in.txt=d2, mf_dir/own.txt=d3, mf_taken.txt=old");
    });

    /// <summary>With the setting off, a copy is only compared by the button.</summary>
    [TestMethod]
    public void Validate_ByTheButton() => WithTwins(folder => WithSeveralFolders(() =>
    {
        var result = Validated(() =>
        {
            GoTo(folder, 1);
            Select("twins");
            Focus("list");
            TakeSelected(isCut: false);
            GoTo($"{Several}/dst", 1);
            Focus("list");
            PressKey("Ctrl+V");
            WaitAt($"{Several}/dst", 2);
            App.SendUntil("validate", r => r == "ok", ActionTimeout);
        }, isOn: false);

        StringAssert.StartsWith(result, "False:");
        StringAssert.Contains(result, "1 Failed", "One of the two was lost");
    }));

    /// <summary>The files are compared in the tar before the source goes.</summary>
    [TestMethod]
    public void Validate_FolderMovedIntoATar() => WithSeveralFolders(() =>
    {
        Shell($"cd '{Several}/dst' && tar -cf ../mf.tar mf_taken.txt");
        var result = Validated(() =>
        {
            GoTo($"{Several}/src/two é/deep er", 2);
            Select("mf_dir");
            Focus("list");
            TakeSelected(isCut: true);
            GoTo(Several, 3);
            SelectKept("mf.tar");
            PressKey("Ctrl+V");
        });

        StringAssert.StartsWith(result, "True:");
        WaitFiles(() =>
        {
            Shell($"cd '{Several}' && rm -rf out && mkdir out && tar -xf mf.tar -C out");
            return DeviceFiles("out");
        }, "mf_dir/in.txt=d2, mf_dir/own.txt=d3, mf_taken.txt=old");
        Assert.DoesNotContain("mf_dir/in.txt=d2", DeviceFiles("src"));
    });

    /// <summary>Members are compared with what was extracted, and one of these replaced the other.</summary>
    [TestMethod]
    [DataRow("mf_dir", "True:")]
    [DataRow("twins", "False:")]
    public void Validate_FolderCopiedOutOfATar(string member, string expected) => WithTwins(folder => WithSeveralFolders(() =>
    {
        Shell($"cp -r '{Several}/src/one/mf_dir' '{folder}' && cd '{folder}' && tar -cf '{Several}/mf.tar' twins mf_dir");
        var result = Validated(() =>
        {
            GoTo($"{Several}/mf.tar/", 2);
            Select(member);
            Focus("list");
            TakeSelected(isCut: false);
            GoTo($"{Several}/dst", 1);
            Focus("list");
            PressKey("Ctrl+V");
        });

        StringAssert.StartsWith(result, expected);
    }));

    [TestMethod]
    public void Two_MoveIsValidated() => WithOther(TakenOnOther, () =>
    {
        var result = Validated(() =>
        {
            SearchAll();
            TakeSelected(isCut: true);
            PasteOnOther($"{OtherRoot}/dst", 1);
            Answer("PerFile");
        });

        StringAssert.StartsWith(result, "True:");
        WaitFiles(() => FilesOnOther("dst"), Newest);
        WaitFiles(() => DeviceFiles("src"), LeftByACut);
    });

    /// <summary>Every file is transferred, but one of them replaced another, so the source stays.</summary>
    [TestMethod]
    public void Two_MoveThatDiffers_KeepsItsSource() => WithTwins(folder => WithOther("true", () =>
    {
        var result = Validated(() =>
        {
            GoTo(folder, 1);
            Select("twins");
            Focus("list");
            TakeSelected(isCut: true);
            PasteOnOther($"{OtherRoot}/dst", 0);
        });

        StringAssert.StartsWith(result, "False:");
        StringAssert.Contains(result, "1 Failed");
        Assert.AreEqual(BothTwins, Twins(folder));
    }));
}
