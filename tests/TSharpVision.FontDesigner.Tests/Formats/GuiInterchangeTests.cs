using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.Formats;
using TSharpVision.FontDesigner.Import;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests.Formats;

/// <summary>The editor's side: the import wizard's new interpretations and the model of File > Export.</summary>
public sealed class GuiInterchangeTests
{
    private static readonly ImportRegistry s_registry = ImportRegistry.CreateDefault();

    private static TvfFont Font() =>
        FontEdits.MapCode(FontEdits.AddMap(FontEdits.SetMetadata(TrueTypeTests.ShapesFont(8, 8, 7),
            new TvfMetadata("Gui Test", "Synthetic.", "", "Public test data")), "raw"), "raw", 0x41, 0);

    private static async Task<ImportOutcome> Run(FontSource source, ImportCandidate candidate, ImportSettings? settings = null) =>
        (await s_registry.RunAsync(source, [new ImportRequest(candidate, settings ?? candidate.Defaults)], CancellationToken.None))[0];

    // ── wizard ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_pixel_TrueType_is_offered_exactly_before_its_outline_rasterization()
    {
        TvfFont font = Font();
        FontSource source = FontSource.Of("font.ttf", FontInterchange.Export(font, new ExportRequest(FontFormat.TrueType)).Data);
        Detection found = s_registry.Detect(source);
        Assert.Equal(["pixel-ttf", "outline"], found.Candidates.Take(2).Select(c => c.Key));
        Assert.Equal(ImportConfidence.Certain, found.Candidates[0].Confidence);
        ImportOutcome outcome = await Run(source, found.Candidates[0]);
        Assert.NotNull(outcome.Result);
        Assert.Equal(font.Glyphs, outcome.Result!.Font.Glyphs);
        Assert.Equal(font.Unicode, outcome.Result.Font.Unicode);
        Assert.Contains(outcome.Result.Notes, n => n.Contains("legacy") || n.Contains("map")); // what was not in the TTF

        // A font of curves gets no pixel entry and no note: it is an outline font.
        Detection sample = s_registry.Detect(FontSource.Of("x.ttf", TrueTypeFixtures.Curvy()));
        Assert.DoesNotContain(sample.Candidates, c => c.Key == "pixel-ttf");
    }

    [Theory]
    [InlineData("psf2", "font.psf", "psf")]
    [InlineData("bdf", "font.bdf", "bdf")]
    public async Task PSF_and_BDF_are_offered_with_certainty_and_import_their_mappings(string formatName, string name, string key)
    {
        FontFormat format = FormatNames.ExportFormat(formatName)!.Value;
        TvfFont font = Font();
        FontSource source = FontSource.Of(name, FontInterchange.Export(font, new ExportRequest(format)).Data);
        ImportCandidate candidate = s_registry.Detect(source).Candidates[0];
        Assert.Equal((key, ImportConfidence.Certain), (candidate.Key, candidate.Confidence));
        ImportOutcome outcome = await Run(source, candidate, candidate.Defaults with { Shape = candidate.Defaults.Shape with { Baseline = 7 } });
        TvfFont result = outcome.Result!.Font;
        Assert.Equal((8, 8, 7), (result.Width, result.Height, result.Baseline));
        foreach ((int scalar, int id) in font.Unicode) Assert.Equal(font.Glyphs[id], result.Glyphs[result.Unicode[scalar]]);
        if (format == FontFormat.Psf2) Assert.Equal(ImportOptionSet.Baseline, candidate.Options);
    }

    [Fact]
    public async Task A_damaged_PSF_is_named_but_fails_with_its_reason()
    {
        byte[] data = FontInterchange.Export(Font(), new ExportRequest(FontFormat.Psf2)).Data;
        FontSource source = FontSource.Of("cut.psf", data[..40]);
        ImportCandidate candidate = s_registry.Detect(source).Candidates[0];
        Assert.Equal(("psf", ImportConfidence.Likely), (candidate.Key, candidate.Confidence));
        Assert.NotNull((await Run(source, candidate)).Error);
    }

