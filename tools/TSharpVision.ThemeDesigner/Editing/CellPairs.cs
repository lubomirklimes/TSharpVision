using TSharpVision.Drivers.SDL.Themes;

namespace TSharpVision.ThemeDesigner.Editing;

/// <summary>What a classic cell pair is to a reader.</summary>
internal enum CellPairRole
{
    /// <summary>Text that is read.</summary>
    Text,

    /// <summary>A colour that says something about the content (a header, a NULL, bold).</summary>
    Content,

    /// <summary>A coloured background of custom content.</summary>
    Backdrop,
}

/// <summary>One indexed pair and what draws it.</summary>
/// <param name="Attribute">Background and foreground index.</param>
/// <param name="Role">What the pair is in cell content.</param>
/// <param name="DrawnBy">Who draws it as a cell.</param>
/// <param name="StockText">
/// The stock text that is drawn with it in the themes where the driver reports the pair as text, not as a note.
/// </param>
internal sealed record CellPair(int Attribute, CellPairRole Role, string DrawnBy, string? StockText = null)
{
    /// <summary>This pair as the driver classifies it for the theme being edited.</summary>
    public CellPair As(StyledThemeContrast pair) =>
        StockText is { } text && !pair.IsAdvisory ? this with { Role = CellPairRole.Text, DrawnBy = text } : this;

    public string RoleName => Role switch
    {
        CellPairRole.Text => "text",
        CellPairRole.Content => "content",
        _ => "backdrop",
    };
}

/// <summary>
/// The wording of the cell pairs that the driver's contrast table checks. Which pairs those are, their ratios and
/// their thresholds are the driver's; a test holds this list to it and to the palettes of the views it names.
/// </summary>
internal static class CellPairs
{
    public static IReadOnlyList<CellPair> All { get; } =
    [
        new(0x1E, CellPairRole.Text, "editor, hex, table (blue)"),
        new(0x1F, CellPairRole.Content, "table header, errors (blue)"),
        new(0x17, CellPairRole.Content, "table lines, muted rows"),
        new(0x71, CellPairRole.Text, "selection (blue window)"),
        new(0x1A, CellPairRole.Content, "table NULL, special values"),
        new(0x70, CellPairRole.Text, "plain text on gray"),
        new(0x07, CellPairRole.Text, "terminal text"),
        new(0x0F, CellPairRole.Content, "terminal bold text"),
        new(0x30, CellPairRole.Text, "terminal selection, custom views", "memo text"),
        new(0x3E, CellPairRole.Text, "editor, table (cyan window)"),
        new(0x3F, CellPairRole.Content, "table header (cyan window)"),
        new(0x20, CellPairRole.Backdrop, "custom views on green"),
        new(0x2F, CellPairRole.Backdrop, "custom views on green", "memo selection"),
        new(0x4F, CellPairRole.Backdrop, "custom views on red"),
        new(0x21, CellPairRole.Text, "selection (cyan window)"),
        new(0x37, CellPairRole.Content, "table lines, muted (cyan window)"),
        new(0x3A, CellPairRole.Content, "table NULL (cyan window)"),
        new(0x7A, CellPairRole.Content, "table NULL (gray window, dialog)"),
        new(0x7F, CellPairRole.Text, "gray window selection, table header"),
    ];

    public static CellPair? Find(string foregroundKey, string backgroundKey)
    {
        int fg = ThemeProperties.CellIndex(foregroundKey), bg = ThemeProperties.CellIndex(backgroundKey);
        return fg < 0 || bg < 0 ? null : All.FirstOrDefault(pair => pair.Attribute == (bg << 4 | fg));
    }
}
