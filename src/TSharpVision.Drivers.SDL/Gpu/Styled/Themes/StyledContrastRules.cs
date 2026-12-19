namespace TSharpVision.Drivers.SDL.Gpu.Styled;

/// <summary>
/// One colour pair as the renderer draws it: an ink on the last colour of <see cref="Surface"/>, which is
/// composited over the ones before it (over black at the bottom).
/// </summary>
/// <param name="Usage">Where it is drawn, for a theme author.</param>
/// <param name="Ink">The foreground's document key.</param>
/// <param name="Surface">The document keys of the surface, bottom first.</param>
/// <param name="Minimum">The required ratio.</param>
/// <param name="Advisory">A note rather than a readability warning.</param>
/// <param name="Applies">Null: always. Else whether the theme's styles draw this pair at all.</param>
internal sealed record StyledContrastRule(string Usage, string Ink, string[] Surface, double Minimum, bool Advisory,
    Func<StyledTheme, bool>? Applies)
{
    private readonly Func<StyledTheme, uint> _ink = Getter(Ink);
    private readonly Func<StyledTheme, uint>[] _surface = Array.ConvertAll(Surface, Getter);

    public string Background => Surface[^1];

    /// <summary>The usage of a field pair in a theme that draws memos as fields.</summary>
    public string? UsageWithMemo { get; init; }

    public string UsageIn(StyledTheme theme) =>
        UsageWithMemo is { } shared && !StyledContrastRules.MemoUsesCellPalette(theme) ? shared : Usage;

    public bool IsDrawnBy(StyledTheme theme) => Applies == null || Applies(theme);

    public double Ratio(StyledTheme theme)
    {
        uint paper = 0x000000FF;
        foreach (Func<StyledTheme, uint> layer in _surface) paper = Over(layer(theme), paper);
        return StyledThemeCatalog.Contrast(Over(_ink(theme), paper), paper);
    }

    // Straight alpha over an opaque colour, rounded per channel like the designer's swatches.
    private static uint Over(uint top, uint under)
    {
        uint alpha = top & 0xFF;
        if (alpha == 0xFF) return top;
        uint result = 0xFF;
        for (int shift = 8; shift < 32; shift += 8)
            result |= (((top >> shift & 0xFF) * alpha + (under >> shift & 0xFF) * (255 - alpha) + 127) / 255) << shift;
        return result;
    }

    private static Func<StyledTheme, uint> Getter(string key)
    {
        if (key.StartsWith("colors.", StringComparison.Ordinal) && StyledThemeTokens.TryGet(key["colors.".Length..], out var token))
            return token.Get;
        int index = key.StartsWith("cellPalette.", StringComparison.Ordinal)
            ? Array.IndexOf(StyledCellPalette.Names, key["cellPalette.".Length..])
            : -1;
        return index >= 0
            ? theme => theme.CellPalette[index] << 8 | 0xFF
            : throw new InvalidOperationException($"'{key}' is not a colour key.");
    }
}

/// <summary>
/// Which colour pairs matter for reading a theme, and at which ratio. The catalog's load warnings and the
/// editing document's diagnostics are both this table, so they cannot disagree. Table order is report order.
/// </summary>
/// <remarks>
/// Text needs 4.5:1. Marks that are not text (focus, caret, icons) need 3:1 and disabled text, which is low by intent,
/// only has to stay visible (1.5:1): both are notes. So are the pairs of raw-cell content in cyan, green and red, and
/// the light inks on gray: black on gray (0x70) and white on gray (0x7F) need opposite lightness of the gray, and the
/// first one is the text of every dialog.
/// <para>A stock memo is text. It keeps its two cell pairs where both read
/// (<see cref="MemoUsesCellPalette"/>, which the projection asks too) and is an input field otherwise. Either way
/// the pairs it is drawn with are warnings, and each rule has one position, so that a candidate colour does not
/// reorder the table.</para>
/// </remarks>
internal static class StyledContrastRules
{
    internal const double Text = 4.5;
    internal const double Mark = 3;
    internal const double Disabled = 1.5;

