using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Themes;

namespace TSharpVision.ThemeDesigner.Dialogs;

/// <summary>One row of a parent list.</summary>
internal sealed record ParentChoice(PresentationThemeInfo Theme, string Text);

/// <summary>
/// The parents a dialog offers. The runtime lists external themes by id; here built-ins come first, then usable
/// themes, then examples and engine fixtures, then invalid folders (shown, not selectable).
/// </summary>
internal static class ParentChoices
{
    public static IReadOnlyList<ParentChoice> List(string? directory, string? excludeId = null) =>
        StyledThemeDocument.ListBaseThemes(directory)
            .Where(t => t.Id != excludeId)
            .OrderBy(Rank)
            .Select(t => new ParentChoice(t, Describe(t)))
            .ToArray();

    internal static bool IsExample(string id) =>
        id.EndsWith("-example", StringComparison.Ordinal) || id.EndsWith("-fixture", StringComparison.Ordinal);

    private static int Rank(PresentationThemeInfo theme) =>
        theme.Source == PresentationThemeSource.BuiltIn ? 0 : !theme.IsValid ? 3 : IsExample(theme.Id) ? 2 : 1;

    private static string Describe(PresentationThemeInfo theme) => Rank(theme) switch
    {
        0 => $"{theme.Id}  (built-in)",
        2 => $"{theme.Id}  (example)",
        3 => $"{theme.FolderName ?? theme.Id}  [invalid]",
        _ => theme.Id,
    };
}
