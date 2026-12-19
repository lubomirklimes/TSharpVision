using TSharpVision.Drivers.SDL.Gpu.Styled;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// The complete result of loading three fixture themes, written out value by value. A key that the loader maps
/// to the wrong member, drops or takes from the base theme fails here; tests that only compare one load with another
/// cannot see that. When a fixture changes on purpose, change the value here too.
/// </summary>
public sealed class ThemeLiteralRecordTests
{
    [Theory]
    [InlineData("fixture-bevel")]
    [InlineData("fixture-lights")]
    [InlineData("fixture-lights-dark")]
    public void Each_data_theme_resolves_exactly_to_its_written_out_record(string id)
    {
        StyledThemeEntry entry = PackagedThemes.Catalog.Find(id)!;
        Assert.True(entry.IsValid, string.Join("; ", entry.Errors));
        Assert.Empty(entry.Warnings);
        Assert.Equal((StyledThemeSource.External, id), (entry.Source, entry.FolderName));
        StyledTheme actual = entry.Theme!;
        StyledTheme expected = id switch { "fixture-bevel" => Bevel, "fixture-lights" => Lights, _ => LightsDark };

        // Field by field first, for a readable failure ...
        Assert.Equal((expected.Id, expected.Name, expected.Description, expected.IsDark),
            (actual.Id, actual.Name, actual.Description, actual.IsDark));
        foreach (StyledThemeTokens.ColorToken token in StyledThemeTokens.Colors)
            Assert.True(token.Get(expected) == token.Get(actual),
                $"{id} colors.{token.Name}: {token.Get(actual):X8} != {token.Get(expected):X8}");
        Assert.True(expected.CellPalette.SameColors(actual.CellPalette), $"{id} cellPalette: {actual.CellPalette}");
        Assert.Equal(expected.Metrics, actual.Metrics);
        Assert.Equal(expected.Decoration, actual.Decoration);
        Assert.Equal(expected.Typography, actual.Typography);
        Assert.Equal(expected.Logo, actual.Logo);
        // ... then the whole record.
        Assert.Equal(expected, actual);
    }

    private static string? FirstSystemFont(params string[] names) =>
        names.Select(StyledThemePaths.FindSystemFont).FirstOrDefault(path => path is not null);

