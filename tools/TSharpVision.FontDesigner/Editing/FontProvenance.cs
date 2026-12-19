using System.Collections.Immutable;
using TSharpVision.FontDesigner.Glyphs;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Editing;

/// <summary>Where a glyph's bitmap comes from, as far as the operations of one batch know.</summary>
internal enum GlyphOrigin
{
    /// <summary>It was in the TVF that the document was opened from.</summary>
    Original,
    /// <summary>An importer made it from another format, or a merge copied it from another document.</summary>
    Imported,
    /// <summary>An operation changed its pixels, such as a cell change that padded it.</summary>
    Modified,
    /// <summary>An algorithm drew it from parameters alone: a box-drawing, block, shade or symbol generator.</summary>
    Generated,
    /// <summary>A construction operation made it from other glyphs or declared pixels: a composition, an accented letter, a recipe.</summary>
    Constructed,
    /// <summary>Nothing recorded says.</summary>
    Unknown,
}

/// <summary>Where a Unicode entry comes from.</summary>
internal enum MappingOrigin
{
    /// <summary>It was in the TVF that the document was opened from.</summary>
    Original,
    /// <summary>A mapping profile's rule gave it.</summary>
    Profile,
    /// <summary>A further character of a glyph that already had one: a profile alias or a merge link.</summary>
    Alias,
    /// <summary>A merge brought it from another document.</summary>
    Merged,
    /// <summary>A construction operation (a generator, a recipe, repertoire completion) mapped the glyph it made.</summary>
    Constructed,
    Unknown,
}

/// <param name="Origin">The kind.</param>
/// <param name="Input">The input or document it came from.</param>
/// <param name="SourceId">Its glyph ID there, where it had one.</param>
/// <param name="Operation">The step that made it so.</param>
/// <param name="Construction">How a construction operation made it: algorithm, parameters, recipe and sources; or null.</param>
internal sealed record GlyphSource(GlyphOrigin Origin, string Input, int? SourceId, string Operation, Construction? Construction = null);

/// <param name="Origin">The kind.</param>
/// <param name="Input">The input, document or profile it came from.</param>
/// <param name="Operation">The step that made it so.</param>
/// <param name="Rule">The profile rule, such as <c>my-profile entries[3], line 12</c>, or empty.</param>
/// <param name="Confidence">A label that the batch gave the step, such as <c>verified</c>, or empty.</param>
internal sealed record MappingRecord(MappingOrigin Origin, string Input, string Operation, string Rule = "", string Confidence = "");

/// <summary>
/// What a batch knows about where a document's glyphs and Unicode entries come from. It lives beside the font and is
/// written only to a report or a sidecar on request; a TVF never holds it and never needs it. Confidence is a label
/// for people and tools: it does not change how anything is drawn, and it is no claim of historical authenticity.
/// </summary>
internal sealed record FontProvenance(
    ImmutableSortedDictionary<int, GlyphSource> Glyphs, ImmutableSortedDictionary<int, MappingRecord> Unicode)
{
    public static FontProvenance Opened(TvfFont font, string input, string operation, GlyphOrigin origin = GlyphOrigin.Original) => new(
        font.Glyphs.Keys.ToImmutableSortedDictionary(id => id, id => new GlyphSource(origin, input, id, operation)),
        font.Unicode.Keys.ToImmutableSortedDictionary(s => s, _ => new MappingRecord(MappingOrigin.Original, input, operation)));

    /// <summary>The record after an operation turned <paramref name="before"/> into <paramref name="after"/>.</summary>
    /// <param name="glyph">The source of a glyph that is new or whose pixels changed.</param>
    /// <param name="mapping">The source of an entry that is new or points elsewhere.</param>
    public FontProvenance Follow(TvfFont before, TvfFont after, Func<int, GlyphSource> glyph, Func<int, int, MappingRecord> mapping)
    {
        var glyphs = ImmutableSortedDictionary.CreateBuilder<int, GlyphSource>();
        foreach ((int id, TvfGlyph bitmap) in after.Glyphs)
        {
            bool same = before.Glyphs.TryGetValue(id, out TvfGlyph? was) && was.Equals(bitmap);
            glyphs.Add(id, same && Glyphs.TryGetValue(id, out GlyphSource? known) ? known : glyph(id));
        }
        var unicode = ImmutableSortedDictionary.CreateBuilder<int, MappingRecord>();
        foreach ((int scalar, int id) in after.Unicode)
        {
            bool same = before.Unicode.TryGetValue(scalar, out int was) && was == id;
            unicode.Add(scalar, same && Unicode.TryGetValue(scalar, out MappingRecord? known) ? known : mapping(scalar, id));
        }
        return new FontProvenance(glyphs.ToImmutable(), unicode.ToImmutable());
    }

    public static string Name(GlyphOrigin origin) => origin.ToString().ToLowerInvariant();

    public static string Name(MappingOrigin origin) => origin.ToString().ToLowerInvariant();
}
