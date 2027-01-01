namespace ADB_Explorer.Controls;

/// <summary>
/// ic_fluent_rename_a_20_regular — document frames and caret as paths; letter from the UI language resources.
/// </summary>
public partial class RenameAIcon : ScaledPathIcon
{
    public string AlphabetLetter { get; }

    public Geometry AlphabetGlyph { get; }

    public RenameAIcon()
    {
        AlphabetLetter = Strings.Resources.S_RENAME_ICON_LETTER;
        AlphabetGlyph = InkCenteredText.InkGlyph(AlphabetLetter, new Typeface("Segoe UI"), 8);
        InitializeComponent();
    }
}
