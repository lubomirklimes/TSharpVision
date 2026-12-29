using System.Globalization;
using TSharpVision.FontDesigner.Cli;
using TSharpVision.FontDesigner.Dialogs;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Formats;

/// <summary>A format as File > Export offers it.</summary>
internal sealed record ExportFormatChoice(FontFormat Format, string Title, string Note);

/// <summary>What File > Export asked for: the request and whether the metadata sidecar is written too.</summary>
internal sealed record ExportChoice(ExportRequest Request, bool Sidecar);

/// <summary>
/// The model of File > Export, apart from its dialogs so that it can be tested: the formats, the fields and choices
/// of each, the request they make, and writing the result. An export never changes the document, its undo history or
/// whether it is saved.
/// </summary>
internal static class ExportChoices
{
    public static IReadOnlyList<ExportFormatChoice> Formats { get; } =
    [
        new(FontFormat.TrueType, "TrueType, pixel-preserving (.ttf)",
            "Square outlines of every pixel on one grid: exact at whole multiples of the cell height. Keeps the cell, "
            + "baseline, Unicode map and glyph IDs (as glyph names); legacy maps are not kept."),
        new(FontFormat.Raw, "Raw glyph rows (.bin)",
            "Bitmaps without a header. With the metadata sidecar the way back is lossless; without it the cell, "
            + "baseline, Unicode and maps have to be given again."),
        new(FontFormat.Atlas, "PNG atlas (.png)",
            "A grid of glyph cells for programs. With the metadata sidecar the way back is lossless."),
        new(FontFormat.Specimen, "PNG specimen (.png)",
            "A labeled sheet for people: glyphs enlarged on a grid with their IDs. Not meant to be imported."),
        new(FontFormat.Psf1, "PSF1 console font (.psf)",
            "Width 8, 256 or 512 glyphs, with a Unicode table. No baseline, no names."),
        new(FontFormat.Psf2, "PSF2 console font (.psf)",
            "Any cell, any count, with a Unicode table. No baseline, no names."),
        new(FontFormat.Bdf, "BDF bitmap font (.bdf)",
            "Fixed-cell BDF 2.1 with the Unicode map and font properties; glyphs without Unicode get no encoding."),
    ];

    /// <summary>The fields of the format's dialog.</summary>
    public static FormField[] Fields(FontFormat format, TvfFont font) => format switch
    {
        FontFormat.TrueType =>
        [
            new("~F~amily name", font.Metadata.Family, 255), new("~S~tyle", "Regular", 64), new("~V~ersion", "Version 1.000", 64),
        ],
        FontFormat.Raw => [new("~O~rder", "glyphs", 40)],
        FontFormat.Atlas => [new("~C~olumns", "16", 4), new("~S~cale", "1", 2), new("~O~rder", "glyphs", 40)],
        FontFormat.Specimen => [new("~C~olumns", "16", 4), new("~S~cale", "4", 2), new("~O~rder", "glyphs", 40)],
        _ => [],
    };

    /// <summary>The format's one choice; the first is the default.</summary>
    public static string[] Choices(FontFormat format) => format switch
    {
        FontFormat.TrueType => ["Keep glyphs without Unicode", "Leave out glyphs without Unicode"],
        FontFormat.Raw => ["Glyph by glyph, with metadata sidecar", "Glyph by glyph, data only",
            "Row by row (scanline), with metadata sidecar", "Row by row (scanline), data only"],
        FontFormat.Atlas => ["White paper, with metadata sidecar", "Transparent paper, with metadata sidecar", "White paper, image only"],
        FontFormat.Psf1 => ["Unicode table, padded to 256 or 512 glyphs", "Unicode table, exactly 256 or 512 glyphs", "No Unicode table, padded"],
        FontFormat.Psf2 => ["With Unicode table", "Without Unicode table"],
        FontFormat.Bdf => ["Boxes fit the ink", "Boxes are the whole cell"],
        _ => [],
    };

    /// <summary>The note under the fields.</summary>
    public static string Note(FontFormat format) => format switch
    {
        FontFormat.Raw or FontFormat.Atlas or FontFormat.Specimen =>
            "Order: glyphs (by ID), map:NAME (by legacy code) or unicode (by character).",
        _ => "",
    };

