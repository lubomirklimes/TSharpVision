namespace TSharpVision.Drivers.SDL.Gpu.Styled;

/// <summary>
/// The colour tokens of <see cref="StyledTheme"/> by their JSON name (camelCase of the property). An explicit,
/// AOT-safe table (no reflection): a token that is not listed here cannot be set by a theme file. A test asserts that the
/// table covers every colour property of the record.
/// </summary>
internal static class StyledThemeTokens
{
    internal readonly record struct ColorToken(string Name, Func<StyledTheme, uint> Get, Func<StyledTheme, uint, StyledTheme> With);

    internal static readonly ColorToken[] Colors =
    [
        new("desktop", t => t.Desktop, (t, v) => t with { Desktop = v }),
        new("desktopPattern", t => t.DesktopPattern, (t, v) => t with { DesktopPattern = v }),
        new("panel", t => t.Panel, (t, v) => t with { Panel = v }),
        new("panelBorder", t => t.PanelBorder, (t, v) => t with { PanelBorder = v }),
        new("titleActive", t => t.TitleActive, (t, v) => t with { TitleActive = v }),
        new("titleInactive", t => t.TitleInactive, (t, v) => t with { TitleInactive = v }),
        new("titleSeparator", t => t.TitleSeparator, (t, v) => t with { TitleSeparator = v }),
        new("windowShadow", t => t.WindowShadow, (t, v) => t with { WindowShadow = v }),
        new("text", t => t.Text, (t, v) => t with { Text = v }),
        new("textSecondary", t => t.TextSecondary, (t, v) => t with { TextSecondary = v }),
        new("textDisabled", t => t.TextDisabled, (t, v) => t with { TextDisabled = v }),
        new("titleText", t => t.TitleText, (t, v) => t with { TitleText = v }),
        new("titleTextInactive", t => t.TitleTextInactive, (t, v) => t with { TitleTextInactive = v }),
        new("accent", t => t.Accent, (t, v) => t with { Accent = v }),
        new("accentHover", t => t.AccentHover, (t, v) => t with { AccentHover = v }),
        new("accentPressed", t => t.AccentPressed, (t, v) => t with { AccentPressed = v }),
        new("onAccent", t => t.OnAccent, (t, v) => t with { OnAccent = v }),
        new("focusRing", t => t.FocusRing, (t, v) => t with { FocusRing = v }),
        new("field", t => t.Field, (t, v) => t with { Field = v }),
        new("fieldBorder", t => t.FieldBorder, (t, v) => t with { FieldBorder = v }),
        new("fieldBorderHover", t => t.FieldBorderHover, (t, v) => t with { FieldBorderHover = v }),
        new("fieldText", t => t.FieldText, (t, v) => t with { FieldText = v }),
        new("selection", t => t.Selection, (t, v) => t with { Selection = v }),
        new("selectionText", t => t.SelectionText, (t, v) => t with { SelectionText = v }),
        new("caret", t => t.Caret, (t, v) => t with { Caret = v }),
        new("button", t => t.Button, (t, v) => t with { Button = v }),
        new("buttonBorder", t => t.ButtonBorder, (t, v) => t with { ButtonBorder = v }),
        new("buttonBorderHover", t => t.ButtonBorderHover, (t, v) => t with { ButtonBorderHover = v }),
        new("buttonHover", t => t.ButtonHover, (t, v) => t with { ButtonHover = v }),
        new("buttonPressed", t => t.ButtonPressed, (t, v) => t with { ButtonPressed = v }),
        new("buttonText", t => t.ButtonText, (t, v) => t with { ButtonText = v }),
        new("buttonShadow", t => t.ButtonShadow, (t, v) => t with { ButtonShadow = v }),
        new("bevelLight", t => t.BevelLight, (t, v) => t with { BevelLight = v }),
        new("bevelDark", t => t.BevelDark, (t, v) => t with { BevelDark = v }),
        new("checkBox", t => t.CheckBox, (t, v) => t with { CheckBox = v }),
        new("checkBorder", t => t.CheckBorder, (t, v) => t with { CheckBorder = v }),
        new("checkHover", t => t.CheckHover, (t, v) => t with { CheckHover = v }),
        new("list", t => t.List, (t, v) => t with { List = v }),
        new("listBorder", t => t.ListBorder, (t, v) => t with { ListBorder = v }),
        new("listText", t => t.ListText, (t, v) => t with { ListText = v }),
        new("listSelected", t => t.ListSelected, (t, v) => t with { ListSelected = v }),
        new("listSelectedText", t => t.ListSelectedText, (t, v) => t with { ListSelectedText = v }),
        new("listHover", t => t.ListHover, (t, v) => t with { ListHover = v }),
        new("separator", t => t.Separator, (t, v) => t with { Separator = v }),
        new("track", t => t.Track, (t, v) => t with { Track = v }),
        new("thumb", t => t.Thumb, (t, v) => t with { Thumb = v }),
        new("thumbHover", t => t.ThumbHover, (t, v) => t with { ThumbHover = v }),
        new("arrow", t => t.Arrow, (t, v) => t with { Arrow = v }),
        new("menuBar", t => t.MenuBar, (t, v) => t with { MenuBar = v }),
        new("menu", t => t.Menu, (t, v) => t with { Menu = v }),
        new("menuBorder", t => t.MenuBorder, (t, v) => t with { MenuBorder = v }),
        new("statusBar", t => t.StatusBar, (t, v) => t with { StatusBar = v }),
        new("barText", t => t.BarText, (t, v) => t with { BarText = v }),
        new("barHotkey", t => t.BarHotkey, (t, v) => t with { BarHotkey = v }),
        new("barHover", t => t.BarHover, (t, v) => t with { BarHover = v }),
        new("barOpen", t => t.BarOpen, (t, v) => t with { BarOpen = v }),
        new("barBorder", t => t.BarBorder, (t, v) => t with { BarBorder = v }),
        new("closeButton", t => t.CloseButton, (t, v) => t with { CloseButton = v }),
        new("closeButtonHover", t => t.CloseButtonHover, (t, v) => t with { CloseButtonHover = v }),
        new("icon", t => t.Icon, (t, v) => t with { Icon = v }),
        new("iconOnHover", t => t.IconOnHover, (t, v) => t with { IconOnHover = v }),
        // Traffic-light window gadgets (windowButtons: traffic).
        new("trafficClose", t => t.TrafficClose, (t, v) => t with { TrafficClose = v }),
        new("trafficMinimize", t => t.TrafficMinimize, (t, v) => t with { TrafficMinimize = v }),
        new("trafficZoom", t => t.TrafficZoom, (t, v) => t with { TrafficZoom = v }),
        new("trafficBorder", t => t.TrafficBorder, (t, v) => t with { TrafficBorder = v }),
        new("trafficIcon", t => t.TrafficIcon, (t, v) => t with { TrafficIcon = v }),
        // The neutral lights of inactive windows.
        new("trafficInactive", t => t.TrafficInactive, (t, v) => t with { TrafficInactive = v }),
        // Hotkey emphasis colours (barHotkey covers the bar surfaces).
        new("hotkey", t => t.Hotkey, (t, v) => t with { Hotkey = v }),
        new("hotkeyOnAccent", t => t.HotkeyOnAccent, (t, v) => t with { HotkeyOnAccent = v }),
        // Help cross-references.
        new("link", t => t.Link, (t, v) => t with { Link = v }),
    ];

    private static readonly Dictionary<string, ColorToken> s_byName = Colors.ToDictionary(c => c.Name, StringComparer.Ordinal);

    /// <summary>The token named <paramref name="name"/> (exact, case-sensitive camelCase).</summary>
    internal static bool TryGet(string name, out ColorToken token) => s_byName.TryGetValue(name, out token);
}
