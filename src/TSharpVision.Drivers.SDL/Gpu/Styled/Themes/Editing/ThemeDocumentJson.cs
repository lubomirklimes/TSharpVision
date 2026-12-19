using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using TSharpVision.Drivers.SDL.Gpu.Styled;

#pragma warning disable TSVTHEME001 // The experimental document's own internal helpers.

namespace TSharpVision.Drivers.SDL.Themes;

/// <summary>
/// The editable part of a theme file: metadata and the explicit overrides by key, colours as written and the typed
/// keys as values. Immutable: an edit makes a new state.
/// </summary>
internal sealed record ThemeEditState(string Id, string Name, string Description, string BaseTheme,
    IReadOnlyDictionary<string, string> Overrides, IReadOnlyDictionary<string, StyledThemeValue> Properties)
{
    public bool SameAs(ThemeEditState other) =>
        Id == other.Id && Name == other.Name && Description == other.Description && BaseTheme == other.BaseTheme
        && Overrides.Count == other.Overrides.Count
        && Overrides.All(p => other.Overrides.TryGetValue(p.Key, out string? value) && value == p.Value)
        && Properties.Count == other.Properties.Count
        && Properties.All(p => other.Properties.TryGetValue(p.Key, out StyledThemeValue? value) && value.Equals(p.Value));
}

/// <summary>
/// One theme file as read: its bytes, root object and formatting. <see cref="Write"/> touches only edited members, so
/// what the editor does not edit (<c>$schema</c>, every untouched key) passes through as written.
/// </summary>
internal sealed class ThemeDocumentJson
{
    private static readonly string[] RootOrder =
    [
        "$schema", "schemaVersion", "id", "name", "description", "baseTheme", "appearance",
        ThemeColorKeys.Colors, ThemeColorKeys.CellPalette,
        StyledThemeProperties.Metrics, StyledThemeProperties.Decoration, StyledThemeProperties.Typography, "assets",
    ];

    // Each editable section with its keys, in canonical order.
    private static readonly (string Section, (string Key, string Name)[] Members)[] Sections =
        ThemeColorKeys.All.Select(k => (k.Section, k.Key, k.Name))
            .Concat(StyledThemeProperties.All.Select(p => (p.Section, p.Key, p.Name)))
            .GroupBy(k => k.Section)
            .Select(g => (g.Key, g.Select(k => (k.Key, k.Name)).ToArray()))
            .ToArray();

    private readonly JsonObject _root;
    private readonly string _newLine;

    private ThemeDocumentJson(JsonObject root, ThemeEditState saved, string newLine, bool hasComments)
    {
        _root = root;
        Saved = saved;
        _newLine = newLine;
        HasComments = hasComments;
    }

    /// <summary>The editable state the file holds.</summary>
    public ThemeEditState Saved { get; }

    public bool HasComments { get; }

    /// <summary>A new child document: the required members only, every value inherited.</summary>
    public static ThemeDocumentJson Create(string id, string name, string description, string baseTheme)
    {
        var root = new JsonObject
        {
            ["schemaVersion"] = StyledThemeLoader.SchemaVersion,
            ["id"] = id,
            ["name"] = name,
        };
        if (description.Length > 0) root["description"] = description;
        root["baseTheme"] = baseTheme;
        var state = new ThemeEditState(id, name, description, baseTheme, new Dictionary<string, string>(),
            new Dictionary<string, StyledThemeValue>());
        return new ThemeDocumentJson(root, state, "\n", hasComments: false);
    }

