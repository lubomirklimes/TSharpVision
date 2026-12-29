using System.Text;
using TSharpVision.Drivers.SDL.Gpu.Styled;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// Runs only with <c>TSV_R2B_PRIVATE_THEMES</c> set to a themes directory (read only) and <c>TSV_R2B_OUTPUT</c> to an
/// output folder: the TV20-R2b inventory of local (private) themes. CI never sets them, so CI never depends on them.
/// </summary>
public sealed class PrivateThemesR2bFactAttribute : FactAttribute
{
    public const string ThemesVariable = "TSV_R2B_PRIVATE_THEMES", OutputVariable = "TSV_R2B_OUTPUT";

    public PrivateThemesR2bFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(ThemesVariable)) || string.IsNullOrEmpty(Environment.GetEnvironmentVariable(OutputVariable)))
            Skip = $"Local inventory for the TV20-R2b report: set {ThemesVariable} to a themes directory and {OutputVariable} to an output folder.";
    }
}

/// <summary>
/// TV20-R2b (OD-R2-7, OD-R2-8): reads every theme of a local themes directory without changing it and writes
/// ExpectedPrivateThemeWarnings.csv: each theme's validity, duplicate keys, loader warnings, and the typography rules
/// (rule id, severity, key, declaring theme) with the catalog's messages. Asserts only that no theme repeats a key.
/// </summary>
public sealed class PrivateThemesR2bInventory
{
    [PrivateThemesR2bFact]
    public void Inventory_of_local_themes()
    {
        string root = Environment.GetEnvironmentVariable(PrivateThemesR2bFactAttribute.ThemesVariable)!;
        string output = Environment.GetEnvironmentVariable(PrivateThemesR2bFactAttribute.OutputVariable)!;
        Directory.CreateDirectory(output);

        var notes = new List<string>();
        List<StyledThemeLoadResult> results = StyledThemeCatalog.Scan(root, notes);
        StyledThemeCatalog catalog = StyledThemeCatalog.Build(results, root, notes);
        var defs = results.Where(r => r.IsValid).GroupBy(r => r.Definition!.Id).ToDictionary(g => g.Key, g => g.First().Definition!);

        var csv = new StringBuilder("Folder,Id,Valid,DuplicateKey,Kind,Rule,Severity,Key,DeclaredBy,Message\n");
        var duplicates = new List<string>();
        foreach (string folder in Directory.GetDirectories(root).Where(f => File.Exists(Path.Combine(f, "theme.json"))).Order(StringComparer.Ordinal))
        {
            string name = Path.GetFileName(folder);
            byte[] bytes = File.ReadAllBytes(Path.Combine(folder, "theme.json"));
            string duplicate = StyledThemeJson.FindDuplicateKey(bytes) is { } d ? $"{d.Path} (line {d.Line})" : "";
            if (duplicate.Length > 0) duplicates.Add($"{name}: {duplicate}");

            StyledThemeEntry? entry = catalog.Entries.FirstOrDefault(e => e.FolderName == name);
            string id = entry?.Id ?? "";
            string valid = entry?.IsValid == true ? "yes" : "no";
            void Row(string kind, string rule, string severity, string key, string declaredBy, string message) =>
                csv.Append(string.Join(",", new[] { name, id, valid, duplicate, kind, rule, severity, key, declaredBy, message }.Select(Csv))).Append('\n');

            if (entry == null) { Row("missing", "", "", "", "", "not listed by the catalog"); continue; }
            foreach (string e in entry.Errors) Row("error", "", "Error", KeyOf(e), "", e);
            if (entry.Theme is not { } theme || !defs.TryGetValue(entry.Id, out StyledThemeDefinition? def))
            {
                if (entry.Errors.Count == 0) Row("none", "", "", "", "", "");
                continue;
            }

            IReadOnlyList<StyledTypographyDiagnostic> typography = StyledTypographyDiagnostics.Check(theme, def.Id,
                key => StyledTypographyDiagnostics.DeclaredBy(Chain(def, defs), key));
            var typographyMessages = typography.Select(t => t.Message).ToHashSet(StringComparer.Ordinal);
            foreach (string w in entry.Warnings.Where(w => !typographyMessages.Contains(w)))
                Row("warning", w.Contains("contrast", StringComparison.OrdinalIgnoreCase) ? "contrast" : "loader", "Warning", KeyOf(w), "", w);
            foreach (StyledTypographyDiagnostic t in typography)
                Row("typography", t.Rule, t.Severity.ToString(), t.Property, t.DeclaredBy ?? "", t.Message);
            if (entry.Warnings.Count == 0 && typography.Count == 0) Row("none", "", "", "", "", "");
        }
        File.WriteAllText(Path.Combine(output, "ExpectedPrivateThemeWarnings.csv"), csv.ToString(), new UTF8Encoding(false));
        Assert.Empty(duplicates);
    }

    private static IEnumerable<StyledThemeDefinition> Chain(StyledThemeDefinition def, Dictionary<string, StyledThemeDefinition> defs)
    {
        StyledThemeDefinition? at = def;
        for (int depth = 0; at != null && depth <= StyledThemeCatalog.MaxInheritanceDepth; depth++)
        {
            yield return at;
            at = defs.GetValueOrDefault(at.BaseTheme);
        }
    }

    private static string KeyOf(string message)
    {
        int end = message.IndexOfAny([' ', ':']);
        return end > 0 ? message[..end] : "";
    }

    private static string Csv(string value) =>
        value.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
}
