using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Formats;

/// <summary>
/// A TrueType font made from the pixels of a TVF: every ink pixel is an exact square of
/// <see cref="TrueTypeOptions.UnitsPerPixel"/> font units, merged into closed axis-aligned contours (<see cref="PixelOutline"/>);
/// no curves, no hinting, no smoothing. One advance for every glyph, ascent and descent are the rows above and below
/// the baseline, so at <c>height</c> pixels per em one font unit square is one source pixel and the font is the pixel
/// font the runtime's pixel-face check (typography.pixelGridWidth/Height) expects.
/// <para>
/// The tables (cmap, glyf, head, hhea, hmtx, loca, maxp, name, OS/2, post) are written in tag order with their
/// checksums and the head's checkSumAdjustment; the output is the same bytes for the same font and options.
/// A port of the verified generic TV20-R1 bitmap2ttf algorithm, without its production data.
/// </para>
/// </summary>
internal static class TrueTypeExport
{
    public const int DefaultUnitsPerPixel = 128;
    public const int MaxGlyphs = 65535;

    /// <summary>1 January 2026, 00:00 UTC, in seconds since 1904: created and modified, for reproducible output.</summary>
    public const long FixedTimestamp = 3849984000;

    private static readonly (int Bit, int First, int Last)[] s_unicodeRanges =
    [
        (0, 0x0000, 0x007F), (1, 0x0080, 0x00FF), (2, 0x0100, 0x017F), (3, 0x0180, 0x024F), (4, 0x0250, 0x02AF),
        (5, 0x02B0, 0x02FF), (6, 0x0300, 0x036F), (7, 0x0370, 0x03FF), (9, 0x0400, 0x052F), (10, 0x0530, 0x058F),
        (11, 0x0590, 0x05FF), (13, 0x0600, 0x06FF), (24, 0x0E00, 0x0E7F), (29, 0x1E00, 0x1EFF), (30, 0x1F00, 0x1FFF),
        (31, 0x2000, 0x206F), (32, 0x2070, 0x209F), (33, 0x20A0, 0x20CF), (35, 0x2100, 0x214F), (36, 0x2150, 0x218F),
        (37, 0x2190, 0x21FF), (38, 0x2200, 0x22FF), (39, 0x2300, 0x23FF), (40, 0x2400, 0x243F), (42, 0x2460, 0x24FF),
        (43, 0x2500, 0x257F), (44, 0x2580, 0x259F), (45, 0x25A0, 0x25FF), (46, 0x2600, 0x26FF), (47, 0x2700, 0x27BF),
        (57, 0x10000, 0x10FFFF), (60, 0xE000, 0xF8FF), (68, 0xFF00, 0xFFEF), (69, 0xFFF0, 0xFFFF),
    ];

    private sealed record Outline(int SourceId, string Name, List<List<(int X, int Y)>> Contours, (int XMin, int YMin, int XMax, int YMax)? Box);

