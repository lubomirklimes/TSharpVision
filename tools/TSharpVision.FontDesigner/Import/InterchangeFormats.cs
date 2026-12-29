using TSharpVision.FontDesigner.Formats;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Import;

/// <summary>
/// The interchange formats in the import wizard: pixel TrueType, PSF, BDF, PNG atlases, and RAW or atlas files with
/// their metadata sidecar. Each runs the same importer as <c>--import FORMAT</c>, and its conversion report becomes
/// the notes the wizard shows.
/// </summary>
internal abstract class InterchangeFormatImporter : IFontDetector, IFontImporter
{
    public abstract string Id { get; }

    public abstract string Name { get; }

    public abstract Detection Detect(FontSource source);

    public ImportedFont Import(FontSource source, ImportSettings settings, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        InterchangeResult result;
        try { result = FontInterchange.Import(source.Span, source.Name, Request(source, settings)); }
        catch (ConversionRefusedException ex) { throw new FontImportException(ex.Message, ex); }
        return new ImportedFont(result.Font, Notes(result.Report));
    }

    /// <summary>The request for these settings.</summary>
    protected abstract InterchangeRequest Request(FontSource source, ImportSettings settings);

    /// <summary>The losses first, then the rest: the wizard shows the first note under the preview.</summary>
    public static IReadOnlyList<string> Notes(ConversionReport report) => [.. report.Text()];

    /// <summary>A trial import, to tell a usable file from a damaged one at detection. These formats are small and cheap to read.</summary>
    protected static (InterchangeResult? Result, string? Problem) Try(FontSource source, InterchangeRequest request)
    {
        try { return (FontInterchange.Import(source.Span, source.Name, request), null); }
        catch (ConversionRefusedException ex) { return (null, ex.Message); }
    }

    protected ImportCandidate Candidate(string key, string title, InterchangeResult? trial, string? problem, string reason,
        ImportOptionSet options = ImportOptionSet.None, ImportSettings? defaults = null)
    {
        TvfFont? font = trial?.Font;
        var warnings = new List<string>();
        if (problem != null) warnings.Add(problem);
        if (trial != null) warnings.AddRange(trial.Report.Losses.Select(l => l.Message));
        return new ImportCandidate(Id, key, title, problem == null ? ImportConfidence.Certain : ImportConfidence.Likely, reason, options,
            defaults ?? new ImportSettings(font != null ? new ImportShape(font.Width, font.Height, font.Glyphs.Count, font.Baseline) : new ImportShape(8, 8, 0, 7)),
            warnings);
    }
}

/// <summary>A TrueType font whose outlines are whole pixels on one grid, read back exactly.</summary>
internal sealed class PixelTrueTypeFormatImporter : InterchangeFormatImporter
{
    public override string Id => "pixel-ttf";

    public override string Name => "Pixel TrueType";

    public override Detection Detect(FontSource source)
    {
        if (!Signatures.IsOutline(source.Span) || source.Span.StartsWith("OTTO"u8) || source.Span.StartsWith("ttcf"u8)) return Detection.Nothing;
        (InterchangeResult? trial, _) = Try(source, new InterchangeRequest(FontFormat.TrueType));
        // A font of curves is an outline font, not a damaged pixel font: the outline entry is the one to offer.
        if (trial == null) return Detection.Nothing;
        return new Detection([Candidate(Id, "Pixel TrueType, exact pixels", trial, null,
            "Every outline is whole pixels on one grid: cell, baseline, bitmaps, glyph IDs and Unicode are read exactly, "
            + "without rasterizing.")], []);
    }

    protected override InterchangeRequest Request(FontSource source, ImportSettings settings) => new(FontFormat.TrueType);
}

/// <summary>PSF1 and PSF2 console fonts.</summary>
internal sealed class PsfFormatImporter : InterchangeFormatImporter
{
    public override string Id => "psf";

    public override string Name => "PSF";

    public override Detection Detect(FontSource source)
    {
        if (!Signatures.IsPsf(source.Span)) return Detection.Nothing;
        (InterchangeResult? trial, string? problem) = Try(source, new InterchangeRequest(FontFormat.Psf2));
        return new Detection([Candidate(Id, "PSF console font", trial, problem,
            "The PSF signature. Glyphs and the Unicode table are read as stored. PSF has no baseline: change it in the "
            + "next step if the default does not fit.", ImportOptionSet.Baseline)], []);
    }

    protected override InterchangeRequest Request(FontSource source, ImportSettings settings) =>
        new(FontFormat.Psf2) { Baseline = settings.Shape.Baseline };
}

/// <summary>Fixed-cell BDF fonts.</summary>
internal sealed class BdfFormatImporter : InterchangeFormatImporter
{
    public override string Id => "bdf";

