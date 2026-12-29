namespace TSharpVision.FontDesigner.HelpSystem;

/// <summary>
/// The manual's help contexts. Each is a <c>.topic</c> of <c>Help/font-designer.txt</c> with the same name and
/// number; a test holds the two to each other. The status line follows the ranges: below 40 the editor, 40 the
/// Welcome, 41-50 the modal workflows.
/// </summary>
internal static class HelpTopics
{
    public const ushort
        Index = 1, // THelpViewer.IndexContext: Alt+I
        Contents = 2,
        Overview = 10,
        Workspace = 11,
        Grid = 12,
        Pixels = 13,
        Mappings = 14,
        Preview = 15,
        Files = 16,
        Import = 17,
        Profiles = 18,
        ProfileFiles = 19,
        Export = 20,
        Outline = 21,
        Reference = 22,
        Diacritics = 23,
        Runtime = 24,
        Shortcuts = 25,
        Rights = 26,
        UsingHelp = 27,
        Compatibility = 28,
        TaskCreate = 30,
        TaskOutline = 31,
        TaskRaw = 32,
        TaskCompare = 33,
        TaskAccents = 34,
        TaskTheme = 35,
        TaskProfile = 36,
        Construction = 37,
        Recipes = 38,
        Completion = 39,
        GettingStarted = 40,
        ImportSource = 41,
        ImportInterpret = 42,
        ImportConfigure = 43,
        ImportDestination = 44,
        Compare = 45,
        MergeReview = 46,
        MapProfile = 47,
        MapSource = 48,
        MapReview = 49,
        MapApply = 50,
        Troubleshooting = 51;

    /// <summary>The help window's own context, for its status line. No topic has it.</summary>
    public const ushort HelpWindow = 65000;
}
