using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using ADB_Explorer.Models;

namespace ADB_Explorer.Services;

/// <summary>
/// Sends unhandled exception reports via the Faro collector API, for both apps.
/// Debug builds use local Grafana Alloy. Release builds use an embedded <c>FaroCollector.url</c> when present.
/// </summary>
public static class CrashReportService
{
    private const string LocalAlloyCollectorUrl = "http://127.0.0.1:12347/collect";

    private const string EmbeddedCollectorResourceName = "FaroCollector.url";

    private static readonly JsonSerializerOptions PayloadOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static readonly string SessionId = Guid.NewGuid().ToString("N");

    private static readonly Lazy<Uri?> CollectorUrl = new(ResolveCollectorUrl);

    /// <summary>Set once at startup by each app.</summary>
    public static CrashReportPlatform Platform { get; set; } = null!;

    public static bool IsConfigured => CollectorUrl.Value is not null;

    /// <summary>True when crash reports are sent to local Grafana Alloy.</summary>
    public static bool UsesLocalCollector => CollectorUrl.Value is { IsLoopback: true };

    public static string LocalCrashLogPath => Path.Combine(Platform.AppDataPath, AdbExplorerConst.LAST_CRASH_FILE);

    public readonly record struct SendResult(bool Success, int? StatusCode, string? Error);

    public static void WriteLocalCrashLog(Exception exception)
    {
        try
        {
            if (string.IsNullOrEmpty(Platform.AppDataPath))
                return;

            Directory.CreateDirectory(Platform.AppDataPath);
            File.WriteAllText(LocalCrashLogPath, exception.ToString());
        }
        catch
        { }
    }

    public static async Task<SendResult> SendAsync(Exception exception)
    {
        if (!IsConfigured)
            return new(false, null, "Crash reporting is not configured");

        var reportable = GetReportableException(exception);
        var collectorUrl = CollectorUrl.Value!;
        var ping = await CrashCollector.PingAsync(collectorUrl).ConfigureAwait(false);
        if (!ping.IsReachable)
            return new(false, ping.StatusCode, ping.Error);

        var json = BuildPayloadJson(exception, reportable);
        var headers = new Dictionary<string, string> { ["X-Faro-Session-Id"] = SessionId };
        CrashCollector.PostJsonFireAndForget(collectorUrl, json, headers);
        return new(true, ping.StatusCode, null);
    }

    /// <summary>
    /// Returns the exception that should be reported to telemetry. Unwraps reflection/dispatch
    /// wrappers that hide the real failure (e.g. <see cref="TargetInvocationException"/>).
    /// </summary>
    internal static Exception GetReportableException(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var current = exception;
        while (ShouldUnwrap(current) && current.InnerException is not null)
            current = current.InnerException;

        return current;
    }

    private static bool ShouldUnwrap(Exception exception) =>
        exception is TargetInvocationException
        or AggregateException { InnerExceptions.Count: 1 };

    private static Uri? ResolveCollectorUrl()
    {
        foreach (var candidate in EnumerateCollectorUrlCandidates())
        {
            if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri))
                continue;

            if (uri.Scheme is not ("http" or "https"))
                continue;

