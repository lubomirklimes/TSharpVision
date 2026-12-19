using TSharpVision.Drivers.SDL.Gpu.Styled;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-7 parity oracle, test-only: the four styled themes exactly as the SDL driver defined them in C# before they
/// were externalized (HEAD 1a0d0f3, copied verbatim). Production code never sees these records; the shipped themes are
/// the <c>themes/&lt;id&gt;/theme.json</c> data folders. <see cref="ThemePackagingE7Tests"/> asserts that each data folder
/// resolves to a record equal to its oracle (apart from <c>Source</c> and <c>BaseId</c>), so the migration is lossless.
/// Do not edit to follow a theme change: change the theme's JSON and update the parity expectation deliberately.
/// </summary>
internal static class LegacyThemeOracle
{
    /// <summary>
    /// TV20e-2 Windows 3.1-inspired family: grey faces, navy active title, sizing frames, raised bevel buttons and window
    /// boxes, sunken fields, boxed scroll bars with stepped triangles, dotted focus, inverse menu highlight, square
    /// corners, no shadows. UI text in the OS-supplied Microsoft Sans Serif (Arial, Liberation Sans or DejaVu Sans
    /// where it is missing, else the system UI font), crisp. Colours approximate the period default scheme; nothing is
    /// copied from Windows (no fonts or bitmaps are bundled).
    /// </summary>
    public static readonly StyledTheme Windows31 = new()
    {
        Id = "windows-31", IsDark = false, Name = "Windows 3.1",
        Description = "Windows 3.1-inspired: grey 3D bevels, navy title bars, sizing frames.",
        // TV20e-6a-1: the period's 16 standard display colours (navy, maroon, teal, silver, ...).
        CellPalette = StyledCellPalette.FromRgb(
            0x000000, 0x000080, 0x008000, 0x008080, 0x800000, 0x800080, 0x808000, 0xC0C0C0,
            0x808080, 0x0000FF, 0x00FF00, 0x00FFFF, 0xFF0000, 0xFF00FF, 0xFFFF00, 0xFFFFFF),
        Desktop = 0xA0A0A4FF, DesktopPattern = 0xA0A0A4FF, Panel = 0xC0C0C0FF, PanelBorder = 0x000000FF,
        TitleActive = 0x000080FF, TitleInactive = 0xFFFFFFFF, TitleSeparator = 0x000000FF, WindowShadow = 0x00000080,
        Text = 0x000000FF, TextSecondary = 0x404040FF, TextDisabled = 0x808080FF,
        TitleText = 0xFFFFFFFF, TitleTextInactive = 0x000000FF,
        Accent = 0x000080FF, AccentHover = 0x0000A8FF, AccentPressed = 0x000060FF, OnAccent = 0xFFFFFFFF,
        FocusRing = 0x000000FF,
        Field = 0xFFFFFFFF, FieldBorder = 0x000000FF, FieldBorderHover = 0x000000FF, FieldText = 0x000000FF,
        Selection = 0x000080FF, SelectionText = 0xFFFFFFFF, Caret = 0x000000FF,
        Button = 0xC0C0C0FF, ButtonBorder = 0x000000FF, ButtonBorderHover = 0x000000FF, ButtonHover = 0xCBCBCBFF, ButtonPressed = 0xC0C0C0FF,
        ButtonText = 0x000000FF, ButtonShadow = 0x00000000, BevelLight = 0xFFFFFFFF, BevelDark = 0x808080FF,
        CheckBox = 0xFFFFFFFF, CheckBorder = 0x000000FF, CheckHover = 0xEEEEEEFF,
        List = 0xFFFFFFFF, ListBorder = 0x000000FF, ListText = 0x000000FF,
        ListSelected = 0xC0C0C0FF, ListSelectedText = 0x000000FF, ListHover = 0xE8E8E8FF, Separator = 0x808080FF,
        Track = 0xDFDFDFFF, Thumb = 0xC0C0C0FF, ThumbHover = 0xCBCBCBFF, Arrow = 0x000000FF,
        MenuBar = 0xFFFFFFFF, Menu = 0xFFFFFFFF, MenuBorder = 0x000000FF, StatusBar = 0xC0C0C0FF,
        // TV20e-6a: dark red mnemonics (4.6:1 on the grey faces), yellow on the navy selection.
        BarText = 0x000000FF, BarHotkey = 0xA00000FF, BarHover = 0xE0E0E0FF, BarOpen = 0xC0C0C0FF, BarBorder = 0x000000FF,
        CloseButton = 0x00000000, CloseButtonHover = 0xCBCBCBFF, Icon = 0x000000FF, IconOnHover = 0x000000FF,
        Hotkey = 0xA00000FF, HotkeyOnAccent = 0xFFFF00FF, Link = 0x008000FF,
        Metrics = new StyledMetrics { BorderWidth = 1f, FocusRingWidth = 1f, FocusRingGap = 2f },
        Decoration = new StyledDecoration
        {
            Corners = StyledCornerStyle.Square, Buttons = StyledButtonStyle.Bevel, Shadows = StyledShadowStyle.None,
            WindowButtons = StyledWindowButtonStyle.Bevel, CheckMark = StyledCheckMarkStyle.Cross,
            TitleBar = StyledTitleBarStyle.FullRow, WindowFrame = StyledWindowFrameStyle.Sizing,
            CloseIcon = StyledCloseIcon.Bar, ZoomIcon = StyledZoomIcon.Triangle, DefaultButton = StyledDefaultButtonStyle.Border,
            Fields = StyledFieldStyle.Sunken, CheckBoxes = StyledCheckBoxStyle.Plain, ScrollBars = StyledScrollBarStyle.Boxed,
            Arrows = StyledArrowStyle.Triangle, Focus = StyledFocusStyle.Dotted, BarHighlight = StyledBarHighlightStyle.Inverse,
            WindowButtonPlacement = StyledWindowButtonPlacement.Frame, ListFrame = StyledListFrameStyle.Inset,
            MenuAttachment = StyledMenuAttachment.OverlappingBorder,
        },
        Typography = new StyledTypography
        {
            RegularPath = FirstSystemFont("micross.ttf", "arial.ttf", "LiberationSans-Regular.ttf", "DejaVuSans.ttf"),
            SizeScale = 0.8f, Rendering = StyledTextRendering.Crisp,
            TitleSizeScale = 1f, TitleWeight = StyledTitleWeight.Semibold, TitleCentering = StyledTitleCentering.Ink,
        },
    };