    private static readonly StyledTheme Bevel = new()
    {
        Id = "fixture-bevel", IsDark = false, Name = "Bevel fixture", BaseId = "modern-light",
        Source = StyledThemeSource.External,
        Description = "Test fixture: raised bevels, square corners, sizing frames, sunken fields and dotted focus, in warm greys and plum.",
        CellPalette = StyledCellPalette.FromRgb(
            0x000000, 0x060078, 0x067D00, 0x067D78, 0x860000, 0x860078, 0x867D00, 0xC6BDB8,
            0x867D78, 0x0600F7, 0x06FC00, 0x06FCF7, 0xFF0000, 0xFF00F7, 0xFFFC00, 0xFFFFFF),
        Desktop = 0xA89C90FF, DesktopPattern = 0xA89C90FF, Panel = 0xC8BFB0FF,
        PanelBorder = 0x000000FF, TitleActive = 0x4B0F52FF, TitleInactive = 0xFFFFFFFF,
        TitleSeparator = 0x000000FF, WindowShadow = 0x00000080, Text = 0x000000FF,
        TextSecondary = 0x45392EFF, TextDisabled = 0x857E70FF, TitleText = 0xFFFFFFFF,
        TitleTextInactive = 0x000000FF, Accent = 0x4B0F52FF, AccentHover = 0x651A6EFF,
        AccentPressed = 0x380A3EFF, OnAccent = 0xFFFFFFFF, FocusRing = 0x000000FF,
        Field = 0xFFFFFFFF, FieldBorder = 0x000000FF, FieldBorderHover = 0x000000FF,
        FieldText = 0x000000FF, Selection = 0x4B0F52FF, SelectionText = 0xFFFFFFFF,
        Caret = 0x000000FF, Button = 0xC8BFB0FF, ButtonBorder = 0x000000FF,
        ButtonBorderHover = 0x000000FF, ButtonHover = 0xD3CABBFF, ButtonPressed = 0xC8BFB0FF,
        ButtonText = 0x000000FF, ButtonShadow = 0x00000000, BevelLight = 0xFFFFFFFF,
        BevelDark = 0x857E70FF, CheckBox = 0xFFFFFFFF, CheckBorder = 0x000000FF,
        CheckHover = 0xF2EDE4FF, List = 0xFFFFFFFF, ListBorder = 0x000000FF,
        ListText = 0x000000FF, ListSelected = 0xC8BFB0FF, ListSelectedText = 0x000000FF,
        ListHover = 0xEEE7DBFF, Separator = 0x857E70FF, Track = 0xE4DCCDFF,
        Thumb = 0xC8BFB0FF, ThumbHover = 0xD3CABBFF, Arrow = 0x000000FF,
        MenuBar = 0xFFFFFFFF, Menu = 0xFFFFFFFF, MenuBorder = 0x000000FF,
        StatusBar = 0xC8BFB0FF, BarText = 0x000000FF, BarHotkey = 0x961410FF,
        BarHover = 0xE3DCCEFF, BarOpen = 0xC8BFB0FF, BarBorder = 0x000000FF,
        CloseButton = 0x00000000, CloseButtonHover = 0xD3CABBFF, Icon = 0x000000FF,
        IconOnHover = 0x000000FF, TrafficClose = 0xFF5F57FF, TrafficMinimize = 0xFEBC2EFF,
        TrafficZoom = 0x28C840FF, TrafficBorder = 0x0000002E, TrafficIcon = 0x000000A0,
        TrafficInactive = 0xD1D1D6FF, Hotkey = 0x961410FF, HotkeyOnAccent = 0xFFE45CFF,
        Link = 0x1B6E3CFF,
        Metrics = new StyledMetrics
        {
            ControlRadius = 5f, BorderWidth = 1f, FocusRingWidth = 1f,
            FocusRingGap = 2f, WindowCloseInset = 0f, WindowZoomInset = 0f,
        },
        Decoration = new StyledDecoration
        {
            Corners = StyledCornerStyle.Square, Buttons = StyledButtonStyle.Bevel,
            Shadows = StyledShadowStyle.None, WindowButtons = StyledWindowButtonStyle.Bevel,
            CheckMark = StyledCheckMarkStyle.Cross, TitleAlignment = StyledTitleAlignment.Center,
            TitleBar = StyledTitleBarStyle.FullRow, TitleFill = StyledTitleFill.Solid,
            WindowFrame = StyledWindowFrameStyle.Sizing, CloseIcon = StyledCloseIcon.Bar,
            ZoomIcon = StyledZoomIcon.Triangle, DefaultButton = StyledDefaultButtonStyle.Border,
            Fields = StyledFieldStyle.Sunken, CheckBoxes = StyledCheckBoxStyle.Plain,
            ScrollBars = StyledScrollBarStyle.Boxed, Arrows = StyledArrowStyle.Triangle,
            Focus = StyledFocusStyle.Dotted, BarHighlight = StyledBarHighlightStyle.Inverse,
            DesktopPattern = StyledDesktopPattern.None, WindowButtonPlacement = StyledWindowButtonPlacement.Frame,
            ListFrame = StyledListFrameStyle.Inset, HotkeyEmphasis = StyledHotkeyEmphasis.Color,
            MenuAttachment = StyledMenuAttachment.OverlappingBorder,
        },
        Typography = new StyledTypography
        {
            RegularPath = FirstSystemFont("micross.ttf", "arial.ttf", "LiberationSans-Regular.ttf", "DejaVuSans.ttf"),
            SizeScale = 0.8f,
            Rendering = StyledTextRendering.Crisp,
            TitleSizeScale = 1f,
            TitleWeight = StyledTitleWeight.Semibold,
            TitleCentering = StyledTitleCentering.Ink,
            TitleOffset = 0f,
        },
    };

