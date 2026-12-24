#nullable enable

using ADB_Explorer.Services;
using ADB_Explorer.Strings;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Threading;

namespace ADB_Test;

/// <summary>What the status bar says while thumbnails and app icons load.</summary>
[TestClass]
public class ThumbnailProgressTests
{
    private static ThumbnailProgress Create(double timeoutSeconds = 60, Func<bool>? isIconPullInProgress = null)
        => new(TimeSpan.FromSeconds(timeoutSeconds), isIconPullInProgress ?? (() => false));

    [TestMethod]
    public void Text_FollowsTheSteps()
    {
        var progress = Create();
        Assert.IsFalse(progress.IsActive);

        progress.SetStep(ThumbnailStep.ReadingDatabase, true);
        Assert.AreEqual(Resources.S_THUMB_SNACKBAR_READING, progress.Text);

        progress.SetStep(ThumbnailStep.ReadingDatabase, false);
        Assert.IsFalse(progress.IsActive);
    }

    [TestMethod]
    public void Text_PullingStaysWhenTheCheckEndsAfterItStarted()
    {
        var progress = Create();
        progress.SetStep(ThumbnailStep.CheckingUpdates, true);
        progress.SetStep(ThumbnailStep.Pulling, true);
        progress.SetStep(ThumbnailStep.CheckingUpdates, false);
        progress.SetStep(ThumbnailStep.CheckingUpdates, false);
        Assert.AreEqual(Resources.S_THUMB_SNACKBAR_PULLING, progress.Text);

        progress.SetStep(ThumbnailStep.Pulling, false);
        Assert.IsFalse(progress.IsActive);
    }

    [TestMethod]
    public void Text_ReturnsToAppIconsAfterThumbnails()
    {
        var progress = Create();
        progress.SetIconPull(true);
        progress.SetStep(ThumbnailStep.CheckingUpdates, true);
        Assert.AreEqual(Resources.S_THUMB_SNACKBAR_CHECKING, progress.Text);

        progress.SetStep(ThumbnailStep.CheckingUpdates, false);
        Assert.AreEqual(Resources.S_THUMB_SNACKBAR_APK_ICONS, progress.Text);

        progress.SetIconPull(false);
        Assert.IsFalse(progress.IsActive);
    }

    [TestMethod]
    public void Pulling_HidesOnceItGoesQuiet()
    {
        var progress = Create(0.2);
        progress.SetStep(ThumbnailStep.Pulling, true);

        Assert.IsTrue(SpinWait.SpinUntil(() => !progress.IsActive, 2000));
    }

    [TestMethod]
    public void AppIcons_StayWhileTheQueueWorks()
    {
        var isWorking = true;
        var progress = Create(0.1, () => Volatile.Read(ref isWorking));
        progress.SetIconPull(true);

        Thread.Sleep(400);
        Assert.IsTrue(progress.IsActive);

        Volatile.Write(ref isWorking, false);
        Assert.IsTrue(SpinWait.SpinUntil(() => !progress.IsActive, 2000));
    }
}
