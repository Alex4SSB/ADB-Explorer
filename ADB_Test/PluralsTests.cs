using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using ADB_Explorer.Services;
using ADB_Explorer.Strings;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ADB_Test;

[TestClass]
public class PluralsTests
{
    private static CultureInfo Culture(string name) => CultureInfo.GetCultureInfo(name);

    [TestMethod]
    public void PluralRules_SelectsCldrCategories()
    {
        Assert.AreEqual("one", PluralRules.Select(Culture("ru"), 21));
        Assert.AreEqual("few", PluralRules.Select(Culture("ru"), 22));
        Assert.AreEqual("many", PluralRules.Select(Culture("ru"), 11));
        Assert.AreEqual("few", PluralRules.Select(Culture("pl"), 3));
        Assert.AreEqual("many", PluralRules.Select(Culture("pl"), 21));
        Assert.AreEqual("zero", PluralRules.Select(Culture("ar"), 0));
        Assert.AreEqual("two", PluralRules.Select(Culture("ar"), 2));
        Assert.AreEqual("one", PluralRules.Select(Culture("fr"), 0));
        Assert.AreEqual("one", PluralRules.Select(Culture("pt-BR"), 0));
        Assert.AreEqual("other", PluralRules.Select(Culture("en"), 0));
        Assert.AreEqual("other", PluralRules.Select(Culture("ja"), 1));
    }

    [TestMethod]
    public void PluralRules_ListsLanguageCategories()
    {
        CollectionAssert.AreEquivalent(new[] { "one", "few", "many", "other" }, PluralRules.Categories(Culture("ru")).ToArray());
        CollectionAssert.AreEquivalent(new[] { "zero", "one", "two", "few", "many", "other" }, PluralRules.Categories(Culture("ar")).ToArray());
        CollectionAssert.AreEquivalent(new[] { "other" }, PluralRules.Categories(Culture("ja")).ToArray());
    }

    [TestMethod]
    public void Lookup_FallsBackToGeneralFormThenSourceLanguage()
    {
        var ru = Plurals.Table("ru")!;

        Assert.AreEqual(ru["Items_one"], Plurals.Lookup(Culture("ru"), "Items", 21));

        // Weblate gives ru no "other" form, so an untranslated "few" falls back to "many"
        Assert.IsFalse(ru.ContainsKey("Items_other"));
        var few = ru.GetValueOrDefault("Items_few") is { Length: > 0 } text ? text : ru["Items_many"];
        Assert.AreEqual(few, Plurals.Lookup(Culture("ru"), "Items", 2));

        // a form that spells out its number never stands in for another count
        var he = Plurals.Table("he-IL")!;
        Assert.AreEqual(he["Items_other"], Plurals.Lookup(Culture("he-IL"), "Items", 5));

        Assert.AreEqual(Plurals.Table("de")!["Items_one"], Plurals.Lookup(Culture("de-AT"), "Items", 1));

        // tr has no Items forms, so it gets the source language's
        var source = Plurals.Table(Plurals.SourceLanguage)!;
        Assert.AreEqual(source["Items_one"], Plurals.Lookup(Culture("tr"), "Items", 1));
        Assert.AreEqual(source["Items_other"], Plurals.Lookup(Culture("en-US"), "Items", null));
    }

    [TestMethod]
    public void Format_FillsPlaceholders()
    {
        var culture = Resources.Culture;
        try
        {
            Resources.Culture = Culture("en");

            // Dialog strings spell out one ("one item"), counters never do
            Assert.AreEqual("one item", Plurals.Items(1));
            Assert.AreEqual("2 items", Plurals.Items(2));
            Assert.AreEqual("1 item", Plurals.ItemCount(1));
            Assert.AreEqual("?? items", Plurals.ItemCount(null));
            Assert.AreEqual("There are 3 conflicting items in Download", Plurals.ConflictingItemsIn(3, "Download"));
        }
        finally
        {
            Resources.Culture = culture;
        }
    }

