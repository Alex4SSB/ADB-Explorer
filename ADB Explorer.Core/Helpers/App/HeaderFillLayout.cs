namespace ADB_Explorer.Helpers;

/// <summary>Both apps' header-and-content row: the content widens into space the header doesn't need.</summary>
public static class HeaderFillLayout
{
    public const double Gap = 20;

    public const double MinContent = 250;

    /// <summary>
    /// The header's and the content's widths: the header keeps <paramref name="headerWidth"/> while the content
    /// can have at least <see cref="MinContent"/>, and wraps after that; <see cref="Gap"/> is kept between them.
    /// </summary>
    public static (double Header, double Content) Split(double available, double headerWidth)
    {
        if (double.IsInfinity(available))
            return (headerWidth, MinContent);

        var content = Math.Max(MinContent, available - headerWidth - Gap);

        return (Math.Max(0, available - content - Gap), content);
    }
}

/// <summary>Rows that share their widest header, so their contents line up at one width.</summary>
public sealed class HeaderFillScope
{
    private readonly Dictionary<object, double> _headers = [];

    public double Widest { get; private set; }

    /// <summary>Raised when <see cref="Widest"/> changes, for every row to lay itself out again.</summary>
    public event Action? WidestChanged;

    public void Report(object row, double headerWidth)
    {
        _headers[row] = headerWidth;
        Update();
    }

    public void Remove(object row)
    {
        if (_headers.Remove(row))
            Update();
    }

    private void Update()
    {
        var widest = _headers.Count > 0 ? _headers.Values.Max() : 0;
        if (widest == Widest)
            return;

        Widest = widest;
        WidestChanged?.Invoke();
    }
}

/// <summary>The settings page's lists, each lining up its own textbox cards.</summary>
public static class HeaderFillScopes
{
    public static HeaderFillScope Group { get; } = new();

    public static HeaderFillScope Sorted { get; } = new();

    public static HeaderFillScope Search { get; } = new();
}
