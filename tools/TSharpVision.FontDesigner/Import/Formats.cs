using System.Buffers.Binary;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Import;

/// <summary>The signatures that decide whether a raw interpretation may be guessed at all.</summary>
internal static class Signatures
{
    public static bool IsTvf(ReadOnlySpan<byte> bytes) => TvfFormat.HasSignature(bytes);

    public static bool IsOutline(ReadOnlySpan<byte> bytes) =>
        bytes.StartsWith((ReadOnlySpan<byte>)[0, 1, 0, 0]) || bytes.StartsWith("OTTO"u8)
        || bytes.StartsWith("ttcf"u8) || bytes.StartsWith("true"u8);

    public static bool IsPng(ReadOnlySpan<byte> bytes) =>
        bytes.StartsWith((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10]);

    public static bool IsBdf(ReadOnlySpan<byte> bytes) => bytes.StartsWith("STARTFONT "u8);

    public static bool IsPsf(ReadOnlySpan<byte> bytes) =>
        bytes.StartsWith((ReadOnlySpan<byte>)[0x72, 0xB5, 0x4A, 0x86])
        // PSF version 1 has only two signature bytes: the size has to agree too.
        || (bytes.Length >= 4 && bytes[0] == 0x36 && bytes[1] == 0x04 && bytes[2] < 8 && bytes[3] > 0
            && bytes.Length >= 4 + ((bytes[2] & 1) != 0 ? 512 : 256) * bytes[3]);

    /// <summary>A format with an importer of its own (PNG atlas, BDF, PSF), so not to be guessed as raw bitmaps; or null.</summary>
    public static string? Interchange(ReadOnlySpan<byte> bytes)
    {
        if (IsPng(bytes)) return "a PNG image";
        if (IsBdf(bytes)) return "a BDF font";
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0x72, 0xB5, 0x4A, 0x86])) return "a PSF version 2 font";
        if (IsPsf(bytes)) return "a PSF version 1 font";
        return null;
    }

    /// <summary>A recognizable format that has no importer here, or null.</summary>
    public static string? Unsupported(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith("wOFF"u8) || bytes.StartsWith("wOF2"u8)) return "a WOFF web font";
        if (bytes.Length >= 0x40 && bytes.StartsWith("MZ"u8)) return "a program or font container (fonts inside are not extracted)";
        return null;
    }

    public static bool IsText(ReadOnlySpan<byte> bytes)
    {
        foreach (byte value in bytes)
            if (value is not (9 or 10 or 13 or (>= 32 and < 127)))
                return false;
        return !bytes.IsEmpty;
    }
}

/// <summary>An editable TVF, read as a copy.</summary>
internal sealed class TvfFormatImporter : IFontDetector, IFontImporter
{
    public const string ImporterId = "tvf";

    public string Id => ImporterId;

    public string Name => "TVF";

    public Detection Detect(FontSource source)
    {
        ReadOnlySpan<byte> bytes = source.Span;
        if (!Signatures.IsTvf(bytes))
            return source.Extension == TvfFormat.Extension
                ? new Detection([], ["The name ends in .tvf, but the content has no TVF signature."])
                : Detection.Nothing;

        var warnings = new List<string>();
        var shape = new ImportShape(8, 8, 0, 7);
        bool whole = bytes.Length >= 48 // the header
            && BinaryPrimitives.ReadUInt16LittleEndian(bytes[4..]) == TvfFormat.Version
            && BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..]) == (uint)bytes.Length;
        if (bytes.Length >= 28)
            shape = new ImportShape(BinaryPrimitives.ReadUInt16LittleEndian(bytes[16..]), BinaryPrimitives.ReadUInt16LittleEndian(bytes[18..]),
                (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(bytes[24..]), TvfFormat.MaxGlyphs),
                BinaryPrimitives.ReadUInt16LittleEndian(bytes[20..]));
        if (!whole) warnings.Add("The header's version or length is wrong: the file may be truncated or newer than this tool.");
        if (source.Extension != TvfFormat.Extension) warnings.Add("The file name does not end in .tvf; the content decides.");
        return new Detection(
            [new ImportCandidate(Id, Id, "TVF bitmap font", whole ? ImportConfidence.Certain : ImportConfidence.Likely,
                "The TVF signature. Glyphs, baseline and every mapping are read as stored.",
                ImportOptionSet.None, new ImportSettings(shape), warnings)],
            []);
    }

    public ImportedFont Import(FontSource source, ImportSettings settings, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        return new ImportedFont(TvfFont.Load(source.Span), []);
    }
}

/// <summary>TrueType and OpenType, converted to bitmaps.</summary>
internal sealed class OutlineFormatImporter : IFontDetector, IFontImporter
{
    public const string ImporterId = "outline";

