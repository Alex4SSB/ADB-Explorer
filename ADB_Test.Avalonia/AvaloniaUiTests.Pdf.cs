using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ADB_Test.Avalonia;

public partial class AvaloniaUiTests
{
    // One blue square page; PDFium rebuilds the cross-reference table this file leaves out
    private const string MinimalPdf = """
        printf '%%PDF-1.1\n1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj\n2 0 obj<</Type/Pages/Kids[3 0 R]/Count 1>>endobj\n3 0 obj<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 200]/Contents 4 0 R/Resources<<>>>>endobj\n4 0 obj<</Length 28>>stream\n0 0 1 rg 20 20 160 160 re f\nendstream endobj\ntrailer<</Root 1 0 R>>\n%%%%EOF\n'
        """;

    [TestMethod]
    public void Pane_Preview_RendersPdf()
    {
        const string name = "page.pdf";
        Shell($"{MinimalPdf} > '{_root}/{name}'");

        try
        {
            GoTo(_root, TopCount + 1);
            WithPane("preview", () =>
            {
                Select(name);

                var pane = App.SendUntil("pane", r => r.Contains("preview=Pdf "), PaneTimeout);

                StringAssert.Contains(pane, "preview=Pdf ", pane);
            });
        }
        finally
        {
            Shell($"rm -f '{_root}/{name}'");
        }
    }
}
