namespace TSharpVision.Drivers.SDL.Gpu.Styled;

// Data-driven theme engine: the non-colour parts of a theme. Every value is plain data (numbers, enumerations,
// already-decoded pixels, validated file paths); a theme never carries code, shaders or expressions. The defaults are
// exactly the modern presentation, so the built-in modern themes render unchanged.

/// <summary>Corner geometry of panels, menus and controls.</summary>
internal enum StyledCornerStyle : byte
{
    /// <summary>Rounded corners with the metric radii (modern).</summary>
    Rounded = 0,
    /// <summary>Square corners everywhere (radii are ignored): pixel/bevel families.</summary>
    Square = 1,
}

/// <summary>How a push button face is drawn.</summary>
internal enum StyledButtonStyle : byte
{
    /// <summary>A flat filled face with a hairline border and a soft lift shadow (modern).</summary>
    Flat = 0,
    /// <summary>A raised 3D face: light top/left and dark bottom/right edges, inverted when pressed; no soft shadow.</summary>
    Bevel = 1,
    /// <summary>A plain face with a border and no shadow; pressed is drawn inverted (accent fill, on-accent text).</summary>
    Outline = 2,
}

// ── Generic decoration families. Each is a closed set; the first value is the presentation. ──────────

/// <summary>Where a window's title band is painted inside its one title row.</summary>
internal enum StyledTitleBarStyle : byte
{
    /// <summary>The panel starts 0.2 row below the row's top; a hairline separates the band from the content.</summary>
    Panel = 0,
    /// <summary>The panel starts at the top of the title row: the band fills the row inside the frame's edge.</summary>
    FullRow = 1,
}

/// <summary>How the active title band is filled.</summary>
internal enum StyledTitleFill : byte
{
    Solid = 0,
    /// <summary>Horizontal lines in <c>titleSeparator</c> over <c>titleActive</c>; the caption sits on a plate of <c>titleActive</c>.</summary>
    Lines = 1,
}

/// <summary>The window frame's edge profile.</summary>
internal enum StyledWindowFrameStyle : byte
{
    /// <summary>One border line (<c>borderWidth</c>).</summary>
    Hairline = 0,
    /// <summary>A sizing frame: outer and inner <c>panelBorder</c> lines with a <c>panel</c> band between them.</summary>
    Sizing = 1,
}

/// <summary>Icon of the window close button.</summary>
internal enum StyledCloseIcon : byte
{
    Cross = 0,
    /// <summary>A short horizontal bar (a control-menu box).</summary>
    Bar = 1,
}

/// <summary>Icon of the window zoom button.</summary>
internal enum StyledZoomIcon : byte
{
    /// <summary>An outlined square.</summary>
    Square = 0,
    /// <summary>An upward filled triangle (maximise).</summary>
    Triangle = 1,
    /// <summary>A small outlined box in the corner of a larger one (a "fuller").</summary>
    Nested = 2,
}

/// <summary>How the default push button is marked.</summary>
internal enum StyledDefaultButtonStyle : byte
{
    /// <summary>Accent face, on-accent caption (modern).</summary>
    Accent = 0,
    /// <summary>A normal face with an extra outline in <c>panelBorder</c>.</summary>
    Border = 1,
}

/// <summary>Edge profile of input fields and lists.</summary>
internal enum StyledFieldStyle : byte
{
    Flat = 0,
    /// <summary>A sunken 3D edge: <c>bevelDark</c> top/left, <c>bevelLight</c> bottom/right.</summary>
    Sunken = 1,
}

/// <summary>How a checked check box is filled.</summary>
internal enum StyledCheckBoxStyle : byte
{
    /// <summary>The box takes the accent colour and the mark the on-accent colour (modern).</summary>
    Accent = 0,
    /// <summary>The box keeps its <c>checkBox</c> colour and the mark is drawn in <c>text</c>.</summary>
    Plain = 1,
}

