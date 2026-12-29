using TSharpVision.Drivers;
using TSharpVision.ThemeDesigner.Views;

namespace TSharpVision.ThemeDesigner.Tests;

/// <summary>A temporary directory per test.</summary>
internal sealed class Workspace : IDisposable
{
    public string Root { get; } = Directory.CreateTempSubdirectory("tsv-designer-test-").FullName;

    public string Themes => Path.Combine(Root, "themes");

    public string Theme(string id, string extra = "", string baseTheme = "modern-light", string? name = null)
    {
        string folder = Path.Combine(Themes, id);
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, "theme.json");
        string more = extra.Length > 0 ? ", " + extra : "";
        File.WriteAllText(file,
            $$"""{ "schemaVersion": 1, "id": "{{id}}", "name": "{{name ?? id}}", "baseTheme": "{{baseTheme}}"{{more}} }""");
        return file;
    }

    public void Dispose()
    {
        try { Directory.Delete(Root, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>TV20e-8d-1b: where the selected row's state is told, since the line under the table is gone.</summary>
internal static class SelectedRow
{
    /// <summary>Its Status column: the error or unsaved mark, then the own-value mark.</summary>
    public static string Status(DesignerHarness h)
    {
        EditorWindow editor = h.Editor;
        return editor.Properties.GetText(editor.Properties.focused, int.MaxValue)[..editor.Columns.Status.Width].TrimEnd();
    }
}

/// <summary>A theme service that lists what is in the staging directory and records each call.</summary>
internal sealed class RecordingService(string directory) : IPresentationThemeService
{
    private HashSet<string> _scanned = [];

    public List<string> Calls { get; } = [];

    public bool Fail { get; set; }

    public IReadOnlyList<PresentationThemeInfo> Themes => [];

    public string ActiveThemeId { get; private set; } = "modern-light";

    public bool CanReloadActive => ActiveThemeId is not ("classic" or "modern-light" or "modern-dark");

    public string? ThemesDirectory => directory;

    public string Status => "";

    public PresentationThemeResult Apply(string themeId)
    {
        Calls.Add("apply " + themeId);
        if (Fail) return new(false, "refused by the test");
        if (themeId is not ("classic" or "modern-light" or "modern-dark") && !_scanned.Contains(themeId))
            return new(false, $"'{themeId}' is not in the list");
        ActiveThemeId = themeId;
        return new(true, $"Theme: {themeId}.");
    }

    public PresentationThemeResult ReloadActive()
    {
        Calls.Add("reload");
        if (Fail) return new(false, "refused by the test");
        Scan();
        return new(true, $"Reloaded: {ActiveThemeId}.");
    }

    public PresentationThemeResult Rescan()
    {
        Calls.Add("rescan");
        Scan();
        return new(true, "Scanned.");
    }

    private void Scan()
    {
        _scanned = [];
        if (!Directory.Exists(directory)) return;
        foreach (string folder in Directory.GetDirectories(directory))
        {
            string file = Path.Combine(folder, "theme.json");
            if (!File.Exists(file)) continue;
            using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(file));
            _scanned.Add(json.RootElement.GetProperty("id").GetString()!);
        }
    }
}
