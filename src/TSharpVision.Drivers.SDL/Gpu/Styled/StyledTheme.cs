namespace TSharpVision.Drivers.SDL.Gpu.Styled;

/// <summary>
/// Internal visual tokens of the SDL GPU styled presentation (straight-alpha 0xRRGGBBAA). Adapters never hard-code a
/// colour: every role takes its colours from one token here. A theme also carries its metrics, decoration
/// styles, typography and an optional logo (<see cref="Metrics"/>, <see cref="Decoration"/>, <see cref="Typography"/>,
/// <see cref="Logo"/>); external themes are resolved from <c>theme.json</c> files into this same immutable record
/// (<see cref="StyledThemeLoader"/>). Instances are immutable and shared between the UI and render threads.
/// </summary>
/// <remarks>
/// Contrast targets (WCAG 2.x, against the surface the token is drawn on): body text ≥ 7:1, secondary text ≥ 4.5:1,
/// on-accent text ≥ 4.5:1, disabled text deliberately low (≈ 2–3:1), control borders ≥ 1.5:1 against their surface
/// with the focus ring as the accessible focus indicator.
/// </remarks>
internal sealed record StyledTheme
{
    public required string Id { get; init; }
    public required bool IsDark { get; init; }

    // Identity and non-colour parts (defaults = the modern presentation).
    /// <summary>Display name (built-ins: "Modern Light" / "Modern Dark").</summary>
    public string Name { get; init; } = "";
    /// <summary>
    /// A one-line description for theme lists; empty for the modern built-ins. An external theme's
    /// <c>description</c> (not inherited).
    /// </summary>
    public string Description { get; init; } = "";
    public StyledThemeSource Source { get; init; }
    /// <summary>The id this theme was resolved from (external themes), or null.</summary>
    public string? BaseId { get; init; }
    public StyledMetrics Metrics { get; init; } = StyledMetrics.Modern;
    public StyledDecoration Decoration { get; init; } = StyledDecoration.Modern;
    public StyledTypography Typography { get; init; } = StyledTypography.System;
    /// <summary>
    /// <c>typography.cellFont</c>, or null for the built-in cell font. Not part of <see cref="Typography"/>:
    /// changing it rebuilds no UI text.
    /// </summary>
    public StyledCellFace? CellFace { get; init; }
    public StyledLogo? Logo { get; init; }

    // Surfaces
    public required uint Desktop { get; init; }
    /// <summary>The dots of <see cref="StyledDesktopPattern.Checker"/> over <see cref="Desktop"/> (unused otherwise).</summary>
    public required uint DesktopPattern { get; init; }
    public required uint Panel { get; init; }
    public required uint PanelBorder { get; init; }
    public required uint TitleActive { get; init; }      // title bar surface of the active window
    public required uint TitleInactive { get; init; }    // title bar surface of an inactive window
    public required uint TitleSeparator { get; init; }
    public required uint WindowShadow { get; init; }

    // Text
    public required uint Text { get; init; }
    public required uint TextSecondary { get; init; }
    public required uint TextDisabled { get; init; }
    public required uint TitleText { get; init; }
    /// <summary>
    /// Title text of an inactive window, ≥ 4.5:1 on <see cref="TitleInactive"/> (readable), drawn in the
    /// regular weight while the active title is semibold and darker, so active vs inactive does not rely on faint text.
    /// </summary>
    public required uint TitleTextInactive { get; init; }

    // Accent and focus
    public required uint Accent { get; init; }
    public required uint AccentHover { get; init; }
    public required uint AccentPressed { get; init; }
    public required uint OnAccent { get; init; }
    public required uint FocusRing { get; init; }

    // Inputs
    public required uint Field { get; init; }
    public required uint FieldBorder { get; init; }
    /// <summary>The border of an enabled, unfocused field under the pointer.</summary>
    public required uint FieldBorderHover { get; init; }
    public required uint FieldText { get; init; }
    public required uint Selection { get; init; }
    public required uint SelectionText { get; init; }
    public required uint Caret { get; init; }

    // Buttons
    public required uint Button { get; init; }
    public required uint ButtonBorder { get; init; }
    /// <summary>Hover and pressed also darken the border, so the state change is not a fill tint alone.</summary>
    public required uint ButtonBorderHover { get; init; }
    public required uint ButtonHover { get; init; }
    public required uint ButtonPressed { get; init; }
    public required uint ButtonText { get; init; }
    public required uint ButtonShadow { get; init; }
    /// <summary>The lit (top/left) edge of a <see cref="StyledButtonStyle.Bevel"/> button; unused by flat buttons.</summary>
    public required uint BevelLight { get; init; }
    /// <summary>The shaded (bottom/right) edge of a bevel button.</summary>
    public required uint BevelDark { get; init; }

