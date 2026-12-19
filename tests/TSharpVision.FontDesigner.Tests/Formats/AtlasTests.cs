using System.Text;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.Formats;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests.Formats;

public sealed class AtlasTests
{
    private static AtlasLayout Layout(TvfFont font, int columns = 16, int scale = 1, int spacing = 0, int margin = 0, int ink = 0,
        int? paper = 0xFFFFFF) => new(columns, font.Width, font.Height, scale, spacing, margin, ink, paper);

    private static InterchangeRequest WithSidecar(byte[] sidecar, int? threshold = null) =>
        new(FontFormat.Atlas) { Metadata = sidecar, MetadataName = "atlas.json", Threshold = threshold };

    [Theory]
    [InlineData(16, 1, 0, 0)]
    [InlineData(2, 1, 0, 0)]
    [InlineData(3, 1, 2, 5)]
    [InlineData(4, 3, 1, 2)]
    [InlineData(1, 3, 0, 1)]
    public void RoundTripsExactlyThroughAtlasAndSidecar(int columns, int scale, int spacing, int margin)
    {
        TvfFont font = InterchangeFonts.Sparse();
        AtlasLayout layout = Layout(font, columns, scale, spacing, margin);
        ExportResult export = AtlasCodec.Export(font, GlyphOrderSpec.Ids, layout, metadata: true);
        Assert.NotNull(export.Metadata);
        Assert.True(export.Report.Lossless, string.Join("; ", export.Report.Text()));

        PngImage image = PngCodec.Decode(export.Data);
        Assert.Equal(layout.ImageWidth, image.Width);
        Assert.Equal(layout.ImageHeight(font.Glyphs.Count), image.Height);
        if (margin > 0) Assert.Equal(0xFFFFFFFFu, image.Argb[0]);

        InterchangeResult import = AtlasCodec.Import(export.Data, "atlas.png", WithSidecar(export.Metadata!));
        InterchangeFonts.AssertSame(font, import.Font);
        Assert.True(import.Report.Lossless);
    }

    [Fact]
    public void DrawsInkAsScaledBlocksAndEverythingElseAsPaper()
    {
        TvfFont font = Synthetic.Font(3, 2, 2, baseline: 2);
        font = FontEdits.SetGlyph(font, 0, Synthetic.Art("#..", "..#"));
        font = FontEdits.SetGlyph(font, 1, Synthetic.Art("...", "..."));
        ExportResult export = AtlasCodec.Export(font, GlyphOrderSpec.Ids, Layout(font, 2, scale: 2, spacing: 1, margin: 1, ink: 0x112233, paper: 0xFFEEDD), false);
        PngImage image = PngCodec.Decode(export.Data);
        Assert.Equal(1 + 6 + 1 + 6 + 1, image.Width);
        Assert.Equal(1 + 4 + 1, image.Height);
        uint ink = 0xFF112233u, paper = 0xFFFFEEDDu;
        var inkAt = new HashSet<(int, int)> { (1, 1), (2, 1), (1, 2), (2, 2), (5, 3), (6, 3), (5, 4), (6, 4) };
        for (int y = 0; y < image.Height; y++)
            for (int x = 0; x < image.Width; x++)
                Assert.Equal(inkAt.Contains((x, y)) ? ink : paper, image.Argb[y * image.Width + x]);
    }

    [Fact]
    public void TransparentPaperUsesAlphaAndRoundTrips()
    {
        TvfFont font = InterchangeFonts.Sparse();
        ExportResult export = AtlasCodec.Export(font, GlyphOrderSpec.Ids, Layout(font, 3, margin: 2, ink: 0xFFFFFF, paper: null), true);
        Assert.Equal(6, export.Data[8 + 8 + 9]);
        PngImage image = PngCodec.Decode(export.Data);
        Assert.Equal(0u, image.Argb[0]);
        Assert.Contains(0xFFFFFFFFu, image.Argb);
        Assert.Contains("\"paper\": \"transparent\"", Encoding.UTF8.GetString(export.Metadata!));
        InterchangeFonts.AssertSame(font, AtlasCodec.Import(export.Data, "a.png", WithSidecar(export.Metadata!)).Font);

        // Without the sidecar, transparent paper makes the opaque color ink.
        InterchangeResult plain = AtlasCodec.Import(export.Data, "a.png",
            new InterchangeRequest(FontFormat.Atlas) { Width = 6, Height = 9, Baseline = 7, OffsetX = 2, OffsetY = 2, Columns = 3, Count = 5 });
        Assert.Equal(font.Glyphs.Values, plain.Font.Glyphs.Values);
    }

