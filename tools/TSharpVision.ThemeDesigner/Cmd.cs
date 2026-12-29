namespace TSharpVision.ThemeDesigner;

/// <summary>The designer's commands.</summary>
internal static class Cmd
{
    public const ushort
        Startup = 2000,
        New = 2001,
        Open = 2002,
        Save = 2003,
        SaveAs = 2004,
        CloseTheme = 2005,
        Preview = 2006,
        ClosePreview = 2007,
        Reset = 2008,
        ChangeParent = 2009,
        Revert = 2010,
        LookLight = 2011,
        LookDark = 2012,
        LookClassic = 2013,
        Shortcuts = 2014,
        Find = 2015,
        Browse = 2016,
        ListParents = 2017,
        Sample = 2018,
        SampleDisabled = 2019,
        Choose = 2020,
        About = 2021,
        MoveUp = 2022,
        MoveDown = 2023,
        CellFont = 2024,
        MakeOwn = 2025,
        ImportFont = 2026,
        Undo = 2027,
        Redo = 2028,
        Logo = 2029,
        ImportLogo = 2030,
        Palette = 2031,
        PickerReset = 2032,
        PickerPrevious = 2033,
        PickerNext = 2034,
        PaletteEdit = 2035,
        PaletteShow = 2036,
        LivePreview = 2037,
        Switch = 2038,
        EditValue = 2039,
        WholeValue = 2040,
        ThemePath = 2041,
        CopyValue = 2042,
        CopyParent = 2043,
        Spacer = 2044, // never enabled
        HelpContents = 2045,
        HelpIndex = 2046,
        HelpSearch = 2047,
        TypographyDetails = 2048,
        Reload = 2049,
        WholeMessage = 2050;

    /// <summary>The commands that need an open theme. Undo and Redo need a step of its history as well.</summary>
    public static readonly ushort[] NeedTheme =
    [
        Save, SaveAs, Reload, CloseTheme, Preview, LivePreview, Switch, Reset, ChangeParent, Revert, Find, Choose, EditValue,
        WholeValue, WholeMessage, ThemePath, About, Logo, Palette,
    ];
}