    public override string Name => "BDF";

    public override Detection Detect(FontSource source)
    {
        if (!Signatures.IsBdf(source.Span)) return Detection.Nothing;
        (InterchangeResult? trial, string? problem) = Try(source, new InterchangeRequest(FontFormat.Bdf));
        return new Detection([Candidate(Id, "BDF bitmap font", trial, problem,
            "STARTFONT. Every glyph of one advance is placed in one cell by its box; encodings become Unicode where the "
            + "character set is Unicode.")], []);
    }

    protected override InterchangeRequest Request(FontSource source, ImportSettings settings) => new(FontFormat.Bdf);
}

/// <summary>PNG atlases with the metadata sidecar of <c>--export atlas --metadata</c>: every measure comes from it.</summary>
internal sealed class AtlasSidecarFormatImporter : InterchangeFormatImporter
{
    public override string Id => "atlas-sidecar";

    public override string Name => "PNG atlas with metadata";

    public override Detection Detect(FontSource source)
    {
        if (!Signatures.IsPng(source.Span) || source.Sidecar is not { } sidecar) return Detection.Nothing;
        (InterchangeResult? trial, string? problem) = Try(source, Request(source, new ImportSettings(new ImportShape(0, 0, 0, 0))));
        if (trial == null) return new Detection([], [$"{sidecar.Name} does not describe this image: {problem}"]);
        return new Detection([Candidate("atlas:sidecar", $"PNG atlas with {sidecar.Name}", trial, null,
            "The metadata sidecar beside the image describes every cell, glyph ID, mapping and map, and the image is the "
            + "one it was written for.")], []);
    }

    protected override InterchangeRequest Request(FontSource source, ImportSettings settings) =>
        new(FontFormat.Atlas) { Metadata = source.Sidecar is { } sidecar ? [.. sidecar.Bytes] : null, MetadataName = source.Sidecar?.Name ?? "metadata" };
}

/// <summary>PNG atlases without a sidecar, by the grid the user describes.</summary>
internal sealed class AtlasFormatImporter : InterchangeFormatImporter
{
    public override string Id => "atlas";

    public override string Name => "PNG atlas";

    public override Detection Detect(FontSource source)
    {
        if (!Signatures.IsPng(source.Span)) return Detection.Nothing;
        return new Detection([new ImportCandidate(Id, "atlas:manual", "PNG atlas, grid described by you", ImportConfidence.Manual,
            "Nothing is guessed: enter the cell, the baseline, where the first cell is and which pixels are ink.",
            ImportOptionSet.Atlas, new ImportSettings(new ImportShape(8, 8, 0, 7)),
            ["Positions are not characters. Unicode is assigned by you."])], []);
    }

    protected override InterchangeRequest Request(FontSource source, ImportSettings settings) => new(FontFormat.Atlas)
    {
        Width = settings.Shape.Width,
        Height = settings.Shape.Height,
        Baseline = settings.Shape.Baseline,
        Count = settings.Shape.Count,
        Columns = settings.AtlasColumns,
        Scale = settings.AtlasScale,
        Spacing = settings.AtlasSpacing,
        OffsetX = settings.AtlasX,
        OffsetY = settings.AtlasY,
        Ink = settings.AtlasInk,
        Threshold = settings.AtlasThreshold > 0 ? settings.AtlasThreshold : null,
    };
}

/// <summary>RAW glyph rows with the metadata sidecar of <c>--export raw --metadata</c>: every measure comes from it.</summary>
internal sealed class RawSidecarFormatImporter : InterchangeFormatImporter
{
    public override string Id => "raw-sidecar";

    public override string Name => "RAW with metadata";

    public override Detection Detect(FontSource source)
    {
        if (source.Sidecar is not { } sidecar || Signatures.IsPng(source.Span) || Signatures.IsTvf(source.Span)) return Detection.Nothing;
        (InterchangeResult? trial, string? problem) = Try(source, Request(source, new ImportSettings(new ImportShape(0, 0, 0, 0))));
        if (trial == null) return new Detection([], [$"{sidecar.Name} does not describe this file: {problem}"]);
        return new Detection([Candidate("raw:sidecar", $"Raw bitmap with {sidecar.Name}", trial, null,
            "The metadata sidecar beside the file describes the layout, every glyph ID, mapping and map, and the data is "
            + "the one it was written for.")], []);
    }

    protected override InterchangeRequest Request(FontSource source, ImportSettings settings) =>
        new(FontFormat.Raw) { Metadata = source.Sidecar is { } sidecar ? [.. sidecar.Bytes] : null, MetadataName = source.Sidecar?.Name ?? "metadata" };
}