    [Fact]
    public void ExportIsDeterministic()
    {
        TvfFont font = InterchangeFonts.Sparse();
        ExportResult a = AtlasCodec.Export(font, GlyphOrderSpec.Ids, Layout(font, 4, 2, 1, 1), true);
        ExportResult b = AtlasCodec.Export(font, GlyphOrderSpec.Ids, Layout(font, 4, 2, 1, 1), true);
        Assert.Equal(a.Data, b.Data);
        Assert.Equal(a.Metadata, b.Metadata);
        Assert.Equal(a.Report.Text(), b.Report.Text());
    }

    [Fact]
    public void WithoutSidecarStrictExportIsRefusedAndWithItAccepted()
    {
        TvfFont font = InterchangeFonts.Sparse();
        var ex = Assert.Throws<ConversionRefusedException>(() => FontInterchange.Export(font, new ExportRequest(FontFormat.Atlas, Strict: true)));
        Assert.Contains("baseline", ex.Message);
        ExportResult ok = FontInterchange.Export(font, new ExportRequest(FontFormat.Atlas, Strict: true, Metadata: true));
        Assert.True(ok.Report.Lossless);
    }

    [Fact]
    public void RefusesSidecarOfAnotherAtlas()
    {
        TvfFont font = InterchangeFonts.Sparse();
        ExportResult a = AtlasCodec.Export(font, GlyphOrderSpec.Ids, Layout(font, 4), true);
        ExportResult b = AtlasCodec.Export(font, GlyphOrderSpec.Ids, Layout(font, 4, paper: 0xFFFFFE), true);
        var ex = Assert.Throws<ConversionRefusedException>(() => AtlasCodec.Import(b.Data, "b.png", WithSidecar(a.Metadata!)));
        Assert.Contains("do not belong together", ex.Message);

        ExportResult raw = RawCodec.Export(font, GlyphOrderSpec.Ids, new RawLayout(), true);
        Assert.Contains("raw file", Assert.Throws<ConversionRefusedException>(() => AtlasCodec.Import(a.Data, "a.png", WithSidecar(raw.Metadata!))).Message);
    }

    [Theory]
    [InlineData("\"version\": 1", "\"version\": 2", "version 2")]
    [InlineData("\"order\":", "\"extra\": 1, \"order\":", "unknown property 'extra'")]
    [InlineData("\"kind\": \"atlas\"", "\"kind\": \"picture\"", "raw or atlas")]
    [InlineData("\"format\": \"tsharpvision-bitmap-interchange\"", "\"format\": \"other\"", "'format'")]
    public void RefusesInvalidSidecars(string find, string replace, string expected)
    {
        TvfFont font = InterchangeFonts.Sparse();
        ExportResult export = AtlasCodec.Export(font, GlyphOrderSpec.Ids, Layout(font, 4), true);
        string json = Encoding.UTF8.GetString(export.Metadata!);
        Assert.Contains(find, json);
        byte[] bad = Encoding.UTF8.GetBytes(json.Replace(find, replace, StringComparison.Ordinal));
        var ex = Assert.Throws<ConversionRefusedException>(() => AtlasCodec.Import(export.Data, "a.png", WithSidecar(bad)));
        Assert.Contains(expected, ex.Message);
        Assert.StartsWith("atlas.json:", ex.Message);
        Assert.Throws<ConversionRefusedException>(() => AtlasCodec.Import(export.Data, "a.png", WithSidecar("{ not json"u8.ToArray())));
    }