    /// <exception cref="ConversionRefusedException">Names, sizes or counts the format does not allow.</exception>
    public static ExportResult Export(TvfFont font, TrueTypeOptions options)
    {
        var report = new ConversionReport("export", FontFormat.TrueType);
        int upp = options.UnitsPerPixel ?? DefaultUnitsPerPixel;
        int width = font.Width, height = font.Height, baseline = font.Baseline;
        int unitsPerEm = height * upp;
        if (upp < 1 || unitsPerEm is < 16 or > 16384 || (long)width * upp > short.MaxValue)
            throw new ConversionRefusedException($"{upp} units per pixel give {unitsPerEm} units per em for {height} rows; "
                + "TrueType needs 16-16384 units per em and coordinates up to 32767.");
        int ascent = baseline * upp, descent = (height - baseline) * upp, advance = width * upp;

        TrueTypeNames names = TrueTypeNames.Of(font, options);
        HashSet<int> mapped = [.. font.Unicode.Values];
        int[] ids = [.. font.Glyphs.Keys.Where(id => !options.DropUnmapped || mapped.Contains(id))];
        if (ids.Length + 1 > MaxGlyphs)
            throw new ConversionRefusedException($"{ids.Length} glyphs and .notdef are more than the {MaxGlyphs} a TrueType font can hold.");

        // Glyph 0 is .notdef; then the TVF glyphs in ID order.
        TvfGlyph notdef = options.BlankNotdef ? TvfGlyph.Blank(width, height) : NotdefBox(width, height);
        var outlines = new List<Outline> { Make(-1, ".notdef", notdef) };
        var index = new Dictionary<int, int>();
        foreach (int id in ids)
        {
            index.Add(id, outlines.Count);
            outlines.Add(Make(id, $"gid{id.ToString(CultureInfo.InvariantCulture)}", font.Glyphs[id]));
        }
        var cmap = new SortedDictionary<int, int>();
        foreach ((int scalar, int id) in font.Unicode)
            if (index.TryGetValue(id, out int glyph))
                cmap.Add(scalar, glyph);

        int points = 0, contours = 0, totalPoints = 0;
        foreach (Outline o in outlines)
        {
            int count = o.Contours.Sum(c => c.Count);
            if (count > ushort.MaxValue || o.Contours.Count > short.MaxValue)
                throw new ConversionRefusedException($"Glyph {o.SourceId} needs {count} outline points; TrueType allows {ushort.MaxValue}.");
            points = Math.Max(points, count);
            contours = Math.Max(contours, o.Contours.Count);
            totalPoints += count;
        }

        Outline Make(int sourceId, string name, TvfGlyph glyph)
        {
            List<List<(int X, int Y)>> units = [.. PixelOutline.Contours(glyph)
                .Select(c => c.Select(p => (p.X * upp, (baseline - p.Y) * upp)).ToList())];
            (int, int, int, int)? box = units.Count == 0
                ? null
                : (units.Min(c => c.Min(p => p.X)), units.Min(c => c.Min(p => p.Y)), units.Max(c => c.Max(p => p.X)), units.Max(c => c.Max(p => p.Y)));
            return new Outline(sourceId, name, units, box);
        }

        // glyf and loca
        var glyf = new List<byte>();
        var offsets = new List<int>();
        foreach (Outline o in outlines)
        {
            offsets.Add(glyf.Count);
            glyf.AddRange(GlyphRecord(o));
        }
        offsets.Add(glyf.Count);
        bool shortLoca = glyf.Count / 2 <= ushort.MaxValue;
        var loca = new BigEndian();
        foreach (int offset in offsets)
        {
            if (shortLoca) loca.U16(offset / 2);
            else loca.U32((uint)offset);
        }

        var boxes = outlines.Where(o => o.Box != null).Select(o => o.Box!.Value).ToList();
        (int xMin, int yMin, int xMax, int yMax) = boxes.Count == 0
            ? (0, 0, 0, 0)
            : (boxes.Min(b => b.XMin), boxes.Min(b => b.YMin), boxes.Max(b => b.XMax), boxes.Max(b => b.YMax));
        int minLsb = boxes.Count == 0 ? 0 : boxes.Min(b => b.XMin);
        int minRsb = boxes.Count == 0 ? 0 : boxes.Min(b => advance - b.XMax);
        int maxExtent = boxes.Count == 0 ? 0 : boxes.Max(b => b.XMax);

        var tables = new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["OS/2"] = Os2(font, cmap, outlines, upp, ascent, descent, advance, yMin, yMax),
            ["cmap"] = Cmap(cmap, report),
            ["glyf"] = [.. glyf],
            ["head"] = Head(names, unitsPerEm, xMin, yMin, xMax, yMax, height, shortLoca),
            ["hhea"] = Hhea(ascent, descent, advance, minLsb, minRsb, maxExtent, outlines.Count),
            ["hmtx"] = Hmtx(outlines, advance),
            ["loca"] = loca.ToArray(),
            ["maxp"] = Maxp(outlines.Count, points, contours),
            ["name"] = Name(names),
            ["post"] = Post(outlines, upp, descent),
        };
        byte[] file = Assemble(tables);

