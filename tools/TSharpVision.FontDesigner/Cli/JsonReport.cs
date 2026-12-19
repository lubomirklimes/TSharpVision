using System.Security.Cryptography;
using System.Text.Json;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Cli;

/// <summary>An input or output file as a report identifies it: the path as written and the content's hash.</summary>
internal sealed record FileIdentity(string Role, string Path, byte[] Bytes)
{
    /// <summary>
    /// The largest file read whole only to be listed with its hash: the limit of the largest reader that follows
    /// (a bitmap import; recipes, repertoires and manifests are at most 1 MiB). A larger file is not read for the
    /// report; its reader refuses it with its own message.
    /// </summary>
    public const int MaxListedBytes = TvfFormat.MaxFileBytes;

    public string Sha256 => Convert.ToHexStringLower(SHA256.HashData(Bytes));

    /// <summary>Whether a file is too large to be read for its identity (see <see cref="MaxListedBytes"/>).</summary>
    public static bool TooLargeToList(string fullPath)
    {
        try { return new FileInfo(fullPath) is { Exists: true, Length: > MaxListedBytes }; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }
}

/// <summary>A warning or error with a stable code, for scripts, and a sentence, for people.</summary>
internal sealed record Finding(string Code, string Message);

/// <summary>
/// A machine-readable report: one JSON object per command or batch, with one envelope (format, version, operation,
/// status, exit code, inputs, outputs, warnings, errors) and the operation's own <c>result</c>. The text is
/// deterministic: properties in a fixed order, lists in a stated order, "\n" line ends, no time and no machine path
/// that the user did not write.
/// </summary>
internal sealed class JsonReport
{
    public const string Format = "tsharpvision-fontdesigner-report";
    public const int Version = 1;

    // docs/tvf-format.md: the header has 48 bytes, with the CRC-32 at offset 12.
    private const int TvfHeaderSize = 48, TvfCrcOffset = 12;

    public JsonReport(string operation) => Operation = operation;

    public string Operation { get; }

    public List<FileIdentity> Inputs { get; } = [];

    public List<FileIdentity> Outputs { get; } = [];

    public List<Finding> Warnings { get; } = [];

    public List<Finding> Errors { get; } = [];

    /// <summary>Writes the operation's result object's properties, or null for none.</summary>
    public Action<Utf8JsonWriter>? Result { get; set; }

