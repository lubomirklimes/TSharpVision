using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.Import;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Formats;

/// <summary>
/// Glyph Bitmap Distribution Format (Adobe, version 2.2 of the specification), written as <c>STARTFONT 2.1</c> with a
/// fixed cell. TVF has fixed cells only, so a proportional BDF is refused. Text is written with <c>\n</c> line ends,
/// as ASCII unless the font's names need UTF-8; it is read as UTF-8, or as Latin-1 when it is not UTF-8.
/// </summary>
internal static class BdfCodec
{
    private const int MaxFileBytes = 16 * 1024 * 1024;
    private const int MaxChars = TvfFormat.MaxGlyphs;
    private const int MaxProperties = 1024;
    private const int MaxBox = 4096;
    private const int Resolution = 75;
    private const int Examples = 5;
    private const string ExportComment = "Exported by TSharpVision FontDesigner";

    /// <summary>Properties that only restate the cell, which TVF keeps by other means.</summary>
    private static readonly HashSet<string> s_derived =
    [
        "SPACING", "PIXEL_SIZE", "POINT_SIZE", "RESOLUTION", "RESOLUTION_X", "RESOLUTION_Y", "AVERAGE_WIDTH",
        "CHARSET_REGISTRY", "CHARSET_ENCODING", "FONT_ASCENT", "FONT_DESCENT",
    ];

    /// <summary>Properties whose information goes into the TVF metadata.</summary>
    private static readonly HashSet<string> s_metadata =
        ["FAMILY_NAME", "COPYRIGHT", "TSV_DESCRIPTION", "TSV_SOURCE", "TSV_ATTRIBUTION"];

    // ── Export ───────────────────────────────────────────────────────────────

    /// <param name="font">A valid font.</param>
    /// <param name="tightBoxes">Each glyph's box is its ink; otherwise the whole cell.</param>
    public static ExportResult Export(TvfFont font, bool tightBoxes)
    {
        var report = new ConversionReport("export", FontFormat.Bdf);
        int width = font.Width, height = font.Height, ascent = font.Baseline, descent = height - font.Baseline;
        TvfMetadata meta = font.Metadata;
        var text = new StringBuilder();
        void Line(FormattableString line) => text.Append(FormattableString.Invariant(line)).Append('\n');

        // The records: one per Unicode entry in scalar order, then each unmapped glyph in ID order.
        var mappedIds = new HashSet<int>(font.Unicode.Values);
        var records = new List<(string Name, int Encoding, TvfGlyph Glyph)>(font.Unicode.Count + font.Glyphs.Count);
        foreach ((int scalar, int id) in font.Unicode) records.Add((GlyphName(scalar), scalar, font.Glyphs[id]));
        int[] unmapped = [.. font.Glyphs.Keys.Where(id => !mappedIds.Contains(id))];
        foreach (int id in unmapped) records.Add(($"gid{id.ToString(CultureInfo.InvariantCulture)}", -1, font.Glyphs[id]));

        Line($"STARTFONT 2.1");
        Line($"COMMENT {ExportComment}");
        Line($"FONT {FontName(meta.Family, width, height)}");
        Line($"SIZE {height} {Resolution} {Resolution}");
        Line($"FONTBOUNDINGBOX {width} {height} 0 {-descent}");

        var properties = new List<string>
        {
            $"FAMILY_NAME {Quoted(meta.Family)}",
            FormattableString.Invariant($"FONT_ASCENT {ascent}"),
            FormattableString.Invariant($"FONT_DESCENT {descent}"),
            "SPACING \"C\"",
            FormattableString.Invariant($"PIXEL_SIZE {height}"),
            FormattableString.Invariant($"POINT_SIZE {height * 10}"),
            FormattableString.Invariant($"RESOLUTION_X {Resolution}"),
            FormattableString.Invariant($"RESOLUTION_Y {Resolution}"),
            FormattableString.Invariant($"AVERAGE_WIDTH {width * 10}"),
            "CHARSET_REGISTRY \"ISO10646\"",
            "CHARSET_ENCODING \"1\"",
        };
        if (meta.Attribution.Length > 0)
        {
            properties.Add($"COPYRIGHT {Quoted(meta.Attribution.Replace('\n', ' '))}");
            if (meta.Attribution.Contains('\n')) properties.Add($"TSV_ATTRIBUTION {Quoted(Escape(meta.Attribution))}");
        }
        if (meta.Description.Length > 0) properties.Add($"TSV_DESCRIPTION {Quoted(Escape(meta.Description))}");
        if (meta.Source.Length > 0) properties.Add($"TSV_SOURCE {Quoted(Escape(meta.Source))}");
        Line($"STARTPROPERTIES {properties.Count}");
        foreach (string property in properties) text.Append(property).Append('\n');
        Line($"ENDPROPERTIES");
        Line($"CHARS {records.Count}");

        // SWIDTH = DWIDTH * 1000 / (point size * resolution / 72), the point size being the height; half rounds up.
        long swidthNumerator = width * 1000L * 72, swidthDenominator = height * (long)Resolution;
        long swidth = (swidthNumerator * 2 + swidthDenominator) / (swidthDenominator * 2);
        foreach ((string name, int encoding, TvfGlyph glyph) in records)
        {
            Line($"STARTCHAR {name}");
            Line($"ENCODING {encoding}");
            Line($"SWIDTH {swidth} 0");
            Line($"DWIDTH {width} 0");
            int left = 0, top = 0, boxWidth = width, boxHeight = height;
            if (tightBoxes)
            {
                if (InkBox(glyph) is { } box) (left, top, boxWidth, boxHeight) = box;
                else boxWidth = boxHeight = 0;
            }
            int bottomOffset = boxHeight == 0 ? 0 : ascent - (top + boxHeight);
            Line($"BBX {boxWidth} {boxHeight} {left} {bottomOffset}");
            Line($"BITMAP");
            var row = new byte[TvfGlyph.GetRowBytes(boxWidth)];
            for (int y = 0; y < boxHeight; y++)
            {
                Array.Clear(row);
                for (int x = 0; x < boxWidth; x++)
                    if (glyph[left + x, top + y]) row[x / 8] |= (byte)(0x80 >> (x % 8));
                text.Append(Convert.ToHexString(row)).Append('\n');
            }
            Line($"ENDCHAR");
        }
        Line($"ENDFONT");

        // The report.
        report.Exact("bitmaps", $"{font.Glyphs.Count} glyph bitmaps of {width}x{height} pixels are written bit for bit"
            + (tightBoxes ? ", each in the box of its ink." : ", each in the whole cell."));
        report.Exact("cell", $"The cell is {width}x{height}: DWIDTH {width}, FONT_ASCENT {ascent}, FONT_DESCENT {descent}.");
        report.Exact("baseline", $"The baseline {ascent} is FONT_ASCENT.");
        report.Exact("unicode", $"{font.Unicode.Count} Unicode entries are glyph encodings (CHARSET_REGISTRY ISO10646).");
        int aliased = font.Unicode.GroupBy(e => e.Value).Count(g => g.Count() > 1);
        if (aliased > 0)
            report.Transformed("aliases",
                $"BDF encodes one character per glyph; the {aliased} glyphs with several characters are written once per character. "
                + "An import merges identical bitmaps again.");
        if (unmapped.Length > 0)
            report.Exact("unmapped-glyphs", $"{unmapped.Length} glyphs without a character are kept unencoded (ENCODING -1).");
        GlyphIdReport(font, report);
        if (font.LegacyMaps.Count > 0)
            report.Unsupported("legacy-maps",
                $"BDF has no legacy maps; {font.LegacyMaps.Count} are not written: {string.Join(", ", font.LegacyMaps.Keys)}.");
        report.Exact("family", "The family is FAMILY_NAME and the family field of the FONT name.");
        if (meta.Description.Length > 0) report.Exact("description", "The description is the property TSV_DESCRIPTION.");
        if (meta.Source.Length > 0) report.Exact("source", "The source is the property TSV_SOURCE.");
        if (meta.Attribution.Length > 0)
            report.Exact("attribution", meta.Attribution.Contains('\n')
                ? "The attribution is COPYRIGHT, on one line, and exactly the property TSV_ATTRIBUTION."
                : "The attribution is COPYRIGHT.");
        if (font.SourceWidth != 0 && (font.SourceWidth != width || font.SourceHeight != height))
            report.Unsupported("source-size", $"BDF has no place for the source size {font.SourceWidth}x{font.SourceHeight}.");
        string written = text.ToString();
        if (!Ascii.IsValid(written))
            report.Normalized("text-encoding", "The names have characters beyond ASCII; they are written as UTF-8.");
        return new ExportResult(Encoding.UTF8.GetBytes(written), null, report);
    }