    /// <summary>Reads bytes the loader accepted as <paramref name="definition"/>.</summary>
    /// <exception cref="StyledThemeDocumentException">A key occurs twice (a rewrite would drop one of the values).</exception>
    public static ThemeDocumentJson Read(byte[] bytes, StyledThemeDefinition definition)
    {
        JsonObject root;
        try
        {
            root = JsonNode.Parse(bytes, documentOptions: new JsonDocumentOptions
            {
                MaxDepth = 16, CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
                AllowDuplicateProperties = false,
            })!.AsObject();
        }
        catch (JsonException ex)
        {
            // The loader refuses the same files first (TV20-R2b); the words are shared and name the key.
            if (StyledThemeJson.FindDuplicateKey(bytes) is { } duplicate)
                throw new StyledThemeDocumentException(StyledThemeJson.DuplicateKeyMessage(duplicate) + ", then open it again");
            string where = ex.LineNumber is { } line ? $" (line {line + 1})" : "";
            throw new StyledThemeDocumentException(
                $"{StyledThemeLoader.FileName} repeats a key{where}; remove one of the two entries, then open it again");
        }

        var overrides = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (ThemeColorKey key in ThemeColorKeys.All)
            if (root[key.Section] is JsonObject section && section[key.Name] is { } value)
                overrides[key.Key] = value.GetValue<string>();

        var properties = new Dictionary<string, StyledThemeValue>(StringComparer.Ordinal);
        foreach (StyledPropertySpec spec in StyledThemeProperties.All)
            if (Find(root, spec.Section) is { } section && section[spec.Name] is { } node)
                properties[spec.Key] = ReadValue(spec, node);
        // TV20-R2b: the root choice appearance, which the loader accepted as "light" or "dark".
        if (root[StyledThemeProperties.Appearance.Name] is { } appearance)
            properties[StyledThemeProperties.Appearance.Key] = ReadValue(StyledThemeProperties.Appearance, appearance);

        var state = new ThemeEditState(definition.Id, definition.Name, definition.Description, definition.BaseTheme,
            overrides, properties);
        return new ThemeDocumentJson(root, state, bytes.AsSpan().IndexOf("\r\n"u8) >= 0 ? "\r\n" : "\n", ContainsComment(bytes));
    }

