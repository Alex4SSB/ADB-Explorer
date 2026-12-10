using System.Collections.Generic;
using System.Linq;
using ADB_Explorer.Models;
using ADB_Explorer.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ADB_Test;

/// <summary>The tab and split rules both apps share.</summary>
[TestClass]
public class ExplorerTabsTests
{
    private sealed class TestPane : ExplorerPane<TestPane>
    {
        public TestPane()
            : base(new FileListBase())
        { }

        public bool Stopped { get; set; }

        protected override bool IsRightToLeft => false;
    }

    private sealed class TestTabs : ExplorerTabsBase<TestPane>
    {
        public List<TestPane> NavigatedLike { get; } = [];

        protected override TestPane CreatePane() => new();

        protected override void NavigateFocusedPaneLike(TestPane source) => NavigatedLike.Add(source);

        protected override void ShowNewTab(TestPane tab, AppSettingsBase.NewTabLocationMode mode, TestPane? source)
        { }

        protected override void StopPane(TestPane pane) => pane.Stopped = true;
    }

    private static TestPane At(TestPane pane, string path)
    {
        pane.History.Navigate(new AdbLocation(path));
        pane.NotifyTabChanged();

        return pane;
    }

    private static (TestTabs Tabs, TestPane A, TestPane B, TestPane C) ThreeTabs()
    {
        var tabs = new TestTabs();
        var a = tabs.EnsureActiveTab();
        var b = tabs.AddDeviceTab(null!, activate: false);
        var c = tabs.AddDeviceTab(null!, activate: false, index: 2);

        return (tabs, a, b, c);
    }

    [TestMethod]
    public void FirstTab_IsCreatedOnceAndFocused()
    {
        var tabs = new TestTabs();
        var first = tabs.EnsureActiveTab();

        Assert.AreSame(first, tabs.EnsureActiveTab());
        Assert.AreSame(first, tabs.FocusedPane);
        Assert.AreEqual(1, tabs.Tabs.Count);
    }

    [TestMethod]
    public void BackgroundTab_GoesRightAfterTheActiveOne()
    {
        var (tabs, a, b, c) = ThreeTabs();

        CollectionAssert.AreEqual(new[] { a, b, c }, tabs.Tabs.ToArray());
        Assert.AreSame(a, tabs.ActiveTab);

        var d = tabs.AddDeviceTab(null!, activate: false);
        Assert.AreEqual(1, tabs.Tabs.IndexOf(d));
    }

    [TestMethod]
    public void CycleTab_WrapsAround()
    {
        var (tabs, a, _, c) = ThreeTabs();

        tabs.CycleTab(-1);
        Assert.AreSame(c, tabs.ActiveTab);

        tabs.CycleTab(1);
        Assert.AreSame(a, tabs.ActiveTab);
    }

    [TestMethod]
    public void CloseTab_ActivatesTheOneBefore_AndKeepsTheLast()
    {
        var (tabs, a, b, c) = ThreeTabs();
        tabs.ActiveTab = b;

        tabs.CloseTab(b);
        Assert.AreSame(a, tabs.ActiveTab);
        CollectionAssert.AreEqual(new[] { a, c }, tabs.Tabs.ToArray());

        tabs.CloseTabs([a, c], keep: c);
        Assert.AreSame(c, tabs.ActiveTab);
        Assert.AreEqual(1, tabs.Tabs.Count);

        tabs.CloseTab(c);
        Assert.AreEqual(1, tabs.Tabs.Count, "the last tab stays");
    }

    [TestMethod]
    public void OpenSplit_OnTheRight_AddsASecondPaneAndFocusesIt()
    {
        var tabs = new TestTabs();
        var tab = At(tabs.EnsureActiveTab(), "/sdcard/DCIM");

        tabs.OpenSplit(tab);

        Assert.IsNotNull(tab.SplitInstance);
        Assert.AreSame(tab, tab.SplitInstance.SplitOwner);
        Assert.AreSame(tab.SplitInstance, tabs.FocusedPane);
        Assert.AreSame(tab, tabs.ActiveTab);
        CollectionAssert.AreEqual(new[] { tab, tab.SplitInstance }, tabs.AllInstances.ToArray());
        CollectionAssert.AreEqual(new[] { tab }, tabs.NavigatedLike);
    }

    [TestMethod]
    public void OpenSplit_OnTheLeft_PutsTheNewPaneFirst()
    {
        var tabs = new TestTabs();
        var tab = tabs.EnsureActiveTab();

        tabs.OpenSplit(tab, SplitSide.Top);

        var primary = tabs.ActiveTab!;
        Assert.AreNotSame(tab, primary);
        Assert.AreSame(tab, primary.SplitInstance);
        Assert.IsTrue(primary.IsSplitStacked);
        Assert.AreSame(primary, tabs.Tabs.Single());
    }

    [TestMethod]
    public void SwapAndClosePanes()
    {
        var tabs = new TestTabs();
        var tab = tabs.EnsureActiveTab();
        tabs.OpenSplit(tab);
        var second = tab.SplitInstance!;

        tabs.SwapPanes(tab);
        Assert.AreSame(second, tabs.Tabs.Single());
        Assert.AreSame(tab, second.SplitInstance);
        Assert.AreSame(second, tabs.ActiveTab);

        // Closing the first pane leaves the second as the tab
        tabs.ClosePane(second, closeFirst: true);
        Assert.AreSame(tab, tabs.Tabs.Single());
        Assert.IsNull(tab.SplitInstance);
        Assert.IsTrue(second.Stopped);
        Assert.AreSame(tab, tabs.FocusedPane);
    }

    [TestMethod]
    public void MergeWithNeighbor_FoldsItIntoASplit()
    {
        var (tabs, a, b, c) = ThreeTabs();

        Assert.IsTrue(tabs.CanMergeWithNeighbor(a, 1));
        tabs.MergeWithNeighbor(a, 1);

        CollectionAssert.AreEqual(new[] { a, c }, tabs.Tabs.ToArray());
        Assert.AreSame(b, a.SplitInstance);
        Assert.AreSame(b, tabs.FocusedPane);
        Assert.IsFalse(tabs.CanMergeWithNeighbor(a, 1), "a split tab takes no third pane");
    }

    [TestMethod]
    public void DuplicateTab_GoesBesideItAndFollowsItsLocation()
    {
        var (tabs, a, b, _) = ThreeTabs();

        var copy = tabs.DuplicateTab(a);

        Assert.AreEqual(1, tabs.Tabs.IndexOf(copy));
        Assert.AreSame(copy, tabs.ActiveTab);
        CollectionAssert.AreEqual(new[] { a }, tabs.NavigatedLike);
        Assert.AreEqual(2, tabs.Tabs.IndexOf(b));
    }

    [TestMethod]
    public void TabLabel_JoinsBothPanesWhileSplit()
    {
        var tabs = new TestTabs();
        var tab = At(tabs.EnsureActiveTab(), "/sdcard/DCIM");
        Assert.AreEqual("DCIM", tab.TabDisplayName);

        tabs.OpenSplit(tab);
        var labels = new List<string?>();
        tab.PropertyChanged += (_, e) => labels.Add(e.PropertyName);
        At(tab.SplitInstance!, "/sdcard/Music");

        Assert.AreEqual("DCIM | Music", tab.TabDisplayName);
        CollectionAssert.Contains(labels, nameof(TestPane.TabDisplayName), "the second pane's move refreshes its tab");
    }
}