    /// <summary>Whether an import gives the glyphs back their IDs, as <see cref="Import"/> numbers and merges them.</summary>
    private static void GlyphIdReport(TvfFont font, ConversionReport report)
    {
        var newIds = new Dictionary<int, int>();
        var byBitmap = new Dictionary<TvfGlyph, (int NewId, int OldId)>();
        var merged = new List<(int Kept, int Merged)>();
        int next = 0;
        foreach (int id in font.Unicode.Values)
        {
            if (newIds.ContainsKey(id)) continue;
            TvfGlyph glyph = font.Glyphs[id];
            if (byBitmap.TryGetValue(glyph, out (int NewId, int OldId) first))
            {
                newIds[id] = first.NewId;
                merged.Add((first.OldId, id));
                continue;
            }
            newIds[id] = next;
            byBitmap[glyph] = (next++, id);
        }
        foreach (int id in font.Glyphs.Keys)
            if (!newIds.ContainsKey(id)) newIds[id] = next++;

        if (merged.Count > 0)
            report.Lost("glyph-ids",
                $"BDF has no glyph IDs, and an import merges identical bitmaps: {merged.Count} glyphs would join another, such as "
                + string.Join(", ", merged.Take(Examples).Select(m => $"{m.Merged} into {m.Kept}")) + ".");
        else if (newIds.Any(e => e.Key != e.Value))
            report.Lost("glyph-ids",
                "BDF has no glyph IDs; an import numbers the glyphs in file order (by character, then the unencoded ones), "
                + "which is not their present order.");
        else
            report.Normalized("glyph-ids", "BDF has no glyph IDs; the file order gives an import the same IDs.");
    }

    // ── Import ───────────────────────────────────────────────────────────────

    private sealed record Property(string Name, string? Text, long Number, int Line);

    private sealed record Record(string Name, int Line, int Encoding, bool ExtraEncoding, int? AdvanceX, int? AdvanceY,
        int BoxWidth, int BoxHeight, int BoxX, int BoxY, byte[][] Rows, bool Swidth);