    /// <summary>The request the dialog's values make.</summary>
    /// <exception cref="FontEditException">A value that is not valid.</exception>
    public static ExportChoice Request(FontFormat format, IReadOnlyList<string> values, int choice)
    {
        var request = new ExportRequest(format);
        bool sidecar = false;
        switch (format)
        {
            case FontFormat.TrueType:
                request = request with
                {
                    TrueType = new TrueTypeOptions(values[0].Trim(), values[1].Trim(), values[2].Trim(), DropUnmapped: choice == 1),
                };
                break;
            case FontFormat.Raw:
                sidecar = choice is 0 or 2;
                request = request with { Order = Order(values[0]), Raw = new RawLayout(Scanline: choice >= 2), Metadata = sidecar };
                break;
            case FontFormat.Atlas:
                sidecar = choice != 2;
                request = request with
                {
                    Columns = Number(values[0], "Columns", 1, AtlasLayout.MaxColumns),
                    Scale = Number(values[1], "Scale", 1, AtlasLayout.MaxScale),
                    Order = Order(values[2]),
                    Paper = choice == 1 ? null : 0xFFFFFF,
                    Metadata = sidecar,
                };
                break;
            case FontFormat.Specimen:
                request = request with
                {
                    Columns = Number(values[0], "Columns", 1, AtlasLayout.MaxColumns),
                    Scale = Number(values[1], "Scale", 1, AtlasLayout.MaxScale),
                    Order = Order(values[2]),
                };
                break;
            case FontFormat.Psf1:
                request = request with { FillCount = choice != 1, UnicodeTable = choice != 2 };
                break;
            case FontFormat.Psf2:
                request = request with { UnicodeTable = choice == 0 };
                break;
            case FontFormat.Bdf:
                request = request with { TightBoxes = choice == 0 };
                break;
        }
        return new ExportChoice(request, sidecar);

        static int Number(string text, string name, int least, int most) =>
            int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int value) && value >= least && value <= most
                ? value
                : throw new FontEditException($"{name} must be a whole number from {least} to {most}.");
    }

    /// <exception cref="FontEditException">Not glyphs, map:NAME or unicode.</exception>
    public static GlyphOrderSpec Order(string text) => text.Trim() switch
    {
        "glyphs" or "" => GlyphOrderSpec.Ids,
        "unicode" => new GlyphOrderSpec(GlyphOrderKind.Unicode),
        var map when map.StartsWith("map:", StringComparison.Ordinal) && map.Length > 4 => new GlyphOrderSpec(GlyphOrderKind.LegacyMap, map[4..]),
        _ => throw new FontEditException($"The order is glyphs, map:NAME or unicode; not '{text.Trim()}'."),
    };

    /// <summary>The export itself, as a message on refusal.</summary>
    /// <exception cref="FontEditException">The font cannot be written so.</exception>
    public static ExportResult Run(TvfFont font, ExportRequest request)
    {
        try { return FontInterchange.Export(font, request); }
        catch (ConversionRefusedException ex) { throw new FontEditException(ex.Message); }
    }

    /// <summary>A file name to start from: the document's, or the family's, with the format's extension.</summary>
    public static string DefaultName(TvfFont font, string? documentPath, FontFormat format)
    {
        string stem = documentPath != null
            ? Path.Combine(Path.GetDirectoryName(documentPath) ?? "", Path.GetFileNameWithoutExtension(documentPath))
            : new string([.. font.Metadata.Family.Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')]) is { Length: > 0 } family
                ? family
                : "font";
        return stem + FormatNames.Extension(format);
    }

    /// <summary>Where the sidecar of an output goes: beside it, with <c>.json</c> added. The import wizard looks there.</summary>
    public static string SidecarPath(string output) => output + ".json";

    /// <summary>The files an export would write, so that the user can be asked before any of them is replaced.</summary>
    public static IReadOnlyList<string> Targets(string output, ExportResult result) =>
        result.Metadata != null ? [output, SidecarPath(output)] : [output];

    /// <summary>
    /// Writes the file and its sidecar together, or neither. The document's own file is an input and is never
    /// replaced, nor is any .tvf.
    /// </summary>
    /// <exception cref="FontEditException">Not written; nothing was changed.</exception>
    public static void Write(string output, ExportResult result, string? documentPath, bool overwrite)
    {
        string full = Path.GetFullPath(output);
        if (TvfFormat.IsTvfPath(full)) throw new FontEditException("An export does not write .tvf files; use Save as.");
        var files = new OutputFiles();
        if (documentPath != null) files.Read(Path.GetFullPath(documentPath));
        try
        {
            files.Add(output, full, result.Data, FormatNames.Name(result.Report.Format));
            if (result.Metadata != null) files.Add(SidecarPath(output), SidecarPath(full), result.Metadata, "metadata");
            files.Commit(overwrite);
        }
        catch (Exception ex) when (ex is CliFailure or CliUsageException) { throw new FontEditException(ex.Message); }
    }

    /// <summary>What the export kept and lost, for the message after it.</summary>
    public static string Summary(string output, ExportResult result)
    {
        IReadOnlyList<string> lines = [.. result.Report.Text()];
        int losses = result.Report.Losses.Count();
        string head = $"Exported {Path.GetFileName(output)}{(result.Metadata != null ? " and its metadata sidecar" : "")}. "
            + (losses == 0 ? "Nothing was lost." : $"{losses} items are not kept:");
        return head + "\n" + string.Join("\n", lines.Take(6)) + (lines.Count > 6 ? $"\n... {lines.Count - 6} more." : "");
    }
}