            return uri;
        }

        return null;
    }

    private static IEnumerable<string> EnumerateCollectorUrlCandidates()
    {
#if DEBUG
        var devOverride = ReadAdjacentCollectorUrl();
        if (!string.IsNullOrWhiteSpace(devOverride))
            yield return devOverride;

        yield return LocalAlloyCollectorUrl;
#else
        if (!Platform.AllowsReporting)
            yield break;

        var embedded = ReadEmbeddedCollectorUrl();
        if (!string.IsNullOrWhiteSpace(embedded))
            yield return embedded;
#endif
    }

    private static string? ReadAdjacentCollectorUrl()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, EmbeddedCollectorResourceName);
            if (!File.Exists(path))
                return null;

            return NormalizeCollectorUrl(File.ReadAllText(path));
        }
        catch
        {
            return null;
        }
    }

    private static string? ReadEmbeddedCollectorUrl()
    {
        var assembly = Platform.CollectorUrlAssembly;
        var stream = assembly.GetManifestResourceStream(EmbeddedCollectorResourceName);
        if (stream is null)
        {
            var fallbackName = assembly.GetManifestResourceNames()
                .FirstOrDefault(name => name.EndsWith(EmbeddedCollectorResourceName, StringComparison.Ordinal));
            if (fallbackName is null)
                return null;

            stream = assembly.GetManifestResourceStream(fallbackName);
            if (stream is null)
                return null;
        }

        using (stream)
        {
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return NormalizeCollectorUrl(reader.ReadToEnd());
        }
    }

    private static string? NormalizeCollectorUrl(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var url = raw.Trim();
        if (url.Length > 0 && url[0] == '﻿')
            url = url[1..].Trim();

        return string.IsNullOrWhiteSpace(url) ? null : url;
    }

    internal static string BuildPayloadJson(Exception original, Exception reportable)
    {
        var timestamp = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
        var pageId = GetPageId(GetCurrentViewName(reportable));
        var version = Platform.AppVersion.ToString();

        var exceptionObject = new JsonObject
        {
            ["type"] = reportable.GetType().FullName ?? reportable.GetType().Name,
            ["value"] = reportable.Message,
            ["timestamp"] = timestamp,
        };

        if (BuildStacktrace(reportable) is { } stacktrace)
            exceptionObject["stacktrace"] = stacktrace;

        var context = BuildContext(original, reportable);
        if (context.Count > 0)
            exceptionObject["context"] = context;

        var payload = new JsonObject
        {
            ["meta"] = new JsonObject
            {
                ["sdk"] = new JsonObject
                {
                    ["name"] = "adb-explorer-desktop",
                    ["version"] = version,
                },
                ["app"] = new JsonObject
                {
                    ["name"] = Platform.AppDisplayName,
                    ["version"] = version,
                    ["environment"] = Platform.Environment,
                },
                ["session"] = new JsonObject { ["id"] = SessionId },
                ["page"] = new JsonObject
                {
                    ["id"] = pageId,
                    ["url"] = $"https://adb-explorer.local{pageId}",
                },
                ["browser"] = new JsonObject
                {
                    ["name"] = Platform.OsName,
                    ["version"] = Platform.OsVersion,
                    ["os"] = RuntimeInformation.OSDescription,
                    ["userAgent"] = $"ADB-Explorer/{version} ({RuntimeInformation.OSArchitecture})",
                },
            },
            ["events"] = new JsonArray(new JsonObject
            {
                ["name"] = "session_start",
                ["domain"] = "session",
                ["timestamp"] = timestamp,
            }),
            ["exceptions"] = new JsonArray(exceptionObject),
        };

        return payload.ToJsonString(PayloadOptions);
    }

    private static string GetCurrentViewName(Exception exception)
    {
        // The stack wins: the current page can lag behind a page that crashes while navigating to itself.
        foreach (var frame in new StackTrace(exception, true).GetFrames() ?? [])
        {
            var declaringType = frame.GetMethod()?.DeclaringType?.FullName;
            if (declaringType is null)
                continue;

            if (Platform.ViewNameFromType(declaringType) is { } viewName)
                return viewName;
        }

        return Platform.CurrentViewName() ?? "Unknown";
    }

    private static string GetPageId(string viewName) => $"/{viewName.ToLowerInvariant()}";

    private static JsonObject? BuildStacktrace(Exception exception)
    {
        var frames = new StackTrace(exception, true).GetFrames();
        if (frames is null || frames.Length == 0)
            return null;

        var frameObjects = new JsonArray();
        foreach (var frame in frames)
        {
            var frameObject = new JsonObject
            {
                ["function"] = frame.GetMethod()?.Name ?? "",
                ["module"] = frame.GetMethod()?.DeclaringType?.FullName ?? "",
            };

            var filename = frame.GetFileName();
            if (!string.IsNullOrWhiteSpace(filename))
                frameObject["filename"] = filename;

            var line = frame.GetFileLineNumber();
            if (line > 0)
                frameObject["lineno"] = line;

            var column = frame.GetFileColumnNumber();
            if (column > 0)
                frameObject["colno"] = column;

            frameObjects.Add(frameObject);
        }

        return new JsonObject { ["frames"] = frameObjects };
    }

    private static JsonObject BuildContext(Exception original, Exception reportable)
    {
        var context = new JsonObject
        {
            ["dotnetVersion"] = Environment.Version.ToString(),
            ["osArchitecture"] = RuntimeInformation.OSArchitecture.ToString(),
        };

        if (!ReferenceEquals(original, reportable))
        {
            context["wrapperException"] = new JsonObject
            {
                ["type"] = original.GetType().FullName ?? original.GetType().Name,
                ["value"] = original.Message,
            };
        }

        if (reportable.InnerException is not null)
            context["innerException"] = FormatExceptionChain(reportable.InnerException);

        try
        {
            Platform.AddLayoutContext(context);
        }
        catch
        { }

        context["fullException"] = original.ToString();

        return context;
    }

    private static string FormatExceptionChain(Exception exception)
    {
        var builder = new StringBuilder();
        var current = exception;

        while (current is not null)
        {
            builder.Append(current.GetType().FullName);
            builder.Append(": ");
            builder.AppendLine(current.Message);
            current = current.InnerException;
        }

        return builder.ToString().TrimEnd();
    }
}