    // Check boxes / radio buttons
    public required uint CheckBox { get; init; }
    public required uint CheckBorder { get; init; }
    public required uint CheckHover { get; init; }

    // Lists
    public required uint List { get; init; }
    public required uint ListBorder { get; init; }
    public required uint ListText { get; init; }
    public required uint ListSelected { get; init; }        // a selected or current row while the list is not focused
    public required uint ListSelectedText { get; init; }
    /// <summary>A row under the pointer that is neither current nor selected (lightest step).</summary>
    public required uint ListHover { get; init; }
    public required uint Separator { get; init; }

    // Scroll bars
    public required uint Track { get; init; }
    public required uint Thumb { get; init; }
    public required uint ThumbHover { get; init; }
    public required uint Arrow { get; init; }

    // Menus and bars
    public required uint MenuBar { get; init; }
    public required uint Menu { get; init; }
    public required uint MenuBorder { get; init; }
    public required uint StatusBar { get; init; }
    public required uint BarText { get; init; }
    public required uint BarHotkey { get; init; }
    public required uint BarHover { get; init; }
    /// <summary>The current (open) menu bar title, one step stronger than hover.</summary>
    public required uint BarOpen { get; init; }
    /// <summary>Hairline between the menu bar / status line and the desktop.</summary>
    public required uint BarBorder { get; init; }

    // Window buttons
    public required uint CloseButton { get; init; }
    public required uint CloseButtonHover { get; init; }
    public required uint Icon { get; init; }
    public required uint IconOnHover { get; init; }

    // Traffic-light gadgets (used only by StyledWindowButtonStyle.Traffic). Not required: every theme, built-in
    // or external, inherits these macOS-like defaults, so choosing `windowButtons: traffic` never yields invisible lights.
    /// <summary>Fill of the close light.</summary>
    public uint TrafficClose { get; init; } = 0xFF5F57FF;
    /// <summary>Fill of the minimize light.</summary>
    public uint TrafficMinimize { get; init; } = 0xFEBC2EFF;
    /// <summary>Fill of the zoom light.</summary>
    public uint TrafficZoom { get; init; } = 0x28C840FF;
    /// <summary>Hairline ring around each light.</summary>
    public uint TrafficBorder { get; init; } = 0x0000002E;
    /// <summary>The ×, − and + marks shown while the pointer is over the lights.</summary>
    public uint TrafficIcon { get; init; } = 0x000000A0;
    /// <summary>Fill of the neutral, render-only lights of an inactive window (no marks, never hovered).</summary>
    public uint TrafficInactive { get; init; } = 0xD1D1D6FF;

    // Hotkey emphasis (StyledDecoration.HotkeyEmphasis). Not required: external themes inherit them from their
    // base; the defaults are the Modern Light values. Red-family mnemonics in every built-in (in the spirit of
    // Turbo Vision), a darker red on light surfaces, a lighter one on dark surfaces, pale yellow on accent surfaces; every
    // value is chosen by measured contrast on the surfaces it is really drawn on (see docs/styled-themes.md).
    /// <summary>A hotkey run on a panel, menu or button surface (labels, check items, menu items, buttons).</summary>
    public uint Hotkey { get; init; } = 0xB01C1CFF;
    /// <summary>A hotkey run on an accent surface (selected menu item, inverse menu-bar title, accent button).</summary>
    public uint HotkeyOnAccent { get; init; } = 0xFFFF80FF;

    /// <summary>
    /// A help cross-reference (<c>THelpViewer</c> keyword) on the document surface (<see cref="List"/>); the
    /// selected one is drawn on the accent. Not required: external themes inherit it from their base; the default is the
    /// Modern Light value. Each built-in value is at least 4.5:1 on its <see cref="List"/> surface.
    /// </summary>
    public uint Link { get; init; } = 0x1A5FB4FF;

    /// <summary>
    /// The theme's colours for the 16 classic cell colour indices. Styled frames draw every palette channel
    /// of every cell through it (Keep content, GlyphOnly glyphs without a theme colour, ring fills); explicit RGB channels
    /// are never remapped. Not required: external themes inherit it (entry by entry) from their base. Default: VGA.
    /// </summary>
    public StyledCellPalette CellPalette { get; init; } = StyledCellPalette.Vga;

