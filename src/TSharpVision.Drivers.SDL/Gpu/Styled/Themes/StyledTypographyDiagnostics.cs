using TSharpVision.Tvf;

namespace TSharpVision.Drivers.SDL.Gpu.Styled;

/// <summary>
/// How a typography finding is reported. There is no public severity model: the catalog keeps
/// <see cref="Warning"/> findings in <see cref="StyledThemeEntry.Warnings"/> and <see cref="Note"/> findings in
/// <see cref="StyledThemeEntry.Notes"/>; the editing document lists notes among its warnings with the
/// <see cref="StyledTypographyDiagnostics.NotePrefix"/> prefix, which the designer shows as notes. Invalid configurations
/// are loader errors and never reach these rules.
/// </summary>
internal enum StyledDiagnosticSeverity : byte
{
    /// <summary>Intentional or expected behaviour that is worth knowing (nothing to fix).</summary>
    Note,

    /// <summary>A supported configuration that cannot behave as the theme asks.</summary>
    Warning,
}

/// <summary>
/// One static finding over a <b>resolved</b> typography: the rule, the property it is reported on, that property's
/// effective value and the theme that declares it, why, and what the theme can do about it.
/// </summary>
internal sealed record StyledTypographyDiagnostic(string Rule, StyledDiagnosticSeverity Severity, string Property,
    string Value, string? DeclaredBy, string Reason, string Fix, bool Inherited = false)
{
    /// <summary>The font keys (<c>uiFont</c>, <c>uiFontSemibold</c>, <c>cellFont</c>) whose continuous scaling it explains (TW02-TW04).</summary>
    public IReadOnlyList<string> Roles { get; init; } = [];

    /// <summary>
    /// One line that starts with the property's key (editors link it to the row): <c>typography.pixelGridWidth: 16
    /// (from 'parent') has no effect ...; fix ...</c>. The declaring theme is named only when it is an ancestor.
    /// </summary>
    public string Message => $"{Property}: {Value}{(Inherited && DeclaredBy is { } d ? $" (from '{d}')" : "")} {Reason}; {Fix}";
}

/// <summary>
/// Document-level typography rules, W1-W3, W5-W7 (static part) and W9-W11, plus the fontOnly note (TW10).
/// They read only the resolved typography, the kind of each font (from its extension) and
/// which theme of the chain declares a value: no font is opened and nothing is rendered, so they are equally true in the
/// runtime catalog and the designer. What only the renderer knows (whether a TrueType font is a valid pixel face of its
/// grid, glyph coverage under <c>fontOnly</c>, why a face fell back at run time) is not decided here.
/// <para>
/// Each rule fires only on a non-default effective value, so ordinary themes are silent. Rules whose only consequence is
/// "no effect" are notes when the value is inherited (a child cannot clear an inherited value in schema v1, so there is
/// nothing to fix there); rules that report a fallback stay warnings and name a correction the format can express.
/// Overlapping rules are reported once, by the root cause.
/// </para>
/// </summary>
internal static class StyledTypographyDiagnostics
{
    /// <summary>The prefix of a note among the editing document's warnings.</summary>
    internal const string NotePrefix = "note: ";

    private const string Y = StyledThemeProperties.Typography + ".";

    // What a font role is, from its resolved path and extension alone.
    private enum Kind : byte { None, SystemUi, Cell, Tvf, TrueType }

