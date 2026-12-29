using System.Globalization;
using System.Text;
using System.Text.Json;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Mapping;

/// <summary>A profile that cannot be used: the file, the profile, the entry and the reason.</summary>
internal sealed class MappingProfileException(string file, string? profile, string? entry, int line, string problem,
    Exception? inner = null) : Exception(Describe(file, profile, entry, line, problem), inner)
{
    private static string Describe(string file, string? profile, string? entry, int line, string problem)
    {
        var where = new StringBuilder(file);
        if (profile != null) where.Append($", profile {profile}");
        if (entry != null) where.Append($", {entry}");
        if (line > 0) where.Append($", line {line}");
        return $"{where}: {problem}";
    }
}

/// <summary>
/// Reads a mapping profile, strictly: what is not understood is an error, so a typing mistake cannot drop a rule.
/// Nothing here knows a platform, and nothing here sees a font.
/// </summary>
internal sealed class MappingProfileReader
{
    public const string Extension = ".tvmap.json";
    public const int Version = 1;
    public const int MaxFileBytes = 1024 * 1024;
    public const int MaxSlots = 65536;
    public const int MaxInheritance = 4;

    // Short enough that every screen of the wizard shows them whole at 80x25.
    public const int MaxName = 48, MaxDescription = 200, MaxNote = 120, MaxLayout = 60, MaxReason = 160;

    private const int MaxId = 40, MaxMetadata = 400, MaxList = 256, MaxSegments = 64;

    private readonly string _file;
    private readonly Dictionary<string, int> _lines;
    private string? _id;
    private string? _at;
    private int _budget = MaxSlots;

    private MappingProfileReader(string file, Dictionary<string, int> lines)
    {
        _file = file;
        _lines = lines;
    }

    /// <summary>Reads a file and what it extends: the same folder first, then <paramref name="library"/>.</summary>
    /// <exception cref="MappingProfileException">Unreadable or invalid.</exception>
    public static MappingProfile ReadFile(string path, string? library = null) => ReadFile(path, library, [], null);

    /// <summary>
    /// Reads a file and what it extends, and tells every file it read, with its content: the command line registers
    /// them as inputs, so that no output can replace a profile that a step depends on, however indirectly.
    /// </summary>
    /// <exception cref="MappingProfileException">Unreadable or invalid.</exception>
    public static MappingProfile ReadFile(string path, string? library, ICollection<(string FullPath, byte[] Bytes)> files) =>
        ReadFile(path, library, [], files);

    private static MappingProfile ReadFile(string path, string? library, List<string> chain, ICollection<(string FullPath, byte[] Bytes)>? files)
    {
        string name = Path.GetFileName(path);
        byte[] bytes;
        string full;
        try
        {
            full = Path.GetFullPath(path);
            using var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var held = new byte[MaxFileBytes + 1];
            int read = stream.ReadAtLeast(held, held.Length, throwOnEndOfStream: false);
            if (read > MaxFileBytes) throw new MappingProfileException(name, null, null, 0, "the file is larger than 1 MiB");
            bytes = held[..read];
            files?.Add((full, bytes));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new MappingProfileException(name, null, null, 0, $"the file cannot be read ({ex.Message})", ex);
        }

        return Read(bytes, name, (id, child) =>
        {
            chain.Add(child);
            if (chain.Contains(id))
                throw new MappingProfileException(name, child, "extends", 0, $"'{id}' extends itself through this profile");
            if (chain.Count > MaxInheritance)
                throw new MappingProfileException(name, child, "extends", 0, $"more than {MaxInheritance} levels of inheritance");
            string file = id + Extension;
            string found = Path.Combine(Path.GetDirectoryName(full)!, file);
            if (!File.Exists(found) && library != null) found = Path.Combine(library, file);
            if (!File.Exists(found))
                throw new MappingProfileException(name, child, "extends", 0, $"{file} is neither beside this file nor built in");
            MappingProfile parent = ReadFile(found, library, chain, files);
            if (parent.Id != id)
                throw new MappingProfileException(file, parent.Id, "id", 0, $"the ID must be '{id}', as the file's name is");
            return parent;
        });
    }