    [Theory]
    [InlineData("atlas", "font.png", "atlas:sidecar")]
    [InlineData("raw", "font.bin", "raw:sidecar")]
    public async Task A_sidecar_beside_the_file_makes_the_import_exact(string formatName, string name, string key)
    {
        FontFormat format = FormatNames.ExportFormat(formatName)!.Value;
        using var work = new Workspace();
        TvfFont font = Font();
        ExportResult export = FontInterchange.Export(font, new ExportRequest(format, Metadata: true));
        string path = work.File(name, export.Data);
        work.File(name + ".json", export.Metadata!);
        FontSource source = FontSource.Read(path);
        Assert.NotNull(source.Sidecar);
        Detection found = s_registry.Detect(source);
        ImportCandidate candidate = found.Candidates[0];
        Assert.Equal((key, ImportConfidence.Certain, ImportOptionSet.None), (candidate.Key, candidate.Confidence, candidate.Options));
        TvfFont result = (await Run(source, candidate)).Result!.Font;
        Assert.Equal(font.ToArray(), result.ToArray());

        // Another file's sidecar is no sidecar of this one.
        work.File(name, FontInterchange.Export(FontEdits.Invert(font, 1), new ExportRequest(format)).Data);
        Detection other = s_registry.Detect(FontSource.Read(path));
        Assert.DoesNotContain(other.Candidates, c => c.Key == key);
        Assert.Contains(other.Notes, n => n.Contains("does not describe"));
    }

    [Fact]
    public async Task A_PNG_atlas_without_a_sidecar_is_read_by_the_grid_described()
    {
        TvfFont font = Font();
        byte[] png = FontInterchange.Export(font, new ExportRequest(FontFormat.Atlas) { Columns = 4, Scale = 2, Spacing = 1, Margin = 3 }).Data;
        FontSource source = FontSource.Of("font.png", png);
        ImportCandidate manual = s_registry.Detect(source).Candidates.Single(c => c.Key == "atlas:manual");
        Assert.Equal(ImportOptionSet.Atlas, manual.Options);
        ImportSettings settings = manual.Defaults with
        {
            Shape = new ImportShape(8, 8, font.Glyphs.Count, 7), AtlasColumns = 4, AtlasScale = 2, AtlasSpacing = 1, AtlasX = 3, AtlasY = 3,
        };
        ImportOutcome outcome = await Run(source, manual, settings);
        Assert.True(outcome.Result != null, outcome.Error);
        Assert.Equal(font.Glyphs.Values, outcome.Result!.Font.Glyphs.Values);
        Assert.Contains("columns", settings.Describe(ImportOptionSet.Atlas));
    }

    // ── File > Export ────────────────────────────────────────────────────────

    [Fact]
    public void Every_format_has_a_dialog_whose_defaults_export()
    {
        TvfFont font = Font();
        foreach (ExportFormatChoice choice in ExportChoices.Formats)
        {
            string[] values = [.. ExportChoices.Fields(choice.Format, font).Select(f => f.Value)];
            ExportChoice request = ExportChoices.Request(choice.Format, values, 0);
            Assert.Equal(choice.Format, request.Request.Format);
            ExportResult result = ExportChoices.Run(font, request.Request);
            Assert.NotEmpty(result.Data);
            Assert.Equal(request.Sidecar, result.Metadata != null);
            Assert.Contains(FormatNames.Extension(choice.Format), ExportChoices.DefaultName(font, null, choice.Format));
        }
        Assert.Equal(7, ExportChoices.Formats.Count);
    }

