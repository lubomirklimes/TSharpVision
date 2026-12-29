using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.Import;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Formats;

/// <summary>
/// PC Screen Font versions 1 and 2, as the Linux kbd project documents them (psf.h). A glyph's position is its identity;
/// the optional Unicode table lists the characters of each position. PSF stores no baseline and no names.
/// </summary>
internal static class PsfCodec
{
    private const byte Psf1Magic0 = 0x36, Psf1Magic1 = 0x04;
    private const int Psf1Mode512 = 0x01, Psf1ModeHasTab = 0x02, Psf1ModeHasSeq = 0x04;
    private const int Psf1HeaderSize = 4;
    private const uint Psf2Magic = 0x864AB572;
    private const int Psf2HeaderSize = 32;
    private const uint Psf2HasUnicodeTable = 0x01;
    private const byte Psf2Separator = 0xFF, Psf2StartSeq = 0xFE;
    private const ushort Psf1Separator = 0xFFFF, Psf1StartSeq = 0xFFFE;
    private const int Examples = 5;

    // ── Export ───────────────────────────────────────────────────────────────

    /// <param name="font">A valid font.</param>
    /// <param name="version">1 or 2.</param>
    /// <param name="fillCount">PSF1: pad with blank glyphs to 256 or 512.</param>
    /// <param name="unicodeTable">Write the Unicode table when the font has Unicode entries.</param>
    /// <exception cref="ConversionRefusedException">PSF1 cannot hold the font's cell or glyph count.</exception>
    public static ExportResult Export(TvfFont font, int version, bool fillCount, bool unicodeTable)
    {
        if (version is not (1 or 2)) throw new ArgumentOutOfRangeException(nameof(version), "PSF is version 1 or 2.");
        FontFormat format = version == 1 ? FontFormat.Psf1 : FontFormat.Psf2;
        var report = new ConversionReport("export", format);
        int width = font.Width, height = font.Height;
        int[] ids = [.. font.Glyphs.Keys];
        int count = ids.Length;

        int slots = count;
        if (version == 1)
        {
            if (width != 8)
                throw new ConversionRefusedException(
                    $"PSF1 glyphs are exactly 8 pixels wide; this font is {width}x{height}. Export psf2 instead.", report);
            if (count > 512)
                throw new ConversionRefusedException(
                    $"PSF1 holds 256 or 512 glyphs; this font has {count}. Export psf2 instead.", report);
            if (count is not (256 or 512))
            {
                if (!fillCount)
                    throw new ConversionRefusedException(
                        $"PSF1 holds exactly 256 or 512 glyphs; this font has {count}. "
                        + "Pad it with blank glyphs (--fill-count) or export psf2 instead.", report);
                slots = count <= 256 ? 256 : 512;
            }
        }

        report.Exact("bitmaps", $"{count} glyph bitmaps of {width}x{height} pixels are written bit for bit.");
        report.Exact("cell", $"The cell is {width}x{height}.");
        if (slots != count)
            report.Transformed("glyph-count",
                $"{slots - count} blank glyphs pad the font from {count} to {slots} glyphs (positions {count}-{slots - 1}).");
        else
            report.Exact("glyph-count", $"{count} glyphs.");

        bool renumbered = false;
        for (int i = 0; i < count && !renumbered; i++) renumbered = ids[i] != i;
        if (renumbered)
            report.Lost("glyph-ids",
                $"PSF identifies a glyph by its position; glyph IDs {Range(ids)} become positions 0-{count - 1} in ID order.");
        else
            report.Exact("glyph-ids", $"Glyph IDs 0-{count - 1} are the positions.");

        // The Unicode table: each position's scalars, ascending.
        var position = new Dictionary<int, int>(count);
        for (int i = 0; i < count; i++) position.Add(ids[i], i);
        var perGlyph = new List<int>[slots];
        bool writeTable = unicodeTable && font.Unicode.Count > 0;
        var omitted = new List<int>();
        if (writeTable)
        {
            foreach ((int scalar, int id) in font.Unicode)
            {
                if (version == 1 && (scalar > 0xFFFF || scalar is Psf1StartSeq or Psf1Separator))
                {
                    omitted.Add(scalar);
                    continue;
                }
                (perGlyph[position[id]] ??= []).Add(scalar);
            }
        }
        int aliased = perGlyph.Count(l => l is { Count: > 1 });
        if (font.Unicode.Count == 0)
            report.Exact("unicode", "The font has no Unicode entries; no Unicode table is written.");
        else if (!unicodeTable)
            report.Lost("unicode", $"{font.Unicode.Count} Unicode entries are not written: the Unicode table was turned off.");
        else
        {
            int written = font.Unicode.Count - omitted.Count;
            report.Exact("unicode", $"{written} Unicode entries are written in the Unicode table"
                + (aliased > 0 ? $", {aliased} glyphs with several characters." : "."));
            if (omitted.Count > 0)
                report.Unsupported("supplementary-scalars",
                    $"PSF1 stores 16-bit characters below U+FFFE; {omitted.Count} entries are left out: {Scalars(omitted)}.");
        }

        report.Unsupported("baseline", $"PSF stores no baseline; the baseline {font.Baseline} is not written.");
        if (font.LegacyMaps.Count > 0)
            report.Unsupported("legacy-maps",
                $"PSF has no legacy maps; {font.LegacyMaps.Count} are not written: {string.Join(", ", font.LegacyMaps.Keys)}.");
        string[] metadata = MetadataFields(font.Metadata);
        if (metadata.Length > 0)
            report.Unsupported("metadata", $"PSF stores no font names or notes; not written: {string.Join(", ", metadata)}.");
        if (font.SourceWidth != 0 && (font.SourceWidth != width || font.SourceHeight != height))
            report.Unsupported("source-size", $"PSF has no place for the source size {font.SourceWidth}x{font.SourceHeight}.");

        int bytesPerGlyph = TvfGlyph.GetRowBytes(width) * height;
        var output = new MemoryStream();
        if (version == 1)
        {
            int mode = (slots == 512 ? Psf1Mode512 : 0) | (writeTable ? Psf1ModeHasTab : 0);
            output.Write([Psf1Magic0, Psf1Magic1, (byte)mode, (byte)height]);
        }
        else
        {
            Span<byte> header = stackalloc byte[Psf2HeaderSize];
            BinaryPrimitives.WriteUInt32LittleEndian(header, Psf2Magic);
            BinaryPrimitives.WriteUInt32LittleEndian(header[4..], 0);
            BinaryPrimitives.WriteUInt32LittleEndian(header[8..], Psf2HeaderSize);
            BinaryPrimitives.WriteUInt32LittleEndian(header[12..], writeTable ? Psf2HasUnicodeTable : 0);
            BinaryPrimitives.WriteUInt32LittleEndian(header[16..], (uint)slots);
            BinaryPrimitives.WriteUInt32LittleEndian(header[20..], (uint)bytesPerGlyph);
            BinaryPrimitives.WriteUInt32LittleEndian(header[24..], (uint)height);
            BinaryPrimitives.WriteUInt32LittleEndian(header[28..], (uint)width);
            output.Write(header);
        }
        foreach (int id in ids) output.Write(font.Glyphs[id].Rows);
        if (slots > count) output.Write(new byte[(slots - count) * bytesPerGlyph]);

        if (writeTable)
        {
            Span<byte> unit = stackalloc byte[4];
            foreach (List<int>? scalars in perGlyph)
            {
                foreach (int scalar in scalars ?? [])
                {
                    if (version == 1)
                    {
                        BinaryPrimitives.WriteUInt16LittleEndian(unit, (ushort)scalar);
                        output.Write(unit[..2]);
                    }
                    else
                    {
                        output.Write(unit[..new Rune(scalar).EncodeToUtf8(unit)]);
                    }
                }
                if (version == 1)
                {
                    BinaryPrimitives.WriteUInt16LittleEndian(unit, Psf1Separator);
                    output.Write(unit[..2]);
                }
                else
                {
                    output.WriteByte(Psf2Separator);
                }
            }
        }
        return new ExportResult(output.ToArray(), null, report);
    }