    /// <summary>
    /// TV20e-2 Atari ST GEM-inspired family: black, white and grey; 1 px black outlines; active titles striped with
    /// horizontal lines and the caption on a white plate, inactive titles plain; outlined closer and fuller boxes;
    /// outline buttons drawn inverted when pressed, thick default outline; filled check marks; boxed scroll bars;
    /// inverse menu highlight; hard black shadows; a black/white dither desktop. UI text in the terminal cell font
    /// (monospace, like GEM's system font), crisp. Historical cues only: no ROM, font or bitmap is copied.
    /// </summary>
    public static readonly StyledTheme AtariStGem = new()
    {
        Id = "atari-st-gem", IsDark = false, Name = "Atari ST GEM",
        Description = "Atari ST GEM-inspired: black outlines, striped title bars, monospace text.",
        // TV20e-6a-1: the same hues on the ST's 3-bit channel levels (0x00, 0x49, 0x6D, 0xB6, 0xFF of its eight).
        CellPalette = StyledCellPalette.FromRgb(
            0x000000, 0x0000B6, 0x00B600, 0x00B6B6, 0xB60000, 0xB600B6, 0xB66D00, 0xB6B6B6,
            0x6D6D6D, 0x4949FF, 0x49FF49, 0x49FFFF, 0xFF4949, 0xFF49FF, 0xFFFF49, 0xFFFFFF),
        Desktop = 0xFFFFFFFF, DesktopPattern = 0x000000FF, Panel = 0xFFFFFFFF, PanelBorder = 0x000000FF,
        TitleActive = 0xFFFFFFFF, TitleInactive = 0xFFFFFFFF, TitleSeparator = 0x000000FF, WindowShadow = 0x000000FF,
        Text = 0x000000FF, TextSecondary = 0x333333FF, TextDisabled = 0x808080FF,
        TitleText = 0x000000FF, TitleTextInactive = 0x000000FF,
        Accent = 0x000000FF, AccentHover = 0x333333FF, AccentPressed = 0x000000FF, OnAccent = 0xFFFFFFFF,
        FocusRing = 0x000000FF,
        Field = 0xFFFFFFFF, FieldBorder = 0x000000FF, FieldBorderHover = 0x000000FF, FieldText = 0x000000FF,
        Selection = 0x000000FF, SelectionText = 0xFFFFFFFF, Caret = 0x000000FF,
        Button = 0xFFFFFFFF, ButtonBorder = 0x000000FF, ButtonBorderHover = 0x000000FF, ButtonHover = 0xE6E6E6FF, ButtonPressed = 0x000000FF,
        ButtonText = 0x000000FF, ButtonShadow = 0x00000000, BevelLight = 0xFFFFFFFF, BevelDark = 0x000000FF,
        CheckBox = 0xFFFFFFFF, CheckBorder = 0x000000FF, CheckHover = 0xEEEEEEFF,
        List = 0xFFFFFFFF, ListBorder = 0x000000FF, ListText = 0x000000FF,
        ListSelected = 0xC0C0C0FF, ListSelectedText = 0x000000FF, ListHover = 0xEEEEEEFF, Separator = 0x000000FF,
        Track = 0xB0B0B0FF, Thumb = 0xFFFFFFFF, ThumbHover = 0xE6E6E6FF, Arrow = 0x000000FF,
        MenuBar = 0xFFFFFFFF, Menu = 0xFFFFFFFF, MenuBorder = 0x000000FF, StatusBar = 0xFFFFFFFF,
        // TV20e-5: hotkeys in the ST medium-resolution red (barHotkey was black: no visible emphasis).
        BarText = 0x000000FF, BarHotkey = 0x9E0000FF, BarHover = 0xE6E6E6FF, BarOpen = 0xC0C0C0FF, BarBorder = 0x000000FF,
        CloseButton = 0xFFFFFFFF, CloseButtonHover = 0x000000FF, Icon = 0x000000FF, IconOnHover = 0xFFFFFFFF,
        Hotkey = 0x9E0000FF, HotkeyOnAccent = 0xFF9C9CFF, Link = 0x0000B6FF,
        Metrics = new StyledMetrics { BorderWidth = 1f, FocusRingWidth = 1f, FocusRingGap = 2f, ShadowOffset = 3f },
        Decoration = new StyledDecoration
        {
            Corners = StyledCornerStyle.Square, Buttons = StyledButtonStyle.Outline, Shadows = StyledShadowStyle.Hard,
            WindowButtons = StyledWindowButtonStyle.Square, CheckMark = StyledCheckMarkStyle.Fill,
            TitleBar = StyledTitleBarStyle.FullRow, TitleFill = StyledTitleFill.Lines,
            CloseIcon = StyledCloseIcon.Cross, ZoomIcon = StyledZoomIcon.Nested, DefaultButton = StyledDefaultButtonStyle.Border,
            CheckBoxes = StyledCheckBoxStyle.Plain, ScrollBars = StyledScrollBarStyle.Boxed, Arrows = StyledArrowStyle.Triangle,
            Focus = StyledFocusStyle.Dotted, BarHighlight = StyledBarHighlightStyle.Inverse, DesktopPattern = StyledDesktopPattern.Checker,
            WindowButtonPlacement = StyledWindowButtonPlacement.Frame, ListFrame = StyledListFrameStyle.Inset,
            MenuAttachment = StyledMenuAttachment.OverlappingBorder,
        },
        Typography = new StyledTypography
        {
            CellFont = true, Rendering = StyledTextRendering.Crisp,
            TitleSizeScale = 1f, TitleWeight = StyledTitleWeight.Regular, TitleCentering = StyledTitleCentering.Ink,
        },
    };