    /// <param name="data">A BDF file of at most 16 MiB.</param>
    /// <param name="sourceName">The file name, for the family and messages.</param>
    /// <exception cref="ConversionRefusedException">Not a valid fixed-cell BDF file, or one TVF cannot hold.</exception>
    public static InterchangeResult Import(ReadOnlySpan<byte> data, string sourceName)
    {
        var report = new ConversionReport("import", FontFormat.Bdf);
        if (data.Length > MaxFileBytes)
            throw new ConversionRefusedException($"The BDF file is {data.Length} bytes; the limit is {MaxFileBytes}.", report);

        string text;
        bool utf8 = true;
        try { text = FontBuilding.StrictUtf8.GetString(data); }
        catch (DecoderFallbackException)
        {
            text = Encoding.Latin1.GetString(data);
            utf8 = false;
        }
        if (text.StartsWith('\uFEFF')) text = text[1..];
        if (!Ascii.IsValid(text))
            report.Normalized("text-encoding", utf8 ? "The text beyond ASCII was read as UTF-8." : "The text is not UTF-8; it was read as Latin-1.");

        string[] lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].EndsWith('\r')) lines[i] = lines[i][..^1];
            foreach (char c in lines[i])
                if (char.IsControl(c) && c != '\t')
                    throw new ConversionRefusedException($"Line {i + 1} has a control character (U+{(int)c:X4}).", report);
        }

        var parser = new Parser(lines, report);
        return parser.Run(sourceName);
    }

    private sealed class Parser(string[] lines, ConversionReport report)
    {
        private int _at;
        private int _line;

        private string? _fontName;
        private bool _size;
        private (int Width, int Height, int X, int Y)? _box;
        private (int X, int Y)? _advance;
        private readonly List<string> _comments = [];
        private readonly List<string> _ignored = [];
        private readonly Dictionary<string, Property> _properties = new(StringComparer.Ordinal);
        private readonly List<Record> _records = [];

        public InterchangeResult Run(string sourceName)
        {
            ReadHeader();
            ReadChars();
            return Build(sourceName);
        }

        // ── Lines ──

        /// <summary>The next line that is not blank, split into its keyword and the rest; false at the end.</summary>
        private bool Next(out string keyword, out string rest)
        {
            while (_at < lines.Length)
            {
                string line = lines[_at++].Trim(' ', '\t');
                if (line.Length == 0) continue;
                _line = _at;
                int space = line.IndexOfAny([' ', '\t']);
                keyword = space < 0 ? line : line[..space];
                rest = space < 0 ? "" : line[(space + 1)..].Trim(' ', '\t');
                return true;
            }
            _line = lines.Length;
            keyword = rest = "";
            return false;
        }

        private ConversionRefusedException Refuse(string message) => new($"Line {_line}: {message}", report);

        private int[] Numbers(string keyword, string rest, int min, int max)
        {
            string[] fields = rest.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < min || fields.Length > max)
                throw Refuse(min == max
                    ? $"{keyword} takes {min} numbers, not {fields.Length}."
                    : $"{keyword} takes {min}-{max} numbers, not {fields.Length}.");
            var numbers = new int[fields.Length];
            for (int i = 0; i < fields.Length; i++)
                if (!int.TryParse(fields[i], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out numbers[i]))
                    throw Refuse($"'{Short(fields[i])}' after {keyword} is not a whole number in the 32-bit range.");
            return numbers;
        }

        // ── Header ──

        private void ReadHeader()
        {
            if (!Next(out string keyword, out string rest) || keyword != "STARTFONT")
                throw Refuse("A BDF file starts with STARTFONT.");
            if (rest is not ("2.1" or "2.2" or "2.3"))
                throw Refuse($"BDF version '{Short(rest)}' is not known; 2.1, 2.2 and 2.3 are.");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            while (true)
            {
                if (!Next(out keyword, out rest)) throw Refuse("The file ends before CHARS.");
                if (keyword is not ("COMMENT" or "STARTPROPERTIES") && !seen.Add(keyword))
                    throw Refuse($"{keyword} appears twice.");
                switch (keyword)
                {
                    case "COMMENT":
                        _comments.Add(rest);
                        break;
                    case "FONT":
                        if (rest.Length == 0) throw Refuse("FONT has no name.");
                        _fontName = rest;
                        break;
                    case "SIZE":
                        Numbers(keyword, rest, 3, 4);
                        _size = true;
                        break;
                    case "FONTBOUNDINGBOX":
                    {
                        int[] n = Numbers(keyword, rest, 4, 4);
                        if (n[0] < 0 || n[1] < 0) throw Refuse("FONTBOUNDINGBOX has a negative size.");
                        _box = (n[0], n[1], n[2], n[3]);
                        break;
                    }
                    case "CONTENTVERSION":
                        Numbers(keyword, rest, 1, 1);
                        _ignored.Add(keyword);
                        break;
                    case "METRICSSET":
                    {
                        int set = Numbers(keyword, rest, 1, 1)[0];
                        if (set is < 0 or > 2) throw Refuse(FormattableString.Invariant($"METRICSSET {set} is not 0, 1 or 2."));
                        if (set == 1) throw Refuse("METRICSSET 1 is vertical writing only; TVF needs horizontal metrics.");
                        if (set == 2) _ignored.Add("vertical metrics");
                        break;
                    }
                    case "SWIDTH":
                        Numbers(keyword, rest, 2, 2);
                        break;
                    case "DWIDTH":
                    {
                        int[] n = Numbers(keyword, rest, 2, 2);
                        _advance = (n[0], n[1]);
                        break;
                    }
                    case "SWIDTH1" or "DWIDTH1" or "VVECTOR":
                        Numbers(keyword, rest, 2, 2);
                        _ignored.Add("vertical metrics");
                        break;
                    case "STARTPROPERTIES":
                        if (!seen.Add(keyword)) throw Refuse("STARTPROPERTIES appears twice.");
                        ReadProperties(Numbers(keyword, rest, 1, 1)[0]);
                        break;
                    case "CHARS":
                    {
                        int count = Numbers(keyword, rest, 1, 1)[0];
                        if (count is < 0 or > MaxChars)
                            throw Refuse(FormattableString.Invariant($"CHARS {count} is outside 0-{MaxChars}, the TVF glyph limit."));
                        _declaredChars = count;
                        return;
                    }
                    case "STARTFONT":
                        throw Refuse("STARTFONT appears again inside the font.");
                    default:
                        throw Refuse($"'{Short(keyword)}' is not a BDF keyword here (before CHARS).");
                }
            }
        }

        private int _declaredChars;

        private void ReadProperties(int declared)
        {
            if (declared is < 0 or > MaxProperties) throw Refuse(FormattableString.Invariant($"STARTPROPERTIES {declared} is outside 0-{MaxProperties}."));
            int count = 0;
            while (true)
            {
                if (!Next(out string keyword, out string rest)) throw Refuse("The file ends inside the properties, before ENDPROPERTIES.");
                if (keyword == "ENDPROPERTIES") break;
                if (keyword == "COMMENT") { _comments.Add(rest); continue; }
                if (keyword is "CHARS" or "STARTCHAR" or "ENDFONT" or "STARTFONT")
                    throw Refuse($"{keyword} inside the properties; ENDPROPERTIES is missing.");
                if (++count > MaxProperties) throw Refuse($"There are more than {MaxProperties} properties.");
                if (_properties.ContainsKey(keyword)) throw Refuse($"The property {Short(keyword)} appears twice.");
                _properties.Add(keyword, ParseValue(keyword, rest));
            }
            if (count != declared)
                report.Normalized("property-count", $"STARTPROPERTIES says {declared} properties; there are {count}.");
        }

        private Property ParseValue(string name, string rest)
        {
            if (rest.StartsWith('"'))
            {
                var value = new StringBuilder();
                int i = 1;
                while (true)
                {
                    if (i >= rest.Length) throw Refuse($"The string of property {Short(name)} has no closing quote.");
                    char c = rest[i++];
                    if (c != '"') { value.Append(c); continue; }
                    if (i < rest.Length && rest[i] == '"') { value.Append('"'); i++; continue; }
                    break;
                }
                if (i != rest.Length) throw Refuse($"Property {Short(name)} has text after its closing quote.");
                return new Property(name, value.ToString(), 0, _line);
            }
            if (!long.TryParse(rest, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long number))
                throw Refuse($"Property {Short(name)} has neither a whole number nor a quoted string.");
            return new Property(name, null, number, _line);
        }

        // ── Glyphs ──

        private void ReadChars()
        {
            while (true)
            {
                if (!Next(out string keyword, out string rest)) throw Refuse("The file ends without ENDFONT.");
                switch (keyword)
                {
                    case "COMMENT":
                        _comments.Add(rest);
                        continue;
                    case "STARTCHAR":
                        if (_records.Count >= MaxChars) throw Refuse($"There are more than {MaxChars} glyphs, the TVF limit.");
                        _records.Add(ReadChar(rest));
                        continue;
                    case "ENDFONT":
                        if (Next(out string after, out _)) throw Refuse($"'{Short(after)}' after ENDFONT.");
                        if (_records.Count != _declaredChars)
                            throw Refuse($"CHARS says {_declaredChars} glyphs; the file has {_records.Count}.");
                        return;
                    case "STARTFONT":
                        throw Refuse("STARTFONT appears again inside the font.");
                    default:
                        throw Refuse($"'{Short(keyword)}' where STARTCHAR or ENDFONT belongs.");
                }
            }
        }

        private Record ReadChar(string name)
        {
            if (name.Length == 0) throw Refuse("STARTCHAR has no name.");
            int start = _line;
            int? encoding = null;
            bool extra = false, swidth = false;
            (int X, int Y)? advance = null;
            (int W, int H, int X, int Y)? box = null;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            while (true)
            {
                if (!Next(out string keyword, out string rest))
                    throw Refuse($"The file ends inside glyph '{Short(name)}' (line {start}); ENDCHAR is missing.");
                if (keyword != "COMMENT" && !seen.Add(keyword)) throw Refuse($"{keyword} appears twice in glyph '{Short(name)}'.");
                switch (keyword)
                {
                    case "COMMENT":
                        _comments.Add(rest);
                        break;
                    case "ENCODING":
                    {
                        int[] n = Numbers(keyword, rest, 1, 2);
                        if (n[0] < -1) throw Refuse(FormattableString.Invariant($"ENCODING {n[0]} is neither -1 nor a code."));
                        if (n.Length == 2 && n[0] != -1) throw Refuse("A second ENCODING number follows -1 only.");
                        encoding = n[0];
                        extra = n.Length == 2;
                        break;
                    }
                    case "SWIDTH":
                        Numbers(keyword, rest, 2, 2);
                        swidth = true;
                        break;
                    case "DWIDTH":
                    {
                        int[] n = Numbers(keyword, rest, 2, 2);
                        advance = (n[0], n[1]);
                        break;
                    }
                    case "SWIDTH1" or "DWIDTH1" or "VVECTOR":
                        Numbers(keyword, rest, 2, 2);
                        _ignored.Add("vertical metrics");
                        break;
                    case "BBX":
                    {
                        int[] n = Numbers(keyword, rest, 4, 4);
                        if (n[0] < 0 || n[1] < 0) throw Refuse($"BBX of glyph '{Short(name)}' has a negative size.");
                        if (n[0] > MaxBox || n[1] > MaxBox)
                            throw Refuse($"BBX of glyph '{Short(name)}' is {n[0]}x{n[1]}; a box larger than {MaxBox} pixels cannot fit a TVF cell.");
                        box = (n[0], n[1], n[2], n[3]);
                        break;
                    }
                    case "BITMAP":
                    {
                        if (rest.Length > 0) throw Refuse("BITMAP takes nothing after it.");
                        if (encoding is not { } code) throw Refuse($"Glyph '{Short(name)}' has no ENCODING before BITMAP.");
                        if (box is not { } b) throw Refuse($"Glyph '{Short(name)}' has no BBX before BITMAP.");
                        byte[][] rows = ReadRows(name, b.W, b.H);
                        if (!Next(out string end, out _) || end != "ENDCHAR")
                            throw Refuse(end.Length > 0 && IsHex(end)
                                ? $"Glyph '{Short(name)}' has more bitmap rows than its BBX height {b.H}."
                                : $"Glyph '{Short(name)}' (line {start}) has no ENDCHAR.");
                        return new Record(name, start, code, extra, advance?.X, advance?.Y, b.W, b.H, b.X, b.Y, rows, swidth);
                    }
                    case "ENDCHAR":
                        throw Refuse($"Glyph '{Short(name)}' has no BITMAP.");
                    case "STARTCHAR" or "ENDFONT" or "STARTFONT":
                        throw Refuse($"{keyword} inside glyph '{Short(name)}' (line {start}); ENDCHAR is missing.");
                    default:
                        throw Refuse($"'{Short(keyword)}' is not a BDF keyword inside a glyph.");
                }
            }
        }

        /// <summary>
        /// The rows of a bitmap, each exactly ceil(width / 8) bytes. A row may have more bytes only when they are zero;
        /// bits beyond the width must be zero.
        /// </summary>
        private byte[][] ReadRows(string name, int width, int height)
        {
            int bytes = TvfGlyph.GetRowBytes(width);
            int unused = width % 8 == 0 ? 0 : 0xFF >> (width % 8);
            // Grown row by row: the height comes from the file, and a hostile BBX must not allocate before rows exist.
            var rows = new List<byte[]>();
            for (int y = 0; y < height; y++)
            {
                if (!Next(out string row, out string rest) || row == "ENDCHAR")
                    throw Refuse($"Glyph '{Short(name)}' has {y} bitmap rows; its BBX height is {height}.");
                if (rest.Length > 0 || !IsHex(row))
                    throw Refuse($"Bitmap row {y} of glyph '{Short(name)}' is not hexadecimal digits.");
                if (row.Length % 2 != 0)
                    throw Refuse($"Bitmap row {y} of glyph '{Short(name)}' has an odd number of hexadecimal digits.");
                if (row.Length < bytes * 2L)
                    throw Refuse($"Bitmap row {y} of glyph '{Short(name)}' has {row.Length} hexadecimal digits; "
                        + $"a width of {width} needs {bytes * 2}.");
                byte[] value = Convert.FromHexString(row);
                if (value.AsSpan(bytes).ContainsAnyExcept((byte)0))
                    throw Refuse($"Bitmap row {y} of glyph '{Short(name)}' has ink beyond its BBX width {width}.");
                if (unused != 0 && (value[bytes - 1] & unused) != 0)
                    throw Refuse($"Bitmap row {y} of glyph '{Short(name)}' has ink beyond its BBX width {width}.");
                rows.Add(value.Length == bytes ? value : value[..bytes]);
            }
            return [.. rows];
        }

        // ── The font ──

        private InterchangeResult Build(string sourceName)
        {
            _line = 0;
            // The cell.
            long ascent, descent;
            bool fromProperties = true;
            if (NumberProperty("FONT_ASCENT") is { } a) ascent = a;
            else if (_box is { } b) { ascent = (long)b.Height + b.Y; fromProperties = false; }
            else throw Fail("The file has neither FONT_ASCENT nor FONTBOUNDINGBOX; the baseline is unknown.");
            if (NumberProperty("FONT_DESCENT") is { } d) descent = d;
            else if (_box is { } b) { descent = -(long)b.Y; fromProperties = false; }
            else throw Fail("The file has neither FONT_DESCENT nor FONTBOUNDINGBOX; the cell height is unknown.");
            long height = ascent + descent;
            if (height is < 1 or > TvfFormat.MaxSide)
                throw Fail(FormattableString.Invariant($"The cell height (ascent {ascent} + descent {descent}) is {height}; TVF holds 1-{TvfFormat.MaxSide}."));
            if (ascent < 1 || descent < 0)
                throw Fail(FormattableString.Invariant($"The ascent {ascent} and descent {descent} give no baseline inside the cell; TVF needs an ascent of 1-{height}."));
            if (_records.Count == 0) throw Fail("The font has no glyphs.");

            var advances = new SortedSet<int>();
            bool defaultedAdvance = false;
            foreach (Record r in _records)
            {
                int x, y;
                if (r.AdvanceX is { } rx) (x, y) = (rx, r.AdvanceY ?? 0);
                else if (_advance is { } fa) (x, y) = fa;
                else if (_box is { } b) { (x, y) = (b.Width, 0); defaultedAdvance = true; }
                else throw Fail($"Glyph '{Short(r.Name)}' (line {r.Line}) has no DWIDTH, and the font has neither DWIDTH nor FONTBOUNDINGBOX.");
                if (y != 0) throw Fail(FormattableString.Invariant($"Glyph '{Short(r.Name)}' (line {r.Line}) advances vertically (DWIDTH {x} {y}); TVF needs DWIDTH y 0."));
                advances.Add(x);
            }
            if (advances.Count > 1)
                throw Fail("The font is proportional: its glyphs advance by "
                    + string.Join(", ", advances.Take(8)) + (advances.Count > 8 ? ", ..." : "")
                    + " pixels. TVF has one fixed cell width; make every DWIDTH the same before importing.");
            int width = advances.Min;
            if (width is < 1 or > TvfFormat.MaxSide)
                throw Fail(FormattableString.Invariant($"The cell width (DWIDTH) is {width}; TVF holds 1-{TvfFormat.MaxSide}."));
            int cellHeight = (int)height, baseline = (int)ascent;

            // The encoding.
            (string? registry, string? encodingName) = Charset();
            bool isUnicode = string.Equals(registry, "ISO10646", StringComparison.OrdinalIgnoreCase);
            string mapName = isUnicode ? "" : MapName(registry, encodingName);

            // The glyphs, in file order; identical bitmaps of two characters become one glyph.
            var glyphs = ImmutableSortedDictionary.CreateBuilder<int, TvfGlyph>();
            var unicode = ImmutableSortedDictionary.CreateBuilder<int, int>();
            var codes = ImmutableSortedDictionary.CreateBuilder<int, int>();
            var byBitmap = new Dictionary<TvfGlyph, int>();
            List<int> duplicates = [], invalid = [], highCodes = [];
            List<string> foreignNames = [];
            int unencoded = 0, extraEncodings = 0, merged = 0;
            bool swidth = false;
            foreach (Record r in _records)
            {
                TvfGlyph glyph = Place(r, width, cellHeight, baseline);
                swidth |= r.Swidth;
                if (!IsExportName(r)) foreignNames.Add(r.Name);
                int code = r.Encoding;
                if (code == -1)
                {
                    unencoded++;
                    if (r.ExtraEncoding) extraEncodings++;
                    Keep(glyph);
                }
                else if (isUnicode)
                {
                    if (!Rune.IsValid(code)) { invalid.Add(code); Keep(glyph); }
                    else if (unicode.ContainsKey(code)) { duplicates.Add(code); Keep(glyph); }
                    else if (byBitmap.TryGetValue(glyph, out int same)) { unicode.Add(code, same); merged++; }
                    else
                    {
                        int id = Keep(glyph);
                        byBitmap.Add(glyph, id);
                        unicode.Add(code, id);
                    }
                }
                else
                {
                    if (code > 255) { highCodes.Add(code); Keep(glyph); }
                    else if (codes.ContainsKey(code)) { duplicates.Add(code); Keep(glyph); }
                    else codes.Add(code, Keep(glyph));
                }
            }

            int Keep(TvfGlyph glyph)
            {
                int id = glyphs.Count;
                glyphs.Add(id, glyph);
                return id;
            }

            // The metadata.
            TvfMetadata meta = Metadata(sourceName);

            // The report.
            report.Exact("bitmaps", $"{_records.Count} glyph bitmaps are placed in the {width}x{cellHeight} cell bit for bit.");
            if (fromProperties)
            {
                report.Exact("cell", FormattableString.Invariant($"The cell is {width}x{cellHeight}: DWIDTH {width}, FONT_ASCENT {ascent}, FONT_DESCENT {descent}."));
                report.Exact("baseline", $"The baseline {baseline} is FONT_ASCENT.");
            }
            else
            {
                report.Exact("cell", $"The cell is {width}x{cellHeight}.");
                report.Defaulted("baseline", $"The file has no FONT_ASCENT or FONT_DESCENT; the baseline {baseline} comes from FONTBOUNDINGBOX.");
            }
            if (defaultedAdvance)
                report.Defaulted("advance", "Glyphs without DWIDTH advance by the width of FONTBOUNDINGBOX.");
            if (isUnicode)
            {
                report.Exact("unicode", $"{unicode.Count} glyph encodings are Unicode entries (CHARSET_REGISTRY {registry}).");
                if (merged > 0)
                    report.Normalized("aliases-merged",
                        $"{merged} characters show the same bitmap as an earlier one; they share its glyph instead of a copy.");
                if (invalid.Count > 0)
                    report.Unresolved("invalid-encoding",
                        $"{invalid.Count} encodings are not Unicode characters; their glyphs stay unmapped: {Codes(invalid)}.");
            }
            else
            {
                report.Unresolved("unicode",
                    $"CHARSET_REGISTRY is {(registry is null ? "missing" : $"'{registry}-{encodingName}'")}, not ISO10646; "
                    + $"{codes.Count} codes become the legacy map '{mapName}'. Apply a mapping profile to give the glyphs characters.");
                if (highCodes.Count > 0)
                    report.Unresolved("codes",
                        $"A legacy map holds codes 0-255; {highCodes.Count} glyphs with higher codes stay unmapped: {Codes(highCodes)}.");
            }
            if (duplicates.Count > 0)
                report.Unresolved("duplicate-encoding",
                    $"{duplicates.Count} encodings appear more than once; the first glyph keeps each, the others stay unmapped: {Codes(duplicates)}.");
            if (unencoded > 0)
                report.Exact("unencoded-glyphs", $"{unencoded} unencoded glyphs (ENCODING -1) are kept unmapped.");
            if (extraEncodings > 0)
                report.Unsupported("alternate-encodings",
                    $"{extraEncodings} unencoded glyphs have a second, non-standard ENCODING number; it is not kept.");
            report.Defaulted("glyph-ids", $"BDF has no glyph IDs; the {glyphs.Count} glyphs are numbered 0-{glyphs.Count - 1} in file order.");
            if (foreignNames.Count > 0)
                report.Lost("glyph-names",
                    $"TVF has no glyph names; {foreignNames.Count} names are not kept, such as "
                    + string.Join(", ", foreignNames.Take(Examples).Select(n => $"'{Short(n)}'")) + ".");
            else
                report.Normalized("glyph-names", "The glyph names only restate the encodings (uniXXXX, gidN).");
            if (swidth) report.Normalized("swidth", "SWIDTH, the scalable advance, follows from the cell and is not kept.");
            if (_size) report.Normalized("size", "SIZE follows from the cell and is not kept.");

            ReportProperties(meta, width, cellHeight);
            if (_ignored.Count > 0)
                report.Unsupported("ignored", $"TVF has no place for: {string.Join(", ", _ignored.Distinct())}.");

            TvfFont font = FontBuilding.Create(width, cellHeight, baseline, meta, glyphs, unicode,
                isUnicode ? [] : [new TvfLegacyMap(mapName, TvfInversePolicy.None, codes)], width, cellHeight);
            return new InterchangeResult(font, report);
        }

        private ConversionRefusedException Fail(string message) => new(message, report);

        /// <summary>A glyph's pixels in the cell. Ink outside the cell is refused: nothing is cut off or moved.</summary>
        private TvfGlyph Place(Record r, int width, int height, int ascent)
        {
            int stride = TvfGlyph.GetRowBytes(width);
            var cell = new byte[stride * height];
            long top = ascent - ((long)r.BoxY + r.BoxHeight);
            for (int row = 0; row < r.BoxHeight; row++)
            {
                byte[] bits = r.Rows[row];
                for (int col = 0; col < r.BoxWidth; col++)
                {
                    if ((bits[col / 8] & (0x80 >> (col % 8))) == 0) continue;
                    long x = (long)r.BoxX + col, y = top + row;
                    if (x < 0 || x >= width || y < 0 || y >= height)
                        throw Fail(FormattableString.Invariant($"Glyph '{Short(r.Name)}' (line {r.Line}) has ink at ({x}, {y}), outside the {width}x{height} cell. ")
                            + "Nothing was cut off; correct its BBX or the font's ascent, descent and DWIDTH.");
                    cell[(int)y * stride + (int)x / 8] |= (byte)(0x80 >> (int)(x % 8));
                }
            }
            return TvfGlyph.FromRows(width, height, cell);
        }

        private bool IsExportName(Record r)
        {
            if (r.Encoding >= 0) return r.Name == GlyphName(r.Encoding);
            return r.Name.Length > 3 && r.Name.StartsWith("gid", StringComparison.Ordinal) && r.Name[3..].All(char.IsAsciiDigit);
        }

        private long? NumberProperty(string name)
        {
            if (!_properties.TryGetValue(name, out Property? p)) return null;
            if (p.Text != null) throw new ConversionRefusedException($"Line {p.Line}: the property {name} must be a number.", report);
            return p.Number;
        }

        private string? StringProperty(string name)
        {
            if (!_properties.TryGetValue(name, out Property? p)) return null;
            if (p.Text == null) throw new ConversionRefusedException($"Line {p.Line}: the property {name} must be a quoted string.", report);
            return p.Text;
        }

        private string[]? XlfdFields() =>
            _fontName is { } name && name.StartsWith('-') && name.Split('-') is { Length: 15 } fields ? fields : null;

        private (string? Registry, string? Encoding) Charset()
        {
            string? registry = StringProperty("CHARSET_REGISTRY"), encoding = StringProperty("CHARSET_ENCODING");
            if (registry == null && XlfdFields() is { } fields)
            {
                registry = fields[13];
                encoding ??= fields[14];
            }
            return (string.IsNullOrWhiteSpace(registry) ? null : registry.Trim(), encoding?.Trim());
        }

        private static string MapName(string? registry, string? encoding)
        {
            if (registry == null) return "bdf";
            string raw = (string.IsNullOrEmpty(encoding) ? registry : $"{registry}-{encoding}").ToLowerInvariant();
            string name = new([.. raw.Select(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '-' or '.' ? c : '-')]);
            if (name.Length > TvfFormat.MaxLegacyMapName) name = name[..TvfFormat.MaxLegacyMapName];
            return FontBuilding.MapNameError(name) == null ? name : "bdf";
        }

        private TvfMetadata Metadata(string sourceName)
        {
            string? family = StringProperty("FAMILY_NAME");
            string familyFrom = "FAMILY_NAME";
            if (family == null && XlfdFields() is { } fields && fields[2].Length > 0)
            {
                family = fields[2];
                familyFrom = "the FONT name";
            }
            if (family != null && new TvfMetadata(family).Validate() is { } familyError)
            {
                report.Lost("family", $"The family from {familyFrom} cannot be kept: {familyError}.");
                family = null;
            }
            if (family == null)
            {
                family = FontInterchange.FamilyFrom(sourceName);
                report.Defaulted("family", $"The family '{family}' comes from the file name.");
            }
            else
            {
                report.Exact("family", $"The family '{family}' is {familyFrom}.");
            }

            string? attribution = StringProperty("TSV_ATTRIBUTION") is { } exact ? Unescape(exact) : StringProperty("COPYRIGHT");
            string? description = StringProperty("TSV_DESCRIPTION") is { } d ? Unescape(d) : null;
            string? source = StringProperty("TSV_SOURCE") is { } s ? Unescape(s) : null;
            description = Checked("description", description, text => new TvfMetadata(family, Description: text));
            source = Checked("source", source, text => new TvfMetadata(family, Source: text));
            attribution = Checked("attribution", attribution, text => new TvfMetadata(family, Attribution: text));
            if (source == null)
            {
                source = $"Imported from {BitmapImport.Printable(sourceName)} as BDF";
                if (new TvfMetadata(family, Source: source).Validate() != null) source = "Imported as BDF";
                report.Defaulted("source", "The source names the imported file.");
            }
            return new TvfMetadata(family, description ?? "", source, attribution ?? "");

            string? Checked(string field, string? value, Func<string, TvfMetadata> alone)
            {
                if (value == null) return null;
                if (alone(value).Validate() is { } error)
                {
                    report.Lost(field, $"The {field} cannot be kept: {error}.");
                    return null;
                }
                if (value.Length > 0) report.Exact(field, $"The {field} is read from its property.");
                return value;
            }
        }

        private void ReportProperties(TvfMetadata meta, int width, int height)
        {
            string[] other = [.. _properties.Keys.Where(k => !s_derived.Contains(k) && !s_metadata.Contains(k)).Order(StringComparer.Ordinal)];
            if (other.Length > 0)
                report.Unsupported("properties",
                    $"TVF has no place for {other.Length} properties: {string.Join(", ", other.Take(8))}{(other.Length > 8 ? ", ..." : "")}.");
            if (_properties.Keys.Any(s_derived.Contains))
                report.Normalized("derived-properties", "Properties that restate the cell and the character set are not kept.");
            if (_fontName != null)
            {
                if (_fontName == FontName(meta.Family, width, height))
                    report.Normalized("font-name", "The FONT name follows from the family and the cell.");
                else
                    report.Unsupported("font-name", $"TVF has no place for the FONT name '{Short(_fontName)}'.");
            }
            string[] comments = [.. _comments.Where(c => c != ExportComment)];
            if (comments.Length > 0)
                report.Unsupported("comments", $"TVF has no place for {comments.Length} COMMENT lines.");
        }
    }

    // ── Shared ───────────────────────────────────────────────────────────────

    /// <summary>The name the export gives the glyph of a character.</summary>
    private static string GlyphName(int scalar) =>
        scalar <= 0xFFFF
            ? string.Create(CultureInfo.InvariantCulture, $"uni{scalar:X4}")
            : string.Create(CultureInfo.InvariantCulture, $"u{scalar:X}");

    /// <summary>The XLFD name of an export.</summary>
    private static string FontName(string family, int width, int height)
    {
        string name = new string([.. family.Where(c => c is >= ' ' and <= '~' and not ('-' or '*' or '?' or '"' or ','))]).Trim();
        if (name.Length == 0) name = "Unnamed";
        return string.Create(CultureInfo.InvariantCulture,
            $"-TSharpVision-{name}-Medium-R-Normal--{height}-{height * 10}-{Resolution}-{Resolution}-C-{width * 10}-ISO10646-1");
    }

    private static (int Left, int Top, int Width, int Height)? InkBox(TvfGlyph glyph)
    {
        if (glyph.InkRows() is not { } rows) return null;
        int left = glyph.Width, right = -1;
        for (int y = rows.Top; y <= rows.Bottom; y++)
            for (int x = 0; x < glyph.Width; x++)
                if (glyph[x, y])
                {
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                }
        return (left, rows.Top, right - left + 1, rows.Bottom - rows.Top + 1);
    }

    private static string Quoted(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";

    /// <summary>TVF text in a one-line property: a backslash doubled, a line end as <c>\n</c>.</summary>
    private static string Escape(string value) => value.Replace("\\", "\\\\").Replace("\n", "\\n");

    private static string Unescape(string value)
    {
        if (!value.Contains('\\')) return value;
        var text = new StringBuilder(value.Length);
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c == '\\' && i + 1 < value.Length && value[i + 1] is '\\' or 'n')
            {
                text.Append(value[++i] == 'n' ? '\n' : '\\');
                continue;
            }
            text.Append(c);
        }
        return text.ToString();
    }

    private static bool IsHex(string text) => text.Length > 0 && text.All(char.IsAsciiHexDigit);

    private static string Codes(List<int> codes) =>
        string.Join(", ", codes.Take(Examples).Select(c => c.ToString(CultureInfo.InvariantCulture)))
        + (codes.Count > Examples ? $" and {codes.Count - Examples} more" : "");

    private static string Short(string text) => text.Length <= 40 ? text : text[..40] + "...";
}