    // ── Import ───────────────────────────────────────────────────────────────

    /// <param name="data">A PSF1 or PSF2 file; the version is told by its magic.</param>
    /// <param name="sourceName">The file name, for the family and messages.</param>
    /// <param name="baseline">Rows above the baseline; null: a default.</param>
    /// <exception cref="ConversionRefusedException">Not a valid PSF file, or one TVF cannot hold.</exception>
    public static InterchangeResult Import(ReadOnlySpan<byte> data, string sourceName, int? baseline)
    {
        int version;
        if (data.Length >= 4 && BinaryPrimitives.ReadUInt32LittleEndian(data) == Psf2Magic) version = 2;
        else if (data.Length >= 2 && data[0] == Psf1Magic0 && data[1] == Psf1Magic1) version = 1;
        else throw new ConversionRefusedException("Not a PSF file: it starts with neither the PSF1 magic 36 04 nor the PSF2 magic 72 B5 4A 86.");

        var report = new ConversionReport("import", version == 1 ? FontFormat.Psf1 : FontFormat.Psf2);
        int width, height, count, headerSize;
        bool hasTable;
        if (version == 1)
        {
            if (data.Length < Psf1HeaderSize)
                throw new ConversionRefusedException($"The PSF1 header is {Psf1HeaderSize} bytes; the file has {data.Length}.", report);
            int mode = data[2];
            if (mode > (Psf1Mode512 | Psf1ModeHasTab | Psf1ModeHasSeq))
                throw new ConversionRefusedException($"The PSF1 mode 0x{mode:X2} has unknown bits.", report);
            width = 8;
            height = data[3];
            count = (mode & Psf1Mode512) != 0 ? 512 : 256;
            hasTable = (mode & (Psf1ModeHasTab | Psf1ModeHasSeq)) != 0;
            headerSize = Psf1HeaderSize;
            if (height is < 1 or > TvfFormat.MaxSide)
                throw new ConversionRefusedException(
                    $"The PSF1 glyph height is {height}; TVF holds cells up to {TvfFormat.MaxSide}x{TvfFormat.MaxSide}.", report);
        }
        else
        {
            if (data.Length < Psf2HeaderSize)
                throw new ConversionRefusedException($"The PSF2 header is {Psf2HeaderSize} bytes; the file has {data.Length}.", report);
            uint fileVersion = U32(data, 4), size = U32(data, 8), flags = U32(data, 12), length = U32(data, 16),
                charSize = U32(data, 20), rows = U32(data, 24), columns = U32(data, 28);
            if (fileVersion != 0)
                throw new ConversionRefusedException($"PSF2 version {fileVersion} is not known; only version 0 is.", report);
            if (size < Psf2HeaderSize || size > (uint)data.Length)
                throw new ConversionRefusedException(
                    $"The PSF2 header size {size} is not between {Psf2HeaderSize} and the file length {data.Length}.", report);
            if (length is < 1 or > TvfFormat.MaxGlyphs)
                throw new ConversionRefusedException(
                    $"The PSF2 glyph count {length} is outside 1-{TvfFormat.MaxGlyphs}, the TVF limit.", report);
            if (columns is < 1 or > TvfFormat.MaxSide || rows is < 1 or > TvfFormat.MaxSide)
                throw new ConversionRefusedException(
                    $"The PSF2 glyphs are {columns}x{rows}; TVF holds cells up to {TvfFormat.MaxSide}x{TvfFormat.MaxSide}.", report);
            long expected = (long)rows * ((columns + 7) / 8);
            if (charSize != expected)
                throw new ConversionRefusedException(
                    $"The PSF2 header says {charSize} bytes per glyph; {columns}x{rows} glyphs are {expected} bytes.", report);
            width = (int)columns;
            height = (int)rows;
            count = (int)length;
            headerSize = (int)size;
            hasTable = (flags & Psf2HasUnicodeTable) != 0;
            if ((flags & ~Psf2HasUnicodeTable) != 0)
                report.Unresolved("header-flags", $"The PSF2 flags 0x{flags:X8} have unknown bits; they were ignored.");
            if (size > Psf2HeaderSize)
                report.Unsupported("header-tail", $"The PSF2 header has {size - Psf2HeaderSize} bytes beyond the known fields; they were not read.");
        }

        int bytesPerGlyph = TvfGlyph.GetRowBytes(width) * height;
        long glyphEnd = headerSize + (long)bytesPerGlyph * count;
        if (glyphEnd > data.Length)
            throw new ConversionRefusedException(
                $"The file is truncated: {count} glyphs of {bytesPerGlyph} bytes end at byte {glyphEnd}, "
                + $"but the file has {data.Length} bytes.", report);
        if (baseline is { } given && (given < 1 || given > height))
            throw new ConversionRefusedException($"The baseline must be 1-{height}.", report);

        var glyphs = ImmutableSortedDictionary.CreateBuilder<int, TvfGlyph>();
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> rows = data.Slice(headerSize + i * bytesPerGlyph, bytesPerGlyph);
            try { glyphs.Add(i, TvfGlyph.FromRows(width, height, rows)); }
            catch (ArgumentException)
            {
                throw new ConversionRefusedException(
                    $"Glyph {i} has ink beyond {width} pixels in its padding bits; the file is not a valid {width}-pixel PSF.", report);
            }
        }
        report.Exact("bitmaps", $"{count} glyph bitmaps of {width}x{height} pixels are read bit for bit.");
        report.Exact("glyph-ids", $"Positions 0-{count - 1} become glyph IDs 0-{count - 1}.");