/// <summary>Scroll bar construction.</summary>
internal enum StyledScrollBarStyle : byte
{
    /// <summary>A thin rounded track and thumb with bare chevrons (modern).</summary>
    Rounded = 0,
    /// <summary>A full-cell track; arrow cells and the thumb are boxes drawn in the theme's button style.</summary>
    Boxed = 1,
}

/// <summary>Arrow glyphs of scroll bars, input scroll arrows and submenu markers.</summary>
internal enum StyledArrowStyle : byte
{
    Chevron = 0,
    /// <summary>A filled triangle stepped on device pixels.</summary>
    Triangle = 1,
}

/// <summary>The keyboard focus indicator of buttons and check items.</summary>
internal enum StyledFocusStyle : byte
{
    /// <summary>A stroked ring around the control (<c>focusRingWidth</c>, <c>focusRingGap</c>).</summary>
    Ring = 0,
    /// <summary>A one-device-pixel dotted rectangle in <c>focusRing</c>, inside a button face or around a check item's text.</summary>
    Dotted = 1,
}

/// <summary>How the menu bar shows its current (open) title.</summary>
internal enum StyledBarHighlightStyle : byte
{
    /// <summary>A <c>barOpen</c> pill with the normal bar text (modern).</summary>
    Pill = 0,
    /// <summary>The title's cells in <c>accent</c> with <c>onAccent</c> text.</summary>
    Inverse = 1,
}

/// <summary>Where a window's close / zoom box sits inside its own hit cells (TFrame's zones).</summary>
internal enum StyledWindowButtonPlacement : byte
{
    /// <summary>Centred in the part's cells (the original geometry).</summary>
    Center = 0,
    /// <summary>Flush with the frame side of the part's cells: close at their left edge, zoom at their right edge.</summary>
    Edge = 1,
    /// <summary>
    /// At the window frame: the close box's left edge <c>windowCloseInset</c> inside the frame's inner line,
    /// the zoom box's right edge <c>windowZoomInset</c> inside it. The box may leave TFrame's hit cells; the styled
    /// pointer router delivers presses on the drawn box to the gadget's logical zone (and presses on the zone cells the
    /// box left to the title), so the whole drawn box acts and nothing else does.
    /// </summary>
    Frame = 2,
    /// <summary>
    /// Every gadget at the left of the title band in three fixed slots, close, minimize, zoom (a slot stays
    /// empty when its action is absent, never an inert button), <c>windowCloseInset</c> from the frame's inner line.
    /// Routed like <see cref="Frame"/>: a press on a drawn gadget reaches its TFrame zone, a press on a zone cell no
    /// gadget covers acts as title. Made for <see cref="StyledWindowButtonStyle.Traffic"/>.
    /// </summary>
    Left = 3,
}

/// <summary>Where a list box draws its frame.</summary>
internal enum StyledListFrameStyle : byte
{
    /// <summary>
    /// The original geometry: the box 2 dip outside the list's cells. The painter clip (the list's own cells)
    /// cuts its top and bottom edges, so only the side lines show. Kept so legacy data reproduces legacy pixels.
    /// </summary>
    Outset = 0,
    /// <summary>The box inside the list's own cells: four continuous edges; row highlights stay inside the border.</summary>
    Inset = 1,
}

/// <summary>
/// How the hotkey run of a label, button, check item, menu item or status item is emphasised (one policy for
/// every themed text run; window captions carry no hotkey). The emphasis colour is the state's token: <c>barHotkey</c>
/// on the menu bar and status line, <c>hotkey</c> on panel, menu and button surfaces, <c>hotkeyOnAccent</c> on an accent
/// surface; a disabled run uses <c>textDisabled</c>.
/// </summary>
internal enum StyledHotkeyEmphasis : byte
{
    /// <summary>The hotkey run in its emphasis colour (Borland Turbo Vision's convention). Every built-in theme.</summary>
    Color = 0,
    /// <summary>The hotkey run underlined in the run's own text colour (the original menus, buttons and labels).</summary>
    Underline = 1,
    /// <summary>The emphasis colour and an underline in that colour.</summary>
    ColorAndUnderline = 2,
}