    private static readonly StyledTheme Lights = new()
    {
        Id = "fixture-lights", IsDark = false, Name = "Lights fixture", BaseId = "modern-light",
        Source = StyledThemeSource.External,
        Description = "Test fixture: light, rounded, traffic-light window controls on the left, soft shadows, green accent.",
        CellPalette = StyledCellPalette.FromRgb(
            0x251C17, 0x254CA8, 0x2A8735, 0x066E9C, 0xDD000D, 0x8F41A3, 0xA65D02, 0xD7CECE,
            0x746B6B, 0x0677F7, 0x80E28E, 0x60C5F2, 0xFF3828, 0xB54FD6, 0xFFD302, 0xFFFFFF),
        Desktop = 0xD6C6B9FF, DesktopPattern = 0xD6C6B9FF, Panel = 0xECECE7FF,
        PanelBorder = 0xC2BDBDFF, TitleActive = 0xE6E6E1FF, TitleInactive = 0xF5F5F0FF,
        TitleSeparator = 0xD4D0D0FF, WindowShadow = 0x1A0F0A55, Text = 0x1F1F1AFF,
        TextSecondary = 0x645F5FFF, TextDisabled = 0xB2AEAEFF, TitleText = 0x1F1F1AFF,
        TitleTextInactive = 0x736E6EFF, Accent = 0x0B6E4FFF, AccentHover = 0x0E7A58FF,
        AccentPressed = 0x08573EFF, OnAccent = 0xFFFFFFFF, FocusRing = 0x1FA97A80,
        Field = 0xFFFFFFFF, FieldBorder = 0xCBC6C6FF, FieldBorderHover = 0xA49E9EFF,
        FieldText = 0x1F1F1AFF, Selection = 0xBFEBD8FF, SelectionText = 0x000000FF,
        Caret = 0x1F1F1AFF, Button = 0xFFFFFFFF, ButtonBorder = 0xC9C4C4FF,
        ButtonBorderHover = 0xAAA4A4FF, ButtonHover = 0xF7F5F5FF, ButtonPressed = 0xE6E1E1FF,
        ButtonText = 0x1F1F1AFF, ButtonShadow = 0x0000001C, BevelLight = 0xFFFFFFFF,
        BevelDark = 0x938E8EFF, CheckBox = 0xFFFFFFFF, CheckBorder = 0xA09A9AFF,
        CheckHover = 0xF5F2F2FF, List = 0xFFFFFFFF, ListBorder = 0xD4CFCFFF,
        ListText = 0x1F1F1AFF, ListSelected = 0xE1DCDCFF, ListSelectedText = 0x1F1F1AFF,
        ListHover = 0xF5F3F3FF, Separator = 0xE6E2E2FF, Track = 0xF2F0F0FF,
        Thumb = 0xC6C1C1FF, ThumbHover = 0xA49E9EFF, Arrow = 0x827C7CFF,
        MenuBar = 0xF1EFEFFF, Menu = 0xF8F7F7FF, MenuBorder = 0xD0CBCBFF,
        StatusBar = 0xF1EFEFFF, BarText = 0x1F1F1AFF, BarHotkey = 0xA8231CFF,
        BarHover = 0xE6E1E1FF, BarOpen = 0xDAD4D4FF, BarBorder = 0xDAD5D5FF,
        CloseButton = 0x00000000, CloseButtonHover = 0xFF5F57FF, Icon = 0x736E6EFF,
        IconOnHover = 0xFFFFFFFF, TrafficClose = 0xFF5F57FF, TrafficMinimize = 0xFEBC2EFF,
        TrafficZoom = 0x28C840FF, TrafficBorder = 0x0000002E, TrafficIcon = 0x000000A0,
        TrafficInactive = 0xD1D1D6FF, Hotkey = 0xA8231CFF, HotkeyOnAccent = 0xFFFF80FF,
        Link = 0x0A6347FF,
        Metrics = new StyledMetrics
        {
            ControlRadius = 6f, WindowRadius = 10f, MenuRadius = 7f,
            BorderWidth = 1f, FocusRingWidth = 3f, FocusRingGap = 1f,
            WindowCloseInset = 8f, WindowZoomInset = 0f,
        },
        Decoration = new StyledDecoration
        {
            Corners = StyledCornerStyle.Rounded, Buttons = StyledButtonStyle.Flat,
            Shadows = StyledShadowStyle.Soft, WindowButtons = StyledWindowButtonStyle.Traffic,
            CheckMark = StyledCheckMarkStyle.Check, TitleAlignment = StyledTitleAlignment.Center,
            TitleBar = StyledTitleBarStyle.FullRow, TitleFill = StyledTitleFill.Solid,
            WindowFrame = StyledWindowFrameStyle.Hairline, CloseIcon = StyledCloseIcon.Cross,
            ZoomIcon = StyledZoomIcon.Square, DefaultButton = StyledDefaultButtonStyle.Accent,
            Fields = StyledFieldStyle.Flat, CheckBoxes = StyledCheckBoxStyle.Accent,
            ScrollBars = StyledScrollBarStyle.Rounded, Arrows = StyledArrowStyle.Chevron,
            Focus = StyledFocusStyle.Ring, BarHighlight = StyledBarHighlightStyle.Pill,
            DesktopPattern = StyledDesktopPattern.None, WindowButtonPlacement = StyledWindowButtonPlacement.Left,
            ListFrame = StyledListFrameStyle.Inset, HotkeyEmphasis = StyledHotkeyEmphasis.Color,
            MenuAttachment = StyledMenuAttachment.Floating,
        },
        Typography = new StyledTypography
        {
            SizeScale = 1f, Rendering = StyledTextRendering.Smooth,
            TitleWeight = StyledTitleWeight.ActiveSemibold, TitleCentering = StyledTitleCentering.Ink,
            TitleOffset = 0f,
        },
    };

