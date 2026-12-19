using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Formats;

/// <param name="Data">The file.</param>
/// <param name="Metadata">The metadata sidecar (RAW and atlas only, when asked for), or null.</param>
/// <param name="Report">What was preserved and what was not.</param>
internal sealed record ExportResult(byte[] Data, byte[]? Metadata, ConversionReport Report);

/// <param name="Font">The imported font, valid TVF.</param>
/// <param name="Report">What was preserved and what was not.</param>
internal sealed record InterchangeResult(TvfFont Font, ConversionReport Report);

/// <summary>The naming and metrics choices of a TrueType export. Null: derived from the font.</summary>
/// <param name="Family">The family name; the font's family.</param>
/// <param name="Style">The subfamily.</param>
/// <param name="Version">The version string, <c>Version 1.000</c> style.</param>
/// <param name="PostScriptName">The PostScript name; made from family and style.</param>
/// <param name="UniqueId">The unique identifier; made from the names and the version.</param>
/// <param name="UnitsPerPixel">Font units per source pixel; chosen so that units per em are at most 2048.</param>
/// <param name="BlankNotdef">A blank .notdef instead of a hollow box.</param>
/// <param name="DropUnmapped">Leave out glyphs without a Unicode entry instead of keeping them, unreachable by character.</param>
internal sealed record TrueTypeOptions(string? Family = null, string Style = "Regular", string Version = "Version 1.000",
    string? PostScriptName = null, string? UniqueId = null, int? UnitsPerPixel = null, bool BlankNotdef = false,
    bool DropUnmapped = false);

/// <summary>Everything an export can be told. Each format reads its own options; the rest are ignored.</summary>
/// <param name="Format">The target format.</param>
/// <param name="Strict">Refuse when anything would be lost, unsupported or unresolved.</param>
/// <param name="Metadata">Also make the metadata sidecar (RAW and atlas).</param>
internal sealed record ExportRequest(FontFormat Format, bool Strict = false, bool Metadata = false)
{
    /// <summary>RAW, atlas and specimen: which glyphs in which order.</summary>
    public GlyphOrderSpec Order { get; init; } = GlyphOrderSpec.Ids;

    /// <summary>RAW: the byte layout. The default is what the <c>rows</c> import profile reads.</summary>
    public RawLayout Raw { get; init; } = new();

    /// <summary>Atlas and specimen: cells in a row.</summary>
    public int Columns { get; init; } = 16;

    /// <summary>Atlas and specimen: image pixels per source pixel. Null: 1 for an atlas, 4 for a specimen.</summary>
    public int? Scale { get; init; }

    /// <summary>Atlas: image pixels between cells.</summary>
    public int Spacing { get; init; }

    /// <summary>Atlas: image pixels around the cells.</summary>
    public int Margin { get; init; }

    /// <summary>Atlas: the ink color, RRGGBB.</summary>
    public int Ink { get; init; } = 0x000000;

    /// <summary>Atlas: the paper color, RRGGBB; null: transparent.</summary>
    public int? Paper { get; init; } = 0xFFFFFF;

    /// <summary>TrueType: naming and metrics.</summary>
    public TrueTypeOptions TrueType { get; init; } = new();

    /// <summary>PSF1: pad the glyph count with blank glyphs to 256 or 512.</summary>
    public bool FillCount { get; init; }

    /// <summary>PSF: write the Unicode table (when the font has Unicode entries).</summary>
    public bool UnicodeTable { get; init; } = true;

    /// <summary>BDF: each glyph's bounding box is its ink, instead of the whole cell.</summary>
    public bool TightBoxes { get; init; } = true;
}

/// <summary>How the pixels of a PNG atlas are told apart without a sidecar.</summary>
internal enum AtlasInk
{
    /// <summary>Transparent paper if there is any, else the darker of the two colors is ink.</summary>
    Auto,
    /// <summary>The darker color (or below the threshold) is ink.</summary>
    Dark,
    /// <summary>The lighter color (or at or above the threshold) is ink.</summary>
    Light,
    /// <summary>Opaque is ink, transparent is paper (alpha at or above the threshold).</summary>
    Alpha,
}

/// <summary>Everything an interchange import can be told. Each format reads its own options.</summary>
/// <param name="Format">The source format.</param>
/// <param name="Strict">Refuse when anything would be lost, unsupported or unresolved.</param>
internal sealed record InterchangeRequest(FontFormat Format, bool Strict = false)
{
    /// <summary>RAW and atlas: the metadata sidecar's bytes, which make every other measure unnecessary.</summary>
    public byte[]? Metadata { get; init; }

