namespace TSharpVision.ThemeDesigner.Editing;

/// <summary>One allowed value of a choice and what the renderer does with it.</summary>
internal sealed record ValueHelp(string Name, string Meaning);

/// <summary>
/// How one typed key is presented. Names, types, ranges and allowed values are the driver's (see
/// <c>StyledThemeDocument.GetProperty</c>); this is only the wording, and a test holds it to the driver's keys.
/// </summary>
/// <param name="Key">The document key.</param>
/// <param name="Label">The row label (at most 22 cells).</param>
/// <param name="Group">The navigation group.</param>
/// <param name="Summary">What it is, short enough for two rows of the editor's explanation at 80 columns.</param>
/// <param name="Detail">The whole explanation, as the renderer behaves.</param>
/// <param name="Unit">The unit of a number.</param>
/// <param name="WhenUnset">What a null value means (at most 14 cells).</param>
/// <param name="Values">The meaning of each allowed value.</param>
internal sealed record PropertyHelp(string Key, string Label, string Group, string Summary, string Detail,
    string Unit, string WhenUnset, IReadOnlyList<ValueHelp> Values)
{
    public const string MetricsGroup = "Metrics";
    public const string DecorationGroup = "Decoration";
    public const string FramesGroup = "  Frames";
    public const string ControlsGroup = "  Controls";
    public const string MenusGroup = "  Menus";
    public const string TypographyGroup = "Typography";
    public const string AssetsGroup = "Assets";

    private const string NoLogo = "No logo";
    private const string Auto = "Auto (formula)";
    private const string Cell = "Whole cell";
    private const string Dip = "DIP";

    public static IReadOnlyList<PropertyHelp> All { get; } =
    [
        Metric("controlRadius", "Control corner radius", "Rounds buttons, fields and lists.",
            "Corner radius of buttons, fields, lists and highlighted rows, at most a quarter of the cell height. "
            + "Not used with corners: square."),
        Metric("windowRadius", "Window corner radius", "Rounds windows and dialogs.",
            "Corner radius of windows and dialogs. Auto is the larger of 4 DIP and 3/4 of the cell width. "
            + "Not used with corners: square. Over a parent's number there is no way back to Auto.", Auto),
        Metric("menuRadius", "Menu corner radius", "Rounds menus and drop-downs.",
            "Corner radius of menu boxes and drop-down lists. Auto is the larger of 4 DIP and half the cell width. "
            + "Not used with corners: square. Over a parent's number there is no way back to Auto.", Auto),
        Metric("borderWidth", "Border width", "Line width of frames and controls.",
            "Width of window, menu, field, button and list borders. Sunken edges keep their own width, and a focused "
            + "field's edge is at least 1.6 DIP."),
        Metric("focusRingWidth", "Focus ring width", "Thickness of the focus ring.",
            "Thickness of the ring around a focused button or check item. Never 0, so focus stays visible. "
            + "Not used with focus: dotted."),
        Metric("focusRingGap", "Focus ring gap", "Space inside the focus ring.",
            "Distance from a focused button or check box to its ring. Not used with focus: dotted."),
        Metric("shadowOffset", "Shadow offset", "How far shadows fall.",
            "How far window and menu shadows fall, the same right and down. Auto is 0.1 cell right and 0.3 row down "
            + "(menus 0.15). Not used with shadows: none. Over a parent's number there is no way back to Auto.", Auto),
        Metric("verticalScrollBarThickness", "Vertical bar width", "Width of vertical scroll bars.",
            "Drawn width of vertical scroll bars, at most one cell wide. The clickable area stays the whole cell. "
            + "Over a parent's number there is no way back to the whole cell.", Cell),
        Metric("horizontalScrollBarThickness", "Horizontal bar height", "Height of horizontal scroll bars.",
            "Drawn height of horizontal scroll bars, at most one cell high. The clickable area stays the whole cell. "
            + "Over a parent's number there is no way back to the whole cell.", Cell),
        Metric("windowCloseInset", "Close button inset", "Space left of the close button.",
            "Distance from the frame's inner line to the close button, or to the first light. Used only with "
            + "button placement: frame or left."),
        Metric("windowZoomInset", "Zoom button inset", "Space right of the zoom button.",
            "Distance from the frame's inner line to the zoom button. Used only with button placement: frame."),

        Style("corners", "Corner shape", DecorationGroup, "Rounded or square corners.",
            "The corner shape of windows, menus and controls. Square ignores all three corner radii.",
            new("rounded", "Round corners, sized by the radius metrics"),
            new("square", "Square corners; the radii are ignored")),
        Style("buttons", "Button face", ControlsGroup, "How push buttons are drawn.",
            "The face of push buttons, also used by drop-down arrows and boxed scroll bars.",
            new("flat", "Flat face with a soft lift shadow"),
            new("bevel", "Raised 3D edges, inverted when pressed"),
            new("outline", "Plain outlined face, filled when pressed")),
        Style("shadows", "Shadow style", DecorationGroup, "Shadows under windows and menus.",
            "The shadow under windows, dialogs and menus. Shadow offset moves it. The small lift under flat buttons "
            + "is separate.",
            new("soft", "Blurred drop shadow"),
            new("hard", "Solid shadow with a sharp edge"),
            new("none", "No window or menu shadow")),
        Style("windowButtons", "Window button look", FramesGroup, "Close, minimize and zoom look.",
            "How close, minimize and zoom are drawn in the title bar. Traffic uses the light colors and is made for "
            + "button placement: left.",
            new("round", "Bare icons, round highlight under pointer"),
            new("square", "Icons in outlined square boxes"),
            new("bevel", "Icons on raised 3D boxes"),
            new("traffic", "Colored circles, marks under pointer")),
        Style("checkMark", "Check mark", ControlsGroup, "The mark in a checked box.",
            "The mark of a checked check box. Radio buttons always show a dot.",
            new("check", "A check mark"),
            new("cross", "A cross"),
            new("fill", "A filled inner square")),
        Style("titleAlignment", "Title alignment", FramesGroup, "Where the caption sits.",
            "Horizontal placement of the caption between the window buttons.",
            new("center", "Centered on the window"),
            new("left", "After the close button's space")),
        Style("titleBar", "Title band", FramesGroup, "Height of the title band.",
            "Where the title band is painted inside its one row. It never grows past that row.",
            new("panel", "Starts a fifth of a row down"),
            new("fullRow", "Fills the whole title row")),
        Style("titleFill", "Title band fill", FramesGroup, "Fill of the active title band.",
            "Fill of the active window's title band. Inactive titles are always solid.",
            new("solid", "One color"),
            new("lines", "Stripes, with a plate behind the caption")),
        Style("windowFrame", "Frame profile", FramesGroup, "The edge of a window.",
            "The profile of window edges. A sizing frame uses the panel and panel border colors.",
            new("hairline", "One line of the border width"),
            new("sizing", "Two lines with a band between")),
        Style("closeIcon", "Close icon", FramesGroup, "The close button's symbol.",
            "The symbol on the close button. Not used with window button look: traffic.",
            new("cross", "A cross"),
            new("bar", "A short bar, as on a control-menu box")),
        Style("zoomIcon", "Zoom icon", FramesGroup, "The zoom button's symbol.",
            "The symbol on the zoom button. The minimize symbol follows the same family. Not used with window button "
            + "look: traffic.",
            new("square", "An outlined square"),
            new("triangle", "A filled triangle"),
            new("nested", "A box inside a box")),
        Style("defaultButton", "Default button mark", ControlsGroup, "How Enter's button stands out.",
            "How the default button, the one Enter presses, is marked.",
            new("accent", "Accent face and on-accent caption"),
            new("border", "Normal face with an extra outline")),
        Style("fields", "Field edge", ControlsGroup, "Edge of fields and lists.",
            "The edge of input fields, lists and progress bars. Sunken uses the two bevel colors.",
            new("flat", "A line of the border width"),
            new("sunken", "A sunken 3D edge")),
        Style("checkBoxes", "Checked box fill", ControlsGroup, "Color of checked boxes.",
            "How checked check boxes and radio buttons are filled.",
            new("accent", "Accent box with an on-accent mark"),
            new("plain", "Normal box with a text-colored mark")),
        Style("scrollBars", "Scroll bar style", ControlsGroup, "How scroll bars are built.",
            "The construction of scroll bars. Boxed bars use the button face for arrows and thumb.",
            new("rounded", "Thin rounded track and thumb"),
            new("boxed", "Full track, boxed arrows and thumb")),
        Style("arrows", "Arrow glyphs", ControlsGroup, "The shape of small arrows.",
            "Arrows of scroll bars, drop-downs, scrolled fields and submenus.",
            new("chevron", "Thin open chevrons"),
            new("triangle", "Filled stepped triangles")),
        Style("focus", "Focus indicator", ControlsGroup, "How keyboard focus shows.",
            "The focus mark of buttons and check items.",
            new("ring", "A ring sized by the focus ring metrics"),
            new("dotted", "A dotted box in the focus ring color")),
        Style("barHighlight", "Open menu title", MenusGroup, "The open title in the menu bar.",
            "How the menu bar shows the title whose menu is open.",
            new("pill", "A pill in the open bar item color"),
            new("inverse", "Accent cells with on-accent text")),
        Style("desktopPattern", "Desktop dither", MenusGroup, "A pattern on the desktop.",
            "A pattern over the desktop color, in the desktop pattern color. The Modern themes make the two colors "
            + "equal, so also give Desktop pattern its own color.",
            new("none", "Plain desktop color"),
            new("checker", "A fine checker of dots")),
        Style("windowButtonPlacement", "Button placement", FramesGroup, "Where window buttons sit.",
            "Where close, minimize and zoom sit. With frame and left the drawn buttons are what reacts to the mouse.",
            new("center", "Centered in their own cells"),
            new("edge", "At the frame side of their cells"),
            new("frame", "On the frame, moved by the inset metrics"),
            new("left", "All three at the left, close inset first")),
        Style("listFrame", "List frame", ControlsGroup, "Where a list's frame is.",
            "Where a list box draws its frame. Outset exists to reproduce old themes.",
            new("outset", "Old look: only the side lines show"),
            new("inset", "Four edges inside the list")),
        Style("hotkeyEmphasis", "Hotkey emphasis", MenusGroup, "How hotkey letters show.",
            "How hotkey letters of menus, buttons, labels, check items and the status line are marked.",
            new("color", "In the hotkey color"),
            new("underline", "Underlined, in the text color"),
            new("colorAndUnderline", "Colored and underlined")),
        Style("menuAttachment", "Menu attachment", MenusGroup, "How menus join the bar.",
            "How a menu box sits against the bar or menu that opened it. Its clickable cells never change.",
            new("floating", "Detached, with a small gap"),
            new("attached", "Touches what opened it"),
            new("overlappingBorder", "Shares the bar's bottom line")),

        Font("uiFont", "UI font", "The typeface of all UI text.",
            "cell is the built-in cell font, whatever Cell font says. Otherwise up to 8 references in order: system:file.ttf, or a file in "
            + "the theme folder (Import into theme copies one there on Save). The first installed one is used, else the system UI font. Names differ per OS. "
            + "Setting it resets the semibold face.", "System UI font"),
        Font("uiFontSemibold", "UI font, semibold", "The bolder face of UI text.",
            "The semibold face, with the same references as UI font. It needs this theme's own UI font and cannot "
            + "accompany cell. Automatic means the system's semibold, or a bold made from the UI font. A .tvf is never "
            + "emboldened: give it a bold .tvf here.", "Automatic"),
        Font("cellFont", "Cell font", "The typeface of cell content.",
            "Input fields, memos, editors, lists, tables, help and other cell views. The grid keeps its size. "
            + "References are as for UI font, and cell is the built-in cell font, which also applies when no theme "
            + "sets this. What the font cannot show correctly comes from the built-in font; box drawing follows Cell graphics.",
            "Built-in font"),
        Type("sizeScale", "Text size", "UI text size inside a cell.",
            "UI text size as a fraction of the size that fits a cell. Text never grows past the cell, and may be "
            + "reduced further to fit.", unit: "scale"),
        TypeChoice("rendering", "Text rendering", "Smooth or pixel-crisp text.",
            "How UI text and a theme's cell font are rasterized. A .tvf bitmap font always has hard pixels.",
            new("smooth", "Anti-aliased"),
            new("crisp", "One-bit, like a bitmap font")),
        Type("titleSizeScale", "Title size", "Caption size against UI text.",
            "Caption size as a fraction of the UI text size. Auto is the same size. Not used with title weight: "
            + "activeSemibold.", unit: "scale", whenUnset: "Auto (text)"),
        TypeChoice("titleWeight", "Title weight", "Boldness of captions.",
            "The weight of window captions.",
            new("regular", "Regular, active and inactive"),
            new("semibold", "Semibold, active and inactive"),
            new("activeSemibold", "Semibold only when active; no title size")),
        TypeChoice("titleCentering", "Title centering", "Vertical centering of captions.",
            "What is centered vertically in the title band. The caption stays in its row, so this shows only when text "
            + "size leaves room, for example at 0.8.",
            new("line", "The line box of the text"),
            new("ink", "Capital letters; steady across fonts")),
        Type("titleOffset", "Title vertical nudge", "Moves the caption up or down.",
            "Moves the caption after centering: positive is down, negative up. The caption stays in its row, so this "
            + "shows only when text size leaves room, for example at 0.8.",
            unit: Dip),
        TypeChoice("graphicGlyphs", "Cell graphics", "Source of box drawing in cells.",
            "Where box drawing, blocks and shades in cells come from while a cell font is set. A font's glyph is stretched "
            + "to the whole cell so lines join. UI text and window frames do not change.",
            new("builtIn", "Built-in glyphs (the default)"),
            new("fontPreferred", "The cell font's, else built-in"),
            new("fontOnly", "The cell font's only; else U+FFFD or blank")),
        TypeChoice("pixelScaling", "Pixel scaling", "Whole-pixel scaling of pixel fonts.",
            "How a .tvf, or a TrueType font with a pixel grid, fills cells and UI text. Uniform and independent use "
            + "whole factors only, so pixels stay even; a margin may remain. Outline fonts do not change.",
            new("fit", "As before (the default)"),
            new("uniform", "One whole factor; pixels stay square"),
            new("independent", "A whole factor per axis")),
        Type("pixelGridWidth", "Pixel grid width", "Source pixels across a TrueType pixel font.",
            "The source pixels across a TrueType pixel font, for example 8 for an 8x16 font. With Pixel grid height it "
            + "lets Pixel scaling treat this theme's TrueType fonts as pixel fonts.",
            unit: "source pixels", whenUnset: "None"),
        Type("pixelGridHeight", "Pixel grid height", "Source rows of a TrueType pixel font.",
            "The source rows of a TrueType pixel font, its ascent plus descent, for example 16 for an 8x16 font. "
            + "Set it with Pixel grid width.",
            unit: "source pixels", whenUnset: "None"),
        TypeChoice("boldSynthesis", "Bold synthesis", "Emboldening of a missing semibold.",
            "Whether semibold UI text without a semibold file is made by emboldening the regular face. Pixel fonts "
            + "under whole-pixel scaling are never emboldened.",
            new("auto", "Emboldened, as before (the default)"),
            new("none", "Never; semibold file, else regular")),
        TypeChoice("cellGrid", "Cell grid", "Which font sets the cell size.",
            "Which font sets the terminal cell, and so the columns and rows. With font, the cell font owns the cell at "
            + "whole factors: a .tvf, or a TrueType pixel font with uniform or independent pixel scaling and a pixel grid. "
            + "The window keeps its size. The live preview lays this cell out in its own area; Ctrl+T shows it.",
            new("base", "The base font, as before (the default)"),
            new("font", "The cell font, at whole factors")),

        Logo("path", "Logo file", "A PNG on the desktop.",
            "A PNG in the theme's folder, drawn on the desktop: 8-bit, not interlaced, at most 1 MiB and 1024 x 1024. "
            + "Import into theme copies one there on Save. An own logo replaces the parent's whole logo. Reset removes "
            + "this theme's logo and its four options; a parent's logo cannot be switched off."),
        Logo("placement", "Logo placement", "Where the logo sits.",
            "The desktop corner or the center, one cell from the edge. Needs this theme's own logo file; without a "
            + "value of its own it is bottom-right, whatever the parent has.", "",
            new("bottom-right", "Bottom right corner (the default)"),
            new("bottom-left", "Bottom left corner"),
            new("top-right", "Top right corner"),
            new("top-left", "Top left corner"),
            new("center", "Center of the desktop")),
        Logo("maxWidthCells", "Logo width limit", "Widest the logo is drawn.",
            "The logo keeps its proportions and is scaled down to fit this many cells, never up. Needs this theme's "
            + "own logo file; the default is 24.", "whole cells"),
        Logo("maxHeightCells", "Logo height limit", "Tallest the logo is drawn.",
            "The logo keeps its proportions and is scaled down to fit this many rows, never up. Needs this theme's "
            + "own logo file; the default is 8.", "whole cells"),
        Logo("opacity", "Logo opacity", "How solid the logo is.",
            "Multiplies the image's own transparency: 1 is as the image, 0.05 nearly invisible. Needs this theme's "
            + "own logo file; the default is 1.", "(1 = solid)"),

        // TV20-R2b (OD-R2-3): a root key, listed with the theme's own metadata.
        new("appearance", "Appearance", ThemeProperties.Metadata, "Light or dark; descriptive only.",
            "Says whether the theme is meant as light or dark. It is descriptive metadata: nothing reads it in "
            + "version 2.0, so it changes no color, no rendering and nothing in the preview. Without a value of its own "
            + "the theme inherits its parent's.", "", "-",
            [new("light", "A light theme"), new("dark", "A dark theme")]),
    ];

    private static readonly Dictionary<string, PropertyHelp> s_byKey = All.ToDictionary(h => h.Key, StringComparer.Ordinal);

    public static PropertyHelp? Find(string key) => s_byKey.GetValueOrDefault(key);

    /// <summary>The whole explanation, with each value's meaning.</summary>
    public string Explain() =>
        Values.Count == 0 ? Detail : $"{Detail}\n\n{string.Join("\n", Values.Select(v => $"{v.Name}: {v.Meaning}"))}";

    private static PropertyHelp Metric(string name, string label, string summary, string detail, string whenUnset = "-") =>
        new($"metrics.{name}", label, MetricsGroup, summary, detail, Dip, whenUnset, []);

    private static PropertyHelp Style(string name, string label, string group, string summary, string detail,
        params ValueHelp[] values) =>
        new($"decoration.{name}", label, group, summary, detail, "", "-", values);

    private static PropertyHelp Font(string name, string label, string summary, string detail, string whenUnset) =>
        new($"typography.{name}", label, TypographyGroup, summary, detail, "", whenUnset, []);

    private static PropertyHelp Type(string name, string label, string summary, string detail, string unit,
        string whenUnset = "-") =>
        new($"typography.{name}", label, TypographyGroup, summary, detail, unit, whenUnset, []);

    private static PropertyHelp Logo(string name, string label, string summary, string detail, string unit = "",
        params ValueHelp[] values) =>
        new(ThemeProperties.LogoPrefix + name, label, AssetsGroup, summary, detail, unit, NoLogo, values);

    private static PropertyHelp TypeChoice(string name, string label, string summary, string detail,
        params ValueHelp[] values) =>
        new($"typography.{name}", label, TypographyGroup, summary, detail, "", "-", values);
}
