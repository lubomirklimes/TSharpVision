using TSharpVision.ThemeDesigner.Editing;

namespace TSharpVision.ThemeDesigner.HelpSystem;

/// <summary>
/// The manual's help contexts. Each constant is a <c>.topic</c> of <c>Help/theme-designer.txt</c> with the same name
/// and number; a test holds the two to each other. The color groups and the properties are numbered from the
/// Designer's own tables, which also generate those topics.
/// </summary>
internal static class HelpTopics
{
    public const ushort
        Index = 1, // THelpViewer.IndexContext: Alt+I
        Contents = 2,
        Overview = 10,
        GettingStarted = 11,
        NewTheme = 12,
        OpenTheme = 13,
        SaveTheme = 14,
        UnsavedChanges = 15,
        ThemeFiles = 16,
        Inheritance = 17,
        ChangeParent = 18,
        Workspace = 19,
        GroupsAndFind = 20,
        PropertiesTable = 21,
        WholeValues = 22,
        Colors = 23,
        ColorPicker = 24,
        CellPalette = 25,
        CellAttributes = 26,
        PaletteTable = 27,
        Metrics = 28,
        Decoration = 29,
        Frames = 30,
        Controls = 31,
        Menus = 32,
        Typography = 33,
        FontList = 34,
        ImportFont = 35,
        Assets = 36,
        ImportLogo = 37,
        Contrast = 38,
        Validation = 39,
        UndoRedo = 40,
        LivePreview = 41,
        ApplySaved = 42,
        EditorLook = 43,
        Shortcuts = 44,
        Troubleshooting = 45,
        UsingHelp = 46,
        CellFonts = 47,
        TvfFonts = 48,
        ReloadTheme = 49;

    /// <summary>The context of the help window itself, for its status line. No topic has it.</summary>
    public const ushort HelpWindow = 65000;

    public const ushort FirstColorGroup = 100;
    public const ushort FirstProperty = 1000;

    /// <summary>The color groups that have a generated topic; the cell palette has a written one.</summary>
    public static IReadOnlyList<string> ColorGroups { get; } =
        [.. ThemeProperties.Rows.Where(r => r.IsColour && !r.IsCell).Select(r => r.Group).Distinct()];

    private static readonly Dictionary<string, ushort> s_properties = ThemeProperties.Rows
        .Select((row, index) => (row.Key, Context: (ushort)(FirstProperty + index)))
        .ToDictionary(topic => topic.Key, topic => topic.Context, StringComparer.Ordinal);

    /// <summary>The topic of a canonical key, or the workspace's for what is no property.</summary>
    public static ushort ForProperty(string key) => s_properties.GetValueOrDefault(key, Workspace);

    /// <summary>The topic of an entry of the Groups list.</summary>
    public static ushort ForGroup(string group)
    {
        for (int i = 0; i < ColorGroups.Count; i++)
            if (ColorGroups[i] == group) return (ushort)(FirstColorGroup + i);
        return group switch
        {
            ThemeProperties.Metadata => ThemeFiles,
            ThemeProperties.CellPalette => CellPalette,
            PropertyHelp.MetricsGroup => Metrics,
            PropertyHelp.DecorationGroup => Decoration,
            PropertyHelp.FramesGroup => Frames,
            PropertyHelp.ControlsGroup => Controls,
            PropertyHelp.MenusGroup => Menus,
            PropertyHelp.TypographyGroup => Typography,
            PropertyHelp.AssetsGroup => Assets,
            ThemeProperties.Overridden => Inheritance,
            ThemeProperties.Edited => UndoRedo,
            _ => GroupsAndFind,
        };
    }
}
