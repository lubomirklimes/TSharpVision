using System.Globalization;
using System.Text.Json;

namespace TSharpVision.Drivers.SDL.Gpu.Styled;

/// <summary>
/// One schema-v1 key of <c>metrics</c>, <c>decoration</c> or <c>typography</c>; Or of
/// <c>assets.logo</c>.
/// </summary>
internal abstract class StyledPropertySpec(string section, string name)
{
    public string Section { get; } = section;
    public string Name { get; } = name;
    /// <summary><c>section.name</c>; a root key (empty section, <c>appearance</c>) is its name alone.</summary>
    public string Key { get; } = section.Length == 0 ? name : $"{section}.{name}";
}

/// <summary>A key with one value, parsed by its descriptor alone.</summary>
internal abstract class StyledScalarSpec(string section, string name) : StyledPropertySpec(section, name)
{
    /// <summary>What an invalid value is told, without the key.</summary>
    public abstract string Expected { get; }

    /// <summary>Stores the value in <paramref name="def"/>, or null and one error.</summary>
    public abstract void Parse(JsonProperty p, StyledThemeDefinition def, List<string> errors);
}

/// <summary>A number with inclusive bounds, optionally a whole one.</summary>
internal sealed class StyledNumberSpec(string section, string name, float min, float max,
    Action<StyledThemeDefinition, float?> set, Func<StyledTheme, float?> get, bool integer = false) : StyledScalarSpec(section, name)
{
    // A float bound widened to double can pass the decimal it was written as (0.6f is 0.60000002384): accept both, or
    // the documented titleSizeScale minimum 0.6 is refused.
    private readonly double _lowest = Math.Min(min, ToDecimalDouble(min));
    private readonly double _highest = Math.Max(max, ToDecimalDouble(max));

    public double Minimum { get; } = ToDecimalDouble(min);
    public double Maximum { get; } = ToDecimalDouble(max);
    public bool IsInteger { get; } = integer;

    public override string Expected { get; } =
        $"expected {(integer ? "an integer" : "a number")} from {min.ToString(CultureInfo.InvariantCulture)} to {max.ToString(CultureInfo.InvariantCulture)}";

    public bool Accepts(double value) =>
        double.IsFinite(value) && value >= _lowest && value <= _highest && (!IsInteger || value == Math.Floor(value));

    /// <summary>The value in a resolved theme; null: unset, the renderer's own formula.</summary>
    public float? Read(StyledTheme theme) => get(theme);

    public override void Parse(JsonProperty p, StyledThemeDefinition def, List<string> errors)
    {
        if (p.Value.ValueKind == JsonValueKind.Number && p.Value.TryGetDouble(out double value) && Accepts(value))
        {
            set(def, (float)value);
            return;
        }
        errors.Add($"{p.Name}: {Expected}");
        set(def, null);
    }

    /// <summary>The double nearest to the float's shortest decimal: 0.8f is 0.8, not 0.800000011920929.</summary>
    internal static double ToDecimalDouble(float value) =>
        double.Parse(value.ToString("R", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
}

/// <summary>A value from a closed, case-sensitive set of names.</summary>
internal abstract class StyledChoiceSpec(string section, string name, string[] names) : StyledScalarSpec(section, name)
{
    public IReadOnlyList<string> Names { get; } = Array.AsReadOnly(names);

    public override string Expected { get; } = $"expected one of {string.Join(", ", names)}";

    /// <summary>The name of the value in a resolved theme; null: unset.</summary>
    public abstract string? Read(StyledTheme theme);
}

internal sealed class StyledChoiceSpec<T>(string section, string name, Action<StyledThemeDefinition, T?> set,
    Func<StyledTheme, T?> get, (string Name, T Value)[] values)
    : StyledChoiceSpec(section, name, values.Select(v => v.Name).ToArray())
    where T : struct
{
    public override string? Read(StyledTheme theme)
    {
        if (get(theme) is { } value)
            foreach ((string valueName, T candidate) in values)
                if (EqualityComparer<T>.Default.Equals(candidate, value)) return valueName;
        return null;
    }

    public override void Parse(JsonProperty p, StyledThemeDefinition def, List<string> errors)
    {
        if (p.Value.ValueKind == JsonValueKind.String)
        {
            string? text = p.Value.GetString();
            foreach ((string valueName, T value) in values)
                if (valueName == text)
                {
                    set(def, value);
                    return;
                }
        }
        errors.Add($"{p.Name}: {Expected}");
        set(def, null);
    }
}

/// <summary>A font reference or ordered fallback list. The loader parses it: it needs the theme folder.</summary>
internal sealed class StyledFontSpec(string section, string name) : StyledPropertySpec(section, name);

/// <summary>A theme-relative file. The loader parses it: it needs the theme folder.</summary>
internal sealed class StyledAssetSpec(string section, string name) : StyledPropertySpec(section, name);

/// <summary>
/// The typed keys of schema v1, shared by the loader and the editing document: names, bounds, value names
/// and how each reaches the theme records. An explicit, AOT-safe table (no reflection), like
/// <see cref="StyledThemeTokens"/> for the colours; a key that is not listed here cannot be set by a theme file.
/// </summary>
internal static class StyledThemeProperties
{
    internal const string Metrics = "metrics";
    internal const string Decoration = "decoration";
    internal const string Typography = "typography";
    /// <summary>The <c>logo</c> object inside <c>assets</c>.</summary>
    internal const string Logo = "assets.logo";

    internal static readonly StyledAssetSpec LogoPath = new(Logo, "path");
    internal static readonly StyledFontSpec UiFont = new(Typography, "uiFont");
    internal static readonly StyledFontSpec UiFontSemibold = new(Typography, "uiFontSemibold");
    /// <summary>The face of cell content; independent of <see cref="UiFont"/>.</summary>
    internal static readonly StyledFontSpec CellFont = new(Typography, "cellFont");
    /// <summary>Every key that names font files.</summary>
    internal static readonly StyledFontSpec[] Fonts = [UiFont, UiFontSemibold, CellFont];

    /// <summary>
    /// The root key <c>appearance</c>, inherited descriptive metadata (light or dark) that no renderer reads.
    /// Not in <see cref="All"/>: the loader parses it with the other root keys. The editing document offers it as a
    /// choice through this descriptor.
    /// </summary>
    internal static readonly StyledChoiceSpec<bool> Appearance = new("", "appearance", (d, v) => d.IsDark = v, t => t.IsDark,
        [("light", false), ("dark", true)]);

    internal static readonly StyledPropertySpec[] All =
    [
        Metric("controlRadius", 0, StyledMetrics.MaxRadius, (d, v) => d.ControlRadius = v, m => m.ControlRadius),
        Metric("windowRadius", 0, StyledMetrics.MaxRadius, (d, v) => d.WindowRadius = v, m => m.WindowRadius),
        Metric("menuRadius", 0, StyledMetrics.MaxRadius, (d, v) => d.MenuRadius = v, m => m.MenuRadius),
        Metric("borderWidth", 0, StyledMetrics.MaxBorder, (d, v) => d.BorderWidth = v, m => m.BorderWidth),
        // A focus ring of 0 would remove the keyboard focus indicator: at least 1 px.
        Metric("focusRingWidth", 1, StyledMetrics.MaxRingWidth, (d, v) => d.FocusRingWidth = v, m => m.FocusRingWidth),
        Metric("focusRingGap", 0, StyledMetrics.MaxRingGap, (d, v) => d.FocusRingGap = v, m => m.FocusRingGap),
        Metric("shadowOffset", 0, StyledMetrics.MaxShadowOffset, (d, v) => d.ShadowOffset = v, m => m.ShadowOffset),
        Metric("verticalScrollBarThickness", StyledMetrics.MinScrollBarThickness, StyledMetrics.MaxScrollBarThickness,
            (d, v) => d.VerticalScrollBarThickness = v, m => m.VerticalScrollBarThickness),
        Metric("horizontalScrollBarThickness", StyledMetrics.MinScrollBarThickness, StyledMetrics.MaxScrollBarThickness,
            (d, v) => d.HorizontalScrollBarThickness = v, m => m.HorizontalScrollBarThickness),
        Metric("windowCloseInset", 0, StyledMetrics.MaxWindowButtonInset, (d, v) => d.WindowCloseInset = v, m => m.WindowCloseInset),
        Metric("windowZoomInset", 0, StyledMetrics.MaxWindowButtonInset, (d, v) => d.WindowZoomInset = v, m => m.WindowZoomInset),

        Style<StyledCornerStyle>("corners", (d, v) => d.Corners = v, s => s.Corners,
            ("rounded", StyledCornerStyle.Rounded), ("square", StyledCornerStyle.Square)),
        Style<StyledButtonStyle>("buttons", (d, v) => d.Buttons = v, s => s.Buttons,
            ("flat", StyledButtonStyle.Flat), ("bevel", StyledButtonStyle.Bevel), ("outline", StyledButtonStyle.Outline)),
        Style<StyledShadowStyle>("shadows", (d, v) => d.Shadows = v, s => s.Shadows,
            ("soft", StyledShadowStyle.Soft), ("hard", StyledShadowStyle.Hard), ("none", StyledShadowStyle.None)),
        Style<StyledWindowButtonStyle>("windowButtons", (d, v) => d.WindowButtons = v, s => s.WindowButtons,
            ("round", StyledWindowButtonStyle.Round), ("square", StyledWindowButtonStyle.Square),
            ("bevel", StyledWindowButtonStyle.Bevel), ("traffic", StyledWindowButtonStyle.Traffic)),
        Style<StyledCheckMarkStyle>("checkMark", (d, v) => d.CheckMark = v, s => s.CheckMark,
            ("check", StyledCheckMarkStyle.Check), ("cross", StyledCheckMarkStyle.Cross), ("fill", StyledCheckMarkStyle.Fill)),
        Style<StyledTitleAlignment>("titleAlignment", (d, v) => d.TitleAlignment = v, s => s.TitleAlignment,
            ("center", StyledTitleAlignment.Center), ("left", StyledTitleAlignment.Left)),
        // Decoration (the first value is the presentation).
        Style<StyledTitleBarStyle>("titleBar", (d, v) => d.TitleBar = v, s => s.TitleBar,
            ("panel", StyledTitleBarStyle.Panel), ("fullRow", StyledTitleBarStyle.FullRow)),
        Style<StyledTitleFill>("titleFill", (d, v) => d.TitleFill = v, s => s.TitleFill,
            ("solid", StyledTitleFill.Solid), ("lines", StyledTitleFill.Lines)),
        Style<StyledWindowFrameStyle>("windowFrame", (d, v) => d.WindowFrame = v, s => s.WindowFrame,
            ("hairline", StyledWindowFrameStyle.Hairline), ("sizing", StyledWindowFrameStyle.Sizing)),
        Style<StyledCloseIcon>("closeIcon", (d, v) => d.CloseIcon = v, s => s.CloseIcon,
            ("cross", StyledCloseIcon.Cross), ("bar", StyledCloseIcon.Bar)),
        Style<StyledZoomIcon>("zoomIcon", (d, v) => d.ZoomIcon = v, s => s.ZoomIcon,
            ("square", StyledZoomIcon.Square), ("triangle", StyledZoomIcon.Triangle), ("nested", StyledZoomIcon.Nested)),
        Style<StyledDefaultButtonStyle>("defaultButton", (d, v) => d.DefaultButton = v, s => s.DefaultButton,
            ("accent", StyledDefaultButtonStyle.Accent), ("border", StyledDefaultButtonStyle.Border)),
        Style<StyledFieldStyle>("fields", (d, v) => d.Fields = v, s => s.Fields,
            ("flat", StyledFieldStyle.Flat), ("sunken", StyledFieldStyle.Sunken)),
        Style<StyledCheckBoxStyle>("checkBoxes", (d, v) => d.CheckBoxes = v, s => s.CheckBoxes,
            ("accent", StyledCheckBoxStyle.Accent), ("plain", StyledCheckBoxStyle.Plain)),
        Style<StyledScrollBarStyle>("scrollBars", (d, v) => d.ScrollBars = v, s => s.ScrollBars,
            ("rounded", StyledScrollBarStyle.Rounded), ("boxed", StyledScrollBarStyle.Boxed)),
        Style<StyledArrowStyle>("arrows", (d, v) => d.Arrows = v, s => s.Arrows,
            ("chevron", StyledArrowStyle.Chevron), ("triangle", StyledArrowStyle.Triangle)),
        Style<StyledFocusStyle>("focus", (d, v) => d.Focus = v, s => s.Focus,
            ("ring", StyledFocusStyle.Ring), ("dotted", StyledFocusStyle.Dotted)),
        Style<StyledBarHighlightStyle>("barHighlight", (d, v) => d.BarHighlight = v, s => s.BarHighlight,
            ("pill", StyledBarHighlightStyle.Pill), ("inverse", StyledBarHighlightStyle.Inverse)),
        Style<StyledDesktopPattern>("desktopPattern", (d, v) => d.DesktopPattern = v, s => s.DesktopPattern,
            ("none", StyledDesktopPattern.None), ("checker", StyledDesktopPattern.Checker)),
        // Scroll bars and window chrome.
        Style<StyledWindowButtonPlacement>("windowButtonPlacement", (d, v) => d.WindowButtonPlacement = v, s => s.WindowButtonPlacement,
            ("center", StyledWindowButtonPlacement.Center), ("edge", StyledWindowButtonPlacement.Edge),
            ("frame", StyledWindowButtonPlacement.Frame), ("left", StyledWindowButtonPlacement.Left)),
        Style<StyledListFrameStyle>("listFrame", (d, v) => d.ListFrame = v, s => s.ListFrame,
            ("outset", StyledListFrameStyle.Outset), ("inset", StyledListFrameStyle.Inset)),
        // Hotkeys and menus.
        Style<StyledHotkeyEmphasis>("hotkeyEmphasis", (d, v) => d.HotkeyEmphasis = v, s => s.HotkeyEmphasis,
            ("color", StyledHotkeyEmphasis.Color), ("underline", StyledHotkeyEmphasis.Underline),
            ("colorAndUnderline", StyledHotkeyEmphasis.ColorAndUnderline)),
        Style<StyledMenuAttachment>("menuAttachment", (d, v) => d.MenuAttachment = v, s => s.MenuAttachment,
            ("floating", StyledMenuAttachment.Floating), ("attached", StyledMenuAttachment.Attached),
            ("overlappingBorder", StyledMenuAttachment.OverlappingBorder)),

        UiFont,
        UiFontSemibold,
        CellFont,
        TypeNumber("sizeScale", StyledTypography.MinScale, StyledTypography.MaxScale,
            (y, v) => y with { SizeScale = v }, y => y.SizeScale),
        TypeChoice<StyledTextRendering>("rendering", (y, v) => y with { Rendering = v }, y => y.Rendering,
            ("smooth", StyledTextRendering.Smooth), ("crisp", StyledTextRendering.Crisp)),
        TypeNumber("titleSizeScale", StyledTypography.MinTitleScale, StyledTypography.MaxTitleScale,
            (y, v) => y with { TitleSizeScale = v }, y => y.TitleSizeScale),
        TypeChoice<StyledTitleWeight>("titleWeight", (y, v) => y with { TitleWeight = v }, y => y.TitleWeight,
            ("regular", StyledTitleWeight.Regular), ("semibold", StyledTitleWeight.Semibold),
            ("activeSemibold", StyledTitleWeight.ActiveSemibold)),
        TypeChoice<StyledTitleCentering>("titleCentering", (y, v) => y with { TitleCentering = v }, y => y.TitleCentering,
            ("line", StyledTitleCentering.Line), ("ink", StyledTitleCentering.Ink)),
        TypeNumber("titleOffset", -StyledTypography.MaxTitleOffset, StyledTypography.MaxTitleOffset,
            (y, v) => y with { TitleOffset = v }, y => y.TitleOffset),
        // Cell content with the theme's cell font only (box drawing, blocks, shades).
        TypeChoice<StyledGraphicGlyphs>("graphicGlyphs", (y, v) => y with { GraphicGlyphs = v }, y => y.GraphicGlyphs,
            ("builtIn", StyledGraphicGlyphs.BuiltIn), ("fontPreferred", StyledGraphicGlyphs.FontPreferred),
            ("fontOnly", StyledGraphicGlyphs.FontOnly)),
        // Pixel fonts: scaling, the native grid of TrueType pixel faces, and the weight of faces without a semibold file.
        TypeChoice<StyledPixelScaling>("pixelScaling", (y, v) => y with { PixelScaling = v }, y => y.PixelScaling,
            ("fit", StyledPixelScaling.Fit), ("uniform", StyledPixelScaling.Uniform), ("independent", StyledPixelScaling.Independent)),
        TypeNumber("pixelGridWidth", 1, StyledTypography.MaxPixelGrid,
            (y, v) => y with { PixelGridWidth = v }, y => y.PixelGridWidth, integer: true),
        TypeNumber("pixelGridHeight", 1, StyledTypography.MaxPixelGrid,
            (y, v) => y with { PixelGridHeight = v }, y => y.PixelGridHeight, integer: true),
        TypeChoice<StyledBoldSynthesis>("boldSynthesis", (y, v) => y with { BoldSynthesis = v }, y => y.BoldSynthesis,
            ("auto", StyledBoldSynthesis.Auto), ("none", StyledBoldSynthesis.None)),
        TypeChoice<StyledCellGrid>("cellGrid", (y, v) => y with { CellGrid = v }, y => y.CellGrid,
            ("base", StyledCellGrid.Base), ("font", StyledCellGrid.Font)),

        // Logo. A logo object replaces the base's as a whole: an option it leaves out is the default of
        // StyledLogo, never the base's.
        LogoPath,
        new StyledChoiceSpec<StyledLogoPlacement>(Logo, "placement", (d, v) => d.LogoPlacement = v, t => t.Logo?.Placement,
        [
            ("bottom-right", StyledLogoPlacement.BottomRight), ("bottom-left", StyledLogoPlacement.BottomLeft),
            ("top-right", StyledLogoPlacement.TopRight), ("top-left", StyledLogoPlacement.TopLeft),
            ("center", StyledLogoPlacement.Center),
        ]),
        new StyledNumberSpec(Logo, "maxWidthCells", 1, StyledLogo.MostWidthCells,
            (d, v) => d.LogoMaxWidthCells = (int?)v, t => t.Logo?.MaxWidthCells, integer: true),
        new StyledNumberSpec(Logo, "maxHeightCells", 1, StyledLogo.MostHeightCells,
            (d, v) => d.LogoMaxHeightCells = (int?)v, t => t.Logo?.MaxHeightCells, integer: true),
        new StyledNumberSpec(Logo, "opacity", StyledLogo.LeastOpacity, 1,
            (d, v) => d.LogoOpacity = v, t => t.Logo?.Opacity),
    ];

    private static readonly Dictionary<(string Section, string Name), StyledPropertySpec> s_byName =
        All.ToDictionary(p => (p.Section, p.Name));

    /// <summary>The key <paramref name="name"/> of <paramref name="section"/> (exact, case-sensitive camelCase).</summary>
    internal static bool TryGet<TSpec>(string section, string name, out TSpec spec) where TSpec : StyledPropertySpec
    {
        if (s_byName.GetValueOrDefault((section, name)) is TSpec found)
        {
            spec = found;
            return true;
        }
        spec = null!;
        return false;
    }

    private static StyledNumberSpec Metric(string name, float min, float max,
        Action<StyledThemeDefinition, float?> set, Func<StyledMetrics, float?> get) =>
        new(Metrics, name, min, max, set, t => get(t.Metrics));

    private static StyledChoiceSpec<T> Style<T>(string name, Action<StyledThemeDefinition, T?> set,
        Func<StyledDecoration, T?> get, params (string Name, T Value)[] values) where T : struct =>
        new(Decoration, name, set, t => get(t.Decoration), values);

    // The typography override is an immutable record; the loader creates it before the first key is parsed.
    private static StyledNumberSpec TypeNumber(string name, float min, float max,
        Func<StyledTypographyOverride, float?, StyledTypographyOverride> with, Func<StyledTypography, float?> get,
        bool integer = false) =>
        new(Typography, name, min, max, (d, v) => d.Typography = with(d.Typography!, v), t => get(t.Typography), integer);

    private static StyledChoiceSpec<T> TypeChoice<T>(string name, Func<StyledTypographyOverride, T?, StyledTypographyOverride> with,
        Func<StyledTypography, T?> get, params (string Name, T Value)[] values) where T : struct =>
        new(Typography, name, (d, v) => d.Typography = with(d.Typography!, v), t => get(t.Typography), values);
}
