using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.ThemeDesigner.Editing;

namespace TSharpVision.ThemeDesigner.Tests;

/// <summary>TV20-R2d: the counts, keys, rules and links in the Designer's documentation, held to the program.</summary>
public sealed class DesignerDocumentationR2dTests
{
    private static string Repository([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    // One line per paragraph, so that a wrapped sentence is found.
    private static string Read(params string[] path) =>
        Regex.Replace(File.ReadAllText(Path.Combine([Repository(), .. path])).ReplaceLineEndings("\n"), @"(?<!\n)\n(?!\n)", " ");

    private static string Manual() => Read("docs", "theme-designer.md");

    private static string Readme() => Read("tools", "TSharpVision.ThemeDesigner", "README.md");

    private static int Count(string section) => StyledThemeDocument.PropertyKeys.Count(k => k.StartsWith(section + ".", StringComparison.Ordinal));

    private static int Colors(string section) => ThemeProperties.Rows.Count(r => r.Key.StartsWith(section + ".", StringComparison.Ordinal));

    [Fact]
    public void The_documented_counts_are_the_formats()
    {
        string manual = Manual(), readme = Readme();
        Assert.Contains($"all {Colors("colors")} `colors` tokens, the {Colors("cellPalette")} `cellPalette` colors, all "
            + $"{Count("metrics")} `metrics`, {Count("decoration")} `decoration` and {Count("typography")} `typography` settings", manual);
        Assert.Contains($"*Decoration* lists all {Count("decoration")} styles", manual);
        Assert.Contains($"The *Typography* group has {Count("typography")} keys", manual);
        Assert.Contains($"all {Colors("colors")} color tokens and the {Colors("cellPalette")} cell-palette colors", readme);
        Assert.Contains($"**Metrics** ({Count("metrics")})", readme);
        Assert.Contains($"**Decoration** ({Count("decoration")})", readme);
        Assert.Contains($"**Typography** ({Count("typography")})", readme);
        Assert.Contains($"**Assets** ({Count("assets")})", readme);
        Assert.Equal(15, Count("typography")); // the integrated help spells this one out
        Assert.Contains("The fifteen keys set", Read("tools", "TSharpVision.ThemeDesigner", "Help", "theme-designer.txt"));
    }

    [Fact]
    public void Every_typography_key_and_metric_is_documented()
    {
        string manual = Manual(), format = Read("docs", "styled-themes.md");
        foreach (string key in StyledThemeDocument.PropertyKeys)
        {
            string name = key[(key.LastIndexOf('.') + 1)..];
            Assert.Matches($"[`.\"]{name}[`\":]", format); // alone, with its section, or in the example
            if (key.StartsWith("typography.", StringComparison.Ordinal)) Assert.Contains($"`{name}`", manual);
        }
    }

    [Fact]
    public void The_renderer_rules_and_the_theme_rules_are_all_listed()
    {
        Assert.All(new[] { "RW01", "RW02", "RW03", "RW04", "RW05" }, id => Assert.Contains($"| {id} |", Manual()));
        string format = Read("docs", "styled-themes.md");
        for (int i = 1; i <= 10; i++) Assert.Contains($"| TW{i:00} |", format);
    }

    [Theory]
    [InlineData("docs/theme-designer.md")]
    [InlineData("docs/styled-themes.md")]
    [InlineData("docs/tools.md")]
    [InlineData("tools/TSharpVision.ThemeDesigner/README.md")]
    public void Links_lead_to_files_and_headings_that_exist(string document)
    {
        string file = Path.Combine(Repository(), document);
        foreach (Match link in Regex.Matches(File.ReadAllText(file), @"\]\((?!https?:)([^)#\s]*)(?:#([^)\s]+))?\)"))
        {
            string target = link.Groups[1].Length == 0 ? file
                : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, link.Groups[1].Value));
            Assert.True(File.Exists(target) || Directory.Exists(target), $"{document}: {link.Value}");
            if (!link.Groups[2].Success) continue;
            var anchors = File.ReadLines(target).Where(l => l.StartsWith('#')).Select(l => Anchor(l.TrimStart('#').Trim()));
            Assert.Contains(link.Groups[2].Value, anchors);
        }
    }

    // GitHub's rule: lower case, punctuation dropped, blanks to hyphens.
    private static string Anchor(string heading) =>
        Regex.Replace(heading.ToLowerInvariant(), @"[^\p{L}\p{N} _-]", "").Replace(' ', '-');
}