    [Fact]
    public void Dialog_values_are_checked()
    {
        TvfFont font = Font();
        Assert.Throws<FontEditException>(() => ExportChoices.Request(FontFormat.Atlas, ["0", "1", "glyphs"], 0));
        Assert.Throws<FontEditException>(() => ExportChoices.Request(FontFormat.Atlas, ["16", "99", "glyphs"], 0));
        Assert.Throws<FontEditException>(() => ExportChoices.Request(FontFormat.Raw, ["sorted"], 0));
        ExportChoice ttf = ExportChoices.Request(FontFormat.TrueType, ["", "Regular", "Version 1.000"], 0);
        Assert.Throws<FontEditException>(() => ExportChoices.Run(font, ttf.Request)); // an empty family name
        Assert.Throws<FontEditException>(() => ExportChoices.Run(font, ExportChoices.Request(FontFormat.Raw, ["map:none"], 1).Request));
        Assert.True(ExportChoices.Request(FontFormat.TrueType, ["A", "Bold", "Version 2.000"], 1).Request.TrueType.DropUnmapped);
        Assert.Null(ExportChoices.Request(FontFormat.Atlas, ["16", "1", "unicode"], 1).Request.Paper);
        Assert.False(ExportChoices.Request(FontFormat.Psf2, [], 1).Request.UnicodeTable);
        Assert.False(ExportChoices.Request(FontFormat.Bdf, [], 1).Request.TightBoxes);
    }

    [Fact]
    public void Writing_an_export_changes_neither_the_document_nor_its_file()
    {
        using var work = new Workspace();
        string document = work.File("font.tvf", Font().ToArray());
        var session = new FontSession(TvfFont.Load(document), document);
        session.Apply(FontEdits.Invert(session.Current, 2));
        TvfFont before = session.Current;
        bool dirty = session.IsDirty, undo = session.CanUndo;

        ExportChoice choice = ExportChoices.Request(FontFormat.Atlas, ["16", "1", "glyphs"], 0);
        ExportResult result = ExportChoices.Run(session.Current, choice.Request);
        string output = work.At("font.png");
        ExportChoices.Write(output, result, session.FilePath, overwrite: false);
        Assert.True(File.Exists(output) && File.Exists(output + ".json"));
        Assert.Same(before, session.Current);
        Assert.Equal((dirty, undo), (session.IsDirty, session.CanUndo));

        // Replacing needs permission, and neither file is written without the other.
        Assert.Throws<FontEditException>(() => ExportChoices.Write(output, result, session.FilePath, overwrite: false));
        Assert.Equal(["font.png", "font.png.json"], ExportChoices.Targets(output, result).Select(Path.GetFileName));
        // Never the document's own file, and never a .tvf.
        Assert.Throws<FontEditException>(() => ExportChoices.Write(document, result, session.FilePath, overwrite: true));
        Assert.Throws<FontEditException>(() => ExportChoices.Write(work.At("other.tvf"), result, session.FilePath, overwrite: true));
        Assert.Equal(Font().ToArray(), File.ReadAllBytes(document));

        string summary = ExportChoices.Summary(output, result);
        Assert.StartsWith("Exported font.png and its metadata sidecar.", summary);
    }

    [Fact]
    public void Export_is_a_menu_command_of_its_own()
    {
        Assert.True(Cmd.IsOperation(Cmd.Export));
        Assert.Equal(2144, Cmd.Export);
    }
}

/// <summary>A TrueType file that is no pixel font: two advances, made from an export by hand.</summary>
internal static class TrueTypeFixtures
{
    public static byte[] Curvy()
    {
        byte[] file = FontInterchange.Export(TrueTypeTests.ShapesFont(8, 8, 7), new ExportRequest(FontFormat.TrueType)).Data;
        // Two advances make it no pixel font: the first .notdef advance halved (hmtx is long metrics, 4 bytes each).
        int count = System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(4));
        for (int i = 0; i < count; i++)
        {
            int at = 12 + 16 * i;
            if (System.Text.Encoding.ASCII.GetString(file, at, 4) != "hmtx") continue;
            int offset = (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(at + 8));
            int glyph1 = offset + 4;
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(glyph1), 512);
        }
        return file;
    }
}
