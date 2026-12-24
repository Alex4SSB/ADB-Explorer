namespace ADB_Explorer.Helpers;

/// <summary>What a Content view row shows at a list width: its details go one by one as the list gets narrower.</summary>
/// <param name="ShowsDateLine">The date over the size, in the full width; without it the column narrows to the size.</param>
public readonly record struct ContentRowLayout(bool ShowsType, bool ShowsDateSize, bool ShowsDateLine)
{
    private const double NameComfortableWidth = 350;

    // Type names resolve after their rows are shown, so an auto-sized column would start out empty and narrow
    private const double TypeEstimatedWidth = 200;

    private const double DateSizeFullWidth = 250;

    private const double DateSizeCollapsedWidth = 130;

    private const double DateSizeColumnHideWidth = 400;

    public double DateSizeWidth => ShowsDateLine ? DateSizeFullWidth : DateSizeCollapsedWidth;

    public static ContentRowLayout For(double listWidth) => new(
        listWidth >= NameComfortableWidth + DateSizeFullWidth + TypeEstimatedWidth,
        listWidth >= DateSizeColumnHideWidth,
        listWidth >= NameComfortableWidth + DateSizeFullWidth);
}