    private static readonly StyledTheme LightsDark = new()
    {
        Id = "fixture-lights-dark", IsDark = true, Name = "Lights dark fixture", BaseId = "modern-dark",
        Source = StyledThemeSource.External,
        Description = "Test fixture: dark, rounded, traffic-light window controls on the left, violet accent.",
        CellPalette = StyledCellPalette.FromRgb(
            0x221916, 0x254B84, 0x347A36, 0x257B82, 0xAE2F23, 0x813C98, 0xA66212, 0xCDC4C4,
            0x69605E, 0x1081F7, 0x64DD76, 0x6ACFF7, 0xFF4232, 0xC557EA, 0xFFD302, 0xF8EFEF),
        Desktop = 0x30231DFF, DesktopPattern = 0x30231DFF, Panel = 0x2E2C2CFF,
        PanelBorder = 0x4F4A4AFF, TitleActive = 0x3D3A3AFF, TitleInactive = 0x2E2C2CFF,
        TitleSeparator = 0x1E1C1CFF, WindowShadow = 0x000000A6, Text = 0xEFECECFF,
        TextSecondary = 0xA8A1A1FF, TextDisabled = 0x666060FF, TitleText = 0xF0EDEDFF,
        TitleTextInactive = 0xA09A9AFF, Accent = 0x8A4FC0FF, AccentHover = 0x8D55C0FF,
        AccentPressed = 0x6F3CA0FF, OnAccent = 0xFFFFFFFF, FocusRing = 0xB98CF099,
        Field = 0x201E1EFF, FieldBorder = 0x544E4EFF, FieldBorderHover = 0x736C6CFF,
        FieldText = 0xEFECECFF, Selection = 0x6A4F86FF, SelectionText = 0xFFFFFFFF,
        Caret = 0xEFECECFF, Button = 0x4C4848FF, ButtonBorder = 0x625C5CFF,
        ButtonBorderHover = 0x7E7777FF, ButtonHover = 0x5A5555FF, ButtonPressed = 0x3E3A3AFF,
        ButtonText = 0xEFECECFF, ButtonShadow = 0x00000059, BevelLight = 0x6E6868FF,
        BevelDark = 0x131111FF, CheckBox = 0x3E3A3AFF, CheckBorder = 0x827A7AFF,
        CheckHover = 0x4B4646FF, List = 0x201E1EFF, ListBorder = 0x4B4646FF,
        ListText = 0xEFECECFF, ListSelected = 0x403A3AFF, ListSelectedText = 0xEFECECFF,
        ListHover = 0x2C2929FF, Separator = 0x3C3838FF, Track = 0x272525FF,
        Thumb = 0x645E5EFF, ThumbHover = 0x817A7AFF, Arrow = 0xA19A9AFF,
        MenuBar = 0x262323FF, Menu = 0x332F2FFF, MenuBorder = 0x504A4AFF,
        StatusBar = 0x262323FF, BarText = 0xEFECECFF, BarHotkey = 0xFFA69EFF,
        BarHover = 0x3A3434FF, BarOpen = 0x4A4444FF, BarBorder = 0x3D3838FF,
        CloseButton = 0x00000000, CloseButtonHover = 0xFF5F57FF, Icon = 0xA8A1A1FF,
        IconOnHover = 0xFFFFFFFF, TrafficClose = 0xFF5F57FF, TrafficMinimize = 0xFEBC2EFF,
        TrafficZoom = 0x28C840FF, TrafficBorder = 0x00000066, TrafficIcon = 0x000000A6,
        TrafficInactive = 0x5A5A5FFF, Hotkey = 0xFFBEB8FF, HotkeyOnAccent = 0xFFFF80FF,
        Link = 0xC0A0FFFF,
        Metrics = new StyledMetrics
        {
            ControlRadius = 6f, WindowRadius = 10f, MenuRadius = 7f,
            BorderWidth = 1f, FocusRingWidth = 3f, FocusRingGap = 1f,
            WindowCloseInset = 8f, WindowZoomInset = 0f,
        },
        Decoration = new StyledDecoration
        {
            Corners = StyledCornerStyle.Rounded, Buttons = StyledButtonStyle.Flat,
            Shadows = StyledShadowStyle.Soft, WindowButtons = StyledWindowButtonStyle.Traffic,
            CheckMark = StyledCheckMarkStyle.Check, TitleAlignment = StyledTitleAlignment.Center,
            TitleBar = StyledTitleBarStyle.FullRow, TitleFill = StyledTitleFill.Solid,
            WindowFrame = StyledWindowFrameStyle.Hairline, CloseIcon = StyledCloseIcon.Cross,
            ZoomIcon = StyledZoomIcon.Square, DefaultButton = StyledDefaultButtonStyle.Accent,
            Fields = StyledFieldStyle.Flat, CheckBoxes = StyledCheckBoxStyle.Accent,
            ScrollBars = StyledScrollBarStyle.Rounded, Arrows = StyledArrowStyle.Chevron,
            Focus = StyledFocusStyle.Ring, BarHighlight = StyledBarHighlightStyle.Pill,
            DesktopPattern = StyledDesktopPattern.None, WindowButtonPlacement = StyledWindowButtonPlacement.Left,
            ListFrame = StyledListFrameStyle.Inset, HotkeyEmphasis = StyledHotkeyEmphasis.Color,
            MenuAttachment = StyledMenuAttachment.Floating,
        },
        Typography = new StyledTypography
        {
            SizeScale = 1f, Rendering = StyledTextRendering.Smooth,
            TitleWeight = StyledTitleWeight.ActiveSemibold, TitleCentering = StyledTitleCentering.Ink,
            TitleOffset = 0f,
        },
    };
}