    private static readonly string[] OnPanel = ["desktop", "panel"];
    private static readonly string[] OnButton = [.. OnPanel, "button"];
    private static readonly string[] OnButtonHover = [.. OnPanel, "buttonHover"];
    private static readonly string[] OnButtonPressed = [.. OnPanel, "buttonPressed"];
    private static readonly string[] OnAccent = [.. OnPanel, "accent"];
    private static readonly string[] OnAccentHover = [.. OnPanel, "accentHover"];
    private static readonly string[] OnAccentPressed = [.. OnPanel, "accentPressed"];
    private static readonly string[] OnField = [.. OnPanel, "field"];
    private static readonly string[] OnList = [.. OnPanel, "list"];
    private static readonly string[] OnTitle = [.. OnPanel, "titleActive"];
    private static readonly string[] OnMenu = ["desktop", "menu"];
    private static readonly string[] OnMenuHover = [.. OnMenu, "barHover"];
    private static readonly string[] OnBar = ["desktop", "menuBar"];
    private static readonly string[] OnBarHover = [.. OnBar, "barHover"];
    private static readonly string[] OnBarOpen = [.. OnBar, "barOpen"];
    private static readonly string[] OnStatus = ["desktop", "statusBar"];
    private static readonly string[] OnStatusHover = [.. OnStatus, "barHover"];

    /// <summary>
    /// The classic attributes of a memo's text and selection in a dialog, a blue and a gray window. A cyan
    /// window's palette gives its text 0x70, which is checked as content.
    /// </summary>
    internal const int MemoTextPair = 0x30, MemoSelectionPair = 0x2F;

    private static readonly StyledContrastRule MemoTextCells =
        Cells("memo text", MemoTextPair, advisory: false, MemoUsesCellPalette);
    private static readonly StyledContrastRule MemoSelectionCells =
        Cells("memo selection", MemoSelectionPair, advisory: false, MemoUsesCellPalette);

    private static readonly StyledContrastRule[] Surfaces =
    [
        Readable("window text", "text", OnPanel),
        Readable("button", "buttonText", OnButton),
        Readable("selected row or menu item", "onAccent", OnAccent),
        Readable("input field", "fieldText", OnField) with { UsageWithMemo = "input field and memo text" },
        Readable("menu bar", "barText", OnBar),
        Readable("active title", "titleText", OnTitle),
        Readable("list", "listText", OnList),
    ];

    private static readonly StyledContrastRule SelectedText =
        Readable("selected text", "selectionText", [.. OnField, "selection"]) with { UsageWithMemo = "field and memo selection" };

    /// <summary>
    /// The pairs a loading theme is warned about, in their reporting order: the seven original pairs, then the
    /// selection of fields and memos.
    /// </summary>
    internal static readonly StyledContrastRule[] CheckedOnLoad = [.. Surfaces, SelectedText];