    /// <param name="bytes">The file's content.</param>
    /// <param name="file">Its name, for messages.</param>
    /// <param name="resolve">Gives the profile that is extended, from its ID and the ID of the one extending it.</param>
    /// <exception cref="MappingProfileException">Invalid.</exception>
    public static MappingProfile Read(byte[] bytes, string file, Func<string, string, MappingProfile>? resolve = null)
    {
        if (bytes.Length > MaxFileBytes) throw new MappingProfileException(file, null, null, 0, "the file is larger than 1 MiB");
        ReadOnlyMemory<byte> text = bytes;
        if (text.Span.StartsWith("﻿"u8)) text = text[3..];
        try { FontBuilding.StrictUtf8.GetCharCount(text.Span); }
        catch (DecoderFallbackException ex)
        {
            int line = text.Span[..Math.Clamp(ex.Index, 0, text.Length)].Count((byte)'\n') + 1;
            throw new MappingProfileException(file, null, null, line, "the file is not valid UTF-8", ex);
        }
        try
        {
            using JsonDocument document = JsonDocument.Parse(text,
                new JsonDocumentOptions { MaxDepth = 16, AllowDuplicateProperties = false });
            return new MappingProfileReader(file, LinesOf(text.Span)).Profile(document.RootElement, resolve);
        }
        catch (JsonException ex)
        {
            int line = ex.LineNumber is { } zeroBased ? (int)zeroBased + 1 : 0;
            throw new MappingProfileException(file, null, null, line, $"not valid JSON ({ex.Message})", ex);
        }
        catch (InvalidOperationException ex)
        {
            // System.Text.Json unescapes names only when it compares them, and this is how it refuses a lone surrogate.
            throw new MappingProfileException(file, null, null, 0, "a property name is not valid Unicode", ex);
        }
    }

    /// <summary>The lines of the top-level keys and of each entry, which JsonDocument does not keep.</summary>
    private static Dictionary<string, int> LinesOf(ReadOnlySpan<byte> json)
    {
        var lines = new Dictionary<string, int>(StringComparer.Ordinal);
        var reader = new Utf8JsonReader(json, new JsonReaderOptions { MaxDepth = 16 });
        int line = 1, counted = 0, entry = 0;
        bool inEntries = false;
        while (reader.Read())
        {
            int at = (int)reader.TokenStartIndex;
            line += json[counted..at].Count((byte)'\n');
            counted = at;
            if (reader.TokenType == JsonTokenType.PropertyName && reader.CurrentDepth == 1)
            {
                // An invalid escape is reported where the key is read.
                string key = reader.ValueIsEscaped ? "" : reader.GetString()!;
                inEntries = key == "entries";
                lines.TryAdd(key, line);
            }
            else if (inEntries && reader.CurrentDepth == 2
                && reader.TokenType is not (JsonTokenType.EndObject or JsonTokenType.EndArray))
            {
                lines.TryAdd($"entries[{entry++}]", line);
            }
        }
        return lines;
    }

    private MappingProfileException Error(string problem, Exception? inner = null) =>
        new(_file, _id, _at, _at != null ? _lines.GetValueOrDefault(_at) : 0, problem, inner);

    private MappingProfile Profile(JsonElement root, Func<string, string, MappingProfile>? resolve)
    {
        if (root.ValueKind != JsonValueKind.Object) throw Error("a profile is a JSON object");

        // The version first: a newer file is not a file of typing mistakes.
        _at = "schemaVersion";
        if (!root.TryGetProperty(_at, out JsonElement version)) throw Error("schemaVersion is missing");
        if (version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int number) || number != Version)
            throw Error($"schema version {Printable(version.GetRawText())} is not supported; this Font Designer reads {Version}");

