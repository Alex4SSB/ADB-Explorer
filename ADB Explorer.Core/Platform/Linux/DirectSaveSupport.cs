namespace ADB_Explorer.Platform.Linux;

/// <summary>Why <see cref="DirectSaveSupport"/> found the protocol usable or not.</summary>
public enum DirectSaveVerdict
{
    Supported,

    /// <summary>A Wayland session, or no X display: XDS is an X11 protocol.</summary>
    NotX11,

    /// <summary>No default handler for folders, or its <c>.desktop</c> file wasn't found.</summary>
    NoFileManager,

    /// <summary>The handler's program couldn't be found on disk (such as a Flatpak).</summary>
    ProgramNotFound,

    /// <summary>Neither the program nor a library it links has the XDS drop code.</summary>
    NoDropCode,
}

public sealed record DirectSaveProbe(DirectSaveVerdict Verdict, string? DesktopId = null, string? Program = null, string? MarkerFile = null)
{
    public bool IsSupported => Verdict is DirectSaveVerdict.Supported;
}

/// <summary>
/// Whether files dragged out of the app can be saved by the drop target itself (XDS, X Direct Save) instead of being
/// pulled first. Decided from the system, with no list of distributions: an X11 session, and a default file manager
/// whose program or linked libraries contain the protocol's property name, which every implementation has to use.
/// </summary>
public static class DirectSaveSupport
{
    /// <summary>The X property and drag type a drop target reads; nothing else uses this name.</summary>
    public const string Marker = "XdndDirectSave0";

    private static readonly Lazy<Task<DirectSaveProbe>> SystemProbe = new(() => Task.Run(ProbeCurrentSystem));

    /// <summary>The probe for this machine, started on first use on a pool thread and run once.</summary>
    public static Task<DirectSaveProbe> Current => SystemProbe.Value;

    /// <summary>The result once <see cref="Current"/> finished; false until then.</summary>
    public static bool IsSupported => SystemProbe.IsValueCreated && SystemProbe.Value.IsCompletedSuccessfully && SystemProbe.Value.Result.IsSupported;

    private static DirectSaveProbe ProbeCurrentSystem()
    {
        try
        {
            return Probe(Environment.GetEnvironmentVariable,
                FileManagerNameLookup.XdgDataDirs(),
                () => FileManagerNameLookup.QueryDefaultHandler("inode/directory"),
                LinkedLibraries,
                FileContainsMarker);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new(DirectSaveVerdict.NoFileManager);
        }
    }

    internal static DirectSaveProbe Probe(
        Func<string, string?> environment,
        IReadOnlyList<string> dataDirs,
        Func<string?> queryDesktopId,
        Func<string, IEnumerable<string>> linkedLibraries,
        Func<string, bool> containsMarker)
    {
        if (!IsX11Session(environment))
            return new(DirectSaveVerdict.NotX11);

        var desktopId = queryDesktopId();
        if (FileManagerNameLookup.FindEntry(dataDirs, desktopId) is not { } entry)
            return new(DirectSaveVerdict.NoFileManager, desktopId);

        var command = ProgramName(entry.Get("TryExec")) ?? ProgramName(entry.Get("Exec"));
        if (command is null || ResolveProgram(command, environment("PATH")) is not { } program)
            return new(DirectSaveVerdict.ProgramNotFound, desktopId, command);

        foreach (var file in linkedLibraries(program).Prepend(program))
        {
            if (containsMarker(file))
                return new(DirectSaveVerdict.Supported, desktopId, program, file);
        }

        return new(DirectSaveVerdict.NoDropCode, desktopId, program);
    }

    /// <summary>X11 by the session type; without one, an X display and no Wayland display.</summary>
    internal static bool IsX11Session(Func<string, string?> environment)
    {
        var type = environment("XDG_SESSION_TYPE");
        if (!string.IsNullOrEmpty(type) && type != "tty")
            return type.Equals("x11", StringComparison.OrdinalIgnoreCase);

        return string.IsNullOrEmpty(environment("WAYLAND_DISPLAY")) && !string.IsNullOrEmpty(environment("DISPLAY"));
    }