    [Theory]
    [InlineData(1, 0, 0, 0, 16)]
    [InlineData(4, 2, 3, 4, 4)]
    [InlineData(3, 1, 1, 0, 3)]
    public void ImportsWithExplicitLayoutWithoutSidecar(int scale, int spacing, int margin, int columnsGiven, int columns)
    {
        TvfFont font = Synthetic.Font(5, 7, 11, baseline: 6);
        ExportResult export = AtlasCodec.Export(font, GlyphOrderSpec.Ids, Layout(font, columns, scale, spacing, margin), false);
        InterchangeResult import = AtlasCodec.Import(export.Data, "my atlas.png", new InterchangeRequest(FontFormat.Atlas)
        {
            Width = 5, Height = 7, Baseline = 6, Scale = scale, Spacing = spacing, OffsetX = margin, OffsetY = margin,
            Columns = columnsGiven, Count = 11,
        });
        Assert.Equal(Enumerable.Range(0, 11), import.Font.Glyphs.Keys);
        Assert.Equal(font.Glyphs.Values, import.Font.Glyphs.Values);
        Assert.Equal(6, import.Font.Baseline);
        Assert.Equal("my atlas", import.Font.Metadata.Family);
        Assert.Contains("PNG atlas", import.Font.Metadata.Source);
        Assert.Empty(import.Font.Unicode);
        Assert.Empty(import.Font.LegacyMaps);
        Assert.Contains(import.Report.Items, i => i is { Category: ConversionCategory.Unresolved, Code: "unicode" });
        Assert.Contains(import.Report.Items, i => i is { Category: ConversionCategory.Defaulted, Code: "glyph-ids" });
        Assert.Contains(import.Report.Items, i => i is { Category: ConversionCategory.Defaulted, Code: "baseline" });
        Assert.Throws<ConversionRefusedException>(() => FontInterchange.Import(export.Data, "a.png", new InterchangeRequest(FontFormat.Atlas, Strict: true)
        {
            Width = 5, Height = 7, Baseline = 6, Scale = scale, Spacing = spacing, OffsetX = margin, OffsetY = margin, Count = 11,
        }));
    }

    [Fact]
    public void ImportsAllWholeCellsWhenCountAndColumnsAreZero()
    {
        TvfFont font = Synthetic.Font(8, 8, 10);
        ExportResult export = AtlasCodec.Export(font, GlyphOrderSpec.Ids, Layout(font, 4), false);
        InterchangeResult import = AtlasCodec.Import(export.Data, "a.png", new InterchangeRequest(FontFormat.Atlas) { Width = 8, Height = 8, Baseline = 7 });
        Assert.Equal(12, import.Font.Glyphs.Count);
        for (int i = 0; i < 10; i++) Assert.Equal(font.Glyphs[i], import.Font.Glyphs[i]);
        Assert.True(import.Font.Glyphs[10].IsBlank && import.Font.Glyphs[11].IsBlank);
    }

    [Fact]
    public void LightInkAndOneColorAtlases()
    {
        TvfFont font = Synthetic.Font(8, 8, 4);
        ExportResult export = AtlasCodec.Export(font, GlyphOrderSpec.Ids, Layout(font, 4, ink: 0xFFFFFF, paper: 0x000000), false);
        var request = new InterchangeRequest(FontFormat.Atlas) { Width = 8, Height = 8, Baseline = 7 };
        Assert.Equal(font.Glyphs.Values, AtlasCodec.Import(export.Data, "a.png", request with { Ink = AtlasInk.Light }).Font.Glyphs.Values);
        Assert.Equal(font.Glyphs.Values.Select(g => g.Inverted()), AtlasCodec.Import(export.Data, "a.png", request).Font.Glyphs.Values);

        byte[] solid = PngCodec.Encode(16, 8, Enumerable.Repeat(0xFF336699u, 128).ToArray(), false);
        InterchangeResult blank = AtlasCodec.Import(solid, "s.png", request);
        Assert.All(blank.Font.Glyphs.Values, g => Assert.True(g.IsBlank));
        Assert.Contains(blank.Report.Items, i => i.Category == ConversionCategory.Defaulted && i.Message.Contains("one color", StringComparison.Ordinal));
    }