        // What survived.
        report.Exact("bitmaps", $"{ids.Length} glyphs of {width}x{height} as exact pixel outlines, {upp} units per pixel "
            + $"({unitsPerEm} units per em); {totalPoints} points.");
        report.Exact("metrics", $"Advance {width} pixels, {baseline} rows above and {height - baseline} below the baseline; "
            + $"at {height} pixels per em one unit square of {upp} is one pixel.");
        report.Exact("unicode", $"{cmap.Count} Unicode entries" + (cmap.Keys.Any(s => s > 0xFFFF) ? ", supplementary ones in cmap format 12" : "")
            + (font.Unicode.GroupBy(e => e.Value).Any(g => g.Count() > 1) ? "; aliases share one glyph" : "") + ".");
        int unmapped = font.Glyphs.Count - mapped.Count;
        if (options.DropUnmapped && unmapped > 0)
            report.Lost("unmapped-glyphs", $"{unmapped} glyphs without a Unicode entry are left out (--drop-unmapped).");
        else if (unmapped > 0)
            report.Exact("unmapped-glyphs", $"{unmapped} glyphs without a Unicode entry are kept; only their glyph index reaches them.");
        if (outlines.Count - 1 <= MaxNamedGlyphs)
            report.Exact("glyph-ids", "Glyph IDs are kept in the glyph names (gidN) and the order of the glyphs; .notdef is added as glyph 0"
                + (options.BlankNotdef ? ", blank." : ", a hollow box."));
        else
            report.Lost("glyph-ids", $"{outlines.Count - 1} glyphs are more than the {MaxNamedGlyphs} that post format 2 can name; "
                + "post format 3 is written, and only the order of the glyphs remains.");
        report.Exact("family", $"Family \"{names.Family}\", style \"{names.Style}\", full name \"{names.Full}\", PostScript name \"{names.PostScript}\".");
        if (font.Metadata.Description.Length > 0) report.Exact("description", "The description is name 10.");
        if (font.Metadata.Attribution.Length > 0) report.Exact("attribution", "The attribution is the copyright notice (name 0).");
        if (font.Metadata.Source.Length > 0) report.Unsupported("source", "The source text has no place in the name table and is not written.");
        if (font.LegacyMaps.Count > 0) report.Unsupported("legacy-maps", $"{font.LegacyMaps.Count} legacy maps have no TrueType equivalent and are not written.");
        if (font.SourceWidth != 0 && (font.SourceWidth != width || font.SourceHeight != height))
            report.Unsupported("source-size", $"The source glyph size {font.SourceWidth}x{font.SourceHeight} is not stored.");
        report.Normalized("timestamps", "Created and modified are a fixed date, so the same font gives the same file.");
        return new ExportResult(file, null, report);
    }

    /// <summary>The .notdef of the reference pipeline: a hollow box one pixel inside the cell, or blank when it is too small.</summary>
    public static TvfGlyph NotdefBox(int width, int height) =>
        TvfGlyph.Create(width, height, (x, y) => x > 0 && x < width - 1 && y > 0 && y < height - 1
            && (x == 1 || x == width - 2 || y == 1 || y == height - 2));

    private static byte[] GlyphRecord(Outline o)
    {
        if (o.Box is not { } box) return [];
        var w = new BigEndian();
        w.I16(o.Contours.Count);
        w.I16(box.XMin);
        w.I16(box.YMin);
        w.I16(box.XMax);
        w.I16(box.YMax);
        int end = -1;
        foreach (List<(int X, int Y)> contour in o.Contours)
        {
            end += contour.Count;
            w.U16(end);
        }
        w.U16(0); // no instructions
        var flags = new List<byte>();
        var xs = new BigEndian();
        var ys = new BigEndian();
        int px = 0, py = 0;
        foreach ((int x, int y) in o.Contours.SelectMany(c => c))
        {
            byte flag = 0x01; // on curve
            flag |= Delta(x - px, 0x02, 0x10, xs);
            flag |= Delta(y - py, 0x04, 0x20, ys);
            flags.Add(flag);
            (px, py) = (x, y);
        }
        w.Bytes([.. flags]);
        w.Bytes(xs.ToArray());
        w.Bytes(ys.ToArray());
        w.Pad(4);
        return w.ToArray();

        // A zero delta is "same", a small one a byte with its sign in the flag, else a signed word.
        static byte Delta(int delta, byte shortFlag, byte sameOrPositive, BigEndian into)
        {
            if (delta == 0) return sameOrPositive;
            if (delta is >= -255 and <= 255)
            {
                into.U8(Math.Abs(delta));
                return (byte)(shortFlag | (delta > 0 ? sameOrPositive : 0));
            }
            into.I16(delta);
            return 0;
        }
    }

    private static byte[] Head(TrueTypeNames names, int unitsPerEm, int xMin, int yMin, int xMax, int yMax, int lowestPpem, bool shortLoca)
    {
        var w = new BigEndian();
        w.U16(1);
        w.U16(0);
        w.U32(names.Revision);
        w.U32(0);            // checkSumAdjustment, set last
        w.U32(0x5F0F3CF5);
        w.U16(0b1011);       // baseline at y=0, lsb at x=0, integer scaling
        w.U16(unitsPerEm);
        w.I64(FixedTimestamp);
        w.I64(FixedTimestamp);
        w.I16(xMin);
        w.I16(yMin);
        w.I16(xMax);
        w.I16(yMax);
        w.U16(0);            // macStyle
        w.U16(lowestPpem);
        w.I16(2);            // fontDirectionHint
        w.I16(shortLoca ? 0 : 1);
        w.I16(0);            // glyphDataFormat
        return w.ToArray();
    }

    private static byte[] Hhea(int ascent, int descent, int advance, int minLsb, int minRsb, int maxExtent, int glyphs)
    {
        var w = new BigEndian();
        w.U16(1);
        w.U16(0);
        w.I16(ascent);
        w.I16(-descent);
        w.I16(0);            // lineGap
        w.U16(advance);
        w.I16(minLsb);
        w.I16(minRsb);
        w.I16(maxExtent);
        w.I16(1);            // caretSlopeRise
        w.I16(0);
        w.I16(0);            // caretOffset
        for (int i = 0; i < 4; i++) w.I16(0);
        w.I16(0);            // metricDataFormat
        w.U16(glyphs);       // numberOfHMetrics
        return w.ToArray();
    }

    private static byte[] Hmtx(List<Outline> outlines, int advance)
    {
        var w = new BigEndian();
        foreach (Outline o in outlines)
        {
            w.U16(advance);
            w.I16(o.Box?.XMin ?? 0);
        }
        return w.ToArray();
    }

    private static byte[] Maxp(int glyphs, int points, int contours)
    {
        var w = new BigEndian();
        w.U32(0x00010000);
        w.U16(glyphs);
        w.U16(points);
        w.U16(contours);
        w.U16(0);            // maxCompositePoints
        w.U16(0);            // maxCompositeContours
        w.U16(2);            // maxZones
        for (int i = 0; i < 8; i++) w.U16(0);
        return w.ToArray();
    }

    private static byte[] Os2(TvfFont font, SortedDictionary<int, int> cmap, List<Outline> outlines, int upp, int ascent, int descent,
        int advance, int yMin, int yMax)
    {
        int unitsPerEm = font.Height * upp;
        var ranges = new uint[4];
        foreach ((int bit, int first, int last) in s_unicodeRanges)
            if (cmap.Keys.Any(s => s >= first && s <= last))
                ranges[bit / 32] |= 1u << (bit % 32);
        int Top(int scalar) => cmap.TryGetValue(scalar, out int glyph) && outlines[glyph].Box is { } box ? box.YMax : 0;
        var w = new BigEndian();
        w.U16(4);
        w.I16(advance);                              // xAvgCharWidth: one advance
        w.U16(400);                                  // usWeightClass
        w.U16(5);                                    // usWidthClass
        w.U16(0);                                    // fsType: installable
        int sub = Scaled(unitsPerEm, 0.65), subHeight = Scaled(unitsPerEm, 0.7);
        w.I16(sub); w.I16(subHeight); w.I16(0); w.I16(Scaled(unitsPerEm, 0.14));
        w.I16(sub); w.I16(subHeight); w.I16(0); w.I16(Scaled(unitsPerEm, 0.48));
        w.I16(upp);                                  // yStrikeoutSize: one pixel
        w.I16(Math.Max(upp, Scaled(ascent, 0.5) / upp * upp)); // yStrikeoutPosition, on the grid
        w.I16(0);                                    // sFamilyClass
        w.Bytes([2, 0, 0, 9, 0, 0, 0, 0, 0, 0]);    // PANOSE: Latin text, monospaced
        foreach (uint range in ranges) w.U32(range);
        w.Bytes("NONE"u8);                           // achVendID
        w.U16(0x0040 | 0x0080);                      // REGULAR, USE_TYPO_METRICS
        w.U16(cmap.Count == 0 ? 0 : Math.Min(cmap.Keys.First(), 0xFFFF));
        w.U16(cmap.Count == 0 ? 0 : Math.Min(cmap.Keys.Last(), 0xFFFF));
        w.I16(ascent);
        w.I16(-descent);
        w.I16(0);                                    // sTypoLineGap
        w.U16(Math.Max(ascent, yMax));               // usWinAscent
        w.U16(Math.Max(descent, -yMin));             // usWinDescent
        w.U32(cmap.Keys.Any(s => s is >= 0x20 and <= 0xFF) ? 1u : 0u); // ulCodePageRange1: Latin 1
        w.U32(0);
        w.I16(Top('x'));
        w.I16(Top('H'));
        w.U16(0);                                    // usDefaultChar: .notdef
        w.U16(cmap.ContainsKey(0x20) ? 0x20 : 0);    // usBreakChar
        w.U16(1);                                    // usMaxContext
        return w.ToArray();

        static int Scaled(int value, double factor) => (int)Math.Round(value * factor, MidpointRounding.AwayFromZero);
    }

    private static byte[] Cmap(SortedDictionary<int, int> cmap, ConversionReport report)
    {
        byte[]? format4 = Format4(cmap.Where(e => e.Key <= 0xFFFF).ToList());
        bool supplementary = cmap.Keys.Any(s => s > 0xFFFF);
        if (format4 == null)
            report.Transformed("cmap-format-4", "The BMP entries do not fit cmap format 4; only format 12 is written, which older readers may ignore.");
        // U+FFFF cannot be in format 4 (it ends the segments), so it too needs format 12.
        byte[]? format12 = supplementary || format4 == null || cmap.ContainsKey(0xFFFF) ? Format12(cmap) : null;

        var subtables = new List<(int Platform, int Encoding, byte[] Data)>();
        if (format4 != null) subtables.Add((0, 3, format4));
        if (format12 != null) subtables.Add((0, 4, format12));
        if (format4 != null) subtables.Add((3, 1, format4));
        if (format12 != null) subtables.Add((3, 10, format12));
        var w = new BigEndian();
        w.U16(0);
        w.U16(subtables.Count);
        int at = 4 + 8 * subtables.Count;
        var placed = new List<byte[]>();
        foreach ((int platform, int encoding, byte[] data) in subtables)
        {
            int offset = at;
            int known = placed.FindIndex(p => ReferenceEquals(p, data));
            if (known >= 0) offset = 4 + 8 * subtables.Count + placed.Take(known).Sum(p => p.Length);
            else
            {
                placed.Add(data);
                at += data.Length;
            }
            w.U16(platform);
            w.U16(encoding);
            w.U32((uint)offset);
        }
        foreach (byte[] data in placed) w.Bytes(data);
        return w.ToArray();
    }

    // Segments of consecutive scalars: idDelta where the glyphs are consecutive too, else glyphIdArray. Null when the
    // subtable would be longer than its 16-bit length allows.
    private static byte[]? Format4(List<KeyValuePair<int, int>> bmp)
    {
        var segments = new List<(int Start, int End)>();
        foreach ((int scalar, _) in bmp)
        {
            if (scalar == 0xFFFF) continue;
            if (segments.Count > 0 && segments[^1].End + 1 == scalar) segments[^1] = (segments[^1].Start, scalar);
            else segments.Add((scalar, scalar));
        }
        segments.Add((0xFFFF, 0xFFFF));
        var glyphOf = bmp.ToDictionary(e => e.Key, e => e.Value);
        int n = segments.Count;
        var deltas = new int[n];
        var rangeOffsets = new int[n];
        var glyphIds = new List<int>();
        for (int i = 0; i < n; i++)
        {
            (int start, int end) = segments[i];
            if (start == 0xFFFF)
            {
                deltas[i] = 1;
                continue;
            }
            bool consecutive = Enumerable.Range(start, end - start + 1).All(c => glyphOf[c] - glyphOf[start] == c - start);
            if (consecutive) deltas[i] = (glyphOf[start] - start) & 0xFFFF;
            else
            {
                rangeOffsets[i] = 2 * (n - i) + 2 * glyphIds.Count;
                glyphIds.AddRange(Enumerable.Range(start, end - start + 1).Select(c => glyphOf[c]));
            }
        }
        long length = 16 + 8L * n + 2L * glyphIds.Count;
        if (length > ushort.MaxValue || rangeOffsets.Any(o => o > ushort.MaxValue)) return null;
        int log = (int)Math.Floor(Math.Log2(n));
        int searchRange = 2 * (1 << log);
        var w = new BigEndian();
        w.U16(4);
        w.U16((int)length);
        w.U16(0);
        w.U16(2 * n);
        w.U16(searchRange);
        w.U16(log);
        w.U16(2 * n - searchRange);
        foreach ((_, int end) in segments) w.U16(end);
        w.U16(0);
        foreach ((int start, _) in segments) w.U16(start);
        foreach (int delta in deltas) w.U16(delta);
        foreach (int offset in rangeOffsets) w.U16(offset);
        foreach (int id in glyphIds) w.U16(id);
        return w.ToArray();
    }

    private static byte[] Format12(SortedDictionary<int, int> cmap)
    {
        var groups = new List<(int Start, int End, int Glyph)>();
        foreach ((int scalar, int glyph) in cmap)
        {
            if (groups.Count > 0 && groups[^1].End + 1 == scalar && groups[^1].Glyph + (scalar - groups[^1].Start) == glyph)
                groups[^1] = (groups[^1].Start, scalar, groups[^1].Glyph);
            else groups.Add((scalar, scalar, glyph));
        }
        var w = new BigEndian();
        w.U16(12);
        w.U16(0);
        w.U32((uint)(16 + 12 * groups.Count));
        w.U32(0);
        w.U32((uint)groups.Count);
        foreach ((int start, int end, int glyph) in groups)
        {
            w.U32((uint)start);
            w.U32((uint)end);
            w.U32((uint)glyph);
        }
        return w.ToArray();
    }

    private static byte[] Name(TrueTypeNames names)
    {
        var records = new SortedDictionary<int, string> { [1] = names.Family, [2] = names.Style, [3] = names.UniqueId, [4] = names.Full,
            [5] = names.Version, [6] = names.PostScript };
        if (names.Copyright.Length > 0) records[0] = names.Copyright;
        if (names.Description.Length > 0) records[10] = names.Description;
        var strings = new List<byte>();
        var w = new BigEndian();
        w.U16(0);
        w.U16(records.Count);
        w.U16(6 + 12 * records.Count);
        foreach ((int id, string text) in records)
        {
            byte[] utf16 = Encoding.BigEndianUnicode.GetBytes(text);
            w.U16(3);        // Windows
            w.U16(1);        // Unicode BMP
            w.U16(0x0409);   // English (United States)
            w.U16(id);
            w.U16(utf16.Length);
            w.U16(strings.Count);
            strings.AddRange(utf16);
        }
        w.Bytes([.. strings]);
        return w.ToArray();
    }

    /// <summary>Post format 2 names glyphs with indices 258-32767; more glyphs get post format 3, without names.</summary>
    public const int MaxNamedGlyphs = 32767 - 258 + 1;

    private static byte[] Post(List<Outline> outlines, int upp, int descent)
    {
        bool named = outlines.Count - 1 <= MaxNamedGlyphs;
        var w = new BigEndian();
        w.U32(named ? 0x00020000u : 0x00030000u);
        w.U32(0);                                    // italicAngle
        w.I16(-Math.Max(1, descent / upp / 2) * upp); // underlinePosition: on the grid, below the baseline
        w.I16(upp);                                  // underline thickness: one pixel
        w.U32(1);                                    // isFixedPitch
        for (int i = 0; i < 4; i++) w.U32(0);
        if (!named) return w.ToArray();
        w.U16(outlines.Count);
        var names = new List<byte>();
        int next = 258;
        foreach (Outline o in outlines)
        {
            if (o.Name == ".notdef")
            {
                w.U16(0);
                continue;
            }
            w.U16(next++);
            names.Add((byte)o.Name.Length);
            names.AddRange(Encoding.ASCII.GetBytes(o.Name));
        }
        w.Bytes([.. names]);
        return w.ToArray();
    }

    private static byte[] Assemble(SortedDictionary<string, byte[]> tables)
    {
        int count = tables.Count, log = (int)Math.Floor(Math.Log2(count)), searchRange = (1 << log) * 16;
        var w = new BigEndian();
        w.U32(0x00010000);
        w.U16(count);
        w.U16(searchRange);
        w.U16(log);
        w.U16(count * 16 - searchRange);
        int offset = 12 + 16 * count, headOffset = 0;
        foreach ((string tag, byte[] data) in tables)
        {
            if (tag == "head") headOffset = offset;
            w.Bytes(Encoding.ASCII.GetBytes(tag));
            w.U32(Checksum(data));
            w.U32((uint)offset);
            w.U32((uint)data.Length);
            offset += (data.Length + 3) & ~3;
        }
        foreach (byte[] data in tables.Values)
        {
            w.Bytes(data);
            w.Pad(4);
        }
        byte[] file = w.ToArray();
        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(headOffset + 8), unchecked(0xB1B0AFBA - Checksum(file)));
        return file;
    }

    /// <summary>The TrueType table checksum: the sum of big-endian 32-bit words, zero-padded.</summary>
    public static uint Checksum(ReadOnlySpan<byte> data)
    {
        uint sum = 0;
        int whole = data.Length & ~3;
        for (int i = 0; i < whole; i += 4) sum = unchecked(sum + BinaryPrimitives.ReadUInt32BigEndian(data[i..]));
        if (whole < data.Length)
        {
            Span<byte> last = stackalloc byte[4];
            last.Clear();
            data[whole..].CopyTo(last);
            sum = unchecked(sum + BinaryPrimitives.ReadUInt32BigEndian(last));
        }
        return sum;
    }

    /// <summary>A growing big-endian buffer.</summary>
    private sealed class BigEndian
    {
        private readonly List<byte> _bytes = [];

        public void U8(int value) => _bytes.Add(checked((byte)value));

        public void U16(int value) => U16Unchecked(checked((ushort)value));

        public void I16(int value)
        {
            short v = checked((short)value);
            _bytes.Add((byte)(v >> 8));
            _bytes.Add((byte)v);
        }

        public void U32(uint value)
        {
            _bytes.Add((byte)(value >> 24));
            _bytes.Add((byte)(value >> 16));
            _bytes.Add((byte)(value >> 8));
            _bytes.Add((byte)value);
        }

        public void I64(long value)
        {
            U32((uint)(value >> 32));
            U32((uint)value);
        }

        public void Bytes(ReadOnlySpan<byte> bytes)
        {
            foreach (byte b in bytes) _bytes.Add(b);
        }

        public void Pad(int multiple)
        {
            while (_bytes.Count % multiple != 0) _bytes.Add(0);
        }

        public byte[] ToArray() => [.. _bytes];

        private void U16Unchecked(ushort value)
        {
            _bytes.Add((byte)(value >> 8));
            _bytes.Add((byte)value);
        }
    }
}