        _at = "id";
        string id = Text(root, "id", MaxId, required: true);
        if (!IsId(id)) throw Error($"an ID has 1-{MaxId} characters a-z, 0-9, '-' and '.', starting with a letter or digit");
        _id = id;

        _at = null;
        Keys(root, "$schema", "schemaVersion", "id", "name", "description", "completeness", "language", "encoding", "layout",
            "attribution", "references", "extends", "source", "transform", "expected", "entries");

        string name = Top(root, "name", MaxName, required: true);
        string description = Top(root, "description", MaxDescription, required: true);

        MappingProfile? parent = null;
        _at = "extends";
        if (root.TryGetProperty(_at, out _))
        {
            string parentId = Text(root, "extends", MaxId, required: true);
            if (!IsId(parentId)) throw Error("extends takes a profile ID, not a path");
            parent = resolve?.Invoke(parentId, id) ?? throw Error($"profile '{parentId}' is not available");
            if (root.TryGetProperty("transform", out _))
            {
                _at = "transform";
                throw Error("the transform is inherited and cannot be changed: the inherited entries are written in its codes");
            }
        }

        _at = "source";
        MappingSource source = root.TryGetProperty(_at, out JsonElement declared) ? Source(declared)
            : parent?.Source ?? throw Error("source is missing: say which positions the profile counts in");

        _at = "transform";
        CodeTransform? transform = root.TryGetProperty(_at, out JsonElement conversion) ? Transform(conversion) : parent?.Transform;

        _at = "expected";
        MappingExpected expected = root.TryGetProperty(_at, out JsonElement usual) ? Expected(usual) : parent?.Expected ?? new();

        _at = "completeness";
        var completeness = MappingCompleteness.Unspecified;
        string note = "";
        if (root.TryGetProperty(_at, out JsonElement stated))
        {
            Keys(stated, "status", "note");
            completeness = Text(stated, "status", 16, required: true) switch
            {
                "complete" => MappingCompleteness.Complete,
                "partial" => MappingCompleteness.Partial,
                var other => throw Error($"status '{other}' is neither complete nor partial"),
            };
            note = Text(stated, "note", MaxNote);
        }

        var references = new List<string>();
        _at = "references";
        if (root.TryGetProperty(_at, out JsonElement cited))
            foreach (JsonElement reference in Items(cited, "references", MaxList))
                references.Add(Value(reference, "a reference", MaxMetadata));