    public string Id => ImporterId;

    public string Name => "Outline";

    public Detection Detect(FontSource source)
    {
        ReadOnlySpan<byte> bytes = source.Span;
        bool named = source.Extension is ".ttf" or ".otf" or ".ttc";
        if (!Signatures.IsOutline(bytes))
            return named
                ? new Detection([], [$"Named {source.Extension}, but without a font signature."])
                : Detection.Nothing;

        var warnings = new List<string>();
        bool collection = bytes.StartsWith("ttcf"u8);
        string? problem = Problem(bytes, collection);
        if (problem != null) warnings.Add(problem);
        if (collection) warnings.Add("A collection: its first font is read.");
        if (!named) warnings.Add("The name differs; the content decides.");
        return new Detection(
            [new ImportCandidate(Id, Id, bytes.StartsWith("OTTO"u8) ? "OpenType outlines, as bitmaps" : "TrueType outlines, as bitmaps",
                problem == null ? ImportConfidence.Certain : ImportConfidence.Likely,
                "The signature of an outline font. Choose a pixel cell; Unicode comes from the font's own character map.",
                ImportOptionSet.Outline, new ImportSettings(ImportProfile.Find(ImporterId)!.Shape), warnings)],
            []);
    }

    public ImportedFont Import(FontSource source, ImportSettings settings, CancellationToken cancel)
    {
        OutlineResult result = OutlineImport.Import([.. source.Bytes], source.Name,
            new OutlineOptions(settings.Shape, settings.PointSize, settings.Rendering, settings.Ranges), cancel);
        TvfMetadata made = result.Font.Metadata;
        TvfFont font = result.Font.Edit(b =>
            b.Metadata = made with { Source = $"Imported from {BitmapImport.Printable(source.Name)}. {made.Source}" });
        return new ImportedFont(font,
            [string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"{result.PointSize} px per em; {result.Missing} characters missing, {result.Clipped} glyphs clipped.")]);
    }

    // The table directory, which costs a few reads. The rasterizer judges the rest.
    private static string? Problem(ReadOnlySpan<byte> bytes, bool collection)
    {
        const string damaged = "The table directory is cut short or damaged.";
        long start = 0;
        if (collection)
        {
            if (bytes.Length < 16) return damaged;
            start = BinaryPrimitives.ReadUInt32BigEndian(bytes[12..]);
        }
        if (start + 12 > bytes.Length) return damaged;
        int tables = BinaryPrimitives.ReadUInt16BigEndian(bytes[((int)start + 4)..]);
        if (tables == 0 || start + 12 + tables * 16L > bytes.Length) return damaged;
        bool characterMap = false;
        for (int i = 0; i < tables; i++)
        {
            ReadOnlySpan<byte> entry = bytes.Slice((int)start + 12 + i * 16, 16);
            if ((long)BinaryPrimitives.ReadUInt32BigEndian(entry[8..]) + BinaryPrimitives.ReadUInt32BigEndian(entry[12..]) > bytes.Length)
                return damaged;
            characterMap |= entry.StartsWith("cmap"u8);
        }
        return characterMap ? null : "The font has no character map, so characters may not be found.";
    }
}

/// <summary>Glyph bitmaps without a header, in the layouts the user can describe.</summary>
internal sealed class RawFormatImporter : IFontDetector, IFontImporter
{
    public const string ImporterId = "raw";
    public const string ManualKey = "raw:manual";
    public const int MostGuesses = 6;

    // Common cells with their baselines, the more common first. A usual glyph count says more than a usual cell,
    // so the counts decide the order of the guesses and the cells break a tie.
    private static readonly (int Width, int Height, int Baseline)[] s_cells =
        [(8, 8, 7), (8, 16, 13), (8, 14, 11), (8, 12, 10), (8, 10, 8), (6, 6, 5), (6, 8, 7), (16, 16, 13), (12, 24, 19), (16, 32, 26)];

    private static readonly int[] s_counts = [256, 128, 512, 96];

    public string Id => ImporterId;

    public string Name => "Raw bitmap";