    /// <summary>The program an <c>Exec</c> line runs: its first word, past an <c>env</c> wrapper and its assignments.</summary>
    internal static string? ProgramName(string? exec)
    {
        if (string.IsNullOrWhiteSpace(exec))
            return null;

        var words = SplitExec(exec);
        var i = 0;
        if (i < words.Count && Path.GetFileName(words[i]) == "env")
        {
            i++;
            while (i < words.Count && (words[i].Contains('=') || words[i].StartsWith('-')))
            {
                // -u and --unset name the variable in the next word
                if (words[i] is "-u" or "--unset")
                    i++;

                i++;
            }
        }

        return i < words.Count ? words[i] : null;
    }

    // The Desktop Entry spec's quoting: words split by spaces, double quotes group them
    private static List<string> SplitExec(string exec)
    {
        List<string> words = [];
        StringBuilder word = new();
        var quoted = false;

        for (var i = 0; i < exec.Length; i++)
        {
            var c = exec[i];
            if (quoted && c == '\\' && i + 1 < exec.Length)
            {
                word.Append(exec[++i]);
            }
            else if (c == '"')
            {
                quoted = !quoted;
            }
            else if (c == ' ' && !quoted)
            {
                if (word.Length > 0)
                    words.Add(word.ToString());

                word.Clear();
            }
            else
            {
                word.Append(c);
            }
        }

        if (word.Length > 0)
            words.Add(word.ToString());

        return words;
    }

    /// <summary>An absolute program path as is, else the first match in <c>PATH</c>.</summary>
    internal static string? ResolveProgram(string command, string? path)
    {
        if (Path.IsPathRooted(command))
            return File.Exists(command) ? command : null;

        foreach (var dir in (path ?? "/usr/local/bin:/usr/bin:/bin").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir, command);
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }

    /// <summary>The shared libraries <paramref name="program"/> loads, as <c>ldd</c> resolves them; none without <c>ldd</c>.</summary>
    private static IEnumerable<string> LinkedLibraries(string program)
    {
        ProcessStartInfo info = new("ldd") { RedirectStandardOutput = true, UseShellExecute = false };
        info.ArgumentList.Add(program);

        try
        {
            using var process = Process.Start(info);
            if (process is null)
                return [];

            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();

            return ParseLdd(output);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return [];
        }
    }

    /// <summary>The resolved paths of <c>ldd</c>'s "name =&gt; path (address)" lines.</summary>
    internal static List<string> ParseLdd(string output)
    {
        List<string> paths = [];
        foreach (var line in output.Split('\n'))
        {
            var arrow = line.IndexOf("=>", StringComparison.Ordinal);
            if (arrow < 0)
                continue;

            var rest = line[(arrow + 2)..].Trim();
            var space = rest.IndexOf(' ');
            var path = space < 0 ? rest : rest[..space];
            if (path.StartsWith('/'))
                paths.Add(path);
        }

        return paths;
    }

    // A library that can't be read is one without the marker, not a failed probe
    private static bool FileContainsMarker(string path)
    {
        try
        {
            return FileContains(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Whether the file's bytes contain <see cref="Marker"/>, read in blocks that overlap by the marker's length.</summary>
    internal static bool FileContains(string path)
    {
        var marker = Encoding.ASCII.GetBytes(Marker);
        var buffer = new byte[1 << 20];
        var carried = 0;

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan);
        int read;
        while ((read = stream.Read(buffer, carried, buffer.Length - carried)) > 0)
        {
            var filled = carried + read;
            if (buffer.AsSpan(0, filled).IndexOf(marker) >= 0)
                return true;

            carried = Math.Min(marker.Length - 1, filled);
            buffer.AsSpan(filled - carried, carried).CopyTo(buffer);
        }

        return false;
    }
}
