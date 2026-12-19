using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TSharpVision.FontDesigner.Cli;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Formats;

/// <summary>How the bytes of a RAW export are laid out.</summary>
/// <param name="Scanline">False: glyph after glyph, each row padded to a byte. True: each scanline holds that row of every glyph.</param>
/// <param name="LeastSignificantFirst">Bit 0 is the leftmost pixel instead of bit 7.</param>
/// <param name="WordPadded">A scanline is padded to 16 bits instead of 8 (scanline layout only).</param>
/// <param name="Offset">Bytes before the first glyph.</param>
internal sealed record RawLayout(bool Scanline = false, bool LeastSignificantFirst = false, bool WordPadded = false, int Offset = 0)
{
    public string Describe() =>
        $"{(Scanline ? $"scanline, padded to {(WordPadded ? "16" : "8")} bits" : "glyph by glyph")}, "
        + $"bit {(LeastSignificantFirst ? 0 : 7)} left" + (Offset > 0 ? $", offset {Offset}" : "");
}

/// <summary>Where the glyph cells of a machine-readable PNG atlas are.</summary>
/// <param name="Columns">Cells in a row of the atlas.</param>
/// <param name="CellWidth">Glyph width in source pixels.</param>
/// <param name="CellHeight">Glyph height in source pixels.</param>
/// <param name="Scale">Image pixels per source pixel, across and down.</param>
/// <param name="Spacing">Image pixels between cells.</param>
/// <param name="Margin">Image pixels around the cells.</param>
/// <param name="Ink">The ink color, RRGGBB.</param>
/// <param name="Paper">The paper color, RRGGBB, or null for transparent.</param>
internal sealed record AtlasLayout(int Columns, int CellWidth, int CellHeight, int Scale = 1, int Spacing = 0, int Margin = 0,
    int Ink = 0x000000, int? Paper = 0xFFFFFF)
{
    public const int MaxScale = 16, MaxSpacing = 64, MaxColumns = 4096;

    public int Rows(int slots) => (slots + Columns - 1) / Columns;

    public long ImageWidth => 2L * Margin + (long)Columns * CellWidth * Scale + (long)(Columns - 1) * Spacing;

    public long ImageHeight(int slots) => 2L * Margin + (long)Rows(slots) * CellHeight * Scale + (long)Math.Max(0, Rows(slots) - 1) * Spacing;

    /// <summary>The image pixel of a slot's top-left corner.</summary>
    public (long X, long Y) Origin(int slot) =>
        (Margin + (long)(slot % Columns) * (CellWidth * Scale + Spacing), Margin + (long)(slot / Columns) * (CellHeight * Scale + Spacing));

    /// <summary>Why the layout cannot be used, or null.</summary>
    public string? Problem()
    {
        if (Columns is < 1 or > MaxColumns) return $"the column count must be 1-{MaxColumns}";
        if (CellWidth is < 1 or > TvfFormat.MaxSide || CellHeight is < 1 or > TvfFormat.MaxSide)
            return $"the cell must be 1-{TvfFormat.MaxSide} pixels across and down";
        if (Scale is < 1 or > MaxScale) return $"the scale must be 1-{MaxScale}";
        if (Spacing is < 0 or > MaxSpacing || Margin is < 0 or > MaxSpacing) return $"spacing and margin must be 0-{MaxSpacing}";
        if (Ink is < 0 or > 0xFFFFFF || Paper is < 0 or > 0xFFFFFF) return "a color is not RRGGBB";
        if (Paper == Ink) return "ink and paper must differ";
        return null;
    }
}

/// <summary>What a sidecar says of a font whose glyphs are in the container. Only with them it is checked as a font.</summary>
internal sealed record SidecarFont(int Width, int Height, int Baseline, int SourceWidth, int SourceHeight, TvfMetadata Metadata,
    IReadOnlyDictionary<int, int> Unicode, IReadOnlyDictionary<string, TvfLegacyMap> LegacyMaps);

