namespace TSharpVision.FontDesigner;

/// <summary>
/// The Font Designer's commands. Their names and numbers are stable: they identify the actions of the workspace and
/// of the workflows, so do not renumber or reuse one.
/// </summary>
internal static class Cmd
{
    public const ushort
        Startup = 2100,
        New = 2101,
        Open = 2102,
        Import = 2103,
        Save = 2104,
        SaveAs = 2105,
        Properties = 2106,
        CellSize = 2107,
        Undo = 2108,
        Redo = 2109,
        CopyGlyph = 2110,
        PasteGlyph = 2111,
        Duplicate = 2112,
        ClearGlyph = 2113,
        InvertGlyph = 2114,
        AddGlyph = 2115,
        DeleteGlyph = 2116,
        AddUnicode = 2117,
        AddCode = 2118,
        RemoveMapping = 2119,
        SelectMap = 2120,
        NewMap = 2121,
        DeleteMap = 2122,
        ToggleInverse = 2123,
        ToggleView = 2124,
        Reference = 2125,
        CopyFromReference = 2126,
        CopyWithUnicode = 2127,
        SwitchWindow = 2128,
        Czech = 2129,
        HelpContents = 2130,
        HelpImport = 2131,
        HelpMaps = 2132,
        Shortcuts = 2133,
        GettingStarted = 2134,
        CloseFont = 2140,
        ImportReference = 2141,
        Compare = 2142,
        ApplyProfile = 2143,
        Export = 2144;

    /// <summary>The glyph construction commands of the Tools menu.</summary>
    public const ushort
        TransformGlyphs = 2150,
        ComposeGlyph = 2151,
        AccentLetters = 2152,
        GenerateGraphics = 2153,
        ApplyRecipes = 2154,
        CompleteRepertoire = 2155,
        SimilarGlyphs = 2156;

    /// <summary>The import wizard's.</summary>
    public const ushort
        WizardNext = 2180,
        WizardBack = 2181,
        WizardBrowse = 2182,
        PreviewReady = 2183;

    /// <summary>The Compare / Merge workspace's and its review's.</summary>
    public const ushort
        CompareMaps = 2190,
        CompareShow = 2191,
        MergeMissing = 2192,
        MergeReplace = 2193,
        MergeMappings = 2194,
        MergeCopyGlyph = 2195,
        ReviewAllAlike = 2196;

    /// <summary>The commands that the application runs after the event that carried them is cleared.</summary>
    public static bool IsOperation(ushort command) =>
        command is (>= Startup and <= Czech and not (CopyFromReference or CopyWithUnicode))
            or CloseFont or ImportReference or Compare or ApplyProfile or Export or (>= TransformGlyphs and <= SimilarGlyphs);
}
