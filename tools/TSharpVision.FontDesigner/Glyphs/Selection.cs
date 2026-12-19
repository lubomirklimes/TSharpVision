using System.Globalization;
using System.Text;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Glyphs;

/// <summary>
/// Which glyphs or characters an operation applies to, written as text the command line, batches and the editor
/// share: comma-separated items, each <c>all</c>, a glyph ID <c>#12</c>, an ID range <c>#10-#20</c>, a code point
/// <c>U+0041</c>, a range <c>U+0041-U+005A</c>, one character, <c>chars:TEXT</c> (every character of TEXT; it must be
/// the last item), or a named set: <c>czech-slovak</c>.
/// </summary>
internal static class GlyphSelection
{
    public const int MaxItems = 65536;

    /// <summary>Glyph IDs of a font, ascending. A character that is not mapped is an error, not silently skipped.</summary>
    /// <exception cref="GlyphOperationException">Malformed, or naming a glyph or character the font does not have.</exception>
    public static IReadOnlyList<int> Glyphs(TvfFont font, string text)
    {
        var ids = new SortedSet<int>();
        foreach (Item item in Items(text))
        {
            switch (item)
            {
                case { All: true }:
                    ids.UnionWith(font.Glyphs.Keys);
                    break;
                case { FirstId: { } first, LastId: { } last }:
                    for (int id = first; id <= last; id++)
                    {
                        if (font.Glyphs.ContainsKey(id)) ids.Add(id);
                        else if (first == last) throw new GlyphOperationException("missing-source", $"Glyph {id} does not exist.");
                    }
                    break;
                default:
                    foreach (int scalar in item.Scalars)
                    {
                        if (font.Unicode.TryGetValue(scalar, out int id)) ids.Add(id);
                        else if (item.Scalars.Count == 1) throw new GlyphOperationException("missing-source", $"{GlyphRef.Describe(scalar)} is not mapped.");
                    }
                    break;
            }
            if (ids.Count > MaxItems) throw new GlyphOperationException("invalid-operation", $"A selection has at most {MaxItems} glyphs.");
        }
        if (ids.Count == 0) throw new GlyphOperationException("missing-source", $"'{text}' selects no glyph.");
        return [.. ids];
    }

    /// <summary>Characters (code points), ascending; for operations that make characters, which need not exist yet.</summary>
    public static IReadOnlyList<int> Scalars(string text, IReadOnlyCollection<int>? all = null)
    {
        var scalars = new SortedSet<int>();
        foreach (Item item in Items(text))
        {
            if (item.All)
            {
                if (all == null) throw new GlyphOperationException("invalid-operation", "'all' is not a set of characters here.");
                scalars.UnionWith(all);
            }
            else if (item.FirstId != null) throw new GlyphOperationException("invalid-operation", "Give characters here, not glyph IDs.");
            else scalars.UnionWith(item.Scalars);
            if (scalars.Count > MaxItems) throw new GlyphOperationException("invalid-operation", $"A selection has at most {MaxItems} characters.");
        }
        return [.. scalars];
    }

    /// <summary>Checks the syntax of a selection without a font.</summary>
    /// <exception cref="GlyphOperationException">Malformed.</exception>
    public static bool Check(string text) => Items(text).Any();

    private sealed record Item(bool All, int? FirstId, int? LastId, IReadOnlyList<int> Scalars);

    private static IEnumerable<Item> Items(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new GlyphOperationException("invalid-operation", "The selection is empty.");
        string rest = text;
        var items = new List<Item>();
        while (rest.Length > 0)
        {
            if (rest.StartsWith("chars:", StringComparison.Ordinal))
            {
                items.Add(new Item(false, null, null, [.. rest[6..].EnumerateRunes().Select(r => r.Value).Distinct()]));
                break;
            }
            int comma = rest.IndexOf(',');
            // A lone comma item ("," as a character) is written U+002C.
            string part = (comma < 0 ? rest : rest[..comma]).Trim();
            rest = comma < 0 ? "" : rest[(comma + 1)..];
            if (part.Length == 0) throw new GlyphOperationException("invalid-operation", $"'{text}' has an empty item; write a comma as U+002C.");
            items.Add(Parse(part));
        }
        return items;
    }

    private static Item Parse(string part)
    {
        if (part == "all") return new Item(true, null, null, []);
        if (part == "czech-slovak") return new Item(false, null, null, [.. AccentComposer.CzechSlovak.Select(c => (int)c)]);
        if (part.StartsWith('#'))
        {
            string[] ends = part.Split('-');
            int first = Id(ends[0]), last = ends.Length == 2 ? Id(ends[1]) : ends.Length == 1 ? first : throw Bad(part);
            if (last < first || last - first > MaxItems) throw Bad(part);
            return new Item(false, first, last, []);
        }
        int dash = part.IndexOf('-', 1);
        if (part.StartsWith("U+", StringComparison.OrdinalIgnoreCase) && dash > 0)
        {
            int first = Scalar(part[..dash]), last = Scalar(part[(dash + 1)..]);
            if (last < first || last - first >= MaxItems) throw Bad(part);
            return new Item(false, null, null, [.. Enumerable.Range(first, last - first + 1).Where(s => s is < 0xD800 or > 0xDFFF)]);
        }
        return new Item(false, null, null, [Scalar(part)]);

        int Id(string t) => t.StartsWith('#') && int.TryParse(t.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int id) ? id : throw Bad(part);
    }

    private static int Scalar(string text)
    {
        try { return FontEdits.ParseScalar(text); }
        catch (FontEditException) { throw Bad(text); }
    }

    private static GlyphOperationException Bad(string part) =>
        new("invalid-operation", $"'{part}' is not a selection item: use all, #ID, #ID-#ID, U+XXXX, U+XXXX-U+YYYY, one character, chars:TEXT or czech-slovak.");

    /// <summary>A short description of characters for messages.</summary>
    public static string Describe(IEnumerable<int> scalars)
    {
        var text = new StringBuilder();
        foreach (int s in scalars.Take(12)) text.Append(text.Length > 0 ? " " : "").Append(GlyphRef.Describe(s));
        return text.ToString();
    }
}