/// <summary>
/// The metadata sidecar of a RAW file or a PNG atlas (<c>tsharpvision-bitmap-interchange</c>, version 1): what the
/// container cannot hold, so that TVF to container to TVF is exact. It is an interchange file, never a runtime font.
/// See docs/font-designer-cli.md.
/// </summary>
/// <param name="Raw">The RAW layout, or null for an atlas.</param>
/// <param name="Atlas">The atlas layout, or null for RAW.</param>
/// <param name="DataSha256">The SHA-256 of the data file it describes; a pair that does not belong together is refused.</param>
/// <param name="Font">All of the font but the glyphs.</param>
/// <param name="Order">The order the slots were made in, as text (<c>glyphs</c>, <c>map:NAME</c>, <c>unicode</c>).</param>
/// <param name="Slots">Per slot its glyph ID, or null for a blank filler.</param>
internal sealed record InterchangeMetadata(RawLayout? Raw, AtlasLayout? Atlas, string DataSha256, SidecarFont Font, string Order,
    ImmutableArray<int?> Slots)
{
    public const string Format = "tsharpvision-bitmap-interchange";
    public const int Version = 1;
    public const int MaxBytes = 32 * 1024 * 1024;
    public const int MaxSlots = 262144;

    public static string Sha256(ReadOnlySpan<byte> data) => Convert.ToHexStringLower(SHA256.HashData(data));

    /// <summary>The sidecar of an export. Every glyph has to be in a slot.</summary>
    /// <exception cref="ConversionRefusedException">A glyph is in no slot.</exception>
    public static InterchangeMetadata Of(TvfFont font, GlyphSlots slots, GlyphOrderSpec order, RawLayout? raw, AtlasLayout? atlas,
        ReadOnlySpan<byte> data)
    {
        IReadOnlyList<int> omitted = slots.Omitted(font);
        if (omitted.Count > 0)
            throw new ConversionRefusedException($"A metadata sidecar describes every glyph, but {omitted.Count} glyphs are in no slot of "
                + $"the order {order.Describe()}. Export in glyph order, or without --metadata.");
        var described = new SidecarFont(font.Width, font.Height, font.Baseline, font.SourceWidth, font.SourceHeight, font.Metadata,
            font.Unicode, font.LegacyMaps);
        return new InterchangeMetadata(raw, atlas, Sha256(data), described, order.Describe(), slots.Ids);
    }

    public byte[] ToBytes()
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, JsonReport.WriterOptions))
        {
            w.WriteStartObject();
            w.WriteString("format", Format);
            w.WriteNumber("version", Version);
            w.WriteStartObject("container");
            if (Raw is { } raw)
            {
                w.WriteString("kind", "raw");
                w.WriteString("layout", raw.Scanline ? "scanline" : "rows");
                w.WriteString("bitOrder", raw.LeastSignificantFirst ? "lsb" : "msb");
                w.WriteString("pad", raw.WordPadded ? "word" : "byte");
                w.WriteNumber("offset", raw.Offset);
            }
            else
            {
                AtlasLayout a = Atlas!;
                w.WriteString("kind", "atlas");
                w.WriteNumber("columns", a.Columns);
                w.WriteNumber("cellWidth", a.CellWidth);
                w.WriteNumber("cellHeight", a.CellHeight);
                w.WriteNumber("scale", a.Scale);
                w.WriteNumber("spacing", a.Spacing);
                w.WriteNumber("margin", a.Margin);
                w.WriteString("ink", Color(a.Ink));
                w.WriteString("paper", a.Paper is { } paper ? Color(paper) : "transparent");
            }
            w.WriteEndObject();
            w.WriteString("dataSha256", DataSha256);
            w.WriteStartObject("font");
            w.WriteNumber("width", Font.Width);
            w.WriteNumber("height", Font.Height);
            w.WriteNumber("baseline", Font.Baseline);
            w.WriteNumber("sourceWidth", Font.SourceWidth);
            w.WriteNumber("sourceHeight", Font.SourceHeight);
            w.WriteString("family", Font.Metadata.Family);
            w.WriteString("description", Font.Metadata.Description);
            w.WriteString("source", Font.Metadata.Source);
            w.WriteString("attribution", Font.Metadata.Attribution);
            w.WriteEndObject();
            w.WriteString("order", Order);
            w.WriteStartArray("slots");
            foreach (int? id in Slots)
            {
                if (id is int glyph) w.WriteNumberValue(glyph);
                else w.WriteNullValue();
            }
            w.WriteEndArray();
            w.WriteStartArray("unicode");
            foreach ((int scalar, int id) in Font.Unicode)
            {
                w.WriteStartObject();
                w.WriteString("scalar", JsonReport.Scalar(scalar));
                w.WriteNumber("glyph", id);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartArray("legacyMaps");
            foreach (TvfLegacyMap map in Font.LegacyMaps.Values)
            {
                w.WriteStartObject();
                w.WriteString("name", map.Name);
                w.WriteString("inverse", JsonReport.Policy(map.InversePolicy));
                w.WriteStartArray("entries");
                foreach ((int code, int id) in map.Entries)
                {
                    w.WriteStartObject();
                    w.WriteString("code", JsonReport.Code(code));
                    w.WriteNumber("glyph", id);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        stream.WriteByte((byte)'\n');
        return stream.ToArray();
    }

    public static string Color(int rgb) => rgb.ToString("X6", CultureInfo.InvariantCulture);

    /// <summary>RRGGBB, with or without a leading #.</summary>
    public static int? ParseColor(string text)
    {
        if (text.StartsWith('#')) text = text[1..];
        return text.Length == 6 && int.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int rgb) ? rgb : null;
    }

    /// <summary>
    /// The font a container and its sidecar describe: the glyphs from <paramref name="glyphAt"/> by slot, the rest from
    /// the sidecar. A glyph that fills several slots must look the same in each.
    /// </summary>
    /// <exception cref="ConversionRefusedException">The sidecar does not fit the data.</exception>
    public TvfFont Rebuild(Func<int, TvfGlyph> glyphAt, int slotsInData)
    {
        if (slotsInData < Slots.Length)
            throw new ConversionRefusedException($"The metadata lists {Slots.Length} slots, but the data holds {slotsInData}.");
        var glyphs = ImmutableSortedDictionary.CreateBuilder<int, TvfGlyph>();
        for (int slot = 0; slot < Slots.Length; slot++)
        {
            TvfGlyph glyph = glyphAt(slot);
            if (Slots[slot] is not int id)
            {
                if (!glyph.IsBlank) throw new ConversionRefusedException($"Slot {slot} is a blank filler in the metadata but has ink.");
                continue;
            }
            if (glyphs.TryGetValue(id, out TvfGlyph? seen))
            {
                if (!seen.Equals(glyph)) throw new ConversionRefusedException($"Glyph {id} fills several slots with different bitmaps.");
                continue;
            }
            glyphs.Add(id, glyph);
        }
        try
        {
            return FontBuilding.Create(Font.Width, Font.Height, Font.Baseline, Font.Metadata, glyphs, Font.Unicode, Font.LegacyMaps.Values,
                Font.SourceWidth, Font.SourceHeight);
        }
        catch (TvfException ex)
        {
            throw new ConversionRefusedException($"The metadata and the data do not make a valid TVF: {ex.Message}.");
        }
    }

    /// <exception cref="ConversionRefusedException">Not a valid sidecar, or of another version.</exception>
    public static InterchangeMetadata Parse(ReadOnlySpan<byte> bytes, string display)
    {
        if (bytes.Length > MaxBytes) throw Bad(display, "the file is larger than 32 MiB");
        if (bytes.StartsWith("\uFEFF"u8)) bytes = bytes[3..];
        try { FontBuilding.StrictUtf8.GetCharCount(bytes); }
        catch (DecoderFallbackException) { throw Bad(display, "the file is not valid UTF-8"); }
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(bytes.ToArray(),
                new JsonDocumentOptions { MaxDepth = 8, AllowDuplicateProperties = false });
        }
        catch (JsonException ex) { throw Bad(display, $"not valid JSON ({ex.Message})"); }
        using (document)
        {
            JsonElement root = document.RootElement;
            Only(display, root, "the sidecar", "format", "version", "container", "dataSha256", "font", "order", "slots", "unicode", "legacyMaps");
            if (Text(display, root, "format") != Format) throw Bad(display, $"'format' must be \"{Format}\"");
            int version = Number(display, root, "version");
            if (version != Version) throw Bad(display, $"version {version} is not supported; this build reads version {Version}");

            JsonElement container = Get(display, root, "container");
            RawLayout? raw = null;
            AtlasLayout? atlas = null;
            string kind = Text(display, container, "kind");
            if (kind == "raw")
            {
                Only(display, container, "container", "kind", "layout", "bitOrder", "pad", "offset");
                raw = new RawLayout(Choice(display, container, "layout", "rows", "scanline") == "scanline",
                    Choice(display, container, "bitOrder", "msb", "lsb") == "lsb",
                    Choice(display, container, "pad", "byte", "word") == "word",
                    Number(display, container, "offset", 0, TvfFormat.MaxFileBytes));
            }
            else if (kind == "atlas")
            {
                Only(display, container, "container", "kind", "columns", "cellWidth", "cellHeight", "scale", "spacing", "margin", "ink", "paper");
                string paper = Text(display, container, "paper");
                atlas = new AtlasLayout(Number(display, container, "columns", 1, AtlasLayout.MaxColumns),
                    Number(display, container, "cellWidth", 1, TvfFormat.MaxSide), Number(display, container, "cellHeight", 1, TvfFormat.MaxSide),
                    Number(display, container, "scale", 1, AtlasLayout.MaxScale), Number(display, container, "spacing", 0, AtlasLayout.MaxSpacing),
                    Number(display, container, "margin", 0, AtlasLayout.MaxSpacing),
                    ParseColor(Text(display, container, "ink")) ?? throw Bad(display, "'ink' is not RRGGBB"),
                    paper == "transparent" ? null : ParseColor(paper) ?? throw Bad(display, "'paper' is not RRGGBB or transparent"));
                if (atlas.Problem() is { } problem) throw Bad(display, problem);
            }
            else throw Bad(display, "'container.kind' must be raw or atlas");

            string sha = Text(display, root, "dataSha256");
            if (sha.Length != 64 || !sha.All(char.IsAsciiHexDigitLower)) throw Bad(display, "'dataSha256' is not a lowercase SHA-256");

            JsonElement f = Get(display, root, "font");
            Only(display, f, "font", "width", "height", "baseline", "sourceWidth", "sourceHeight", "family", "description", "source", "attribution");
            int width = Number(display, f, "width", 1, TvfFormat.MaxSide), height = Number(display, f, "height", 1, TvfFormat.MaxSide);
            int baseline = Number(display, f, "baseline", 1, height);
            int sourceWidth = Number(display, f, "sourceWidth", 0, ushort.MaxValue), sourceHeight = Number(display, f, "sourceHeight", 0, ushort.MaxValue);
            var texts = new TvfMetadata(Text(display, f, "family"), Text(display, f, "description"), Text(display, f, "source"),
                Text(display, f, "attribution"));
            if (atlas != null && (atlas.CellWidth != width || atlas.CellHeight != height))
                throw Bad(display, "the atlas cell and the font cell differ");

            string order = Text(display, root, "order");
            JsonElement slotList = Get(display, root, "slots");
            if (slotList.ValueKind != JsonValueKind.Array) throw Bad(display, "'slots' must be a list");
            if (slotList.GetArrayLength() is 0 or > MaxSlots) throw Bad(display, $"'slots' must have 1-{MaxSlots} entries");
            var slots = ImmutableArray.CreateBuilder<int?>(slotList.GetArrayLength());
            foreach (JsonElement slot in slotList.EnumerateArray())
            {
                if (slot.ValueKind == JsonValueKind.Null) slots.Add(null);
                else if (slot.ValueKind == JsonValueKind.Number && slot.TryGetInt32(out int id) && id is >= 0 and <= TvfFormat.MaxGlyphId) slots.Add(id);
                else throw Bad(display, "'slots' holds glyph IDs (0-16777215) or null");
            }

            var unicode = ImmutableSortedDictionary.CreateBuilder<int, int>();
            JsonElement entries = Get(display, root, "unicode");
            if (entries.ValueKind != JsonValueKind.Array || entries.GetArrayLength() > TvfFormat.MaxUnicodeEntries)
                throw Bad(display, $"'unicode' must be a list of at most {TvfFormat.MaxUnicodeEntries} entries");
            foreach (JsonElement entry in entries.EnumerateArray())
            {
                Only(display, entry, "a unicode entry", "scalar", "glyph");
                string text = Text(display, entry, "scalar");
                if (!text.StartsWith("U+", StringComparison.Ordinal)
                    || !int.TryParse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int scalar)
                    || !Rune.IsValid(scalar))
                    throw Bad(display, $"'{text}' is not a Unicode scalar such as U+0041");
                if (!unicode.TryAdd(scalar, Number(display, entry, "glyph", 0, TvfFormat.MaxGlyphId)))
                    throw Bad(display, $"{text} is listed twice");
            }

            var maps = ImmutableSortedDictionary.CreateBuilder<string, TvfLegacyMap>(StringComparer.Ordinal);
            JsonElement mapList = Get(display, root, "legacyMaps");
            if (mapList.ValueKind != JsonValueKind.Array || mapList.GetArrayLength() > TvfFormat.MaxLegacyMaps)
                throw Bad(display, $"'legacyMaps' must be a list of at most {TvfFormat.MaxLegacyMaps} maps");
            foreach (JsonElement map in mapList.EnumerateArray())
            {
                Only(display, map, "a legacy map", "name", "inverse", "entries");
                string name = Text(display, map, "name");
                TvfInversePolicy policy = Choice(display, map, "inverse", "none", "high-bit") == "high-bit"
                    ? TvfInversePolicy.HighBitInverse : TvfInversePolicy.None;
                var codes = ImmutableSortedDictionary.CreateBuilder<int, int>();
                JsonElement list = Get(display, map, "entries");
                if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() > 256) throw Bad(display, "'entries' must be a list of at most 256");
                foreach (JsonElement code in list.EnumerateArray())
                {
                    Only(display, code, "a legacy map entry", "code", "glyph");
                    string hex = Text(display, code, "code");
                    if (hex.Length is < 1 or > 2 || !int.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int value))
                        throw Bad(display, $"'{hex}' is not a hexadecimal code 00-FF");
                    if (!codes.TryAdd(value, Number(display, code, "glyph", 0, TvfFormat.MaxGlyphId)))
                        throw Bad(display, $"map '{name}' lists code {hex} twice");
                }
                TvfLegacyMap read;
                try { read = new TvfLegacyMap(name, policy, codes); }
                catch (TvfException ex) { throw Bad(display, ex.Message); }
                if (!maps.TryAdd(name, read)) throw Bad(display, $"map '{name}' is listed twice");
            }
            var font = new SidecarFont(width, height, baseline, sourceWidth, sourceHeight, texts, unicode.ToImmutable(), maps.ToImmutable());
            return new InterchangeMetadata(raw, atlas, sha, font, order, slots.ToImmutable());
        }
    }

    private static ConversionRefusedException Bad(string display, string problem) => new($"{display}: {problem}.");

    private static void Only(string display, JsonElement element, string where, params string[] allowed)
    {
        if (element.ValueKind != JsonValueKind.Object) throw Bad(display, $"{where} must be a JSON object");
        foreach (JsonProperty property in element.EnumerateObject())
            if (!allowed.Contains(property.Name))
                throw Bad(display, $"{where}: unknown property '{property.Name}'");
        foreach (string name in allowed)
            if (!element.TryGetProperty(name, out _))
                throw Bad(display, $"{where}: '{name}' is required");
    }

    private static JsonElement Get(string display, JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) ? value : throw Bad(display, $"'{name}' is required");

    private static string Text(string display, JsonElement element, string name)
    {
        JsonElement value = Get(display, element, name);
        if (value.ValueKind != JsonValueKind.String) throw Bad(display, $"'{name}' must be a string");
        try { return value.GetString()!; }
        catch (InvalidOperationException) { throw Bad(display, $"'{name}' is not valid Unicode text (a lone surrogate)"); }
    }

    private static int Number(string display, JsonElement element, string name, int min = int.MinValue, int max = int.MaxValue)
    {
        JsonElement value = Get(display, element, name);
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) && number >= min && number <= max
            ? number
            : throw Bad(display, $"'{name}' must be a whole number {min}-{max}");
    }

    private static string Choice(string display, JsonElement element, string name, params string[] choices)
    {
        string value = Text(display, element, name);
        return choices.Contains(value) ? value : throw Bad(display, $"'{name}' takes {string.Join(" or ", choices)}");
    }
}