    internal static readonly StyledContrastRule[] All =
    [
        .. Surfaces,

        Readable("menu item", "text", OnMenu),
        Readable("menu item, hover", "text", OnMenuHover),
        Readable("position indicator", "textSecondary", OnPanel),
        Readable("menu shortcut", "textSecondary", OnMenu),
        Readable("menu shortcut, hover", "textSecondary", OnMenuHover),
        Readable("list detail, tree lines", "textSecondary", OnList),
        Readable("button, hover", "buttonText", OnButtonHover),
        Readable("button, pressed", "buttonText", OnButtonPressed, PressedIsButtonFace),
        Readable("default button, hover", "onAccent", OnAccentHover, AccentDefault),
        Readable("button, pressed on accent", "onAccent", OnAccentPressed, PressedIsAccent),
        Readable("status line", "barText", OnStatus),
        Readable("menu title, hover", "barText", OnBarHover),
        Readable("menu title, open", "barText", OnBarOpen, OpenIsPill),
        Readable("status item, hover", "barText", OnStatusHover),
        SelectedText,
        Readable("list row, hover", "listText", [.. OnList, "listHover"]),
        Readable("selected row, unfocused", "listSelectedText", [.. OnList, "listSelected"]),
        Readable("help link", "link", OnList),
        Readable("inactive title", "titleTextInactive", [.. OnPanel, "titleInactive"]),

        Readable("label hotkey", "hotkey", OnPanel, ColouredHotkeys),
        Readable("menu hotkey", "hotkey", OnMenu, ColouredHotkeys),
        Readable("menu hotkey, hover", "hotkey", OnMenuHover, ColouredHotkeys),
        Readable("button hotkey", "hotkey", OnButton, ColouredHotkeys),
        Readable("button hotkey, hover", "hotkey", OnButtonHover, ColouredHotkeys),
        Readable("button hotkey, pressed", "hotkey", OnButtonPressed, t => ColouredHotkeys(t) && PressedIsButtonFace(t)),
        Readable("selected item hotkey", "hotkeyOnAccent", OnAccent, ColouredHotkeys),
        Readable("default button hotkey, hover", "hotkeyOnAccent", OnAccentHover, t => ColouredHotkeys(t) && AccentDefault(t)),
        Readable("pressed hotkey on accent", "hotkeyOnAccent", OnAccentPressed, t => ColouredHotkeys(t) && PressedIsAccent(t)),
        Readable("menu bar hotkey", "barHotkey", OnBar, ColouredHotkeys),
        Readable("status line key", "barHotkey", OnStatus, ColouredHotkeys),
        Readable("menu bar hotkey, hover", "barHotkey", OnBarHover, ColouredHotkeys),
        Readable("menu bar hotkey, open", "barHotkey", OnBarOpen, t => ColouredHotkeys(t) && OpenIsPill(t)),
        Readable("status line key, hover", "barHotkey", OnStatusHover, ColouredHotkeys),

        // The content of editors, outlines, tables, hex and file views: cells through the theme's palette.
        Content("editor text", 0x1E),
        Content("bright content on blue", 0x1F),
        Content("plain content on blue", 0x17),
        Content("selected content", 0x71),
        Content("green content on blue", 0x1A),
        Content("plain content on gray", 0x70),
        Content("plain content on black", 0x07),
        Content("bright content on black", 0x0F),

        Visible("focus ring", "focusRing", OnPanel),
        Visible("caret", "caret", OnField),
        Visible("plain check mark", "text", [.. OnPanel, "checkBox"], t => t.Decoration.CheckBoxes == StyledCheckBoxStyle.Plain),
        Visible("window button", "icon", OnTitle, t => Buttons(t) == StyledWindowButtonStyle.Round),
        Visible("window button, hover", "icon", [.. OnTitle, "barHover"], t => Buttons(t) == StyledWindowButtonStyle.Round),
        Visible("window button", "icon", [.. OnTitle, "button"], BoxedWindowButtons),
        Visible("window button, hover", "icon", [.. OnTitle, "buttonHover"], BoxedWindowButtons),
        Visible("close button, hover", "iconOnHover", [.. OnTitle, "closeButtonHover"],
            t => Buttons(t) is StyledWindowButtonStyle.Round or StyledWindowButtonStyle.Square),
        Visible("close light mark", "trafficIcon", [.. OnTitle, "trafficClose"], TrafficLights),
        Visible("minimize light mark", "trafficIcon", [.. OnTitle, "trafficMinimize"], TrafficLights),
        Visible("zoom light mark", "trafficIcon", [.. OnTitle, "trafficZoom"], TrafficLights),

        Faint("disabled label", OnPanel),
        Faint("disabled menu item", OnMenu),
        Faint("disabled button", OnButton),
        Faint("disabled field", OnField),
        Faint("disabled list row", OnList),
        Faint("disabled menu title", OnBar),
        Faint("disabled status item", OnStatus),

        MemoTextCells,
        RawCells("terminal selection, custom view", MemoTextPair, MemoIsField),
        RawCells("editor or table in a cyan window", 0x3E),
        RawCells("table header in a cyan window", 0x3F),
        RawCells("custom view, black on green", 0x20),
        MemoSelectionCells,
        RawCells("custom view, white on green", MemoSelectionPair, MemoIsField),
        RawCells("custom view, white on red", 0x4F),
        RawCells("selection in a cyan window", 0x21),
        RawCells("table lines in a cyan window", 0x37),
        RawCells("table NULL in a cyan window", 0x3A),
        RawCells("table NULL on gray", 0x7A),
        RawCells("header, selection on gray", 0x7F),
    ];

