using System.Globalization;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Text;

namespace TSharpVision.Drivers.SDL.Rendering.Fonts;

/// <summary>
/// The one classification of characters that every cell glyph source shares: which characters are cell
/// <em>graphics</em>, whose source a theme chooses (<see cref="StyledGraphicGlyphs"/>), and which other characters an
/// outline face may draw in one cell at all.
/// <para>
/// Graphics are U+2500-259F: box drawing, block elements and shades. Their built-in glyphs (generated CP437 geometry, the
/// built-in face for the rest of the range) reach every cell edge, so frames, tree lines and shades join from cell to
/// cell. The same range decides the built-in face's cell-fill placement (<see cref="SdlCellGlyphRasterizer.ModeFor"/>)
/// and the classic SDL renderer's path, so no second table of it exists.
/// </para>
/// </summary>
internal static class CellGlyphRepertoire
{
    internal const char FirstGraphic = '\u2500', LastGraphic = '\u259F';

    /// <summary>The replacement character, which a font-only theme draws for a graphic its font lacks.</summary>
    internal const char Replacement = '\uFFFD';

    /// <summary>True for box drawing, block elements and shades (U+2500-259F).</summary>
    internal static bool IsGraphic(char ch) => ch is >= FirstGraphic and <= LastGraphic;

    /// <summary>
    /// True for the shades ░ ▒ ▓ (U+2591-2593): patterns, not lines. At whole-pixel scaling their margin continues the
    /// pattern instead of repeating the edge (<see cref="SdlPixelFitting.DrawGraphic"/>).
    /// </summary>
    internal static bool IsShade(char ch) => ch is >= '\u2591' and <= '\u2593';

    /// <summary>
    /// True when an outline face may supply <paramref name="ch"/> as an ordinary character of one cell: a visible,
    /// narrow scalar of the Basic Multilingual Plane that is not a graphic. Excluded are controls, format characters,
    /// combining marks, separators (spaces stay the built-in blank), surrogates, private use, unassigned code points
    /// and characters of East Asian width W or F, emoji presentation or zero width, which never fill exactly one cell.
    /// Ambiguous-width characters (Greek, Cyrillic, many signs) are narrow by default and are included; when a program
    /// lays them out two cells wide they take the cluster path, as before. Whether the face has a fitting glyph is the
    /// face's own decision.
    /// </summary>
    internal static bool IsSingleCellText(char ch)
    {
        if (ch < ' ' || IsGraphic(ch) || char.IsSurrogate(ch)) return false;
        switch (CharUnicodeInfo.GetUnicodeCategory(ch))
        {
            case UnicodeCategory.Control:
            case UnicodeCategory.Format:
            case UnicodeCategory.NonSpacingMark:
            case UnicodeCategory.SpacingCombiningMark:
            case UnicodeCategory.EnclosingMark:
            case UnicodeCategory.SpaceSeparator:
            case UnicodeCategory.LineSeparator:
            case UnicodeCategory.ParagraphSeparator:
            case UnicodeCategory.PrivateUse:
            case UnicodeCategory.Surrogate:
            case UnicodeCategory.OtherNotAssigned:
                return false;
        }
        const byte NotOneCell = UnicodeWidthData.EawWide | UnicodeWidthData.EmojiPresentation | UnicodeWidthData.ZeroWidth
            | UnicodeWidthData.RegionalIndicator | UnicodeWidthData.HangulMedialFinal;
        return (UnicodeWidthData.Get(ch) & NotOneCell) == 0;
    }
}