    [TestMethod]
    public void Accessors_MatchSourceKeys()
    {
        var accessors = typeof(Plurals).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(m => m.ReturnType == typeof(string))
            .Select(m => m.Name);

        CollectionAssert.AreEquivalent(accessors.ToArray(), Plurals.Keys().ToArray());

        var source = Plurals.Table(Plurals.SourceLanguage)!;
        foreach (var key in Plurals.Keys())
        {
            Assert.IsTrue(source.ContainsKey($"{key}_one"), key);
            Assert.IsTrue(source.ContainsKey($"{key}_other"), key);
        }
    }

    /// <summary>The build drops each key with an invalid form, so the embedded files hold none.</summary>
    [TestMethod]
    public void EmbeddedTranslations_AreValid()
    {
        var source = Plurals.Table(Plurals.SourceLanguage)!;

        foreach (var language in Plurals.Languages())
        {
            var table = Plurals.Table(language);
            Assert.IsNotNull(table, language);

            var problems = PluralsValidation.Problems(language, source, table).Select(p => p.Problem).ToList();
            Assert.AreEqual(0, problems.Count, string.Join("\n", problems));
        }
    }

    [TestMethod]
    public void Validation_FindsInvalidForms()
    {
        var source = Plurals.Table(Plurals.SourceLanguage)!;
        var table = new Dictionary<string, string>
        {
            ["ConflictingItemsIn_one"] = "Есть один конфликтный элемент в {{destination}}",
            ["Items_many"] = "{{count}} {{name}}",
            ["Unknown_one"] = "{{count}}",
            ["Files_few"] = "",
        };

        var problems = PluralsValidation.Problems("ru", source, table).Select(p => p.BaseKey).ToList();
        CollectionAssert.AreEquivalent(new[] { "ConflictingItemsIn", "Items", "Unknown_one" }, problems);

        // he "one" covers only 1, so a dialog string may spell it out
        Assert.AreEqual(0, PluralsValidation.Problems("he-IL", source, new Dictionary<string, string> { ["Items_one"] = "פריט אחד" }).Count());
    }

    [TestMethod]
    public void WholeNumberCategories_MatchWeblateForms()
    {
        CollectionAssert.AreEquivalent(new[] { "one", "few", "many" }, PluralRules.WholeNumberCategories(Culture("ru")).ToArray());
        CollectionAssert.AreEquivalent(new[] { "one", "few", "many" }, PluralRules.WholeNumberCategories(Culture("pl")).ToArray());
        CollectionAssert.AreEquivalent(new[] { "one", "two", "other" }, PluralRules.WholeNumberCategories(Culture("he-IL")).ToArray());
        CollectionAssert.AreEquivalent(new[] { "one", "few", "other" }, PluralRules.WholeNumberCategories(Culture("cs")).ToArray());
    }

    [TestMethod]
    public void MayOmitCount_OnlyForOneNumberOrZeroAndOne()
    {
        Assert.IsTrue(MayOmitCount(Culture("he"), "one"));
        Assert.IsTrue(MayOmitCount(Culture("he"), "two"));
        Assert.IsTrue(MayOmitCount(Culture("ar"), "zero"));
        Assert.IsTrue(MayOmitCount(Culture("de"), "one"));

        // one covers 0 too - dialogs never show 0
        Assert.IsTrue(MayOmitCount(Culture("fr"), "one"));
        Assert.IsTrue(MayOmitCount(Culture("pt-BR"), "one"));

        // one also covers 21, 31...
        Assert.IsFalse(MayOmitCount(Culture("ru"), "one"));
        Assert.IsFalse(MayOmitCount(Culture("uk"), "one"));
        Assert.IsFalse(MayOmitCount(Culture("ar"), "few"));
    }

    private static bool MayOmitCount(CultureInfo culture, string category) => PluralsValidation.MayOmitCount(culture, category);
}