    public Detection Detect(FontSource source)
    {
        ReadOnlySpan<byte> bytes = source.Span;
        if (bytes.IsEmpty) return new Detection([], ["The file is empty."]);
        if (bytes.Length > TvfFormat.MaxFileBytes)
            return new Detection([], [$"Raw bitmaps are limited to {TvfFormat.MaxFileBytes >> 20} MiB."]);

        var found = new List<ImportCandidate>();
        var notes = new List<string>();
        string? unsupported = Signatures.Unsupported(bytes);
        if (unsupported != null) notes.Add($"It looks like {unsupported}; there is no importer.");
        string? own = Signatures.Interchange(bytes);
        if (own != null) notes.Add($"It looks like {own}; see its own entry.");
        unsupported ??= own;
        bool text = unsupported == null && Signatures.IsText(bytes);
        if (text) notes.Add("The content looks like text, not glyph bitmaps.");
        // A size says nothing next to a signature.
        if (unsupported == null && !text && !Signatures.IsTvf(bytes) && !Signatures.IsOutline(bytes)) AddGuesses(found, bytes);

        found.Add(new ImportCandidate(Id, ManualKey, "Raw bitmap, described by you", ImportConfidence.Manual,
            "Nothing is guessed: enter the cell, count, offset, layout and bit order of already extracted glyph data.",
            ImportOptionSet.Raw, new ImportSettings(new ImportShape(8, 8, 0, 7)),
            ["Positions are not characters. Unicode is assigned by you."]));
        return new Detection(found, notes);
    }

    public ImportedFont Import(FontSource source, ImportSettings settings, CancellationToken cancel)
    {
        if (source.Length > TvfFormat.MaxFileBytes)
            throw new FontImportException($"Raw bitmaps are limited to {TvfFormat.MaxFileBytes >> 20} MiB.");
        (TvfFont font, long tail) = BitmapImport.ImportRaw(source.Span, settings.Shape, settings.Layout, settings.Offset,
            settings.BitOrder, source.Name, cancel);
        return new ImportedFont(font, tail == 0 ? [] : [$"{tail} bytes after the last glyph are not read."]);
    }

    private void AddGuesses(List<ImportCandidate> found, ReadOnlySpan<byte> bytes)
    {
        foreach (int count in s_counts)
        {
            foreach ((int width, int height, int baseline) in s_cells)
            {
                int stride = TvfGlyph.GetRowBytes(width);
                if (found.Count >= MostGuesses || bytes.Length != stride * height * count) continue;
                if (!PaddingIsClear(bytes, width, stride)) continue;
                found.Add(new ImportCandidate(Id, $"raw:{width}x{height}x{count}", $"Raw {width}x{height}, {count} glyphs",
                    ImportConfidence.Possible,
                    $"{bytes.Length} bytes can be exactly {count} glyphs of {width}x{height}, 1 bit a pixel"
                    + (width % 8 == 0 ? "." : ", and the unused bits are clear.")
                    + " A matching size does not prove a font.",
                    ImportOptionSet.Raw, new ImportSettings(new ImportShape(width, height, count, baseline)),
                    ["Check the preview. Positions are not characters."]));
            }
        }
    }

    private static bool PaddingIsClear(ReadOnlySpan<byte> bytes, int width, int stride)
    {
        if (width % 8 == 0) return true;
        int unused = 0xFF >> (width % 8);
        for (int at = stride - 1; at < bytes.Length; at += stride)
            if ((bytes[at] & unused) != 0)
                return false;
        return true;
    }
}

/// <summary>The specialized profiles, offered only when the user asks for compatibility profiles.</summary>
internal sealed class CompatibilityFormats : IFontDetector
{
    public string Name => "Compatibility profiles";

    public static IEnumerable<IFontImporter> Importers() =>
        ImportProfile.All.Where(p => p.Compatibility).Select(p => new ProfileImporter(p));

    public Detection Detect(FontSource source)
    {
        ReadOnlySpan<byte> bytes = source.Span;
        if (bytes.IsEmpty || bytes.Length > TvfFormat.MaxFileBytes || Signatures.IsTvf(bytes) || Signatures.IsOutline(bytes))
            return Detection.Nothing;
        var found = new List<ImportCandidate>();
        foreach (ImportProfile profile in ImportProfile.All.Where(p => p.Compatibility))
        {
            ImportShape shape = profile.Shape;
            bool fits = !profile.Editable && bytes.Length == TvfGlyph.GetRowBytes(shape.Width) * shape.Height * shape.Count;
            if (!fits && !profile.Editable) continue;
            found.Add(new ImportCandidate(ProfileImporter.IdOf(profile), ProfileImporter.IdOf(profile), profile.Title,
                fits ? ImportConfidence.Possible : ImportConfidence.Manual,
                profile.Note,
                profile.Editable ? ImportOptionSet.Measures : ImportOptionSet.None, new ImportSettings(shape),
                ["Compatibility profile."]));
        }
        return new Detection(found, []);
    }

    private sealed class ProfileImporter(ImportProfile profile) : IFontImporter
    {
        public static string IdOf(ImportProfile profile) => $"compat:{profile.Id}";

        public string Id => IdOf(profile);

        public ImportedFont Import(FontSource source, ImportSettings settings, CancellationToken cancel) =>
            new(BitmapImport.Import(profile, source.Span, profile.Editable ? settings.Shape : profile.Shape, source.Name, cancel), []);
    }
}