/// <summary>
/// How a menu box opened from the menu bar (and its submenus) sits against what opened it. Presentation only:
/// the box's cells, its hit region and Turbo Vision's menu geometry never change.
/// </summary>
internal enum StyledMenuAttachment : byte
{
    /// <summary>A detached popup: the panel is inset inside the box's cells, leaving a gap below the bar (modern, macOS).</summary>
    Floating = 0,
    /// <summary>The panel covers exactly the box's cells: it touches the bar, no seam; its own top border lies under the bar's edge.</summary>
    Attached = 1,
    /// <summary>
    /// As <see cref="Attached"/>, and a box directly below a menu bar shares the bar's bottom line as its top border (one
    /// line, no seam, nothing drawn outside the box's cells). Boxes that are not under a bar are <see cref="Attached"/>.
    /// </summary>
    OverlappingBorder = 2,
}

/// <summary>A deterministic pattern over the desktop background.</summary>
internal enum StyledDesktopPattern : byte
{
    None = 0,
    /// <summary>A one-dot checker of <c>desktopPattern</c> over <c>desktop</c>, dot size scaled with the density.</summary>
    Checker = 1,
}

/// <summary>Weight of title captions when a theme sets title typography.</summary>
internal enum StyledTitleWeight : byte
{
    Regular = 0,
    Semibold = 1,
    /// <summary>
    /// The weights (active semibold, inactive regular) from the UI faces at the UI size, so active and
    /// inactive titles also differ by weight; no separate title face is opened (<c>titleSizeScale</c> does not apply).
    /// </summary>
    ActiveSemibold = 2,
}

/// <summary>Vertical placement of a title caption.</summary>
internal enum StyledTitleCentering : byte
{
    /// <summary>The text line box is centred in the band.</summary>
    Line = 0,
    /// <summary>The cap height (measured from the face's "H") is centred in the band: stable across fonts and densities.</summary>
    Ink = 1,
}

/// <summary>How UI text coverage is rasterised.</summary>
internal enum StyledTextRendering : byte
{
    /// <summary>Anti-aliased, light hinting (modern).</summary>
    Smooth = 0,
    /// <summary>Monochrome hinting and one-bit coverage: bitmap-like, crisp edges.</summary>
    Crisp = 1,
}

/// <summary>
/// Where cell graphics (box drawing, block elements and shades, U+2500-259F) come from when a theme sets a cell
/// font (<c>typography.cellFont</c>). Without one the built-in cell font draws them, whatever this says. UI text and
/// the styled GPU primitives (frames, shadows, window chrome) never depend on it.
/// </summary>
internal enum StyledGraphicGlyphs : byte
{
    /// <summary>The built-in glyphs, which join at cell edges (the default, as before).</summary>
    BuiltIn = 0,
    /// <summary>The cell font's own glyph where it has a suitable one, stretched to the whole cell; else built-in.</summary>
    FontPreferred = 1,
    /// <summary>The cell font's glyphs only. A graphic the font lacks is its replacement glyph, else blank.</summary>
    FontOnly = 2,
}

/// <summary>
/// How a pixel font (a <c>.tvf</c>, or a TrueType face with a declared <c>pixelGrid</c>) is scaled into the cell and
/// into UI text. Conventional outline faces always scale continuously, whatever this says.
/// </summary>
internal enum StyledPixelScaling : byte
{
    /// <summary>
    /// As before (the default): a TVF takes whole steps where they cover most of the cell, else it is stretched to it;
    /// a TrueType face is sized continuously to the built-in cap height.
    /// </summary>
    Fit = 0,
    /// <summary>One whole factor for both axes, the largest at which the native glyph box fits: square source pixels stay square.</summary>
    Uniform = 1,
    /// <summary>The largest whole factor on each axis separately: source pixels may become rectangles, each of the same whole size.</summary>
    Independent = 2,
}

