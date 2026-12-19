using TSharpVision.Constants;
using TSharpVision.FontDesigner.Dialogs;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.Wizard;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests;

/// <summary>
/// TV20e-8d-4c: the longest reasons, warnings and conflicts at 80x25, for every candidate and every row: what tells
/// the user why must not be cut off.
/// </summary>
public sealed class LongTextLayoutTests
{
    public static TheoryData<string> Sources => ["outline", "png", "1024", "1536", "2048", "4096", "collection", "fake"];

    [Theory]
    [MemberData(nameof(Sources))]
    public void Every_interpretation_shows_its_whole_explanation(string kind)
    {
        using var work = new Workspace();
        byte[] png = new byte[1024];
        ((byte[])[0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10]).CopyTo(png, 0);
        string path = kind switch
        {
            "outline" => Synthetic.RepositoryFile("themes/atari-8/atarcc__.ttf"),
            "png" => work.File("a-picture-with-a-rather-long-file-name.png", png),
            "collection" => work.File("broken.bin", [.. "ttcf"u8, 0, 0]),
            "fake" => work.File("not-a-font.ttf", Synthetic.Noise(1024)),
            _ => work.File("rows.bin", kind == "1536" ? Synthetic.Rows(6, 6, 256) : Synthetic.Noise(int.Parse(kind))),
        };
        using var h = new FontDesignerHarness(columns: 80, rows: 25);
        var problems = new List<string>();

        h.Key(Keys.kbF9).Type(path).Key(Keys.kbAltM).Key(Keys.kbEnter)
            .Do(() =>
            {
                var step = (InterpretStep)h.Modal()!;
                for (int i = 0; i < step.List.range; i++)
                {
                    step.List.Show(step.List.range, i);
                    long until = Environment.TickCount64 + 10_000;
                    while (step.Preview == null && Environment.TickCount64 < until) Thread.Sleep(2);
                    step.List.Show(step.List.range, i);
                    CutOff(step, $"candidate {i}", problems);
                }
                step.List.Show(step.List.range);
            })
            .Key(Keys.kbEnter)
            .WaitFor(() => h.Modal() is ConfigureStep step && step.Preview != null)
            .Do(() => CutOff((ConfigureStep)h.Modal()!, "configure", problems))
            .Key(Keys.kbEsc).Key(Keys.kbAltX).Run();

        Assert.True(problems.Count == 0, string.Join('\n', problems));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Every_difference_and_conflict_shows_its_whole_explanation(int comparedBy)
    {
        var mode = (CompareMode)comparedBy;
        using var work = new Workspace();
        const string map = "a-code-page-with-the-longest-nam"; // 32 characters, the format's limit
        TvfFont donor = FontEdits.SetMetadata(Synthetic.Font(16, 16, 4, 13), new TvfMetadata("A donor with a rather long family name"));
        donor = FontEdits.SetGlyph(donor, 3, TvfGlyph.Create(16, 16, (x, y) => (x, y) == (7, 8))); // fits an 8x8 cell
        foreach ((int scalar, int id) in new[] { (0x41, 0), (0x391, 0), (0x410, 0), (0x10FFFD, 1), (0x10D, 2), (0x42, 3) })
            donor = FontEdits.MapScalar(donor, scalar, id);
        donor = FontEdits.AddMap(donor, map);
        for (int id = 0; id < 4; id++) donor = FontEdits.MapCode(donor, map, 0x80 + id, id);
        for (int id = 0; id < 4; id++) donor = FontEdits.MapCode(donor, map, id, id);

        TvfFont target = FontEdits.SetMetadata(Synthetic.Font(8, 8, 3), new TvfMetadata("A working font with a rather long name"));
        foreach ((int scalar, int id) in new[] { (0x41, 0), (0x5A, 0), (0x39B, 0), (0x10FFFC, 1), (0x44, 2) })
            target = FontEdits.MapScalar(target, scalar, id);
        target = FontEdits.ToggleInverse(FontEdits.AddMap(target, map), map);
        target = FontEdits.MapCode(FontEdits.MapCode(target, map, 0, 0), map, 1, 0);

        string from = work.File("a-donor-with-a-rather-long-file-name.tvf", TvfWriter.Write(donor));
        string to = work.File("working.tvf", TvfWriter.Write(target));
        using var h = new FontDesignerHarness(to, columns: 80, rows: 25);
        var problems = new List<string>();

        h.Key(Keys.kbF7).Type(from).Key(Keys.kbEnter).Key(Keys.kbShiftF7).Key(Keys.kbAltB);
        for (int i = 0; i < (int)mode; i++) h.Key(Keys.kbRight);
        h.Do(() =>
        {
            var compare = (CompareDialog)h.Modal()!;
            Assert.Equal(mode, compare.Comparison.Scope.Mode);
            for (int i = 0; i < compare.List.range; i++)
            {
                compare.List.Show(compare.List.range, i);
                CutOff(compare, $"row {i}", problems);
            }
            int different = compare.Shown.ToList().FindIndex(row => row.State == CompareState.Different);
            compare.List.Show(compare.List.range, Math.Max(0, different));
        });

        void EachItem(string operation) => h.Do(() =>
        {
            if (h.Modal() is not MergeReviewDialog review) return;
            for (int i = 0; i < review.Items.range; i++)
            {
                review.Items.Show(review.Items.range, i);
                CutOff(review, $"{operation} {i}", problems);
            }
        });

        h.Key(Keys.kbAltM);
        EachItem("copy missing");
        h.Key(Keys.kbEsc).Key(Keys.kbAltR);
        EachItem("replace");
        h.Key(Keys.kbEsc).Key(Keys.kbAltP).Key(Keys.kbDown).Key(Keys.kbEnter);
        EachItem("merge map");
        h.Key(Keys.kbEsc).Key(Keys.kbEsc).Key(Keys.kbAltX).Run();

        Assert.True(problems.Count == 0, string.Join('\n', problems.Distinct()));
    }

    [Theory]
    [InlineData("atari8-standard")]
    [InlineData("atari8-international")]
    [InlineData("printable-ascii")]
    [InlineData("cp852")]
    [InlineData("longest")]
    [InlineData("invalid")]
    public void Every_profile_and_every_mapping_row_shows_its_whole_explanation(string id)
    {
        using var work = new Workspace();
        TvfFont font = MappingTest.ScreenImport();
        if (id == "longest")
        {
            // Another cell, another count and a map of the longest name, so that all three mismatches show.
            font = FontEdits.AddMap(FontEdits.Duplicate(FontEdits.Resize(font, 10, 10, 8), 0).Font, "a-code-page-with-the-longest-nam");
            font = FontEdits.MapScalar(FontEdits.RemoveMap(font, "raw"), 0x41, 5);
        }
        string path = work.File("font.tvf", TvfWriter.Write(font));
        string custom = work.File("custom.json", System.Text.Encoding.UTF8.GetBytes(LongestProfile()));
        work.File("broken-with-a-rather-long-file-name.tvmap.json", System.Text.Encoding.UTF8.GetBytes(
            LongestProfile().Replace("\"codes\": \"41\"", "\"codes\": \"4G\"")));
        using var h = new FontDesignerHarness(path, columns: 80, rows: 25);
        var problems = new List<string>();

        h.Do(() =>
        {
            if (id == "invalid") h.App.Profiles.Folder = work.Root;
            if (id == "longest") h.App.Profiles.Open(custom);
        });
        h.Key(Keys.kbShiftF8).Do(() =>
        {
            var step = (ProfileStep)h.Modal()!;
            CutOff(step, "profile", problems);
            int found = -1;
            for (int i = 0; i < step.List.range; i++)
            {
                step.List.Show(step.List.range, i);
                CutOff(step, $"profile {i}", problems);
                string? shown = step.Highlighted?.Profile?.Id;
                if (shown == id || (id == "longest" && shown == "longest-profile")) found = i;
            }
            if (found >= 0) step.List.Show(step.List.range, found);
        });
        if (id == "invalid")
        {
            h.Key(Keys.kbEsc).Key(Keys.kbAltX).Run();
        }
        else
        {
            h.Key(Keys.kbEnter).Do(() =>
                {
                    var step = (MatchStep)h.Modal()!;
                    for (int i = step.List.range - 1; i >= 0; i--)
                    {
                        step.List.Show(step.List.range, i);
                        CutOff(step, $"source {i}", problems);
                    }
                    if (step.MismatchList.Count > 0) step.Override.Press(0);
                    CutOff(step, "confirmed", problems);
                })
                .Key(Keys.kbEnter).Do(() =>
                {
                    var step = (MappingReviewStep)h.Modal()!;
                    for (int i = 0; i < step.List.range; i++)
                    {
                        step.List.Show(step.List.range, i);
                        CutOff(step, $"row {i}", problems);
                    }
                })
                .Key(Keys.kbEsc).Key(Keys.kbAltX).Run();
        }

        Assert.True(problems.Count == 0, string.Join('\n', problems.Distinct()));
    }

    /// <summary>Each text at the length the reader still takes.</summary>
    private static string LongestProfile()
    {
        static string Words(int length) => string.Concat(Enumerable.Repeat("longish ", length / 8 + 1))[..(length - 1)] + "x";

        return $$"""
            { "schemaVersion": 1, "id": "longest-profile", "name": "{{Words(48)}}", "description": "{{Words(200)}}",
              "completeness": { "status": "partial", "note": "{{Words(120)}}" }, "layout": "{{Words(60)}}",
              "source": { "space": "legacyCode", "maps": ["a-first-map-name-of-some-length", "a-second-map-name-of-length"] },
              "transform": { "name": "{{Words(60)}}", "segments": [{ "codes": "0-FF", "to": "0" }] },
              "expected": { "width": 8, "height": 8, "glyphs": 128 },
              "entries": [
                { "codes": "41", "unicode": "U+0041", "aliases": [{ "unicode": "U+0391", "intent": "{{Words(120)}}" }] },
                { "codes": "42", "status": "unresolved", "reason": "{{Words(160)}}" },
                { "codes": "43", "status": "control", "reason": "{{Words(160)}}", "unicode": "U+2191" },
                { "codes": "44-50", "status": "inverse", "reason": "{{Words(160)}}" }] }
            """;
    }

    private static void CutOff(TGroup screen, string state, List<string> problems)
    {
        screen.ForEachView(view =>
        {
            if (view is not TStaticText text || view is TLabel) return;
            text.GetText(out string shown);
            int rows = 0;
            foreach (string line in shown.TrimEnd('\n').Split('\n'))
            {
                if (shown.Length == 0) break;
                rows++;
                int used = 0;
                foreach (string word in line.Split(' '))
                {
                    int wanted = used == 0 ? word.Length : used + 1 + word.Length;
                    if (wanted <= view.size.x) used = wanted;
                    else
                    {
                        rows++;
                        used = word.Length;
                    }
                }
            }
            if (rows > view.size.y) problems.Add($"{state}: {rows} rows in {view.size.x}x{view.size.y}: '{shown}'");
        });
    }
}