        var unicode = ImmutableSortedDictionary.CreateBuilder<int, int>();
        TvfLegacyMap? raw = null;
        int tableEnd = (int)glyphEnd;
        if (hasTable)
        {
            List<int>[] scalars = new List<int>[count];
            List<int[]> sequences = [];
            tableEnd = version == 1
                ? ReadPsf1Table(data, (int)glyphEnd, scalars, sequences, report)
                : ReadPsf2Table(data, (int)glyphEnd, scalars, sequences, report);
            var duplicates = new List<int>();
            var repeated = new List<int>();
            for (int i = 0; i < count; i++)
                foreach (int scalar in scalars[i] ?? [])
                {
                    if (unicode.TryGetValue(scalar, out int owner))
                    {
                        // The same glyph listing a character twice is harmless; another glyph listing it is a conflict.
                        (owner == i ? repeated : duplicates).Add(scalar);
                        continue;
                    }
                    if (unicode.Count >= TvfFormat.MaxUnicodeEntries)
                        throw new ConversionRefusedException(
                            $"The Unicode table has more than {TvfFormat.MaxUnicodeEntries} entries, the TVF limit.", report);
                    unicode.Add(scalar, i);
                }
            int aliased = scalars.Count(l => l is { Count: > 1 });
            int unmapped = scalars.Count(l => l is null || l.Count == 0);
            report.Exact("unicode", $"{unicode.Count} Unicode entries are read from the Unicode table"
                + (aliased > 0 ? $", {aliased} glyphs with several characters." : "."));
            if (unmapped > 0)
                report.Exact("unmapped-glyphs", $"{unmapped} glyphs have no character in the Unicode table and stay unmapped.");
            if (duplicates.Count > 0)
                report.Unresolved("duplicate-scalar",
                    $"{duplicates.Count} characters are listed for more than one glyph; the first glyph keeps each: {Scalars(duplicates)}.");
            if (repeated.Count > 0)
                report.Normalized("repeated-scalar",
                    $"{repeated.Count} characters are listed more than once for the same glyph; each is mapped once: {Scalars(repeated)}.");
            if (sequences.Count > 0)
                report.Unresolved("unicode-sequences",
                    $"TVF cannot map character sequences; {sequences.Count} sequences are not mapped, such as "
                    + string.Join(", ", sequences.Take(Examples).Select(s => string.Join(" ", s.Select(c => $"U+{c:X4}")))) + ".");
        }
        else
        {
            raw = new TvfLegacyMap(BitmapImport.RawMap, TvfInversePolicy.None,
                Enumerable.Range(0, Math.Min(count, 256)).Select(i => KeyValuePair.Create(i, i)));
            report.Unresolved("unicode",
                $"The file has no Unicode table; positions 0-{Math.Min(count, 256) - 1} become the legacy map '{BitmapImport.RawMap}'. "
                + "Apply a mapping profile to give the glyphs characters.");
        }
        if (tableEnd < data.Length)
            report.Unsupported("trailing-bytes", $"{data.Length - tableEnd} bytes after byte {tableEnd} were not read.");