/// <summary>Whether a semibold weight without a face of its own is made by emboldening the regular face.</summary>
internal enum StyledBoldSynthesis : byte
{
    /// <summary>As before (the default): a TrueType face without a semibold file is emboldened by SDL_ttf.</summary>
    Auto = 0,
    /// <summary>Never: semibold text uses a configured semibold file that differs from the regular one, else the regular face.</summary>
    None = 1,
}

/// <summary>
/// Which font sets the size of the terminal cell, and so the columns and rows, in the styled presentation of the SDL GPU
/// driver.
/// </summary>
internal enum StyledCellGrid : byte
{
    /// <summary>The base font, as before (the default): the theme's cell font is fitted into the base cell.</summary>
    Base = 0,
    /// <summary>
    /// The theme's cell font: a <c>.tvf</c>, or a TrueType pixel face (<c>pixelScaling</c> uniform or independent with
    /// <c>pixelGridWidth</c> and <c>pixelGridHeight</c>), at whole factors nearest to the base cell. Anything else, the
    /// classic presentation and the CPU-compositing fallback keep the base cell, and diagnostics say why.
    /// </summary>
    Font = 1,
}

/// <summary>How window, dialog and menu shadows are drawn.</summary>
internal enum StyledShadowStyle : byte
{
    /// <summary>A blurred drop shadow (modern).</summary>
    Soft = 0,
    /// <summary>A solid offset shadow with a hard edge.</summary>
    Hard = 1,
    /// <summary>No styled shadow (<c>Keep</c> cells under a classic shadow show their window's own colours; only an unbuffered view keeps core's shadow attribute).</summary>
    None = 2,
}

/// <summary>How the window close / zoom buttons are drawn.</summary>
internal enum StyledWindowButtonStyle : byte
{
    /// <summary>Bare icons with a circular hover disc (modern).</summary>
    Round = 0,
    /// <summary>Icons inside a bordered square box, the box filled on hover.</summary>
    Square = 1,
    /// <summary>Icons on a raised 3D box (<c>button</c> face, <c>bevelLight</c>/<c>bevelDark</c> edges).</summary>
    Bevel = 2,
    /// <summary>
    /// MacOS-inspired traffic lights: filled circles in <c>trafficClose</c> / <c>trafficMinimize</c> /
    /// <c>trafficZoom</c> with a <c>trafficBorder</c> ring; their marks (×, −, +) in <c>trafficIcon</c> appear while the
    /// pointer is over any gadget of the frame.
    /// </summary>
    Traffic = 3,
}

/// <summary>The mark of a checked check box.</summary>
internal enum StyledCheckMarkStyle : byte
{
    Check = 0,
    Cross = 1,
    /// <summary>A filled inner square (radio buttons: the usual dot).</summary>
    Fill = 2,
}

/// <summary>Horizontal placement of a window title between the window buttons.</summary>
internal enum StyledTitleAlignment : byte
{
    Center = 0,
    Left = 1,
}

/// <summary>Where the desktop logo sits inside the desktop background.</summary>
internal enum StyledLogoPlacement : byte
{
    BottomRight = 0,
    BottomLeft = 1,
    TopRight = 2,
    TopLeft = 3,
    Center = 4,
}

