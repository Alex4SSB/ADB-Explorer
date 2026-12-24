#nullable enable

using ADB_Explorer.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Linq;

namespace ADB_Test;

[TestClass]
public class ImageBudgetTests
{
    private sealed class Holder : IBudgetedImage
    {
        public bool HasImage = true;
        public bool IsOnScreen;

        public LinkedListNode<ImageBudget.Entry>? BudgetNode { get; set; }

        public bool TryReleaseImage()
        {
            if (IsOnScreen)
                return false;

            HasImage = false;

            return true;
        }
    }

    [TestMethod]
    public void OverTheLimit_DropsTheLeastRecentlyUsed()
    {
        var budget = new ImageBudget(30);
        Holder[] images = [new(), new(), new(), new()];

        foreach (var image in images[..3])
            budget.Add(image, 10);

        budget.Touch(images[0]);
        budget.Add(images[3], 10);

        CollectionAssert.AreEqual(new[] { true, false, true, true }, images.Select(i => i.HasImage).ToArray());
        Assert.AreEqual(30, budget.TotalBytes);
    }

    [TestMethod]
    public void ImagesOnScreen_StayEvenOverTheLimit()
    {
        var budget = new ImageBudget(10);
        Holder[] images = [new() { IsOnScreen = true }, new() { IsOnScreen = true }, new()];

        foreach (var image in images)
            budget.Add(image, 10);

        Assert.IsTrue(images[0].HasImage && images[1].HasImage);
        Assert.IsFalse(images[2].HasImage);
        Assert.AreEqual(20, budget.TotalBytes);
    }

    [TestMethod]
    public void LoadingAgain_ReplacesTheEarlierSize()
    {
        var budget = new ImageBudget(100);
        var image = new Holder();

        budget.Add(image, 10);
        budget.Add(image, 40);
        Assert.AreEqual(40, budget.TotalBytes);

        budget.Remove(image);
        Assert.AreEqual(0, budget.TotalBytes);
        Assert.IsNull(image.BudgetNode);
    }
}