/// <summary>The name table's strings, validated: what a TrueType export calls the font.</summary>
internal sealed record TrueTypeNames(string Family, string Style, string Full, string PostScript, string Version, string UniqueId,
    string Copyright, string Description, uint Revision)
{
    public const int MaxName = 255;

    /// <exception cref="ConversionRefusedException">A name the format does not allow.</exception>
    public static TrueTypeNames Of(TvfFont font, TrueTypeOptions options)
    {
        string family = Clean(options.Family ?? font.Metadata.Family, "family");
        string style = Clean(options.Style, "style");
        if (family.Length == 0) throw new ConversionRefusedException("The TrueType family name is empty.");
        if (style.Length == 0) throw new ConversionRefusedException("The TrueType style name is empty.");
        string version = Clean(options.Version, "version");
        if (!version.StartsWith("Version ", StringComparison.Ordinal))
            throw new ConversionRefusedException("The version must have the form 'Version 1.000'.");
        string full = style == "Regular" ? family : $"{family} {style}";
        string postScript = options.PostScriptName ?? MakePostScript(family, style);
        if (postScript.Length is 0 or > 63 || postScript.Any(c => c is < '!' or > '~' or '[' or ']' or '(' or ')' or '{' or '}' or '<' or '>' or '/' or '%'))
            throw new ConversionRefusedException($"'{postScript}' is not a PostScript name: 1-63 printable ASCII characters "
                + "without spaces and []{}()<>/%.");
        string unique = Clean(options.UniqueId ?? $"TSharpVision Font Designer: {full}: {version["Version ".Length..]}", "unique identifier");
        return new TrueTypeNames(family, style, full, postScript, version, unique,
            OneLine(font.Metadata.Attribution), OneLine(font.Metadata.Description), ParseRevision(version));
    }

    private static string Clean(string text, string what)
    {
        string value = text.Trim();
        if (value.Length > MaxName) throw new ConversionRefusedException($"The {what} is longer than {MaxName} characters.");
        if (value.Any(char.IsControl)) throw new ConversionRefusedException($"The {what} has a control character.");
        return value;
    }

    // A name record can hold line breaks, but most tools show one line: they become spaces.
    private static string OneLine(string text) => text.Replace("\r\n", " ").Replace('\n', ' ').Trim();

    private static string MakePostScript(string family, string style)
    {
        static string Part(string text) => new([.. text.Where(c => c is >= '!' and <= '~' and not ('[' or ']' or '(' or ')' or '{' or '}' or '<' or '>' or '/' or '%' or '-'))]);
        string name = Part(family);
        if (name.Length == 0) name = "TVFFont";
        string result = $"{name}-{Part(style)}".TrimEnd('-');
        return result.Length > 63 ? result[..63] : result;
    }

    // 'Version 1.250' is head.fontRevision 1.25 as 16.16; anything else is 1.0.
    private static uint ParseRevision(string version)
    {
        string number = version["Version ".Length..].Split(' ', ';')[0];
        return decimal.TryParse(number, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal value)
            && value is >= 0 and < 32768
            ? (uint)Math.Round(value * 65536m, MidpointRounding.AwayFromZero)
            : 0x00010000;
    }
}
