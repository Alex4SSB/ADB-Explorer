#nullable enable

using ADB_Explorer.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using Vanara.PInvoke;

namespace ADB_Test;

[TestClass]
public class VfdoCompletionTests
{
    // Issue 358: a cut of several files deleted only the first, as its handler threw and skipped the others
    [TestMethod]
    public void ThrowingSubscriberDoesNotSkipTheOthers()
    {
        var vfdo = new VirtualFileDataObject();
        var called = 0;

        vfdo.OperationCompleted += (_, _) => called++;
        vfdo.OperationCompleted += (_, _) => throw new InvalidOperationException();
        vfdo.OperationCompleted += (_, _) => called++;

        vfdo.InvokeOperationCompleted(HRESULT.S_OK);

        Assert.AreEqual(2, called);
    }
}
