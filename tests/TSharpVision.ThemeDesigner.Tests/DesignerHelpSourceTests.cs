using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.ThemeDesigner.Editing;
using TSharpVision.ThemeDesigner.HelpSystem;

namespace TSharpVision.ThemeDesigner.Tests;

/// <summary>TV20e-8d-2: the manual's source, held to the Designer's and the driver's tables, and its compiled form.</summary>
public sealed class DesignerHelpSourceTests
{
    private const string Regenerate = "TSV_REGENERATE_DESIGNER_HELP";

    private static string SourcePath([CallerFilePath] string here = "") => Path.GetFullPath(
        Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "tools", "TSharpVision.ThemeDesigner", "Help", "theme-designer.txt"));

    private static string Source() => File.ReadAllText(SourcePath()).ReplaceLineEndings("\n");

    private static Dictionary<string, ushort> Definitions(string source) =>
        Regex.Matches(source, @"^\.topic (\w+)=(\d+)$", RegexOptions.Multiline)
            .ToDictionary(m => m.Groups[1].Value, m => ushort.Parse(m.Groups[2].Value));

    private static THelpCollection Compiled()
    {
        var help = new THelpCollection();
        help.Open(Path.Combine(AppContext.BaseDirectory, "Help", "theme-designer.hlp"));
        return help;
    }

    [Fact]
    public void The_generated_part_is_what_the_tables_give()
    {
        string source = Source();
        string expected = HelpManual.Generate();
        int from = source.IndexOf(HelpManual.GeneratedFrom + "\n", StringComparison.Ordinal);
        if (Environment.GetEnvironmentVariable(Regenerate) == "1")
        {
            string written = from < 0 ? source.TrimEnd('\n') + "\n\n" : source[..from];
            File.WriteAllText(SourcePath(), written + expected);
            return;
        }
        Assert.True(from >= 0 && source[from..] == expected, $"Help/theme-designer.txt is out of date: set {Regenerate}=1 and run this test.");
    }

    [Fact]
    public void Every_constant_is_the_topic_of_that_name_and_number()
    {
        Dictionary<string, ushort> topics = Definitions(Source());
        foreach (FieldInfo field in typeof(HelpTopics).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            if (field.Name is nameof(HelpTopics.HelpWindow) or nameof(HelpTopics.FirstColorGroup) or nameof(HelpTopics.FirstProperty)) continue;
            Assert.Equal((ushort)field.GetRawConstantValue()!, Assert.Contains(field.Name, (IReadOnlyDictionary<string, ushort>)topics));
        }
        Assert.Equal(topics.Count, topics.Values.Distinct().Count());
        Assert.DoesNotContain(HelpTopics.HelpWindow, topics.Values);
        Assert.Equal(THelpViewer.IndexContext, HelpTopics.Index);
    }

    [Fact]
    public void The_manual_has_every_editable_key_with_its_rules()
    {
        Assert.Equal(70, ThemeProperties.Rows.Count(r => r.IsColour && !r.IsCell));
        Assert.Equal(16, ThemeProperties.Rows.Count(r => r.IsCell));
        Assert.Equal(11, ThemeProperties.Rows.Count(r => r.Key.StartsWith("metrics.", StringComparison.Ordinal)));
        Assert.Equal(23, ThemeProperties.Rows.Count(r => r.Key.StartsWith("decoration.", StringComparison.Ordinal)));
        Assert.Equal(15, ThemeProperties.Rows.Count(r => r.Key.StartsWith("typography.", StringComparison.Ordinal)));
        Assert.Equal(5, ThemeProperties.Rows.Count(r => r.Key.StartsWith(ThemeProperties.LogoPrefix, StringComparison.Ordinal)));
        Assert.Equal(1, ThemeProperties.Rows.Count(r => r.IsTyped && r.Group == ThemeProperties.Metadata)); // TV20-R2b: appearance
        Assert.Equal(145, ThemeProperties.Rows.Count); // with id, name, description, baseTheme and appearance
        Assert.Equal(StyledThemeDocument.ColorKeys.Count + StyledThemeDocument.PropertyKeys.Count + 4, ThemeProperties.Rows.Count);

        using THelpCollection help = Compiled();
        foreach (ThemeProperty row in ThemeProperties.Rows)
        {
            ushort context = HelpTopics.ForProperty(row.Key);
            Assert.NotNull(help.FindContext(context));
            string text = string.Concat(Paragraphs(help.GetTopic(context))).Replace('\u00FF', ' ');
            Assert.EndsWith($" - {row.Key}", text.Split('\n')[0]);
            Assert.Contains("Valid values:", text);
            Assert.Contains("Inheritance and reset:", text);
            Assert.Contains("Related:", text);
        }
    }

    [Fact]
    public void Every_group_and_section_has_a_topic()
    {
        using THelpCollection help = Compiled();
        foreach (string group in ThemeProperties.Groups) Assert.NotNull(help.FindContext(HelpTopics.ForGroup(group)));
    }

    [Fact]
    public void Every_compiled_link_leads_to_a_topic_and_every_topic_is_reachable_from_the_index_or_contents()
    {
        Dictionary<string, ushort> topics = Definitions(Source());
        using THelpCollection help = Compiled();
        var reached = new HashSet<int> { HelpTopics.Contents };
        foreach ((string name, ushort context) in topics)
        {
            THelpTopic topic = help.GetTopic(context);
            for (int i = 0; i < topic.GetNumCrossRefs(); i++)
            {
                int target = topic.crossRefs![i]!.@ref;
                Assert.True(target > 0 && help.FindContext(target) != null, $"{name}: link {i} leads nowhere");
                if (context is HelpTopics.Index or HelpTopics.Contents) reached.Add(target);
            }
        }
        Assert.Empty(topics.Where(topic => !reached.Contains(topic.Value)).Select(topic => topic.Key));
    }

    [Fact]
    public void The_index_is_alphabetical_without_collisions_and_names_each_property_twice()
    {
        using THelpCollection help = Compiled();
        THelpTopic index = help.GetTopic(HelpTopics.Index);
        string text = string.Concat(Paragraphs(index)).Replace('ÿ', ' ');
        string[] entries = [.. index.crossRefs!.Select(link => text.Substring(link!.offset, link.length))];
        Assert.Equal(entries.Order(StringComparer.OrdinalIgnoreCase), entries);
        Assert.Equal(entries.Length, entries.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        foreach (ThemeProperty row in ThemeProperties.Rows)
        {
            Assert.Contains(row.Key, entries);
            Assert.Contains(entries, entry => entry.EndsWith($"({row.Key})", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void An_empty_row_in_a_topic_is_a_line_with_one_space()
    {
        // The compiler drops a really empty line, and the paragraphs would touch (an editor that trims does that).
        string[] lines = Source().Split('\n');
        for (int i = 0; i + 1 < lines.Length; i++)
        {
            if (lines[i].Length == 0)
                Assert.True(lines[i + 1].Length == 0 || lines[i + 1].StartsWith(".topic", StringComparison.Ordinal),
                    $"line {i + 1} is empty inside a topic");
        }
    }

    [Fact]
    public void Preformatted_lines_fit_the_help_window_of_an_80_column_screen()
    {
        foreach (string line in Source().Split('\n'))
        {
            if (!line.StartsWith(' ')) continue;
            string shown = Regex.Replace(line, @"\{([^{}:]+)(?::[^{}]+)?\}", "$1");
            Assert.True(shown.Length <= 70, shown);
        }
    }

    [Fact]
    public void The_manual_is_in_American_English()
    {
        Assert.DoesNotMatch(new Regex(
            @"colour|centre|centred|centring|cancelled|behaviour|neighbour|\bgrey|licence|maximise|minimise|serialise|recognise|initialise"
            + @"|optimise|customise|\btowards\b|catalogue|analyse|favour|modelled|labelled|indices", RegexOptions.IgnoreCase), Source());
    }

    private static IEnumerable<string> Paragraphs(THelpTopic topic)
    {
        for (TParagraph? p = topic.paragraphs; p != null; p = p.next) yield return p.Text;
    }
}