    /// <summary>
    /// The findings for <paramref name="theme"/>. <paramref name="declaredBy"/> names the theme that declares a
    /// typography key (<c>uiFont</c>, <c>pixelGridWidth</c>, ...) in the chain, or null when none does;
    /// <paramref name="ownId"/> is the theme being checked, whose own values a correction may change.
    /// </summary>
    public static IReadOnlyList<StyledTypographyDiagnostic> Check(StyledTheme theme, string ownId, Func<string, string?> declaredBy)
    {
        var found = new List<StyledTypographyDiagnostic>();
        StyledTypography y = theme.Typography;

        Kind regular = y.CellFont ? Kind.Cell : y.RegularPath == null ? Kind.SystemUi : KindOf(y.RegularPath);
        bool ownSemibold = !y.CellFont && y.SemiboldPath != null && y.RegularPath != null
            && !string.Equals(y.SemiboldPath, y.RegularPath, StringComparison.OrdinalIgnoreCase);
        Kind semibold = ownSemibold ? KindOf(y.SemiboldPath!) : regular;
        Kind cell = theme.CellFace is { } face ? KindOf(face.Path) : Kind.None;

        // The roles a declared pixel grid applies to: the theme's own TrueType faces (bundled or system:).
        var trueType = new List<string>();
        if (regular == Kind.TrueType) trueType.Add("uiFont");
        if (ownSemibold && semibold == Kind.TrueType) trueType.Add("uiFontSemibold");
        if (cell == Kind.TrueType) trueType.Add("cellFont");
        bool anyTvf = regular == Kind.Tvf || semibold == Kind.Tvf || cell == Kind.Tvf;
        string roles = string.Join(", ", trueType);

        int? gw = y.PixelGridWidth, gh = y.PixelGridHeight;
        bool anyGrid = gw != null || gh != null, wholeGrid = gw != null && gh != null;
        bool pixel = y.PixelScaling != StyledPixelScaling.Fit;
        bool fontGrid = y.CellGrid == StyledCellGrid.Font;
        // A TrueType cell face under cellGrid font owns the cell only as a pixel face: say so with the root cause.
        string cellConsequence = fontGrid && cell == Kind.TrueType ? "; cellGrid font keeps the base cell" : "";

        if (anyGrid && !wholeGrid)
        {
            string set = gw != null ? "pixelGridWidth" : "pixelGridHeight", missing = gw != null ? "pixelGridHeight" : "pixelGridWidth";
            Add("TW02", StyledDiagnosticSeverity.Warning, set,
                $"is declared without {missing}: an incomplete pixel grid is not used{(trueType.Count > 0 ? $", so {roles} keep{(trueType.Count == 1 ? "s" : "")} continuous scaling" : "")}{cellConsequence}",
                $"fix: set {missing} too (both sides of the font's native glyph cell)", roles: trueType);
        }
        else if (wholeGrid && trueType.Count == 0)
        {
            // A warning when this theme states either side (it can remove it), a note when both are inherited.
            bool ownSide = Own("pixelGridWidth") || Own("pixelGridHeight");
            Add("TW01", ownSide ? StyledDiagnosticSeverity.Warning : StyledDiagnosticSeverity.Note, "pixelGridWidth",
                "has no effect: no TrueType font of this theme can use a pixel grid (a .tvf carries its own grid; the system UI font, uiFont cell and the built-in cell font never use one)",
                Own("pixelGridWidth") && Own("pixelGridHeight")
                    ? "fix: remove pixelGridWidth and pixelGridHeight, or name a TrueType pixel font in uiFont or cellFont"
                    : ownSide
                        ? $"fix: remove this theme's {(Own("pixelGridWidth") ? "pixelGridWidth" : "pixelGridHeight")} (the other side is inherited from '{declaredBy(Own("pixelGridWidth") ? "pixelGridHeight" : "pixelGridWidth")}'), or name a TrueType pixel font in uiFont or cellFont"
                        : InheritedFix("pixelGridWidth"), $"{gw}x{gh}");
        }
        else if (wholeGrid && !pixel)
        {
            Add("TW04", StyledDiagnosticSeverity.Warning, "pixelGridWidth",
                $"is used only with pixelScaling uniform or independent: under fit {roles} scale{(trueType.Count == 1 ? "s" : "")} continuously{cellConsequence}",
                "fix: set pixelScaling to uniform or independent, or remove the pixel grid", $"{gw}x{gh}", trueType);
        }
        else if (!anyGrid && pixel && trueType.Count > 0)
        {
            Add("TW03", anyTvf ? StyledDiagnosticSeverity.Note : StyledDiagnosticSeverity.Warning, "pixelScaling",
                $"{(anyTvf ? "applies to the .tvf faces, but" : "has no effect:")} {roles} {(trueType.Count == 1 ? "is a TrueType font" : "are TrueType fonts")} without a declared pixel grid and keep{(trueType.Count == 1 ? "s" : "")} continuous scaling{cellConsequence}",
                "fix: declare pixelGridWidth and pixelGridHeight (the native glyph cell of a TrueType pixel font), or use a .tvf", roles: trueType);
        }

        if (fontGrid && cell == Kind.None)
        {
            Add("TW05", StyledDiagnosticSeverity.Warning, "cellGrid",
                "asks the cell font to own the cell, but no cellFont is in effect: the base cell is kept",
                "fix: set cellFont to a .tvf or a TrueType pixel font, or set cellGrid to base");
        }
        else if (fontGrid && cell == Kind.TrueType && !pixel && !anyGrid)
        {
            Add("TW06", StyledDiagnosticSeverity.Warning, "cellGrid",
                "cannot take effect: a TrueType cellFont owns the cell only as a pixel face (pixelScaling uniform or independent with pixelGridWidth and pixelGridHeight); the base cell is kept",
                "fix: set pixelScaling and the pixel grid, use a .tvf cellFont, or set cellGrid to base");
        }

        if (y.GraphicGlyphs != StyledGraphicGlyphs.BuiltIn && cell == Kind.None)
        {
            Add("TW07", NoEffect("graphicGlyphs"), "graphicGlyphs",
                "has no effect: it chooses the graphics of the theme's cellFont, and no cellFont is in effect (the built-in graphics are drawn)",
                Own("graphicGlyphs") ? "fix: set a cellFont, or remove graphicGlyphs" : InheritedFix("graphicGlyphs"));
        }
        else if (y.GraphicGlyphs == StyledGraphicGlyphs.FontOnly && cell == Kind.TrueType)
        {
            // R1E1-M1 / OD-R2-6: fontOnly never substitutes. Whether this outline face supplies graphics is known only
            // when it is opened, so this is a note on the combination, not a verdict on the font.
            Add("TW10", StyledDiagnosticSeverity.Note, "graphicGlyphs",
                "takes box drawing, blocks and shades only from the TrueType cellFont: a graphic it lacks is drawn as its U+FFFD or left blank, and a proportional or non-standard outline face supplies none",
                "fix: none needed if the font is a standard fixed-pitch face with these glyphs; otherwise use fontPreferred or a .tvf cellFont");
        }

        if (y.BoldSynthesis == StyledBoldSynthesis.None)
        {
            bool bitmapOnly = regular == Kind.Tvf && semibold == Kind.Tvf;
            if (bitmapOnly)
            {
                Add("TW09", StyledDiagnosticSeverity.Note, "boldSynthesis",
                    "has no effect: the UI faces are .tvf bitmaps, which are never emboldened",
                    Own("boldSynthesis") ? "fix: none needed; it can be removed" : InheritedFix("boldSynthesis"));
            }
            else if (!ownSemibold && regular is Kind.TrueType or Kind.Cell)
            {
                bool titles = y.TitleWeight is null or StyledTitleWeight.Semibold or StyledTitleWeight.ActiveSemibold;
                bool ownFont = Own("uiFont");
                Add("TW08", StyledDiagnosticSeverity.Note, "boldSynthesis",
                    $"turns synthetic bold off and the theme names no other semibold file: semibold UI text{(titles ? " and semibold titles" : "")} use the regular face",
                    regular == Kind.Cell
                        ? "fix: none needed if intended; uiFont cell has no semibold file (set boldSynthesis auto for synthetic bold)"
                        : ownFont
                            ? "fix: none needed if intended; otherwise name a semibold file in uiFontSemibold, or set boldSynthesis auto"
                            : "fix: none needed if intended; otherwise restate uiFont in this theme and add uiFontSemibold (uiFontSemibold needs uiFont in the same file), or set boldSynthesis auto");
            }
        }
        return found;

        void Add(string rule, StyledDiagnosticSeverity severity, string name, string reason, string fix, string? value = null, IReadOnlyList<string>? roles = null) =>
            found.Add(new StyledTypographyDiagnostic(rule, severity, Y + name, value ?? ValueOf(theme, name), declaredBy(name), reason, fix,
                Inherited: declaredBy(name) is { } by && by != ownId) { Roles = roles ?? [] });

        bool Own(string name) => declaredBy(name) == ownId;

        StyledDiagnosticSeverity NoEffect(string name) => Own(name) ? StyledDiagnosticSeverity.Warning : StyledDiagnosticSeverity.Note;

        string InheritedFix(string name) =>
            $"it is inherited from '{declaredBy(name)}' and schema v1 cannot clear an inherited value in a child theme; it is harmless here";
    }

    /// <summary>The theme of <paramref name="chain"/> (the theme first, then its ancestors) that declares <paramref name="name"/>.</summary>
    internal static string? DeclaredBy(IEnumerable<StyledThemeDefinition> chain, string name) =>
        chain.FirstOrDefault(d => d.Typography?.Declares(name) == true)?.Id;

    /// <summary>The text of a finding as the catalog and the document list it.</summary>
    internal static string Text(StyledTypographyDiagnostic d) =>
        d.Severity == StyledDiagnosticSeverity.Note ? NotePrefix + d.Message : d.Message;

    private static Kind KindOf(string path) => TvfFormat.IsTvfPath(path) ? Kind.Tvf : Kind.TrueType;

    private static string ValueOf(StyledTheme theme, string name)
    {
        if (StyledThemeProperties.TryGet(StyledThemeProperties.Typography, name, out StyledChoiceSpec choice))
            return choice.Read(theme) ?? "unset";
        if (StyledThemeProperties.TryGet(StyledThemeProperties.Typography, name, out StyledNumberSpec number))
            return number.Read(theme) is float v ? v.ToString(System.Globalization.CultureInfo.InvariantCulture) : "unset";
        return "set";
    }
}
