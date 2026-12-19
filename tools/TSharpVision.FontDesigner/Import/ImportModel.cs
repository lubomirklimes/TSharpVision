using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.InteropServices;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Import;

/// <summary>
/// An immutable snapshot of the file being imported. Detectors and import jobs share it: nobody has a file position,
/// and a file that changes on disk meanwhile changes nothing here.
/// </summary>
internal sealed class FontSource
{
    /// <summary>The most any importer takes; each has its own lower limit where it needs one.</summary>
    public const int MaxBytes = OutlineImport.MaxSourceBytes;

    private FontSource(string name, ImmutableArray<byte> bytes)
    {
        Name = name;
        Bytes = bytes;
        Extension = Path.GetExtension(name).ToLowerInvariant();
    }

    /// <summary>The file name, without a directory.</summary>
    public string Name { get; }

    /// <summary>The extension in lowercase, with its period. A hint only, never the proof of a format.</summary>
    public string Extension { get; }

    public ImmutableArray<byte> Bytes { get; }

    public int Length => Bytes.Length;

    public ReadOnlySpan<byte> Span => Bytes.AsSpan();

    /// <summary>
    /// A metadata sidecar found beside the file (its name with <c>.json</c> added), as RAW and atlas exports write it,
    /// or null. Read with the file, into the same snapshot.
    /// </summary>
    public FontSidecar? Sidecar { get; private init; }

    /// <exception cref="FontImportException">Unreadable or too large.</exception>
    public static FontSource Read(string path)
    {
        var source = new FontSource(Path.GetFileName(path), ImmutableCollectionsMarshal.AsImmutableArray(ReadBytes(path, MaxBytes)));
        string sidecar = path + ".json";
        if (!File.Exists(sidecar)) return source;
        try
        {
            return source.WithSidecar(Path.GetFileName(sidecar), ReadBytes(sidecar, Formats.InterchangeMetadata.MaxBytes));
        }
        catch (FontImportException) { return source; } // an unreadable sidecar is no sidecar; the file itself is still offered
    }

    public static FontSource Of(string name, ReadOnlySpan<byte> bytes) => new(name, [.. bytes]);

    /// <summary>The same file, with a sidecar.</summary>
    public FontSource WithSidecar(string name, ReadOnlySpan<byte> bytes) =>
        new(Name, Bytes) { Sidecar = new FontSidecar(name, [.. bytes]) };

    /// <summary>A file's content, never more than <paramref name="limit"/> bytes.</summary>
    /// <exception cref="FontImportException">Unreadable or too large.</exception>
    public static byte[] ReadBytes(string path, int limit)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > limit) throw new FontImportException($"The file is larger than {limit >> 20} MiB.");
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            return bytes;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new FontImportException($"The file cannot be read: {ex.Message}", ex);
        }
    }
}

/// <summary>A sidecar file read with a source.</summary>
internal sealed record FontSidecar(string Name, ImmutableArray<byte> Bytes);

/// <summary>How much the content itself says for an interpretation.</summary>
internal enum ImportConfidence
{
    /// <summary>A signature and a consistent structure.</summary>
    Certain,
    /// <summary>A signature, but something in the structure is missing or wrong.</summary>
    Likely,
    /// <summary>The bytes are compatible with it. That is no proof that they are a font.</summary>
    Possible,
    /// <summary>Nothing speaks for it: the user describes the layout.</summary>
    Manual,
}

/// <summary>Which settings a candidate takes from the user.</summary>
internal enum ImportOptionSet
{
    /// <summary>None: the format or profile has them.</summary>
    None,
    /// <summary>Cell, count, baseline, offset, layout and bit order.</summary>
    Raw,
    /// <summary>Cell, count and baseline of a profile with a fixed layout.</summary>
    Measures,
    /// <summary>Cell, baseline, size, ranges and rendering.</summary>
    Outline,
    /// <summary>Cell, count and baseline, and where the cells of a PNG atlas are and which pixels are ink.</summary>
    Atlas,
    /// <summary>Only the baseline, for a format that stores everything else (PSF).</summary>
    Baseline,
}

/// <summary>Every explicit option of an import. An importer reads those of its option set.</summary>
/// <param name="Shape">The measures. A raw count of 0 means as many as fit.</param>
internal sealed record ImportSettings(ImportShape Shape)
{
    public int Offset { get; init; }

    public ImportLayout Layout { get; init; }

    public BitOrder BitOrder { get; init; }

    public float PointSize { get; init; }

    public OutlineRendering Rendering { get; init; }

    public string Ranges { get; init; } = OutlineOptions.DefaultRanges;

    /// <summary>Atlas: cells in a row; 0 as many as fit.</summary>
    public int AtlasColumns { get; init; }

    /// <summary>Atlas: image pixels per glyph pixel.</summary>
    public int AtlasScale { get; init; } = 1;