    /// <summary>
    /// Indented with "\n", and text as written: reports are files and pipes, never HTML, so "+" in "U+0041" and
    /// letters such as "č" stay readable. Quotes, backslashes and control characters are still escaped.
    /// </summary>
    public static JsonWriterOptions WriterOptions { get; } = new()
    {
        Indented = true,
        NewLine = "\n",
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string Status(int exitCode) => exitCode switch
    {
        ExitCode.Success => "ok",
        ExitCode.CheckFailed => "check-failed",
        ExitCode.Usage => "usage-error",
        _ => "failed",
    };

    public byte[] ToBytes(int exitCode)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, WriterOptions))
        {
            w.WriteStartObject();
            w.WriteString("format", Format);
            w.WriteNumber("version", Version);
            w.WriteString("operation", Operation);
            w.WriteString("status", Status(exitCode));
            w.WriteNumber("exitCode", exitCode);
            Files(w, "inputs", Inputs, font: false);
            Files(w, "outputs", Outputs, font: true);
            Findings(w, "warnings", Warnings);
            Findings(w, "errors", Errors);
            if (Result != null)
            {
                w.WriteStartObject("result");
                Result(w);
                w.WriteEndObject();
            }
            w.WriteEndObject();
        }
        stream.WriteByte((byte)'\n');
        return stream.ToArray();
    }

    private static void Files(Utf8JsonWriter w, string name, List<FileIdentity> files, bool font)
    {
        w.WriteStartArray(name);
        foreach (FileIdentity file in files)
        {
            w.WriteStartObject();
            w.WriteString("role", file.Role);
            w.WriteString("path", file.Path);
            w.WriteNumber("bytes", file.Bytes.Length);
            w.WriteString("sha256", file.Sha256);
            if (font && TvfFormat.IsTvfPath(file.Path) && file.Bytes.Length >= TvfHeaderSize)
                w.WriteString("crc32", $"{BitConverter.ToUInt32(file.Bytes, TvfCrcOffset):X8}");
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    private static void Findings(Utf8JsonWriter w, string name, List<Finding> findings)
    {
        w.WriteStartArray(name);
        foreach (Finding finding in findings)
        {
            w.WriteStartObject();
            w.WriteString("code", finding.Code);
            w.WriteString("message", finding.Message);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    // ── Shared sections ──────────────────────────────────────────────────────

    public static string Scalar(int scalar) => $"U+{scalar:X4}";

    public static string Code(int code) => $"{code:X2}";

    public static void Font(Utf8JsonWriter w, string name, TvfFont font)
    {
        w.WriteStartObject(name);
        w.WriteNumber("width", font.Width);
        w.WriteNumber("height", font.Height);
        w.WriteNumber("baseline", font.Baseline);
        w.WriteNumber("sourceWidth", font.SourceWidth);
        w.WriteNumber("sourceHeight", font.SourceHeight);
        Metadata(w, "metadata", font.Metadata);
        w.WriteNumber("glyphs", font.Glyphs.Count);
        w.WriteNumber("unicodeEntries", font.Unicode.Count);
        w.WriteStartArray("legacyMaps");
        foreach (TvfLegacyMap map in font.LegacyMaps.Values)
        {
            w.WriteStartObject();
            w.WriteString("name", map.Name);
            w.WriteString("inverse", Policy(map.InversePolicy));
            w.WriteNumber("entries", map.Entries.Count);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
    }

    public static string Policy(TvfInversePolicy policy) => policy == TvfInversePolicy.HighBitInverse ? "high-bit" : "none";

    public static void Metadata(Utf8JsonWriter w, string name, TvfMetadata metadata)
    {
        w.WriteStartObject(name);
        w.WriteString("family", metadata.Family);
        w.WriteString("description", metadata.Description);
        w.WriteString("source", metadata.Source);
        w.WriteString("attribution", metadata.Attribution);
        w.WriteEndObject();
    }

    public static void Statistics(Utf8JsonWriter w, string name, MappingStatistics s)
    {
        w.WriteStartObject(name);
        w.WriteNumber("glyphs", s.Glyphs);
        w.WriteNumber("blankGlyphs", s.BlankGlyphs);
        w.WriteNumber("unicodeEntries", s.UnicodeEntries);
        w.WriteNumber("mappedGlyphs", s.MappedGlyphs);
        w.WriteNumber("aliases", s.Aliases);
        w.WriteNumber("unmappedGlyphs", s.UnmappedGlyphs);
        w.WriteNumber("unreachableGlyphs", s.UnreachableGlyphs);
        w.WriteNumber("legacyMaps", s.LegacyMaps);
        w.WriteNumber("legacyEntries", s.LegacyEntries);
        Numbers(w, "aliasedGlyphIds", s.AliasedGlyphs);
        Numbers(w, "unmappedGlyphIds", s.Unmapped);
        Numbers(w, "unreachableGlyphIds", s.Unreachable);
        Scalars(w, "blankMappedScalars", s.BlankMappedScalars);
        Scalars(w, "controlScalars", s.ControlScalars);
        Scalars(w, "noncharacters", s.Noncharacters);
        w.WriteEndObject();
    }

    /// <summary>Every mapping of a font: the Unicode map in scalar order, glyphs with several scalars, the legacy maps.</summary>
    public static void Mappings(Utf8JsonWriter w, string name, TvfFont font)
    {
        w.WriteStartObject(name);
        w.WriteStartArray("unicode");
        foreach ((int scalar, int id) in font.Unicode)
        {
            w.WriteStartObject();
            w.WriteString("scalar", Scalar(scalar));
            w.WriteNumber("glyph", id);
            w.WriteBoolean("blank", font.Glyphs[id].IsBlank);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteStartArray("aliases");
        foreach (IGrouping<int, int> glyph in font.Unicode.GroupBy(e => e.Value, e => e.Key).Where(g => g.Skip(1).Any()).OrderBy(g => g.Key))
        {
            w.WriteStartObject();
            w.WriteNumber("glyph", glyph.Key);
            Scalars(w, "scalars", [.. glyph.Order()]);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteStartArray("legacyMaps");
        foreach (TvfLegacyMap map in font.LegacyMaps.Values)
        {
            w.WriteStartObject();
            w.WriteString("name", map.Name);
            w.WriteString("inverse", Policy(map.InversePolicy));
            w.WriteStartArray("entries");
            foreach ((int code, int id) in map.Entries)
            {
                w.WriteStartObject();
                w.WriteString("code", Code(code));
                w.WriteNumber("glyph", id);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
    }

    public static void Numbers(Utf8JsonWriter w, string name, IEnumerable<int> values)
    {
        w.WriteStartArray(name);
        foreach (int value in values) w.WriteNumberValue(value);
        w.WriteEndArray();
    }

    public static void Scalars(Utf8JsonWriter w, string name, IEnumerable<int> scalars)
    {
        w.WriteStartArray(name);
        foreach (int scalar in scalars) w.WriteStringValue(Scalar(scalar));
        w.WriteEndArray();
    }
}
