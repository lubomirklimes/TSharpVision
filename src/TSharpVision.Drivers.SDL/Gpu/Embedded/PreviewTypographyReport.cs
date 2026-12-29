using System.Globalization;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.Fonts;

namespace TSharpVision.Drivers.SDL.Gpu;

/// <summary>One renderer-backed finding (RW01-RW05), linked to a property key.</summary>
internal sealed record PreviewFinding(string Rule, string Property, bool IsNote, string Text);

/// <summary>
/// The effective typography of one embedded preview, built while it is drawn from the objects it actually
/// created (font set, cell font, UI rasteriser) and the UI thread's geometry and grid decision carried in the content.
/// Built once per change of any of them, never per frame. Immutable.
/// </summary>
internal sealed record PreviewTypographyReport(
    PreviewGeometry Geometry,
    PreviewGridDecision Decision,
    IReadOnlyList<string> Lines,
    IReadOnlyList<PreviewFinding> Findings)
{
    private const string Y = StyledThemeProperties.Typography + ".";
    private static readonly CultureInfo C = CultureInfo.InvariantCulture;

    /// <summary>The lines known on the UI thread alone (before the first render, or without a renderer).</summary>
    public static IReadOnlyList<string> GeometryLines(PreviewGeometry g, PreviewGridDecision d)
    {
        var lines = new List<string>();
        AddGeometry(lines, g, d);
        return lines;
    }

    /// <summary>
    /// The findings known on the UI thread alone: the grid decision (RW02), unless a static rule on
    /// <paramref name="theme"/> already gives its cause.
    /// </summary>
    public static IReadOnlyList<PreviewFinding> DecisionFindings(PreviewGridDecision d, StyledTheme? theme = null) =>
        GridFinding(d) is { } f && !(theme != null && ExplainsGrid(StyledTypographyDiagnostics.Check(theme, "", _ => null), d)) ? [f] : [];

    // A static finding silences a renderer one only for the same cause: a missing cell font (TW05), or a TrueType cell
    // font that the theme does not declare as a pixel face (TW06, or TW02-TW04 with that consequence). A font that is
    // unreadable, damaged or no pixel face is the renderer's to report beside them.
    private static bool ExplainsGrid(IReadOnlyList<StyledTypographyDiagnostic> statics, PreviewGridDecision d) =>
        d.State == PreviewGridState.Refused && statics.Any(s => s.Rule == "TW05"
            || (d.Reason?.Contains(SdlThemeGridResolver.NoPixelFaceDeclared, StringComparison.Ordinal) == true
                && (s.Rule == "TW06" || s.Reason.Contains("cellGrid font keeps the base cell", StringComparison.Ordinal))));

    // The same for a face's pixel grid: the static rule must name this role, and the reason must be the theme's policy
    // (no or an incomplete grid), not what the check of the font found.
    private static bool ExplainsPixels(IReadOnlyList<StyledTypographyDiagnostic> statics, string role, string why, StyledTypography typography) =>
        why == SdlPixelPolicy.Of(typography).TrueTypeProblem
        && statics.Any(s => s.Rule is "TW02" or "TW03" or "TW04" && s.Roles.Contains(role));

    /// <summary>
    /// The report of a rendered preview. <paramref name="baseCell"/> describes what draws the cells without a theme
    /// font (the built-in outline face or a bitmap base font); <paramref name="face"/> is the theme's cell font source
    /// (null: none, or it failed with <paramref name="faceProblem"/>); <paramref name="text"/> the UI rasteriser (null:
    /// it failed with <paramref name="textProblem"/>, or nothing asked for text yet).
    /// </summary>
    public static PreviewTypographyReport Build(StyledTheme theme, PreviewGeometry g, PreviewGridDecision d, string baseCell,
        IGpuGlyphSource? face, string? faceProblem, SdlUiTextRasterizer? text, string? textProblem)
    {
        StyledTypography y = theme.Typography;
        var lines = new List<string>();
        var findings = new List<PreviewFinding>();
        IReadOnlyList<StyledTypographyDiagnostic> statics = StyledTypographyDiagnostics.Check(theme, "", _ => null);

        AddGeometry(lines, g, d);
        if (GridFinding(d) is { } grid && !ExplainsGrid(statics, d)) findings.Add(grid);

        // The cell font.
        lines.Add("");
        lines.Add("Cells");
        lines.Add($"  Base cell font: {baseCell}");
        if (theme.CellFace is { } cellFace)
        {
            string name = Path.GetFileName(cellFace.Path);
            string described = face switch
            {
                SdlThemeCellGlyphs { PixelFace: not null } t =>
                    $"format ttf-pixel, {t.PixelFit.Describe()}, fixedPitch={t.IsFixedPitch}, standard={t.IsStandard}",
                SdlThemeCellGlyphs t =>
                    string.Create(C, $"format ttf, {t.PointSize:0.#}pt, {t.PixelFit.Describe()}, fixedPitch={t.IsFixedPitch}, standard={t.IsStandard}"),
                SdlTvfCellGlyphs b => $"format tvf, {b.PixelFit.Describe()}",
                _ => "not used",
            };
            lines.Add($"  cellFont '{name}': {described}");
            if (faceProblem != null)
            {
                lines.Add($"  cellFont fallback: {faceProblem}; the built-in cell font is drawn");
                findings.Add(new PreviewFinding("RW04", Y + "cellFont", false,
                    $"{Y}cellFont: '{name}' {faceProblem}; the preview draws the built-in cell font; fix: name a readable .tvf or TrueType file"));
            }
            SdlPixelFit? fit = face switch
            {
                SdlThemeCellGlyphs t => t.PixelFit,
                SdlTvfCellGlyphs b => b.PixelFit,
                _ => null,
            };
            if (fit is { Fallback: { } why })
                AddPixelFallback(findings, statics, y, "cellFont", name, why);
            lines.Add($"  graphicGlyphs {Name(y.GraphicGlyphs)}{Coverage(findings, y.GraphicGlyphs, face, name)}");
        }
        else lines.Add("  cellFont: none (the base cell font draws every cell)");

        // UI text.
        lines.Add("");
        lines.Add("UI text");
        if (text != null)
        {
            string regular = Path.GetFileName(text.RegularPath), semibold = Path.GetFileName(text.SemiboldPath);
            string kind = text.RegularIsPixelTrueType ? "ttf-pixel" : text.RegularPixelFit != null ? "tvf" : y.CellFont ? "cell" : y.RegularPath != null ? "ttf" : "system";
            string size = text.RegularPixelFit is { } rf ? rf.Describe() : string.Create(C, $"{text.PointSize:0.#}pt, continuous");
            lines.Add($"  uiFont '{regular}': format {kind}, {size}");
            lines.Add(string.Create(C, $"  line {text.TextLineHeight}px, baseline {text.TextBaseline}, cap top {text.TextCapTop}"));
            lines.Add($"  semibold '{semibold}': {text.SemiboldKind}; boldSynthesis {(y.BoldSynthesis == StyledBoldSynthesis.None ? "none" : "auto")}");
            foreach ((string path, string why) in text.PixelProblems)
                AddPixelFallback(findings, statics, y, path == text.RegularPath ? "uiFont" : "uiFontSemibold", Path.GetFileName(path), why);
        }
        else lines.Add("  not rasterised yet");
        if (textProblem != null)
        {
            lines.Add($"  uiFont fallback: {textProblem}");
            findings.Add(new PreviewFinding("RW04", Y + "uiFont", false,
                $"{Y}uiFont: {textProblem}; the preview uses the system UI font; fix: name a readable font file"));
        }

        if (findings.Count > 0)
        {
            lines.Add("");
            lines.Add("Renderer findings");
            foreach (PreviewFinding f in findings) lines.Add($"  {(f.IsNote ? "note" : "warning")} {f.Rule}: {f.Text}");
        }
        return new PreviewTypographyReport(g, d, lines, findings);
    }

    private static void AddGeometry(List<string> lines, PreviewGeometry g, PreviewGridDecision d)
    {
        lines.Add("Geometry");
        lines.Add(string.Create(C, $"  View: {g.Width}x{g.Height} px (host cell {g.HostCellWidth}x{g.HostCellHeight} px, density {g.Density:0.##})"));
        lines.Add(string.Create(C, $"  Preview cell: {g.CellWidth}x{g.CellHeight} px{(g.Baseline is { } b ? $", baseline {b}" : "")}{(g.SameCellAsHost ? " (the host's)" : "")}"));
        lines.Add(g.IsEmpty
            ? "  Preview grid: none (not one whole preview cell fits the view)"
            : string.Create(C, $"  Preview grid: {g.Columns}x{g.Rows} cells, margin {g.MarginX}x{g.MarginY} px right and below"));
        string state = d.State switch
        {
            PreviewGridState.Applied => $"applied ({d.Source}{(g.Grid is { } grid ? ", " + grid.Describe(g.Density) : "")})",
            PreviewGridState.Pending => "pending (the base cell until the pixel-face check answers)",
            PreviewGridState.Refused => "refused (the base cell)",
            PreviewGridState.Unavailable => "unavailable (the base cell)",
            _ => "base (the base font's cell)",
        };
        lines.Add($"  cellGrid: {state}");
        if (d.Reason != null) lines.Add($"  why: {d.Reason}");
        if (g.SurfaceProblem is { } problem) lines.Add($"  Surface: refused ({problem})");
    }

    private static PreviewFinding? GridFinding(PreviewGridDecision d) => d.State switch
    {
        PreviewGridState.Refused => new PreviewFinding("RW02", Y + "cellGrid", false,
            $"{Y}cellGrid: font is not applied: {d.Reason ?? "the font cannot own the cell"}; fix: use a .tvf or a valid TrueType pixel cellFont with its pixel grid, or set cellGrid to base"),
        PreviewGridState.Pending => new PreviewFinding("RW02", Y + "cellGrid", true,
            $"{Y}cellGrid: font is pending: {d.Reason ?? "the pixel-face check has not finished"}"),
        PreviewGridState.Unavailable => new PreviewFinding("RW02", Y + "cellGrid", true,
            $"{Y}cellGrid: font cannot be shown: {d.Reason ?? "the styled presentation is unavailable"}"),
        _ => null,
    };

    // RW05: whole factors do not fit (a .tvf has no other reason); RW01: a TrueType pixel grid was refused, for a cause no
    // static rule gives for this role.
    internal static void AddPixelFallback(List<PreviewFinding> findings, IReadOnlyList<StyledTypographyDiagnostic> statics,
        StyledTypography typography, string role, string name, string why)
    {
        if (why.StartsWith("the native ", StringComparison.Ordinal) && why.Contains("does not fit", StringComparison.Ordinal))
        {
            findings.Add(new PreviewFinding("RW05", Y + "pixelScaling", false,
                $"{Y}pixelScaling: '{name}' ({role}) cannot be scaled by whole pixels: {why}; it is fitted continuously; fix: use a smaller font or a larger cell, or pixelScaling fit"));
            return;
        }
        if (ExplainsPixels(statics, role, why, typography)) return;
        findings.Add(new PreviewFinding("RW01", Y + "pixelGridWidth", false,
            $"{Y}pixelGridWidth: the declared pixel grid is not used for '{name}' ({role}): {why}; it is scaled continuously; fix: declare the font's real native glyph cell, or use a .tvf"));
    }

    // RW03: under fontOnly, the graphics this cell font lacks (drawn as U+FFFD or blank). A note: fontOnly is valid.
    private static string Coverage(List<PreviewFinding> findings, StyledGraphicGlyphs graphics, IGpuGlyphSource? face, string name)
    {
        if (graphics != StyledGraphicGlyphs.FontOnly || face == null) return "";
        Func<char, bool>? has = face switch
        {
            SdlThemeCellGlyphs t => t.HasGraphic,
            SdlTvfCellGlyphs b => b.HasGraphic,
            _ => null,
        };
        if (has == null) return "";
        int total = CellGlyphRepertoire.LastGraphic - CellGlyphRepertoire.FirstGraphic + 1, missing = 0;
        char first = '\0';
        for (char ch = CellGlyphRepertoire.FirstGraphic; ch <= CellGlyphRepertoire.LastGraphic; ch++)
        {
            if (has(ch)) continue;
            if (missing++ == 0) first = ch;
        }
        if (missing == 0) return string.Create(C, $": all {total} box drawing, block and shade glyphs are the font's");
        findings.Add(new PreviewFinding("RW03", Y + "graphicGlyphs", true, string.Create(C,
            $"{Y}graphicGlyphs: fontOnly: '{name}' lacks {missing} of {total} box drawing, block and shade glyphs (first U+{(int)first:X4}); they are drawn as U+FFFD or left blank; fix: none needed if intended, otherwise fontPreferred")));
        return string.Create(C, $": {total - missing} of {total} graphics are the font's, {missing} missing (first U+{(int)first:X4})");
    }

    private static string Name(StyledGraphicGlyphs graphics) => graphics switch
    {
        StyledGraphicGlyphs.FontPreferred => "fontPreferred",
        StyledGraphicGlyphs.FontOnly => "fontOnly",
        _ => "builtIn",
    };
}
