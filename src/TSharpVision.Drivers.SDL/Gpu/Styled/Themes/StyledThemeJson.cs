using System.Text.Json;

namespace TSharpVision.Drivers.SDL.Gpu.Styled;

/// <summary>A key that occurs twice in one JSON object: its dotted path and the line of its second occurrence.</summary>
internal readonly record struct StyledThemeDuplicateKey(string Path, int Line);

/// <summary>
/// Lexical checks of a <c>theme.json</c> that a parsed document cannot see. Shared by the runtime loader and
/// the editing document, so both refuse the same files with the same words.
/// </summary>
internal static class StyledThemeJson
{
    /// <summary>
    /// The first key that repeats a key of the same object (names compared after unescaping, ordinal), at any depth,
    /// or null. Comments and trailing commas are read as the loader reads them. Bytes that are not valid JSON yield null:
    /// the parser reports them with its own message.
    /// </summary>
    public static StyledThemeDuplicateKey? FindDuplicateKey(ReadOnlySpan<byte> bytes)
    {
        var reader = new Utf8JsonReader(bytes, new JsonReaderOptions
        {
            MaxDepth = 16, CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
        });
        // One frame per open object or array: the names seen (objects) or the next index (arrays), and the path to it.
        var frames = new Stack<(HashSet<string>? Names, int Index, string Path)>();
        string? pending = null;
        try
        {
            while (reader.Read())
            {
                switch (reader.TokenType)
                {
                    case JsonTokenType.StartObject:
                    case JsonTokenType.StartArray:
                    {
                        string path = frames.Count == 0 ? "" : Child(frames, ref pending);
                        frames.Push(reader.TokenType == JsonTokenType.StartObject
                            ? (new HashSet<string>(StringComparer.Ordinal), 0, path)
                            : (null, 0, path));
                        break;
                    }
                    case JsonTokenType.EndObject:
                    case JsonTokenType.EndArray:
                        frames.Pop();
                        break;
                    case JsonTokenType.PropertyName:
                    {
                        string name = reader.GetString()!;
                        (HashSet<string>? names, _, string path) = frames.Peek();
                        if (!names!.Add(name))
                            return new StyledThemeDuplicateKey(Join(path, name), LineOf(bytes, reader.TokenStartIndex));
                        pending = name;
                        break;
                    }
                    default:
                        if (frames.Count > 0) Child(frames, ref pending); // a scalar value: advances an array index
                        break;
                }
            }
        }
        catch (JsonException)
        {
            return null;
        }
        return null;
    }

    /// <summary>The diagnostic for <paramref name="duplicate"/>: it names the key and the line.</summary>
    public static string DuplicateKeyMessage(StyledThemeDuplicateKey duplicate) =>
        $"{StyledThemeLoader.FileName} repeats the key '{Clip(duplicate.Path)}' (line {duplicate.Line}); " +
        "a key may occur only once in an object: remove one of the two entries";

    // The path of the value that starts now in the innermost frame.
    private static string Child(Stack<(HashSet<string>? Names, int Index, string Path)> frames, ref string? pending)
    {
        (HashSet<string>? names, int index, string path) = frames.Pop();
        string child;
        if (names != null)
        {
            child = Join(path, pending ?? "");
            pending = null;
        }
        else
        {
            child = $"{path}[{index}]";
            index++;
        }
        frames.Push((names, index, path));
        return child;
    }

    private static string Join(string path, string name) => path.Length == 0 ? name : $"{path}.{name}";

    private static int LineOf(ReadOnlySpan<byte> bytes, long offset)
    {
        int line = 1;
        foreach (byte b in bytes[..(int)Math.Min(offset, bytes.Length)])
            if (b == (byte)'\n') line++;
        return line;
    }

    private static string Clip(string s)
    {
        string t = new(s.Where(c => !char.IsControl(c)).Take(60).ToArray());
        return s.Length > 60 ? t + "…" : t;
    }
}