/// <summary>
/// Theme metrics in device-independent pixels (multiplied by the drawable density). <c>null</c> radii keep the default
/// formulas, which also depend on the cell size; a set value replaces the formula.
/// </summary>
internal sealed record StyledMetrics
{
    /// <summary>Controls (buttons, fields, lists, pills): radius, also capped at a quarter of the cell height.</summary>
    public float ControlRadius { get; init; } = 5f;
    /// <summary>Window / dialog panels; null = max(4, 0.75 cell width).</summary>
    public float? WindowRadius { get; init; }
    /// <summary>Menu boxes; null = max(4, 0.5 cell width).</summary>
    public float? MenuRadius { get; init; }
    /// <summary>Panel, field, button and list borders.</summary>
    public float BorderWidth { get; init; } = 1f;
    /// <summary>The focus ring's stroke width.</summary>
    public float FocusRingWidth { get; init; } = 2f;
    /// <summary>Gap between a control and its focus ring.</summary>
    public float FocusRingGap { get; init; } = 2.5f;
    /// <summary>
    /// Offset of window and menu shadows (right and down); null = the geometry (0.1 cell right, 0.3 / 0.15
    /// row down). Thin period drop shadows use a few pixels.
    /// </summary>
    public float? ShadowOffset { get; init; }

    /// <summary>
    /// The visual width of vertical scroll bars; null = the whole cell column. Clamped at render time
    /// to one cell width: a bar never draws over content and its hit cells never grow. A docked bar keeps its outer edge on
    /// the frame, a free bar its left edge.
    /// </summary>
    public float? VerticalScrollBarThickness { get; init; }
    /// <summary>The visual height of horizontal scroll bars; null = the whole cell row. Clamped to one cell height.</summary>
    public float? HorizontalScrollBarThickness { get; init; }
    /// <summary>With <c>windowButtonPlacement: frame</c>, the distance from the frame's inner line to the close box.</summary>
    public float WindowCloseInset { get; init; }
    /// <summary>With <c>windowButtonPlacement: frame</c>, the distance from the frame's inner line to the zoom box.</summary>
    public float WindowZoomInset { get; init; }

    public static readonly StyledMetrics Modern = new();

    internal const float MaxRadius = 24f, MaxBorder = 4f, MaxRingWidth = 4f, MaxRingGap = 6f, MaxShadowOffset = 16f;
    internal const float MinScrollBarThickness = 2f, MaxScrollBarThickness = 64f, MaxWindowButtonInset = 24f;
}

/// <summary>Enumerated decoration styles: the geometry family of a theme, chosen from a closed set.</summary>
internal sealed record StyledDecoration
{
    public StyledCornerStyle Corners { get; init; }
    public StyledButtonStyle Buttons { get; init; }
    public StyledShadowStyle Shadows { get; init; }
    public StyledWindowButtonStyle WindowButtons { get; init; }
    public StyledCheckMarkStyle CheckMark { get; init; }
    public StyledTitleAlignment TitleAlignment { get; init; }

    // Decoration (defaults = the presentation).
    public StyledTitleBarStyle TitleBar { get; init; }
    public StyledTitleFill TitleFill { get; init; }
    public StyledWindowFrameStyle WindowFrame { get; init; }
    public StyledCloseIcon CloseIcon { get; init; }
    public StyledZoomIcon ZoomIcon { get; init; }
    public StyledDefaultButtonStyle DefaultButton { get; init; }
    public StyledFieldStyle Fields { get; init; }
    public StyledCheckBoxStyle CheckBoxes { get; init; }
    public StyledScrollBarStyle ScrollBars { get; init; }
    public StyledArrowStyle Arrows { get; init; }
    public StyledFocusStyle Focus { get; init; }
    public StyledBarHighlightStyle BarHighlight { get; init; }
    public StyledDesktopPattern DesktopPattern { get; init; }

    // Scroll bars and window chrome (defaults = the presentation).
    public StyledWindowButtonPlacement WindowButtonPlacement { get; init; }
    public StyledListFrameStyle ListFrame { get; init; }

    // Hotkeys and menus (defaults: colour hotkeys, floating menus).
    public StyledHotkeyEmphasis HotkeyEmphasis { get; init; }
    public StyledMenuAttachment MenuAttachment { get; init; }