        int rowsAbove;
        if (baseline is { } chosen)
        {
            rowsAbove = chosen;
            report.Defaulted("baseline", $"PSF stores no baseline; the given baseline {chosen} was used.");
        }
        else
        {
            rowsAbove = Math.Max(1, height - Math.Max(1, height / 8));
            report.Defaulted("baseline", $"PSF stores no baseline; {rowsAbove} rows above it were assumed. Give the baseline to choose another.");
        }
        string family = FontInterchange.FamilyFrom(sourceName);
        report.Exact("cell", $"The cell is {width}x{height}.");
        report.Defaulted("family", $"PSF stores no name; the family '{family}' comes from the file name.");

        TvfFont font = FontBuilding.Create(width, height, rowsAbove,
            new TvfMetadata(family, Source: $"Imported from {BitmapImport.Printable(sourceName)} as PSF{version}"),
            glyphs, unicode, raw is null ? [] : [raw], width, height);
        return new InterchangeResult(font, report);
    }

    /// <returns>The byte after the table.</returns>
    private static int ReadPsf1Table(ReadOnlySpan<byte> data, int at, List<int>[] scalars, List<int[]> sequences,
        ConversionReport report)
    {
        for (int glyph = 0; glyph < scalars.Length; glyph++)
        {
            List<int>? sequence = null;
            while (true)
            {
                if (at + 2 > data.Length)
                    throw new ConversionRefusedException(
                        $"The Unicode table is truncated at byte {at}: the entry of glyph {glyph} of {scalars.Length} has no end.", report);
                int value = BinaryPrimitives.ReadUInt16LittleEndian(data[at..]);
                at += 2;
                if (value == Psf1Separator || value == Psf1StartSeq)
                {
                    if (sequence is { Count: > 0 }) sequences.Add([.. sequence]);
                    sequence = value == Psf1StartSeq ? [] : null;
                    if (value == Psf1Separator) break;
                    continue;
                }
                if (value is >= 0xD800 and <= 0xDFFF)
                    throw new ConversionRefusedException(
                        $"Invalid Unicode table at byte {at - 2}: 0x{value:X4} is a surrogate, not a character.", report);
                if (sequence != null) sequence.Add(value);
                else (scalars[glyph] ??= []).Add(value);
            }
        }
        return at;
    }

    /// <returns>The byte after the table.</returns>
    private static int ReadPsf2Table(ReadOnlySpan<byte> data, int at, List<int>[] scalars, List<int[]> sequences,
        ConversionReport report)
    {
        for (int glyph = 0; glyph < scalars.Length; glyph++)
        {
            List<int>? sequence = null;
            while (true)
            {
                if (at >= data.Length)
                    throw new ConversionRefusedException(
                        $"The Unicode table is truncated at byte {at}: the entry of glyph {glyph} of {scalars.Length} has no end.", report);
                byte lead = data[at];
                if (lead is Psf2Separator or Psf2StartSeq)
                {
                    at++;
                    if (sequence is { Count: > 0 }) sequences.Add([.. sequence]);
                    sequence = lead == Psf2StartSeq ? [] : null;
                    if (lead == Psf2Separator) break;
                    continue;
                }
                OperationStatus status = Rune.DecodeFromUtf8(data[at..], out Rune rune, out int used);
                if (status != OperationStatus.Done)
                    throw new ConversionRefusedException(
                        status == OperationStatus.NeedMoreData
                            ? $"The Unicode table is truncated at byte {at}: the entry of glyph {glyph} of {scalars.Length} has no end."
                            : $"Invalid Unicode table at byte {at}: the bytes are not UTF-8.", report);
                at += used;
                if (sequence != null) sequence.Add(rune.Value);
                else (scalars[glyph] ??= []).Add(rune.Value);
            }
        }
        return at;
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private static uint U32(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadUInt32LittleEndian(data[at..]);

    internal static string[] MetadataFields(TvfMetadata metadata) =>
    [
        .. new[] { ("family", metadata.Family), ("description", metadata.Description), ("source", metadata.Source),
            ("attribution", metadata.Attribution) }.Where(f => f.Item2.Length > 0).Select(f => f.Item1),
    ];

    internal static string Scalars(IReadOnlyCollection<int> scalars) =>
        string.Join(", ", scalars.Take(Examples).Select(s => string.Create(CultureInfo.InvariantCulture, $"U+{s:X4}")))
        + (scalars.Count > Examples ? $" and {scalars.Count - Examples} more" : "");

    private static string Range(int[] ids) =>
        ids.Length <= Examples
            ? string.Join(", ", ids)
            : string.Join(", ", ids.Take(Examples)) + string.Create(CultureInfo.InvariantCulture, $", ... {ids[^1]}");
}
