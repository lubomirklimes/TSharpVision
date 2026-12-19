using TSharpVision.Tvf;

/// <summary>
/// The C# examples of docs/tvf-format.md, line for line. TvfDocumentationTests compares and runs them; TvfConsumer runs
/// them from the packages.
/// </summary>
internal static class TvfExamples
{
    public static void Create(string path)
    {
        // 8x8 pixels with 7 rows above the baseline.
        var builder = new TvfFontBuilder(8, 8, 7, new TvfMetadata("Box Demo", Attribution: "Public domain"));

        // A glyph from its rows, bit 7 on the left, or from a function of x and y.
        int box = builder.AddGlyph(TvfGlyph.FromRows(8, 8, [0xFF, 0x81, 0x81, 0x81, 0x81, 0x81, 0x81, 0xFF]));
        int dot = builder.AddGlyph(TvfGlyph.Create(8, 8, (x, y) => x is 3 or 4 && y is 3 or 4));

        // Only this map decides what a text shows.
        builder.MapUnicode('\u25A1', box);
        builder.MapUnicode('\u00B7', dot);
        builder.MapUnicode(' ', builder.AddGlyph(TvfGlyph.Blank(8, 8)));

        // The codes of an old character set are apart from it.
        builder.SetLegacyMap(new TvfLegacyMap("raw", entries: [new(0, box), new(1, dot)]));

        TvfFont font = builder.Build();
        font.Save(path);
    }

    public static void Inspect(string path)
    {
        TvfFont font;
        try
        {
            font = TvfFont.Load(path);
        }
        catch (TvfException ex)
        {
            Console.WriteLine($"Not a valid TVF font: {ex.Message}.");
            return;
        }

        Console.WriteLine($"{font.Metadata.Family}: {font.Width}x{font.Height}, baseline {font.Baseline}, {font.Glyphs.Count} glyphs");
        if (font.GetGlyph('\u25A1') is { } glyph) // null: the font does not have this character
        {
            for (int y = 0; y < glyph.Height; y++)
                Console.WriteLine(string.Concat(Enumerable.Range(0, glyph.Width).Select(x => glyph[x, y] ? '#' : '.')));
        }
    }

    public static void Change(string path, string newPath)
    {
        TvfFont font = TvfFont.Load(path);

        TvfFontBuilder builder = font.ToBuilder();
        builder.Metadata = font.Metadata with { Description = "With a filled box." };
        builder.MapUnicode('\u25A0', builder.AddGlyph(TvfGlyph.Create(8, 8, (_, _) => true)));

        using FileStream stream = File.Create(newPath); // or any other stream
        builder.Build().Save(stream);
    }
}
