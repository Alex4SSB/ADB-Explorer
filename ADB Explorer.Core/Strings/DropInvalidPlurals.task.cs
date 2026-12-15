// Build task only: the Core csproj compiles it with PluralRules.cs and PluralsValidation.cs appended.
// The task factory targets netstandard2.0, hence the polyfills below and no System.Text.Json.
#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

/// <summary>
/// Writes a copy of each plurals file without the keys that fail <see cref="PluralsValidation"/>,
/// so those strings fall back to the source language instead of failing the build.
/// </summary>
public class DropInvalidPlurals : Task
{
    [Required]
    public ITaskItem Source { get; set; } = null!;

    [Required]
    public ITaskItem[] Translations { get; set; } = [];

    [Required]
    public string OutputDirectory { get; set; } = "";

    [Output]
    public ITaskItem[] Cleaned { get; set; } = [];

    // No backslashes in this file: MSBuild turns them into slashes when it writes the task's source on Linux
    private const char Backslash = (char)92, Quote = '"';

    private static readonly string NewLine = ((char)10).ToString();

    // Weblate's files are flat string maps; values are kept escaped, so they're written back as is
    private static readonly Regex Pair = new(@"""((?:[^""~~]|~~.)*)""[ ]*:[ ]*""((?:[^""~~]|~~.)*)""".Replace('~', Backslash));

    public override bool Execute()
    {
        var source = Read(Source.ItemSpec);
        var cleaned = new List<ITaskItem>();

        Directory.CreateDirectory(OutputDirectory);
        foreach (var item in Translations)
        {
            var language = Path.GetFileNameWithoutExtension(item.ItemSpec);
            var table = Read(item.ItemSpec);

            var problems = PluralsValidation.Problems(language, source, table).ToList();
            foreach (var (_, problem) in problems)
            {
                Log.LogMessage(MessageImportance.High, $"Dropping invalid plural translation - {problem}");
            }

            var dropped = new HashSet<string>(problems.Select(p => p.BaseKey));
            var kept = table.Keys.Where(key => !dropped.Contains(key) && !(key.Contains('_') && dropped.Contains(PluralsValidation.BaseKey(key))));

            var json = new StringBuilder("{" + NewLine);
            json.Append(string.Join("," + NewLine, kept.Select(key => $"    {Quote}{key}{Quote}: {Quote}{table[key]}{Quote}")));
            json.Append(NewLine + "}" + NewLine);

            var path = Path.Combine(OutputDirectory, Path.GetFileName(item.ItemSpec));
            if (!File.Exists(path) || File.ReadAllText(path) != json.ToString())
                File.WriteAllText(path, json.ToString());

            var output = new TaskItem(path);
            item.CopyMetadataTo(output);
            cleaned.Add(output);
        }

        Cleaned = cleaned.ToArray();
        return !Log.HasLoggedErrors;
    }

    private static Dictionary<string, string> Read(string path)
    {
        var table = new Dictionary<string, string>();
        foreach (Match match in Pair.Matches(File.ReadAllText(path)))
        {
            table[match.Groups[1].Value] = match.Groups[2].Value;
        }

        return table;
    }
}

internal static class Polyfills
{
    public static bool Contains(this string text, char value) => text.IndexOf(value) >= 0;

    public static HashSet<T> ToHashSet<T>(this IEnumerable<T> items) => new(items);

    public static void Deconstruct<TKey, TValue>(this KeyValuePair<TKey, TValue> pair, out TKey key, out TValue value)
        => (key, value) = (pair.Key, pair.Value);

    public static TValue GetValueOrDefault<TKey, TValue>(this IReadOnlyDictionary<TKey, TValue> dictionary, TKey key, TValue fallback)
        => dictionary.TryGetValue(key, out var value) ? value : fallback;

    public static TValue GetValueOrDefault<TKey, TValue>(this Dictionary<TKey, TValue> dictionary, TKey key, TValue fallback)
        => dictionary.TryGetValue(key, out var value) ? value : fallback;
}

namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit { }
}