    /// <summary>
    /// The built-in modern decoration. A full-row title band and four-sided list frames; every other value is the
    /// record default (the presentation), which <c>new StyledDecoration()</c> still reproduces exactly.
    /// </summary>
    public static readonly StyledDecoration Modern = new() { TitleBar = StyledTitleBarStyle.FullRow, ListFrame = StyledListFrameStyle.Inset };
}

/// <summary>
/// UI text fonts of a theme. Null paths = the system UI font (<c>SdlUiFontLocator.Probe</c>). Paths are absolute and were
/// validated when the theme was loaded (inside the theme folder, or a file name in the OS font folder). A theme may also
/// set the cell face (<see cref="StyledTheme.CellFace"/>) and, with <see cref="CellGrid"/> <c>font</c>, let it own the
/// cell size; columns, rows and hit regions then follow that cell, never the UI faces.
/// </summary>
internal sealed record StyledTypography
{
    public string? RegularPath { get; init; }
    public string? SemiboldPath { get; init; }
    /// <summary>
    /// A hash of a <c>.tvf</c> regular face's content, so that a replaced file is another typography.
    /// Empty for outline fonts, and in a snapshot, whose path already is the identity of the content.
    /// </summary>
    public string RegularContent { get; init; } = "";
    /// <summary>As <see cref="RegularContent"/>, for the semibold face.</summary>
    public string SemiboldContent { get; init; } = "";
    /// <summary>UI text size relative to the size that fits the cell height (0.7 .. 1.0; text never exceeds the cell).</summary>
    public float SizeScale { get; init; } = 1f;

    // ── Titles ──
    /// <summary>The UI text uses the terminal cell font (monospace) instead of a proportional face (paths are then null).</summary>
    public bool CellFont { get; init; }
    /// <summary>Bitmap-like (crisp) or anti-aliased UI text.</summary>
    public StyledTextRendering Rendering { get; init; }
    /// <summary>
    /// Title caption size relative to the UI text size (0.6 .. 1). Null with every other title field unset: the default
    /// title (semibold active / regular inactive UI text, line-centred).
    /// </summary>
    public float? TitleSizeScale { get; init; }
    /// <summary>Weight of both active and inactive titles; null = the default (active semibold, inactive regular).</summary>
    public StyledTitleWeight? TitleWeight { get; init; }
    public StyledTitleCentering TitleCentering { get; init; }
    /// <summary>Vertical nudge of the caption in device-independent pixels (-4 .. 4), applied after centring.</summary>
    public float TitleOffset { get; init; }

    /// <summary>
    /// The source of cell graphics with the theme's cell font (<see cref="StyledGraphicGlyphs"/>). Cell content only:
    /// the UI text faces ignore it, so a change of it alone never rebuilds them.
    /// </summary>
    public StyledGraphicGlyphs GraphicGlyphs { get; init; }

    /// <summary>How pixel fonts are scaled (<see cref="StyledPixelScaling"/>). Cell content and UI text.</summary>
    public StyledPixelScaling PixelScaling { get; init; }

    /// <summary>
    /// The native pixel cell of the theme's own TrueType faces (cell font and UI faces), in source pixels; null: not
    /// declared, so a TrueType face is no pixel font. A TVF carries its own and ignores these.
    /// </summary>
    public int? PixelGridWidth { get; init; }

    /// <summary>As <see cref="PixelGridWidth"/>, the rows.</summary>
    public int? PixelGridHeight { get; init; }

    /// <summary>Whether a missing semibold face is synthesised (<see cref="StyledBoldSynthesis"/>). UI text only.</summary>
    public StyledBoldSynthesis BoldSynthesis { get; init; }

    /// <summary>
    /// Which font owns the terminal cell (<see cref="StyledCellGrid"/>). Read by the driver (layout), not by the
    /// rasterisers: a change of it alone never rebuilds the UI text faces.
    /// </summary>
    public StyledCellGrid CellGrid { get; init; }