    /// <summary>
    /// Light theme. Neutral cool greys, one blue accent. (Also selected by the id <c>experimental</c>.)
    /// </summary>
    public static readonly StyledTheme Light = new()
    {
        Id = "modern-light", IsDark = false, Name = "Modern Light",
        // Softened content hues, every index distinct (yellow on blue ≥ 4.5:1, white on blue ≥ 6:1).
        CellPalette = StyledCellPalette.FromRgb(
            0x1D2127, 0x2A54A6, 0x2E7D32, 0x00838F, 0xC62828, 0x8E3A9E, 0x9A6700, 0xD0D5DD,
            0x6B7480, 0x4C8DF6, 0x9AE39E, 0x26C6DA, 0xEF5350, 0xBA68C8, 0xFFD75E, 0xFFFFFF),
        Desktop = 0xC9D1DCFF, DesktopPattern = 0xC9D1DCFF, Panel = 0xF6F7F9FF, PanelBorder = 0xB7BEC8FF,
        TitleActive = 0xF6F7F9FF, TitleInactive = 0xEEF0F3FF, TitleSeparator = 0xDDE1E6FF, WindowShadow = 0x0A12204A,
        Text = 0x1D2127FF, TextSecondary = 0x56606BFF, TextDisabled = 0xA2A9B2FF,
        TitleText = 0x1D2127FF, TitleTextInactive = 0x56606BFF,
        Accent = 0x2A64D0FF, AccentHover = 0x2F6CDAFF, AccentPressed = 0x2559C2FF, OnAccent = 0xFFFFFFFF,
        FocusRing = 0x2F6FE4B0,
        Field = 0xFFFFFFFF, FieldBorder = 0xB9C0CAFF, FieldBorderHover = 0x8E97A3FF, FieldText = 0x1D2127FF,
        Selection = 0xB9D0FAFF, SelectionText = 0x0F1A2EFF, Caret = 0x1D2127FF,
        Button = 0xFFFFFFFF, ButtonBorder = 0xC1C7D0FF, ButtonBorderHover = 0x9AA3AFFF, ButtonHover = 0xE8EDF4FF, ButtonPressed = 0xD5DCE6FF,
        ButtonText = 0x1D2127FF, ButtonShadow = 0x0A122018, BevelLight = 0xFFFFFFFF, BevelDark = 0x6B7480FF,
        CheckBox = 0xFFFFFFFF, CheckBorder = 0x8E97A3FF, CheckHover = 0xEEF2F7FF,
        List = 0xFFFFFFFF, ListBorder = 0xC1C7D0FF, ListText = 0x1D2127FF,
        ListSelected = 0xE1E7F0FF, ListSelectedText = 0x1D2127FF, ListHover = 0xF0F3F7FF, Separator = 0xE3E6EAFF,
        Track = 0xEBEEF2FF, Thumb = 0xA9B1BCFF, ThumbHover = 0x87909CFF, Arrow = 0x6B7480FF,
        MenuBar = 0xECEEF1FF, Menu = 0xFBFBFCFF, MenuBorder = 0xC9CED6FF, StatusBar = 0xECEEF1FF,
        // Red mnemonics (≥ 5.0:1 down to the pressed button and the open bar title); pale yellow on the accent.
        BarText = 0x1D2127FF, BarHotkey = 0xB01C1CFF, BarHover = 0xE2E6ECFF, BarOpen = 0xD5DCE6FF, BarBorder = 0xD3D8DFFF,
        CloseButton = 0x00000000, CloseButtonHover = 0xD9443CFF, Icon = 0x56606BFF, IconOnHover = 0xFFFFFFFF,
        Hotkey = 0xB01C1CFF, HotkeyOnAccent = 0xFFFF80FF, Link = 0x1A5FB4FF,
    };