    [Fact]
    public void MulticolorIsRefusedWithoutThresholdAndConvertedWithIt()
    {
        // Two 2x2 cells: white paper, black ink, a dark gray and a light gray pixel.
        uint w = 0xFFFFFFFFu, k = 0xFF000000u, dark = 0xFF404040u, light = 0xFFC0C0C0u;
        byte[] png = PngCodec.Encode(4, 2, new uint[] { k, w, dark, w, w, light, w, k }, false);
        var request = new InterchangeRequest(FontFormat.Atlas) { Width = 2, Height = 2, Baseline = 2 };
        var ex = Assert.Throws<ConversionRefusedException>(() => AtlasCodec.Import(png, "a.png", request));
        Assert.Contains("4 colors", ex.Message);
        Assert.Contains("threshold", ex.Message);

        InterchangeResult converted = AtlasCodec.Import(png, "a.png", request with { Threshold = 128 });
        Assert.Equal(Synthetic.Art("#.", ".."), converted.Font.Glyphs[0]);
        Assert.Equal(Synthetic.Art("#.", ".#"), converted.Font.Glyphs[1]);
        Assert.Contains(converted.Report.Items, i => i is { Category: ConversionCategory.Transformed, Code: "threshold" });

        InterchangeResult lightInk = AtlasCodec.Import(png, "a.png", request with { Threshold = 128, Ink = AtlasInk.Light });
        Assert.Equal(Synthetic.Art(".#", "##"), lightInk.Font.Glyphs[0]);

        // Antialiased alpha: by alpha with a threshold.
        byte[] alpha = PngCodec.Encode(2, 1, new uint[] { 0x00000000u, 0x80000000u }, true);
        var alphaRequest = new InterchangeRequest(FontFormat.Atlas) { Width = 2, Height = 1, Baseline = 1, Ink = AtlasInk.Alpha };
        Assert.Throws<ConversionRefusedException>(() => AtlasCodec.Import(alpha, "a.png", alphaRequest));
        Assert.Equal(Synthetic.Art(".#"), AtlasCodec.Import(alpha, "a.png", alphaRequest with { Threshold = 100 }).Font.Glyphs[0]);
        Assert.Equal(Synthetic.Art(".."), AtlasCodec.Import(alpha, "a.png", alphaRequest with { Threshold = 200 }).Font.Glyphs[0]);
    }

    [Fact]
    public void SidecarImportRefusesForeignColorsUnlessThresholded()
    {
        // A sidecar whose hash matches a hand-made image with an off-color pixel.
        TvfFont font = FontEdits.SetGlyph(Synthetic.Font(2, 1, 1, baseline: 1), 0, Synthetic.Art("#."));
        byte[] png = PngCodec.Encode(2, 1, new uint[] { 0xFF202020u, 0xFFFFFFFFu }, false);
        AtlasLayout layout = Layout(font, 1);
        GlyphSlots slots = GlyphOrderSpec.Ids.Resolve(font);
        byte[] sidecar = InterchangeMetadata.Of(font, slots, GlyphOrderSpec.Ids, null, layout, png).ToBytes();
        Assert.Contains("neither the ink nor the paper", Assert.Throws<ConversionRefusedException>(() => AtlasCodec.Import(png, "a.png", WithSidecar(sidecar))).Message);
        InterchangeResult result = AtlasCodec.Import(png, "a.png", WithSidecar(sidecar, threshold: 128));
        Assert.Equal(Synthetic.Art("#."), result.Font.Glyphs[0]);
        Assert.Contains(result.Report.Items, i => i.Category == ConversionCategory.Transformed);
    }

    [Fact]
    public void RefusesNonUniformScaledBlock()
    {
        TvfFont font = FontEdits.SetGlyph(Synthetic.Font(4, 4, 1, baseline: 3), 0, Synthetic.Art("#...", "....", "....", "...."));
        ExportResult export = AtlasCodec.Export(font, GlyphOrderSpec.Ids, Layout(font, 1, scale: 2), false);
        PngImage image = PngCodec.Decode(export.Data);
        image.Argb[1] = 0xFFFFFFFFu; // the top-right pixel of the first 2x2 ink block
        byte[] damaged = PngCodec.Encode(image.Width, image.Height, image.Argb, false);
        var ex = Assert.Throws<ConversionRefusedException>(() => AtlasCodec.Import(damaged, "a.png",
            new InterchangeRequest(FontFormat.Atlas) { Width = 4, Height = 4, Baseline = 3, Scale = 2 }));
        Assert.Contains("part ink and part paper", ex.Message);
    }

