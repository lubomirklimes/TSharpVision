using System.Text.RegularExpressions;
using TSharpVision.Tests.Infrastructure;
using TSharpVision.Tvf;
using Xunit;

namespace TSharpVision.Tests.Graphics;

/// <summary>The C# examples of docs/tvf-format.md are the ones in TvfExamples.cs, which compile, and they do what the page says.</summary>
public sealed class TvfDocumentationTests
{
    [Fact]
    public void Every_example_is_compiled_line_for_line()
    {
        string root = RepositoryLayout.Root(typeof(TvfDocumentationTests).Assembly);
        string code = Lines(File.ReadAllText(Path.Combine(root, "tests/PackageConsumers/TvfConsumer/TvfExamples.cs")));
        string document = File.ReadAllText(Path.Combine(root, "docs/tvf-format.md")).ReplaceLineEndings("\n");
        MatchCollection examples = Regex.Matches(document, "```csharp\n(.*?)```", RegexOptions.Singleline);

        Assert.Equal(3, examples.Count);
        Assert.All(examples, example => Assert.Contains(Lines(example.Groups[1].Value), code));

        static string Lines(string text) => string.Join('\n', text.ReplaceLineEndings("\n").Trim('\n').Split('\n').Select(line => line.Trim()));
    }

    [Fact]
    public void The_examples_create_read_and_change_a_font()
    {
        using var folder = new TempDirectory();
        string first = Path.Combine(folder.Path, "box.tvf"), second = Path.Combine(folder.Path, "boxes.tvf");

        TvfExamples.Create(first);
        TvfExamples.Inspect(first);
        TvfExamples.Change(first, second);

        TvfFont created = TvfFont.Load(first), changed = TvfFont.Load(second);
        Assert.Equal(3, created.Glyphs.Count);
        Assert.Equal(created.GetGlyph('\u25A1'), created.GetLegacyGlyph("raw", 0));
        Assert.Equal(4, changed.Glyphs.Count);
        Assert.Equal(created.GetGlyph('\u25A1'), changed.GetGlyph('\u25A1'));
        Assert.Equal("With a filled box.", changed.Metadata.Description);
    }
}