    // TV20e-3b macOS-inspired families: the modern geometry (rounded panels, soft shadows, full-row title band) with
    // traffic-light window gadgets at the left of the title (red close, yellow minimize, green zoom), larger window
    // radii, a wider translucent focus ring and a blue accent. Inspired by, not copied from, the platform: no font,
    // image or asset of it is used; UI text is the OS system UI font.
    private static readonly StyledMetrics MacMetrics = new()
    {
        ControlRadius = 6f, WindowRadius = 10f, MenuRadius = 7f, BorderWidth = 1f, FocusRingWidth = 3f, FocusRingGap = 1f,
        WindowCloseInset = 8f,
    };

    private static readonly StyledDecoration MacDecoration = StyledDecoration.Modern with
    {
        WindowButtons = StyledWindowButtonStyle.Traffic, WindowButtonPlacement = StyledWindowButtonPlacement.Left,
    };

    /// <summary>TV20e-3b macOS-inspired light theme.</summary>
    public static readonly StyledTheme MacOSLight = new()
    {
        Id = "macos-light", IsDark = false, Name = "macOS Light",
        Description = "macOS-inspired light: traffic-light window controls on the left, soft shadows, blue accent.",
        // TV20e-6a-1: system-style hues (deeper tones for the low indices, the vivid ones for the bright indices).
        CellPalette = StyledCellPalette.FromRgb(
            0x1F1F1F, 0x1F4FB0, 0x248A3D, 0x0071A4, 0xD70015, 0x8944AB, 0xA0600A, 0xD1D1D6,
            0x6E6E73, 0x007AFF, 0x7AE596, 0x5AC8FA, 0xFF3B30, 0xAF52DE, 0xFFD60A, 0xFFFFFF),
        Metrics = MacMetrics, Decoration = MacDecoration,
        Desktop = 0xB9C6D6FF, DesktopPattern = 0xB9C6D6FF, Panel = 0xECECECFF, PanelBorder = 0xBDBDC2FF,
        TitleActive = 0xE6E6E6FF, TitleInactive = 0xF5F5F5FF, TitleSeparator = 0xD0D0D4FF, WindowShadow = 0x0A0F1A55,
        Text = 0x1F1F1FFF, TextSecondary = 0x5F5F64FF, TextDisabled = 0xAEAEB2FF,
        TitleText = 0x1F1F1FFF, TitleTextInactive = 0x6E6E73FF,
        Accent = 0x0064D2FF, AccentHover = 0x0A6CDBFF, AccentPressed = 0x0052B0FF, OnAccent = 0xFFFFFFFF,
        FocusRing = 0x1A82FB80,
        Field = 0xFFFFFFFF, FieldBorder = 0xC6C6CBFF, FieldBorderHover = 0x9E9EA4FF, FieldText = 0x1F1F1FFF,
        Selection = 0xB3D7FFFF, SelectionText = 0x000000FF, Caret = 0x1F1F1FFF,
        Button = 0xFFFFFFFF, ButtonBorder = 0xC4C4C9FF, ButtonBorderHover = 0xA4A4AAFF, ButtonHover = 0xF5F5F7FF, ButtonPressed = 0xE1E1E6FF,
        ButtonText = 0x1F1F1FFF, ButtonShadow = 0x0000001C, BevelLight = 0xFFFFFFFF, BevelDark = 0x8E8E93FF,
        CheckBox = 0xFFFFFFFF, CheckBorder = 0x9A9AA0FF, CheckHover = 0xF2F2F5FF,
        List = 0xFFFFFFFF, ListBorder = 0xCFCFD4FF, ListText = 0x1F1F1FFF,
        ListSelected = 0xDCDCE1FF, ListSelectedText = 0x1F1F1FFF, ListHover = 0xF3F3F5FF, Separator = 0xE2E2E6FF,
        Track = 0xF0F0F2FF, Thumb = 0xC1C1C6FF, ThumbHover = 0x9E9EA4FF, Arrow = 0x7C7C82FF,
        MenuBar = 0xEFEFF1FF, Menu = 0xF7F7F8FF, MenuBorder = 0xCBCBD0FF, StatusBar = 0xEFEFF1FF,
        // TV20e-6a: red mnemonics (4.7:1 on the open-title pill), pale yellow on the accent (≥ 4.75:1 in every accent state).
        BarText = 0x1F1F1FFF, BarHotkey = 0xB01C1CFF, BarHover = 0xE1E1E6FF, BarOpen = 0xD4D4DAFF, BarBorder = 0xD5D5DAFF,
        CloseButton = 0x00000000, CloseButtonHover = 0xFF5F57FF, Icon = 0x6E6E73FF, IconOnHover = 0xFFFFFFFF,
        TrafficClose = 0xFF5F57FF, TrafficMinimize = 0xFEBC2EFF, TrafficZoom = 0x28C840FF, TrafficBorder = 0x0000002E,
        TrafficIcon = 0x000000A0, TrafficInactive = 0xD1D1D6FF,
        Hotkey = 0xB01C1CFF, HotkeyOnAccent = 0xFFFF80FF, Link = 0x0058C8FF,
    };