    [Fact]
    public void RefusesOutOfBoundsCellsAndMissingMeasures()
    {
        TvfFont font = Synthetic.Font(8, 8, 4);
        byte[] png = AtlasCodec.Export(font, GlyphOrderSpec.Ids, Layout(font, 4), false).Data;
        var request = new InterchangeRequest(FontFormat.Atlas) { Width = 8, Height = 8, Baseline = 7 };
        Assert.Contains("beyond the image", Assert.Throws<ConversionRefusedException>(() => AtlasCodec.Import(png, "a.png", request with { Count = 5 })).Message);
        Assert.Contains("beyond the image", Assert.Throws<ConversionRefusedException>(() => AtlasCodec.Import(png, "a.png", request with { Columns = 5 })).Message);
        Assert.Contains("beyond the image", Assert.Throws<ConversionRefusedException>(() => AtlasCodec.Import(png, "a.png", request with { OffsetX = 1, Columns = 4, Count = 4 })).Message);
        Assert.Contains("--baseline", Assert.Throws<ConversionRefusedException>(() => AtlasCodec.Import(png, "a.png", request with { Baseline = null })).Message);
        Assert.Contains("width and height", Assert.Throws<ConversionRefusedException>(() => AtlasCodec.Import(png, "a.png", request with { Width = null })).Message);
        Assert.Contains("not one cell", Assert.Throws<ConversionRefusedException>(() => AtlasCodec.Import(png, "a.png", request with { Width = 40, Height = 40, Baseline = 1 })).Message);
    }

    [Fact]
    public void ExportRefusesImpossibleLayouts()
    {
        TvfFont font = Synthetic.Font(64, 64, 4);
        Assert.Throws<ConversionRefusedException>(() => AtlasCodec.Export(font, GlyphOrderSpec.Ids, Layout(font, 4, paper: 0), false));
        Assert.Throws<ConversionRefusedException>(() => AtlasCodec.Export(font, GlyphOrderSpec.Ids, Layout(font, 4, scale: 17), false));
        Assert.Contains("larger than", Assert.Throws<ConversionRefusedException>(() =>
            AtlasCodec.Export(font, GlyphOrderSpec.Ids, Layout(font, 4096, scale: 16), false)).Message);
    }

    [Fact]
    public void AtlasInMapOrderWithFillersRoundTripsThroughSidecar()
    {
        TvfFont font = InterchangeFonts.Sparse();
        var order = new GlyphOrderSpec(GlyphOrderKind.LegacyMap, "plain", BlankMissing: true);
        Assert.Throws<ConversionRefusedException>(() => AtlasCodec.Export(font, order, Layout(font, 16), true));
        ExportResult export = AtlasCodec.Export(font, order, Layout(font, 16), false);
        Assert.Contains(export.Report.Items, i => i.Code == "blank-fillers");
        Assert.Contains(export.Report.Items, i => i is { Category: ConversionCategory.Lost, Code: "omitted-glyphs" });
        Assert.Equal(16 * 6, PngCodec.Decode(export.Data).Width);
    }

    [Fact]
    public void SpecimenIsLargerThanTheAtlasAndRefusedUnderStrict()
    {
        TvfFont font = InterchangeFonts.Sparse();
        PngImage atlas = PngCodec.Decode(AtlasCodec.Export(font, GlyphOrderSpec.Ids, Layout(font, 16), false).Data);
        ExportResult specimen = AtlasCodec.Specimen(font, GlyphOrderSpec.Ids, 16, 4);
        Assert.Null(specimen.Metadata);
        Assert.Equal(FontFormat.Specimen, specimen.Report.Format);
        PngImage picture = PngCodec.Decode(specimen.Data);
        Assert.True(picture.Width > atlas.Width && picture.Height > atlas.Height);
        Assert.All(picture.Argb, p => Assert.Equal(0xFFu, p >> 24));
        Assert.Contains(0xFFE4E4E4u, picture.Argb); // the cell background, distinct from paper
        Assert.Contains(0xFF808080u, picture.Argb); // the grid
        Assert.Contains(0xFF000000u, picture.Argb); // ink
        Assert.Contains(specimen.Report.Items, i => i is { Category: ConversionCategory.Unsupported, Code: "specimen" });
        Assert.Equal(specimen.Data, AtlasCodec.Specimen(font, GlyphOrderSpec.Ids, 16, 4).Data);

        Assert.Contains("specimen", Assert.Throws<ConversionRefusedException>(() =>
            FontInterchange.Export(font, new ExportRequest(FontFormat.Specimen, Strict: true))).Message);
        var unicode = new GlyphOrderSpec(GlyphOrderKind.Unicode, Scalars: [0x41, 0x42, 0x43], BlankMissing: true);
        Assert.True(PngCodec.Decode(AtlasCodec.Specimen(font, unicode, 2, 1).Data).Width > 0);
        Assert.Throws<ConversionRefusedException>(() => AtlasCodec.Specimen(font, GlyphOrderSpec.Ids, 0, 4));
    }
}