    /// <summary>Atlas: image pixels between cells.</summary>
    public int AtlasSpacing { get; init; }

    /// <summary>Atlas: the first cell's top left pixel.</summary>
    public int AtlasX { get; init; }

    public int AtlasY { get; init; }

    /// <summary>Atlas: which pixels are ink.</summary>
    public Formats.AtlasInk AtlasInk { get; init; }

    /// <summary>Atlas: the level from which a pixel is ink when the image has more than two colors; 0 refuses such images.</summary>
    public int AtlasThreshold { get; init; }

    public string Describe(ImportOptionSet options)
    {
        (int width, int height, int count, int baseline) = Shape;
        string cell = $"{width}x{height}, baseline {baseline}";
        string glyphs = count == 0 ? "all glyphs that fit" : $"{count} glyphs";
        return options switch
        {
            ImportOptionSet.Outline => string.Create(CultureInfo.InvariantCulture,
                $"{cell}, size {(PointSize == 0 ? "automatic" : $"{PointSize} px")}, {Rendering}"),
            ImportOptionSet.Raw => $"{cell}, {glyphs}, offset {Offset}, "
                + $"{(Layout == ImportLayout.GemForm ? "row by row" : "glyph by glyph")}, "
                + $"bit {(BitOrder == BitOrder.LeastSignificantFirst ? 0 : 7)} left",
            ImportOptionSet.Measures => $"{cell}, {glyphs}",
            ImportOptionSet.Baseline => $"baseline {baseline}",
            ImportOptionSet.Atlas => $"{cell}, {glyphs}, {(AtlasColumns == 0 ? "columns that fit" : $"{AtlasColumns} columns")}, "
                + $"scale {AtlasScale}, spacing {AtlasSpacing}, origin {AtlasX},{AtlasY}, ink {AtlasInk.ToString().ToLowerInvariant()}"
                + (AtlasThreshold > 0 ? $", threshold {AtlasThreshold}" : ""),
            _ => "as stored",
        };
    }
}

/// <summary>One interpretation of a source, as a detector proposes it.</summary>
/// <param name="ImporterId">The importer that turns it into a font.</param>
/// <param name="Key">Stable and unique within one detection.</param>
/// <param name="Title">Its name in the list, generic.</param>
/// <param name="Confidence">What the content says for it.</param>
/// <param name="Reason">Why it is proposed.</param>
/// <param name="Options">What the user may set.</param>
/// <param name="Defaults">The settings it starts with.</param>
/// <param name="Warnings">What to check before accepting it.</param>
internal sealed record ImportCandidate(string ImporterId, string Key, string Title, ImportConfidence Confidence,
    string Reason, ImportOptionSet Options, ImportSettings Defaults, IReadOnlyList<string> Warnings);

/// <param name="Candidates">The interpretations.</param>
/// <param name="Notes">What was seen that is no interpretation, for example a format that is not supported.</param>
internal sealed record Detection(IReadOnlyList<ImportCandidate> Candidates, IReadOnlyList<string> Notes)
{
    public static Detection Nothing { get; } = new([], []);
}

/// <summary>Looks at a source cheaply and changes nothing.</summary>
internal interface IFontDetector
{
    string Name { get; }

    Detection Detect(FontSource source);
}

/// <summary>
/// Turns one accepted interpretation into a font of its own. It runs on a worker and knows no document.
/// </summary>
internal interface IFontImporter
{
    string Id { get; }

    /// <exception cref="FontImportException">The source does not fit the settings.</exception>
    ImportedFont Import(FontSource source, ImportSettings settings, CancellationToken cancel);
}

/// <param name="Font">The temporary font.</param>
/// <param name="Notes">What the import found, such as clipped glyphs.</param>
internal sealed record ImportedFont(TvfFont Font, IReadOnlyList<string> Notes);

/// <summary>Where an imported font came from.</summary>
internal sealed record ImportProvenance(string FileName, string ImporterId, ImportConfidence Confidence,
    ImportOptionSet Options, ImportSettings Settings, int Width, int Height, int Glyphs)
{
    public override string ToString() =>
        $"Source: {FileName}\nImporter: {ImporterId}, {Confidence}\nGlyphs: {Glyphs} of {Width}x{Height}\n"
        + $"Settings: {Settings.Describe(Options)}";
}

/// <summary>A candidate with the settings to import it with.</summary>
internal sealed record ImportRequest(ImportCandidate Candidate, ImportSettings Settings)
{
    public ImportRequest(ImportCandidate candidate) : this(candidate, candidate.Defaults) { }
}

/// <summary>What became of one job: a font, a reason, or canceled.</summary>
internal sealed record ImportOutcome(ImportRequest Request, ImportedFont? Result, string? Error, ImportProvenance? Provenance)
{
    public bool Canceled => Result == null && Error == null;
}