    /// <summary>
    /// Whether a memo keeps its cell-palette colours: both its text and its selection read at
    /// <see cref="Text"/>. They switch together, so a memo never mixes cell colours and field tokens. Allocation-free.
    /// </summary>
    internal static bool MemoUsesCellPalette(StyledTheme theme) =>
        MemoTextCells.Ratio(theme) >= Text && MemoSelectionCells.Ratio(theme) >= Text;

    private static bool MemoIsField(StyledTheme theme) => !MemoUsesCellPalette(theme);

    private static bool ColouredHotkeys(StyledTheme t) => t.Decoration.HotkeyEmphasis != StyledHotkeyEmphasis.Underline;

    private static bool AccentDefault(StyledTheme t) => t.Decoration.DefaultButton == StyledDefaultButtonStyle.Accent;

    // An outline button is drawn inverted while pressed, and so is an accent default button.
    private static bool PressedIsAccent(StyledTheme t) => AccentDefault(t) || t.Decoration.Buttons == StyledButtonStyle.Outline;

    private static bool PressedIsButtonFace(StyledTheme t) => t.Decoration.Buttons != StyledButtonStyle.Outline;

    private static bool OpenIsPill(StyledTheme t) => t.Decoration.BarHighlight == StyledBarHighlightStyle.Pill;

    private static StyledWindowButtonStyle Buttons(StyledTheme t) => t.Decoration.WindowButtons;

    private static bool BoxedWindowButtons(StyledTheme t) =>
        Buttons(t) is StyledWindowButtonStyle.Square or StyledWindowButtonStyle.Bevel;

    private static bool TrafficLights(StyledTheme t) => Buttons(t) == StyledWindowButtonStyle.Traffic;

    private static StyledContrastRule Readable(string usage, string ink, string[] surface, Func<StyledTheme, bool>? applies = null) =>
        Tokens(usage, ink, surface, Text, advisory: false, applies);

    private static StyledContrastRule Visible(string usage, string ink, string[] surface, Func<StyledTheme, bool>? applies = null) =>
        Tokens(usage, ink, surface, Mark, advisory: true, applies);

    private static StyledContrastRule Faint(string usage, string[] surface) =>
        Tokens(usage, "textDisabled", surface, Disabled, advisory: true, applies: null);

    private static StyledContrastRule Tokens(string usage, string ink, string[] surface, double minimum, bool advisory,
        Func<StyledTheme, bool>? applies) =>
        new(usage, "colors." + ink, Array.ConvertAll(surface, token => "colors." + token), minimum, advisory, applies);

    private static StyledContrastRule Content(string usage, int attribute) => Cells(usage, attribute, advisory: false);

    private static StyledContrastRule RawCells(string usage, int attribute, Func<StyledTheme, bool>? applies = null) =>
        Cells(usage, attribute, advisory: true, applies);

    private static StyledContrastRule Cells(string usage, int attribute, bool advisory, Func<StyledTheme, bool>? applies = null) =>
        new(usage, "cellPalette." + StyledCellPalette.Names[attribute & 15],
            ["cellPalette." + StyledCellPalette.Names[attribute >> 4]], Text, advisory, applies);
}