    /// <summary>The name of the sidecar, for messages.</summary>
    public string MetadataName { get; init; } = "metadata";

    /// <summary>Rows above the baseline, where the format does not store it (PSF, RAW, atlas).</summary>
    public int? Baseline { get; init; }

    /// <summary>RAW and atlas without a sidecar: the glyph cell.</summary>
    public int? Width { get; init; }

    public int? Height { get; init; }

    /// <summary>RAW and atlas without a sidecar: glyphs to read; 0: all that fit.</summary>
    public int Count { get; init; }

    /// <summary>RAW without a sidecar.</summary>
    public RawLayout Raw { get; init; } = new();

    /// <summary>Atlas without a sidecar: cells in a row; 0: as many as fit across the image.</summary>
    public int Columns { get; init; }

    /// <summary>Atlas without a sidecar: the first cell's image pixel.</summary>
    public int OffsetX { get; init; }

    public int OffsetY { get; init; }

    /// <summary>Atlas without a sidecar: image pixels between cells.</summary>
    public int Spacing { get; init; }

    /// <summary>Atlas without a sidecar: image pixels per source pixel.</summary>
    public int Scale { get; init; } = 1;

    /// <summary>Atlas without a sidecar: which pixels are ink.</summary>
    public AtlasInk Ink { get; init; } = AtlasInk.Auto;

    /// <summary>Atlas: convert non-binary pixels at this level (0-255) instead of refusing them.</summary>
    public int? Threshold { get; init; }
}

/// <summary>The one entry to every export and interchange import, for the editor, the command line and batches.</summary>
internal static class FontInterchange
{
    /// <exception cref="ConversionRefusedException">The font cannot be written in this format with these options, or strict mode refuses.</exception>
    public static ExportResult Export(TvfFont font, ExportRequest request)
    {
        ExportResult result = request.Format switch
        {
            FontFormat.TrueType => TrueTypeExport.Export(font, request.TrueType),
            FontFormat.Raw => RawCodec.Export(font, request.Order, request.Raw, request.Metadata),
            FontFormat.Atlas => AtlasCodec.Export(font, request.Order,
                new AtlasLayout(request.Columns, font.Width, font.Height, request.Scale ?? 1, request.Spacing, request.Margin, request.Ink, request.Paper),
                request.Metadata),
            FontFormat.Specimen => AtlasCodec.Specimen(font, request.Order, request.Columns, request.Scale ?? 4),
            FontFormat.Psf1 => PsfCodec.Export(font, 1, request.FillCount, request.UnicodeTable),
            FontFormat.Psf2 => PsfCodec.Export(font, 2, request.FillCount, request.UnicodeTable),
            _ => BdfCodec.Export(font, request.TightBoxes),
        };
        if (request.Metadata && request.Format is not (FontFormat.Raw or FontFormat.Atlas))
            result.Report.Unsupported("metadata-sidecar", $"{FormatNames.Name(request.Format)} has no metadata sidecar; --metadata is ignored.");
        result.Report.Enforce(request.Strict);
        return result;
    }

    /// <param name="data">The file.</param>
    /// <param name="sourceName">Its name, without a directory, for the family and messages.</param>
    /// <param name="request">The format and its options.</param>
    /// <exception cref="ConversionRefusedException">Not a valid file of the format, inconsistent options, or strict mode refuses.</exception>
    public static InterchangeResult Import(ReadOnlySpan<byte> data, string sourceName, InterchangeRequest request)
    {
        InterchangeResult result;
        try { result = Read(data, sourceName, request); }
        catch (TvfException ex) { throw new ConversionRefusedException($"The import does not make a valid TVF: {ex.Message}."); }
        result.Report.Enforce(request.Strict);
        return result;
    }

    private static InterchangeResult Read(ReadOnlySpan<byte> data, string sourceName, InterchangeRequest request) =>
        request.Format switch
        {
            FontFormat.TrueType => PixelTrueTypeImport.Import(data, sourceName),
            FontFormat.Raw => RawCodec.Import(data, sourceName, request),
            FontFormat.Atlas => AtlasCodec.Import(data, sourceName, request),
            FontFormat.Psf1 or FontFormat.Psf2 => PsfCodec.Import(data, sourceName, request.Baseline),
            FontFormat.Bdf => BdfCodec.Import(data, sourceName),
            _ => throw new ConversionRefusedException($"{FormatNames.Name(request.Format)} cannot be imported."),
        };

    /// <summary>The family name an import uses when the file has none.</summary>
    public static string FamilyFrom(string sourceName) => TSharpVision.FontDesigner.Import.BitmapImport.FamilyFrom(sourceName);
}
