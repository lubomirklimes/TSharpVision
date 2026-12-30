using TSharpVision.Semantics;

namespace TSharpVision.Drivers.SDL.Gpu.Styled;

/// <summary>
/// Theme inks for content whose meaning is a classic colour index (syntax classes, errors) when that content is drawn on
/// a surface of the theme instead of its own cell background.
/// </summary>
/// <remarks>
/// A syntax scheme picks bright foregrounds for the classic blue editor; on a light surface most of them vanish. The hue is
/// what carries the meaning, so an index keeps its hue and changes its intensity until it reads: the cell palette's colour,
/// else its bright or dark twin, else the colour mixed with the surface's text colour. White is emphasis and takes the
/// accent, or the link colour where the accent is only a surface or the text colour itself; the grays are quiet text. No theme is treated specially.
/// </remarks>
internal static class StyledContentInk
{
    internal const int LightRed = 12;
    private const int LightGray = 7, DarkGray = 8, White = 15;

    /// <summary>The ink for colour <paramref name="index"/> on <paramref name="paper"/>, whose plain text is <paramref name="text"/> (RGBA).</summary>
    public static uint For(StyledTheme theme, uint paper, uint text, int index)
    {
        uint ink = index switch
        {
            0 or LightGray or DarkGray => theme.TextSecondary,
            White => theme.Accent != text && Reads(theme.Accent) ? theme.Accent : theme.Link,
            _ => theme.CellPalette[index] << 8 | 0xFF,
        };
        if (Reads(ink)) return ink;
        if (index is not (0 or LightGray or DarkGray or White))
        {
            uint twin = theme.CellPalette[index ^ 8] << 8 | 0xFF;
            if (Reads(twin)) return twin;
        }
        return Readable(ink, paper, text);

        bool Reads(uint color) => StyledContentInk.Reads(color, paper);
    }

    /// <summary><paramref name="ink"/>, mixed with <paramref name="text"/> as far as it takes to read on <paramref name="paper"/>.</summary>
    public static uint Readable(uint ink, uint paper, uint text)
    {
        if (Reads(ink, paper)) return ink;
        for (uint part = 64; part < 256; part += 64)
        {
            uint mixed = Mix(ink, text, part);
            if (Reads(mixed, paper)) return mixed;
        }
        return text;
    }

    private static bool Reads(uint color, uint paper) => StyledThemeCatalog.Contrast(color, paper) >= StyledContrastRules.Text;

    private static uint Mix(uint ink, uint text, uint part)
    {
        uint mixed = 0xFF;
        for (int shift = 8; shift < 32; shift += 8)
            mixed |= ((ink >> shift & 0xFF) * (256 - part) + (text >> shift & 0xFF) * part >> 8) << shift;
        return mixed;
    }

    /// <summary>
    /// Gives the cells of every enabled node whose text colours have a meaning the ink of their foreground index: the
    /// unselected cells of a <see cref="SemanticRole.CodeText"/> and of an application's surface that keeps its text
    /// colours, and the cells of a bar that draws itself. Cells whose ink a part chose
    /// (<see cref="StyledProjectionInput.Papers"/>) stay. Runs on every frame against the pinned cells and allocates
    /// nothing. A cell under a classic shadow takes the index its own window holds there.
    /// </summary>
    public static void ApplySyntax(SemanticSnapshot scene, StyledTheme theme, ScreenBuffer cells, StyledProjectionInput input)
    {
        ReadOnlySpan<SemanticNode> nodes = scene.Nodes;
        bool any = false;
        foreach (ref readonly SemanticNode node in nodes)
        {
            if (!HasInks(node)) continue;
            any = true;
            uint[]? inks = InksOf(node, input, theme);
            foreach (CellRect r in scene.VisibleOf(node))
                for (int y = r.Y; y < r.Bottom; y++)
                    for (int x = r.X; x < r.Right; x++)
                        Put(input, y * scene.Columns + x, (byte)cells.GetChar((uint)x, (uint)y).Attr, node, inks, theme);
        }
        if (!any) return;

        foreach (SemanticShadowCell c in scene.ShadowUnder)
        {
            int at = c.Y * scene.Columns + c.X;
            if ((uint)c.X >= (uint)scene.Columns || (uint)at >= (uint)input.Owners.Length || input.Owners[at] < 0) continue;
            ref readonly SemanticNode node = ref nodes[input.Owners[at]];
            if (HasInks(node)) Put(input, at, c.Attr, node, InksOf(node, input, theme), theme);
        }
    }

    private static bool HasInks(in SemanticNode node) => (node.State & SemanticState.Enabled) != 0 && node.Role switch
    {
        SemanticRole.CodeText => true,
        SemanticRole.MenuBar or SemanticRole.StatusLine => node.Treatment == CellTreatment.GlyphOnly && node.Content != null,
        _ => node.Role.IsCustomSurface() && node.Content != null,
    };

    // Null for a bar, whose attributes are few and known.
    private static uint[]? InksOf(in SemanticNode node, StyledProjectionInput input, StyledTheme theme) => node.Role switch
    {
        SemanticRole.MenuBar or SemanticRole.StatusLine => null,
        SemanticRole.CustomPanel => Table(input, theme, Normal(node) & 15, theme.Panel, theme.Text),
        SemanticRole.CustomList => Table(input, theme, Normal(node) & 15, theme.List, theme.ListText),
        _ => Table(input, theme, Normal(node) & 15, theme.Field, theme.FieldText),
    };

    private static int Normal(in SemanticNode node) => node.Content?.Number ?? 0;

    private static void Put(StyledProjectionInput input, int at, byte attr, in SemanticNode node, uint[]? inks, StyledTheme theme)
    {
        if (input.Papers[at] != 0) return;
        int normal = Normal(node);
        // A syntax colour keeps the background of the normal text; anything else is not one.
        if (inks != null) input.GlyphColors[at] = inks[(attr & 0xF0) == (normal & 0xF0) ? attr & 15 : normal & 15];
        // SemanticNodeWriter.KeepBarGlyphs: normal, shortcut and disabled text, selected shortcut.
        else input.GlyphColors[at] = attr == (byte)normal ? theme.BarText
            : attr == (byte)(normal >> 16) ? theme.TextDisabled
            : attr == (byte)(normal >> 8) || attr == (byte)(normal >> 24) ? theme.BarHotkey : theme.BarText;
    }

    // The table holds the last surface only: it is made again, without allocating, when a frame shows another one.
    private static uint[] Table(StyledProjectionInput input, StyledTheme theme, int plain, uint paper, uint text)
    {
        if (ReferenceEquals(input.SyntaxTheme, theme) && input.SyntaxPlain == plain && input.SyntaxPaper == paper) return input.SyntaxInks;
        for (int i = 0; i < 16; i++)
            input.SyntaxInks[i] = i == plain ? text : For(theme, paper, text, i);
        input.SyntaxTheme = theme;
        input.SyntaxPlain = plain;
        input.SyntaxPaper = paper;
        return input.SyntaxInks;
    }
}