    /// <summary>True when the theme styles titles itself (a dedicated title face and placement).</summary>
    public bool HasTitleStyle => TitleSizeScale != null || TitleWeight != null || TitleCentering != StyledTitleCentering.Line || TitleOffset != 0f;

    /// <summary>
    /// True when titles use a dedicated title face (<see cref="StyledFontWeight.Title"/>): a title style other than
    /// <see cref="StyledTitleWeight.ActiveSemibold"/>, which keeps the UI faces.
    /// </summary>
    public bool HasTitleFace => HasTitleStyle && TitleWeight != StyledTitleWeight.ActiveSemibold;

    /// <summary>
    /// The built-in modern typography: the system UI font. Ink-centred titles with the weights
    /// (<see cref="StyledTitleWeight.ActiveSemibold"/>); <c>new StyledTypography()</c> is still the title.
    /// </summary>
    public static readonly StyledTypography System = new()
    {
        TitleWeight = StyledTitleWeight.ActiveSemibold, TitleCentering = StyledTitleCentering.Ink,
    };

    internal const float MinScale = 0.7f, MaxScale = 1f;
    internal const float MinTitleScale = 0.6f, MaxTitleScale = 1f, MaxTitleOffset = 4f;
    /// <summary>The largest native pixel cell side, as in TVF.</summary>
    internal const int MaxPixelGrid = 64;
}

/// <summary>
/// A resolved cell font. <see cref="Content"/> is a hash of its bytes, so that other content under the same
/// name is another face; a snapshot's <see cref="Path"/> already is the identity of the content and has none.
/// </summary>
internal sealed record StyledCellFace(string Path, string Content = "");

/// <summary>
/// An immutable decoded image of a theme (straight-alpha RGBA8, rows top to bottom). Shared read-only. Equality is by
/// content, so reloading an unchanged file yields an equal theme and the renderer keeps its texture.
/// </summary>
internal sealed class StyledThemeImage : IEquatable<StyledThemeImage>
{
    private static long s_nextId;
    private readonly int _hash;

    public StyledThemeImage(int width, int height, byte[] rgba)
    {
        if (width <= 0 || height <= 0 || rgba.Length != width * height * 4)
            throw new ArgumentException("RGBA size does not match the image size.", nameof(rgba));
        Width = width;
        Height = height;
        Rgba = rgba;
        Id = Interlocked.Increment(ref s_nextId);
        var h = new HashCode();
        h.Add(width);
        h.Add(height);
        h.AddBytes(rgba);
        _hash = h.ToHashCode();
    }

    public bool Equals(StyledThemeImage? other) =>
        other != null && (ReferenceEquals(this, other)
            || (_hash == other._hash && Width == other.Width && Height == other.Height && Rgba.AsSpan().SequenceEqual(other.Rgba)));

    public override bool Equals(object? obj) => Equals(obj as StyledThemeImage);

    public override int GetHashCode() => _hash;

    public int Width { get; }
    public int Height { get; }
    /// <summary>Never written after construction.</summary>
    public byte[] Rgba { get; }
    /// <summary>Unique per decoded image: a renderer uploads an image once per id.</summary>
    public long Id { get; }
}

/// <summary>The optional desktop logo of a theme.</summary>
internal sealed record StyledLogo
{
    public required StyledThemeImage Image { get; init; }
    public StyledLogoPlacement Placement { get; init; }
    /// <summary>Upper bound of the drawn size in cells (the image is scaled down to fit, never up).</summary>
    public int MaxWidthCells { get; init; } = 24;
    public int MaxHeightCells { get; init; } = 8;
    /// <summary><see cref="LeastOpacity"/> .. 1.</summary>
    public float Opacity { get; init; } = 1f;

    internal const float LeastOpacity = 0.05f;
    internal const int MostWidthCells = 200, MostHeightCells = 100;
}

/// <summary>Where a theme came from.</summary>
internal enum StyledThemeSource : byte
{
    BuiltIn = 0,
    External = 1,
}
