using ADB_Explorer.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;

namespace ADB_Test;

[TestClass]
public class SearchQueryTests
{
    [TestMethod]
    [DataRow("Holiday.JPG", "day", false, true)]
    [DataRow("Holiday.JPG", "DAY", false, true)]
    [DataRow("Holiday.JPG", "DAY", true, false)]
    [DataRow("Holiday.JPG", "*.jpg", false, true)]
    [DataRow("Holiday.JPG", "*.jpg", true, false)]
    [DataRow("Holiday.JPG", "h?liday*", false, true)]
    [DataRow("Holiday.JPG", "[gh]oli*", false, true)]
    [DataRow("Holiday.JPG", "[!h]oli*", false, false)]
    [DataRow("a*b.txt", "a\\*b*", false, true)]
    [DataRow("axb.txt", "a\\*b*", false, false)]
    [DataRow("anything", "", false, true)]
    public void Matches_PlainAndWildcard(string text, string query, bool caseSensitive, bool expected)
        => Assert.AreEqual(expected, SearchQuery.Matches(text, query, caseSensitive));

    [TestMethod]
    public void HighlightRanges_PlainQueryMarksEveryOccurrence()
        => CollectionAssert.AreEqual(new[] { (0, 2), (4, 2) }, SearchQuery.HighlightRanges("abc_ab", "ab", false).ToArray());

    [TestMethod]
    public void HighlightRanges_WildcardMarksLiteralSegments()
        => CollectionAssert.AreEqual(new[] { (0, 3), (7, 4) }, SearchQuery.HighlightRanges("IMG_001.jpg", "img*.jpg", false).ToArray());

    [TestMethod]
    public void HighlightRanges_NoMatchIsEmpty()
        => Assert.AreEqual(0, SearchQuery.HighlightRanges("notes.txt", "*.jpg", false).Count);
}