    /// <summary>The file for <paramref name="state"/>: deterministic, independent of the order of the edits.</summary>
    public byte[] Write(ThemeEditState state)
    {
        var root = (JsonObject)_root.DeepClone();
        if (state.Id != Saved.Id) root["id"] = state.Id;
        if (state.Name != Saved.Name) root["name"] = state.Name;
        if (state.BaseTheme != Saved.BaseTheme) root["baseTheme"] = state.BaseTheme;
        if (state.Description != Saved.Description)
        {
            if (state.Description.Length == 0) root.Remove("description");
            else Put(root, "description", state.Description, RootOrder);
        }
        foreach ((string section, (string Key, string Name)[] members) in Sections) WriteSection(root, section, members, state);
        string appearance = StyledThemeProperties.Appearance.Key;
        if (IsChanged(appearance, state))
        {
            if (state.Properties.GetValueOrDefault(appearance) is { } value) Put(root, appearance, ToNode(value), RootOrder);
            else root.Remove(appearance);
        }

        using var stream = new MemoryStream();
        var options = new JsonWriterOptions
        {
            Indented = true, NewLine = _newLine, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
        using (var writer = new Utf8JsonWriter(stream, options)) root.WriteTo(writer);
        foreach (char c in _newLine) stream.WriteByte((byte)c);
        return stream.ToArray();
    }

    /// <summary>The theme-relative files the document names (bundled fonts and the logo).</summary>
    public IEnumerable<string> AssetPaths()
    {
        if (_root["typography"] is JsonObject typography)
            foreach (string name in StyledThemeProperties.Fonts.Select(font => font.Name))
            {
                // Not a collection expression: next to a JsonArray branch that would re-parent the node.
                IEnumerable<JsonNode?> values = typography[name] switch
                {
                    JsonArray list => list,
                    { } one => new JsonNode?[] { one },
                    _ => Array.Empty<JsonNode?>(),
                };
                foreach (JsonNode? value in values)
                {
                    string reference = value!.GetValue<string>();
                    if (reference != "cell" && !reference.StartsWith("system:", StringComparison.Ordinal))
                        yield return reference;
                }
            }
        if (_root["assets"] is JsonObject assets && assets["logo"] is JsonObject logo && logo["path"] is { } path)
            yield return path.GetValue<string>();
    }

    private void WriteSection(JsonObject root, string name, (string Key, string Name)[] members, ThemeEditState state)
    {
        (string Key, string Name)[] changed = members.Where(m => IsChanged(m.Key, state)).ToArray();
        if (changed.Length == 0) return;

        var section = Find(root, name) ?? new JsonObject();
        string[] order = members.Select(m => m.Name).ToArray();
        foreach ((string key, string member) in changed)
        {
            if (state.Overrides.TryGetValue(key, out string? colour)) Put(section, member, colour, order);
            else if (state.Properties.TryGetValue(key, out StyledThemeValue? value)) Put(section, member, ToNode(value), order);
            else section.Remove(member);
        }
        if (section.Count == 0) Detach(root, name);
        else if (section.Parent == null) Attach(root, name, section);
    }

    // A section is a root member, or (assets.logo) a member of one.
    private static JsonObject? Find(JsonObject root, string section)
    {
        JsonObject? at = root;
        foreach (string part in section.Split('.')) at = at?[part] as JsonObject;
        return at;
    }

    private static void Attach(JsonObject root, string section, JsonObject value)
    {
        if (section.Split('.') is not [var outer, var inner])
        {
            Put(root, section, value, RootOrder);
            return;
        }
        if (root[outer] is JsonObject existing) Put(existing, inner, value, [inner]);
        else Put(root, outer, new JsonObject { [inner] = value }, RootOrder);
    }

    private static void Detach(JsonObject root, string section)
    {
        if (section.Split('.') is not [var outer, var inner])
        {
            root.Remove(section);
            return;
        }
        if (root[outer] is not JsonObject existing) return;
        existing.Remove(inner);
        if (existing.Count == 0) root.Remove(outer);
    }

    private bool IsChanged(string key, ThemeEditState state) =>
        state.Overrides.GetValueOrDefault(key) != Saved.Overrides.GetValueOrDefault(key)
        || !Equals(state.Properties.GetValueOrDefault(key), Saved.Properties.GetValueOrDefault(key));

    private static StyledThemeValue ReadValue(StyledPropertySpec spec, JsonNode node) => spec switch
    {
        StyledNumberSpec => StyledThemeValue.FromNumber(node.GetValue<double>()),
        StyledChoiceSpec => StyledThemeValue.FromChoice(node.GetValue<string>()),
        StyledAssetSpec => StyledThemeValue.FromAsset(node.GetValue<string>()),
        _ => node is JsonArray list
            ? StyledThemeValue.CreateFonts(list.Select(item => item!.GetValue<string>()), isList: true)
            : StyledThemeValue.CreateFonts([node.GetValue<string>()], isList: false),
    };

    private static JsonNode ToNode(StyledThemeValue value) => value.Kind switch
    {
        StyledThemePropertyKind.Number => JsonValue.Create(value.Number),
        StyledThemePropertyKind.Choice => JsonValue.Create(value.Choice),
        StyledThemePropertyKind.Asset => JsonValue.Create(value.AssetPath),
        _ => value.IsList
            ? new JsonArray(value.Fonts.Select(font => (JsonNode?)JsonValue.Create(font)).ToArray())
            : JsonValue.Create(value.Fonts[0]),
    };

    // An existing member keeps its place; a new one goes before the first member that follows it in the canonical order.
    private static void Put(JsonObject target, string name, JsonNode value, string[] order)
    {
        if (target.ContainsKey(name))
        {
            target[name] = value;
            return;
        }
        int rank = Array.IndexOf(order, name), at = 0;
        foreach ((string existing, _) in target)
        {
            if (Array.IndexOf(order, existing) > rank) break;
            at++;
        }
        target.Insert(at, name, value);
    }

    private static bool ContainsComment(byte[] bytes)
    {
        var reader = new Utf8JsonReader(bytes, new JsonReaderOptions
        {
            MaxDepth = 16, CommentHandling = JsonCommentHandling.Allow, AllowTrailingCommas = true,
        });
        while (reader.Read())
            if (reader.TokenType == JsonTokenType.Comment) return true;
        return false;
    }
}
