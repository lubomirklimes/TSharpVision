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
        for (uint part = 64; part < 256; part += 64)
        {
            uint mixed = Mix(ink, text, part);
            if (Reads(mixed)) return mixed;
        }
        return text;

        bool Reads(uint color) => StyledThemeCatalog.Contrast(color, paper) >= StyledContrastRules.Text;
    }

    private static uint Mix(uint ink, uint text, uint part)
    {
        uint mixed = 0xFF;
        for (int shift = 8; shift < 32; shift += 8)
            mixed |= ((ink >> shift & 0xFF) * (256 - part) + (text >> shift & 0xFF) * part >> 8) << shift;
        return mixed;
    }

    /// <summary>
    /// Gives the unselected cells of every enabled <see cref="SemanticRole.CodeText"/> node the ink of their foreground
    /// index. Runs on every frame against the pinned cells; allocates only when the theme or the editor's text colour
    /// changes. A cell under a classic shadow takes the index its own window holds there.
    /// </summary>
    public static void ApplySyntax(SemanticSnapshot scene, StyledTheme theme, ScreenBuffer cells, StyledProjectionInput input)
    {
        ReadOnlySpan<SemanticNode> nodes = scene.Nodes;
        bool any = false;
        for (int n = 0; n < nodes.Length; n++)
        {
            ref readonly SemanticNode node = ref nodes[n];
            if (!IsCode(node)) continue;
            any = true;
            int normal = node.Content?.Number ?? 0;
            uint[] inks = Table(input, theme, normal & 15);
            foreach (CellRect r in scene.VisibleOf(node))
                for (int y = r.Y; y < r.Bottom; y++)
                    for (int x = r.X; x < r.Right; x++)
                        Put(input, scene.Columns, x, y, (byte)cells.GetChar((uint)x, (uint)y).Attr, normal, inks, theme);
        }
        if (!any) return;

        foreach (SemanticShadowCell c in scene.ShadowUnder)
        {
            int at = c.Y * scene.Columns + c.X;
            if ((uint)c.X >= (uint)scene.Columns || (uint)at >= (uint)input.Owners.Length || input.Owners[at] < 0) continue;
            ref readonly SemanticNode node = ref nodes[input.Owners[at]];
            if (!IsCode(node)) continue;
            int normal = node.Content?.Number ?? 0;
            Put(input, scene.Columns, c.X, c.Y, c.Attr, normal, Table(input, theme, normal & 15), theme);
        }

        for (int n = 0; n < nodes.Length; n++)
        {
            if (!IsCode(nodes[n])) continue;
            foreach (ref readonly SemanticPart part in scene.PartsOf(nodes[n]))
                if (part.Role == SemanticRole.TextSelection)
                    foreach (CellRect r in scene.VisibleOf(part))
                        for (int y = r.Y; y < r.Bottom; y++)
                            input.GlyphColors.AsSpan(y * scene.Columns + r.X, r.Width).Fill(theme.SelectionText);
        }
    }

    private static bool IsCode(in SemanticNode node) =>
        node.Role == SemanticRole.CodeText && (node.State & SemanticState.Enabled) != 0;

    // A syntax colour keeps the background of the normal text; anything else is not one.
    private static void Put(StyledProjectionInput input, int columns, int x, int y, byte attr, int normal, uint[] inks, StyledTheme theme) =>
        input.GlyphColors[y * columns + x] = (attr & 0xF0) == (normal & 0xF0) ? inks[attr & 15] : theme.FieldText;

    private static uint[] Table(StyledProjectionInput input, StyledTheme theme, int plain)
    {
        if (ReferenceEquals(input.SyntaxTheme, theme) && input.SyntaxPlain == plain) return input.SyntaxInks;
        for (int i = 0; i < 16; i++)
            input.SyntaxInks[i] = i == plain ? theme.FieldText : For(theme, theme.Field, theme.FieldText, i);
        input.SyntaxTheme = theme;
        input.SyntaxPlain = plain;
        return input.SyntaxInks;
    }
}