    /// <summary>TV20e-3b macOS-inspired dark theme: the same shapes, dark graphite surfaces.</summary>
    public static readonly StyledTheme MacOSDark = new()
    {
        Id = "macos-dark", IsDark = true, Name = "macOS Dark",
        Description = "macOS-inspired dark: graphite surfaces, traffic-light window controls on the left.",
        // TV20e-6a-1: graphite-friendly low indices, the dark-appearance system hues for the bright indices.
        CellPalette = StyledCellPalette.FromRgb(
            0x1C1C1E, 0x1F4E8C, 0x2E7D3E, 0x1F7E8A, 0xA8322B, 0x7B3FA0, 0xA0651A, 0xC7C7CC,
            0x636366, 0x0A84FF, 0x5EE07E, 0x64D2FF, 0xFF453A, 0xBF5AF2, 0xFFD60A, 0xF2F2F7),
        Metrics = MacMetrics, Decoration = MacDecoration,
        Desktop = 0x1D2330FF, DesktopPattern = 0x1D2330FF, Panel = 0x2C2C2EFF, PanelBorder = 0x4A4A4FFF,
        TitleActive = 0x3A3A3DFF, TitleInactive = 0x2C2C2EFF, TitleSeparator = 0x1C1C1EFF, WindowShadow = 0x000000A6,
        Text = 0xECECEFFF, TextSecondary = 0xA1A1A8FF, TextDisabled = 0x606066FF,
        TitleText = 0xEDEDF0FF, TitleTextInactive = 0x9A9AA0FF,
        Accent = 0x0A6AD6FF, AccentHover = 0x0F6AD0FF, AccentPressed = 0x0857B3FF, OnAccent = 0xFFFFFFFF,
        FocusRing = 0x409CFF99,
        Field = 0x1E1E20FF, FieldBorder = 0x4E4E54FF, FieldBorderHover = 0x6C6C73FF, FieldText = 0xECECEFFF,
        Selection = 0x3F638BFF, SelectionText = 0xFFFFFFFF, Caret = 0xECECEFFF,
        Button = 0x48484CFF, ButtonBorder = 0x5C5C62FF, ButtonBorderHover = 0x77777EFF, ButtonHover = 0x55555AFF, ButtonPressed = 0x3A3A3EFF,
        ButtonText = 0xECECEFFF, ButtonShadow = 0x00000059, BevelLight = 0x68686EFF, BevelDark = 0x111113FF,
        CheckBox = 0x3A3A3EFF, CheckBorder = 0x7A7A82FF, CheckHover = 0x46464BFF,
        List = 0x1E1E20FF, ListBorder = 0x46464BFF, ListText = 0xECECEFFF,
        ListSelected = 0x3A3A40FF, ListSelectedText = 0xECECEFFF, ListHover = 0x29292CFF, Separator = 0x38383CFF,
        Track = 0x252527FF, Thumb = 0x5E5E64FF, ThumbHover = 0x7A7A81FF, Arrow = 0x9A9AA1FF,
        MenuBar = 0x232326FF, Menu = 0x2F2F33FF, MenuBorder = 0x4A4A50FF, StatusBar = 0x232326FF,
        // TV20e-6a: light reds — the bars' (4.97:1 on the open-title pill) and a paler one for controls, so a hovered
        // button (#55555A) still reaches 4.68:1; pale yellow on the accent.
        BarText = 0xECECEFFF, BarHotkey = 0xFFA0A0FF, BarHover = 0x34343AFF, BarOpen = 0x44444AFF, BarBorder = 0x38383DFF,
        CloseButton = 0x00000000, CloseButtonHover = 0xFF5F57FF, Icon = 0xA1A1A8FF, IconOnHover = 0xFFFFFFFF,
        TrafficClose = 0xFF5F57FF, TrafficMinimize = 0xFEBC2EFF, TrafficZoom = 0x28C840FF, TrafficBorder = 0x00000066,
        TrafficIcon = 0x000000A6, TrafficInactive = 0x5A5A5FFF,
        Hotkey = 0xFFBDBDFF, HotkeyOnAccent = 0xFFFF80FF, Link = 0x5CA8FFFF,
    };

    // The first of the given OS font files that exists (as the pre-migration built-in did).
    private static string? FirstSystemFont(params string[] names)
    {
        foreach (string n in names)
            if (StyledThemePaths.FindSystemFont(n) is { } path) return path;
        return null;
    }

    /// <summary>The four oracles by id.</summary>
    public static readonly IReadOnlyDictionary<string, StyledTheme> ById = new Dictionary<string, StyledTheme>
    {
        ["windows-31"] = Windows31, ["atari-st-gem"] = AtariStGem, ["macos-light"] = MacOSLight, ["macos-dark"] = MacOSDark,
    };
}