    /// <summary>Dark theme: the same shapes and spacing, dark surfaces. (Formerly id <c>experimental-alt</c>.)</summary>
    public static readonly StyledTheme Dark = new()
    {
        Id = "modern-dark", IsDark = true, Name = "Modern Dark",
        // Dark surfaces for the low indices, bright accents for the high ones.
        CellPalette = StyledCellPalette.FromRgb(
            0x14171C, 0x2A4A80, 0x2F7D4A, 0x1F7A80, 0xA63A3A, 0x7E4A94, 0x9A7430, 0xB8BEC6,
            0x5C6470, 0x6A9EF2, 0x86DC95, 0x5FD3DD, 0xF27272, 0xD08AE6, 0xF5D76E, 0xE8EAED),
        Desktop = 0x14171CFF, DesktopPattern = 0x14171CFF, Panel = 0x272B32FF, PanelBorder = 0x40464FFF,
        TitleActive = 0x272B32FF, TitleInactive = 0x22262CFF, TitleSeparator = 0x343941FF, WindowShadow = 0x00000099,
        Text = 0xE8EAEDFF, TextSecondary = 0xA6AEB8FF, TextDisabled = 0x646C76FF,
        TitleText = 0xE8EAEDFF, TitleTextInactive = 0xA6AEB8FF,
        Accent = 0x2C66CCFF, AccentHover = 0x2D68D2FF, AccentPressed = 0x2A62C2FF, OnAccent = 0xFFFFFFFF,
        FocusRing = 0x6A9EF2C0,
        Field = 0x1B1E23FF, FieldBorder = 0x4A515BFF, FieldBorderHover = 0x6A727DFF, FieldText = 0xE8EAEDFF,
        Selection = 0x2C4F8CFF, SelectionText = 0xFFFFFFFF, Caret = 0xE8EAEDFF,
        Button = 0x363B43FF, ButtonBorder = 0x4C535DFF, ButtonBorderHover = 0x646C77FF, ButtonHover = 0x434A54FF, ButtonPressed = 0x2A2E34FF,
        ButtonText = 0xE8EAEDFF, ButtonShadow = 0x00000040, BevelLight = 0x5A626DFF, BevelDark = 0x0E1014FF,
        CheckBox = 0x1B1E23FF, CheckBorder = 0x7A828DFF, CheckHover = 0x2C3037FF,
        List = 0x1B1E23FF, ListBorder = 0x4A515BFF, ListText = 0xE8EAEDFF,
        ListSelected = 0x3A404AFF, ListSelectedText = 0xE8EAEDFF, ListHover = 0x262A31FF, Separator = 0x30353CFF,
        Track = 0x23272DFF, Thumb = 0x5C6470FF, ThumbHover = 0x77808CFF, Arrow = 0x9AA2ADFF,
        MenuBar = 0x1D2026FF, Menu = 0x2E333AFF, MenuBorder = 0x454B55FF, StatusBar = 0x1D2026FF,
        // A light red (≥ 4.8:1 down to the hovered button), pale yellow on the accent.
        BarText = 0xE8EAEDFF, BarHotkey = 0xFFA8A8FF, BarHover = 0x2C3138FF, BarOpen = 0x3A404AFF, BarBorder = 0x30353CFF,
        CloseButton = 0x00000000, CloseButtonHover = 0xD9443CFF, Icon = 0xA6AEB8FF, IconOnHover = 0xFFFFFFFF,
        Hotkey = 0xFFA8A8FF, HotkeyOnAccent = 0xFFFF80FF, Link = 0x7CB0FFFF,
    };

    /// <summary>
    /// The theme for a configuration value: <c>modern-light</c> / <c>light</c> / <c>modern</c> (and the ids
    /// <c>experimental</c>, <c>experimental-neutral</c>), <c>modern-dark</c> / <c>dark</c> (and <c>experimental-alt</c>,
    /// <c>experimental-warm</c>); null for anything else. The Windows 3.1, Atari ST GEM and macOS families are no
    /// longer built in: they are data-only themes (<c>themes/&lt;id&gt;/theme.json</c>) resolved by <see cref="StyledThemeCatalog"/>
    /// from the themes directory, and their ids are ordinary external ids.
    /// </summary>
    public static StyledTheme? FromId(string? id) => id?.Trim().ToLowerInvariant() switch
    {
        "modern-light" or "light" or "modern" or "experimental" or "experimental-neutral" => Light,
        "modern-dark" or "dark" or "experimental-alt" or "experimental-warm" => Dark,
        _ => null,
    };

    /// <summary>
    /// The canonical ids of the built-in styled themes, in catalog order (classic is not a styled theme: it is the cell
    /// renderer). Only the two Modern fallbacks; every other styled theme is external data.
    /// </summary>
    internal static readonly string[] BuiltInIds = ["modern-light", "modern-dark"];

    /// <summary>The built-in styled themes in catalog order.</summary>
    internal static IEnumerable<StyledTheme> BuiltIns => BuiltInIds.Select(id => FromId(id)!);

    /// <summary>Every id or alias that names a built-in (external themes may not reuse one).</summary>
    internal static bool IsReservedId(string id) =>
        FromId(id) != null || id.Equals("classic", StringComparison.OrdinalIgnoreCase);
}