        IReadOnlyList<MappingSlot> slots = Entries(root, parent, transform, source);
        return new MappingProfile
        {
            Id = id,
            Name = name,
            Description = description,
            Source = source,
            Transform = transform,
            Expected = expected,
            Completeness = completeness,
            CompletenessNote = note,
            Language = Top(root, "language", MaxMetadata, fallback: parent?.Language),
            Encoding = Top(root, "encoding", MaxMetadata, fallback: parent?.Encoding),
            Layout = Top(root, "layout", MaxLayout, fallback: parent?.Layout),
            Attribution = Top(root, "attribution", MaxMetadata, fallback: parent?.Attribution),
            References = references.Count > 0 || parent == null ? references : parent.References,
            Slots = slots,
        };
    }

    private string Top(JsonElement root, string key, int most, bool required = false, string? fallback = null)
    {
        _at = key;
        string value = Text(root, key, most, required);
        return value.Length > 0 ? value : fallback ?? "";
    }

    private MappingSource Source(JsonElement element)
    {
        Keys(element, "space", "maps");
        string space = Text(element, "space", 16, required: true);
        bool listed = element.TryGetProperty("maps", out JsonElement names);
        if (space == "glyphId")
        {
            if (listed) throw Error("maps belong to the space legacyCode");
            return new MappingSource(true, []);
        }
        if (space != "legacyCode") throw Error($"space '{space}' is neither glyphId nor legacyCode");
        if (!listed) throw Error("legacyCode needs maps: the names of the legacy maps whose codes it knows");
        var maps = new List<string>();
        foreach (JsonElement item in Items(names, "maps", TvfFormat.MaxLegacyMaps))
        {
            string name = Value(item, "a map name", TvfFormat.MaxLegacyMapName);
            if (FontBuilding.MapNameError(name) is { } wrong) throw Error(wrong);
            if (maps.Contains(name)) throw Error($"map '{name}' is listed twice");
            maps.Add(name);
        }
        if (maps.Count == 0) throw Error("maps is empty");
        return new MappingSource(false, maps);
    }

    private CodeTransform Transform(JsonElement element)
    {
        Keys(element, "name", "segments");
        string name = Text(element, "name", MaxLayout, required: true);
        if (!element.TryGetProperty("segments", out JsonElement listed)) throw Error("segments are missing");
        var segments = new List<CodeSegment>();
        foreach (JsonElement item in Items(listed, "segments", MaxSegments))
        {
            Keys(item, "codes", "to");
            (int first, int last) = Range(Text(item, "codes", 32, required: true));
            int to = Code(Text(item, "to", 16, required: true));
            int end = to + (last - first);
            if (end > TvfFormat.MaxGlyphId) throw Error($"segment {first:X2}-{last:X2} ends past the largest glyph ID");
            foreach (CodeSegment other in segments)
            {
                if (first <= other.Last && other.First <= last)
                    throw Error($"two segments convert code {Math.Max(first, other.First):X2}");
                if (to <= other.To + (other.Last - other.First) && other.To <= end)
                    throw Error($"two segments give position {Math.Max(to, other.To):X2}");
            }
            segments.Add(new CodeSegment(first, last, to));
        }
        if (segments.Count == 0) throw Error("segments are empty");
        return new CodeTransform(name, segments);
    }

    private MappingExpected Expected(JsonElement element)
    {
        Keys(element, "width", "height", "glyphs");
        return new MappingExpected(Measure("width", TvfFormat.MaxSide), Measure("height", TvfFormat.MaxSide),
            Measure("glyphs", TvfFormat.MaxGlyphs));

        int? Measure(string key, int most)
        {
            if (!element.TryGetProperty(key, out JsonElement given)) return null;
            return given.ValueKind == JsonValueKind.Number && given.TryGetInt32(out int value) && value >= 1 && value <= most
                ? value
                : throw Error($"{key} must be 1-{most}");
        }
    }

    private IReadOnlyList<MappingSlot> Entries(JsonElement root, MappingProfile? parent, CodeTransform? transform,
        MappingSource source)
    {
        var slots = new SortedDictionary<int, MappingSlot>();
        if (parent != null)
        {
            foreach (MappingSlot slot in parent.Slots)
            {
                slots.Add(slot.Code, slot);
                _budget -= 1 + slot.Aliases.Count;
            }
        }
        _at = "entries";
        if (!root.TryGetProperty(_at, out JsonElement listed)) throw Error("entries are missing");
        var here = new Dictionary<int, string>();
        int index = 0;
        foreach (JsonElement entry in Items(listed, "entries", MaxSlots))
        {
            _at = $"entries[{index++}]";
            Entry(entry, slots, here, transform);
        }
        if (slots.Count == 0) throw Error("the profile has no entries");
        Check([.. slots.Values], source);
        return [.. slots.Values];
    }

    private void Entry(JsonElement entry, SortedDictionary<int, MappingSlot> slots, Dictionary<int, string> here,
        CodeTransform? transform)
    {
        Keys(entry, "codes", "except", "unicode", "status", "reason", "blank", "aliases", "replaces");
        (int first, int last) = Range(Text(entry, "codes", 32, required: true));

        var except = new List<(int First, int Last)>();
        if (entry.TryGetProperty("except", out JsonElement excluded))
        {
            foreach (JsonElement item in Items(excluded, "except", MaxList))
            {
                (int from, int to) = Range(Value(item, "an exception", 32));
                if (from < first || to > last) throw Error($"exception {from:X2}-{to:X2} is outside {first:X2}-{last:X2}");
                except.Add((from, to));
            }
        }

        SlotRole role = SlotRole.Mapped;
        if (entry.TryGetProperty("status", out _))
        {
            role = Text(entry, "status", 16, required: true) switch
            {
                "unresolved" => SlotRole.Unresolved,
                "control" => SlotRole.Control,
                "inverse" => SlotRole.Inverse,
                "reserved" => SlotRole.Reserved,
                var other => throw Error($"status '{other}' is not unresolved, control, inverse or reserved"),
            };
        }

        string reason = Text(entry, "reason", MaxReason, required: role != SlotRole.Mapped);
        bool blank = Flag(entry, "blank"), replaces = Flag(entry, "replaces");
        int? start = entry.TryGetProperty("unicode", out JsonElement given) ? Scalar(Value(given, "unicode", 16)) : null;
        if (role == SlotRole.Mapped && start == null) throw Error("needs unicode, or a status with a reason");
        if (role is SlotRole.Unresolved or SlotRole.Inverse or SlotRole.Reserved && start != null)
            throw Error($"a position that is {role.ToString().ToLowerInvariant()} gets no Unicode");
        if (blank && role != SlotRole.Mapped) throw Error("blank is for a mapped position");

        var aliases = new List<MappingAlias>();
        if (entry.TryGetProperty("aliases", out JsonElement also))
        {
            if (first != last) throw Error("aliases need an entry of a single code");
            if (start == null) throw Error("aliases need unicode");
            foreach (JsonElement item in Items(also, "aliases", MaxList))
            {
                Keys(item, "unicode", "intent");
                int scalar = Scalar(Text(item, "unicode", 16, required: true));
                NoControl(scalar);
                if (scalar == start || aliases.Exists(alias => alias.Scalar == scalar))
                    throw Error($"duplicate alias U+{scalar:X4}");
                aliases.Add(new MappingAlias(scalar, Text(item, "intent", MaxNote, required: true)));
            }
        }

        // The size before the loop: a range is no way to ask for memory or time.
        _budget -= last - first + 1 + aliases.Count;
        if (_budget < 0) throw Error($"the profile expands to more than {MaxSlots} positions and aliases");

        var rule = new MappingRule(_id!, _at!, _lines.GetValueOrDefault(_at!));
        bool used = false;
        for (int code = first; code <= last; code++)
        {
            if (except.Exists(range => code >= range.First && code <= range.Last)) continue;
            used = true;
            if (here.TryGetValue(code, out string? other))
                throw Error($"code {code:X2} is already given by {other}: a duplicate or contradictory rule");
            here.Add(code, _at!);
            bool inherited = slots.TryGetValue(code, out MappingSlot? old);
            if (inherited && !replaces)
                throw Error($"code {code:X2} is inherited from {old!.Rule}; write \"replaces\": true to change it");
            if (!inherited && replaces) throw Error($"code {code:X2} replaces nothing: no inherited entry has it");

            int? scalarOf = null;
            if (start is { } from)
            {
                int value = from + (code - first);
                if (!Rune.IsValid((int)value)) throw Error($"code {code:X2} would be 0x{value:X}, which is no Unicode scalar");
                NoControl(value);
                scalarOf = value;
            }
            int? position = transform == null ? code : transform.Apply(code);
            if (position == null && scalarOf != null) throw Error($"the transform has no segment for code {code:X2}");
            slots[code] = new MappingSlot(code, position, role, scalarOf, aliases, reason, blank, rule);
        }
        if (!used) throw Error("the exceptions leave no code");
    }

    /// <summary>What needs the whole profile.</summary>
    private void Check(MappingSlot[] slots, MappingSource source)
    {
        HashSet<int> primary = [.. slots.Where(slot => slot.Scalar != null).Select(slot => slot.Scalar!.Value)];
        var aliased = new HashSet<int>();
        foreach (MappingSlot slot in slots)
        {
            if (!source.ByGlyphId && slot is { Scalar: not null, Position: > 0xFF })
                throw At(slot, $"code {slot.Code:X2} gives position {slot.Position:X}, outside a legacy map (00-FF)");
            foreach (MappingAlias alias in slot.Aliases)
                if (primary.Contains(alias.Scalar) || !aliased.Add(alias.Scalar))
                    throw At(slot, $"alias collision: U+{alias.Scalar:X4} is also given to another position");
        }

        MappingProfileException At(MappingSlot slot, string problem) => slot.Rule.ProfileId == _id
            ? new(_file, _id, slot.Rule.Key, slot.Rule.Line, problem)
            : new(_file, _id, "entries", 0, $"{problem} (inherited from {slot.Rule})");
    }

    private void NoControl(int scalar)
    {
        if (Rune.IsControl(new Rune(scalar))) throw Error($"U+{scalar:X4} is a control character and is never mapped to a glyph");
    }

    private void Keys(JsonElement element, params ReadOnlySpan<string> known)
    {
        if (element.ValueKind != JsonValueKind.Object) throw Error("an object is expected");
        foreach (JsonProperty property in element.EnumerateObject())
        {
            string key;
            try { key = property.Name; }
            catch (InvalidOperationException ex) { throw Error("a property name is not valid Unicode", ex); }
            if (!known.Contains(key)) throw Error($"unknown property '{Printable(key)}'");
        }
    }

    private JsonElement.ArrayEnumerator Items(JsonElement element, string key, int most)
    {
        if (element.ValueKind != JsonValueKind.Array) throw Error($"{key} must be an array");
        return element.GetArrayLength() <= most ? element.EnumerateArray() : throw Error($"{key} has more than {most} items");
    }

    private bool Flag(JsonElement owner, string key)
    {
        if (!owner.TryGetProperty(key, out JsonElement given)) return false;
        return given.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? given.GetBoolean()
            : throw Error($"{key} must be true or false");
    }

    private string Text(JsonElement owner, string key, int most, bool required = false)
    {
        if (owner.TryGetProperty(key, out JsonElement given)) return Value(given, key, most);
        return required ? throw Error($"{key} is missing") : "";
    }

    private string Value(JsonElement given, string what, int most)
    {
        if (given.ValueKind != JsonValueKind.String) throw Error($"{what} must be a string");
        string text;
        try { text = given.GetString()!; }
        catch (InvalidOperationException ex) { throw Error($"{what} is not valid Unicode", ex); }
        if (string.IsNullOrWhiteSpace(text)) throw Error($"{what} is empty");
        if (text.Length > most) throw Error($"{what} is longer than {most} characters");
        if (text.Any(char.IsControl)) throw Error($"{what} has a control character");
        return text;
    }

    private (int First, int Last) Range(string text)
    {
        int dash = text.IndexOf('-', StringComparison.Ordinal);
        int first = Code(dash < 0 ? text : text[..dash]);
        int last = dash < 0 ? first : Code(text[(dash + 1)..]);
        return last >= first ? (first, last) : throw Error($"range {text} runs backward");
    }

    private int Code(string text) =>
        text.Length is >= 1 and <= 6 && text.All(char.IsAsciiHexDigit)
            ? int.Parse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture)
            : throw Error($"'{Printable(text)}' is no code: write 1-6 hexadecimal digits, such as 41");

    private int Scalar(string text)
    {
        if (!text.StartsWith("U+", StringComparison.Ordinal) || text.Length is < 6 or > 10 || !text[2..].All(char.IsAsciiHexDigit))
            throw Error($"'{Printable(text)}' is no scalar: write U+ and 4-6 hexadecimal digits, such as U+0041");
        long value = long.Parse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        return Rune.IsValid((int)value) ? (int)value
            : throw Error($"{text} is no Unicode scalar (a surrogate, or above U+10FFFF)");
    }

    private static bool IsId(string text) => text.Length is >= 1 and <= MaxId && char.IsAsciiLetterOrDigit(text[0])
        && text.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '-' or '.');

    private static string Printable(string text) =>
        new([.. (text.Length > 40 ? text[..40] : text).Where(c => !char.IsControl(c))]);
}
