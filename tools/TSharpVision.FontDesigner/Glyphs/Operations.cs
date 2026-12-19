using System.Collections.Immutable;
using System.Globalization;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Glyphs;

/// <summary>A glyph that an operation read: the document or reference it is in, its ID there and its character.</summary>
internal sealed record ConstructionSource(string Font, int GlyphId, int? Scalar)
{
    public override string ToString() => Scalar is { } s ? $"{Font}#{GlyphId} (U+{s:X4})" : $"{Font}#{GlyphId}";
}

/// <summary>
/// How a glyph was made by a construction operation, for the provenance sidecar and reports. It says what was done and
/// from what; it never claims that the result is historical or authentic.
/// </summary>
/// <param name="Kind"><c>transformed</c>, <c>composed</c>, <c>generated</c>, <c>drawn</c> (a declared bitmap) or <c>copied</c>.</param>
/// <param name="Algorithm">The operation, such as <c>accent</c> or <c>box</c>.</param>
/// <param name="Recipe">The recipe's ID, or empty.</param>
/// <param name="Parameters">The parameters as text, sorted by name.</param>
/// <param name="Sources">The glyphs it was made from, in the order used.</param>
internal sealed record Construction(string Kind, string Algorithm, string Recipe,
    ImmutableSortedDictionary<string, string> Parameters, IReadOnlyList<ConstructionSource> Sources)
{
    public static Construction Of(string kind, string algorithm, IEnumerable<KeyValuePair<string, string>>? parameters = null,
        IEnumerable<ConstructionSource>? sources = null, string recipe = "") =>
        new(kind, algorithm, recipe, (parameters ?? []).ToImmutableSortedDictionary(StringComparer.Ordinal), [.. sources ?? []]);

    public Construction WithRecipe(string recipe) => this with { Recipe = recipe };
}

/// <summary>Something an operation noticed: a warning or a conflict that it reported and did not hide.</summary>
/// <param name="Code">A stable code, such as <c>clipped</c>, <c>touches</c>, <c>topology</c>, <c>kept-existing</c>.</param>
/// <param name="Subject">The glyph or character it is about, such as <c>U+010C</c> or <c>#12</c>, or empty.</param>
/// <param name="Message">A sentence for people.</param>
internal sealed record OperationFinding(string Code, string Subject, string Message)
{
    /// <summary>Whether a finding is a warning in reports: something a person should look at.</summary>
    public bool IsWarning => Code is "clipped" or "check" or "not-generated" or "approximate" or "structure" or "refused" or "blocked"
        or "incomplete" or "conflicting" or "not-made" or "unshared";
}

/// <summary>A glyph whose pixels an operation changed in place: the same ID, so legacy maps and aliases follow.</summary>
internal sealed record GlyphChange(int Id, TvfGlyph Before, TvfGlyph After, int Clipped, int Removed);

/// <summary>A glyph an operation added, and the characters it was mapped to.</summary>
internal sealed record GlyphAddition(int Id, TvfGlyph Glyph, IReadOnlyList<int> Scalars);

/// <summary>A Unicode entry that an operation created or pointed elsewhere.</summary>
internal sealed record MappingChange(int Scalar, int? Before, int After);

/// <summary>
/// The common result of every glyph operation, whether the GUI, the command line or a batch ran it: the font before
/// and after, what changed, what was added, mappings, findings and how each new or changed glyph was made.
/// </summary>
internal sealed record OperationResult(
    TvfFont Before, TvfFont Font, IReadOnlyList<GlyphChange> Changed, IReadOnlyList<GlyphAddition> Added,
    IReadOnlyList<MappingChange> Mappings, IReadOnlyList<OperationFinding> Findings,
    IReadOnlyDictionary<int, Construction> Constructions)
{
    public bool IsUnchanged => ReferenceEquals(Before, Font);

    public int Clipped => Changed.Sum(c => c.Clipped);
}

/// <summary>What happens when a target character is already mapped.</summary>
internal enum ExistingPolicy
{
    /// <summary>The existing glyph and mapping stay; the proposal is reported as skipped. The default.</summary>
    Skip,
    /// <summary>The operation is refused.</summary>
    Fail,
    /// <summary>The pixels of the existing glyph are replaced in place, keeping its ID and every mapping to it.</summary>
    Replace,
}

/// <summary>
/// A font being changed by one operation, and the record of what it did. Every construction operation writes through
/// this, so that results, findings and provenance are reported the same way everywhere. The input font is never
/// changed: it is immutable, and the result is a new font.
/// </summary>
internal sealed class FontWork(TvfFont font)
{
    private readonly List<GlyphChange> _changed = [];
    private readonly List<GlyphAddition> _added = [];
    private readonly List<MappingChange> _mappings = [];
    private readonly Dictionary<int, Construction> _constructions = [];
    private readonly HashSet<int> _put = [];

    public TvfFont Before { get; } = font;

    public TvfFont Font { get; private set; } = font;

    public List<OperationFinding> Findings { get; } = [];

    public void Note(string code, string subject, string message) => Findings.Add(new OperationFinding(code, subject, message));

    /// <summary>New pixels for an existing glyph, under its ID.</summary>
    public void Replace(int id, TvfGlyph glyph, Construction construction, int clipped = 0, int removed = 0)
    {
        TvfGlyph before = Font.Glyphs.GetValueOrDefault(id) ?? throw new GlyphOperationException("missing-source", $"Glyph {id} does not exist.");
        TvfFont next = FontEdits.SetGlyph(Font, id, glyph);
        if (ReferenceEquals(next, Font)) return;
        Font = next;
        int at = _changed.FindIndex(c => c.Id == id);
        if (at >= 0) _changed[at] = _changed[at] with { After = glyph, Clipped = _changed[at].Clipped + clipped, Removed = _changed[at].Removed + removed };
        else if (_added.FindIndex(a => a.Id == id) is var added and >= 0) _added[added] = _added[added] with { Glyph = glyph };
        else _changed.Add(new GlyphChange(id, before, glyph, clipped, removed));
        _constructions[id] = construction;
    }

    /// <summary>A new glyph after the last ID, mapped to <paramref name="scalars"/> that must be free.</summary>
    public int Add(TvfGlyph glyph, Construction construction, IReadOnlyList<int> scalars)
    {
        foreach (int scalar in scalars)
            if (Font.Unicode.ContainsKey(scalar))
                throw new GlyphOperationException("mapping-conflict", $"{Scalar(scalar)} is already mapped to glyph {Font.Unicode[scalar]}.");
        (TvfFont next, int id) = FontEdits.Add(Font, glyph);
        foreach (int scalar in scalars)
        {
            next = FontEdits.MapScalar(next, scalar, id);
            _mappings.Add(new MappingChange(scalar, null, id));
        }
        Font = next;
        _added.Add(new GlyphAddition(id, glyph, [.. scalars]));
        _constructions[id] = construction;
        return id;
    }

    /// <summary>
    /// A character's glyph: a new one when it is not mapped, or per <paramref name="existing"/> when it is. Returns the
    /// glyph's ID, or null when the existing mapping was kept. Replace changes the glyph in place, unless another
    /// character also maps to it or this operation already put it for another character: then only this character
    /// gets a new glyph, the others keep theirs, and an <c>unshared</c> finding says so.
    /// </summary>
    public int? Put(int scalar, TvfGlyph glyph, Construction construction, ExistingPolicy existing)
    {
        if (!Font.Unicode.TryGetValue(scalar, out int id))
        {
            int added = Add(glyph, construction, [scalar]);
            _put.Add(added);
            return added;
        }
        switch (existing)
        {
            case ExistingPolicy.Replace:
                if (Font.Glyphs[id].Equals(glyph)) return id;
                if (_put.Contains(id) || Font.Unicode.Any(e => e.Key != scalar && e.Value == id))
                {
                    (TvfFont next, int own) = FontEdits.Add(Font, glyph);
                    Font = FontEdits.MapScalar(next, scalar, own);
                    _mappings.Add(new MappingChange(scalar, id, own));
                    _added.Add(new GlyphAddition(own, glyph, [scalar]));
                    _constructions[own] = construction;
                    _put.Add(own);
                    Note("unshared", Scalar(scalar), $"glyph {id} is shared with other characters; {Scalar(scalar)} got its own glyph {own}, and the others keep glyph {id}.");
                    return own;
                }
                Replace(id, glyph, construction);
                _put.Add(id);
                return id;
            case ExistingPolicy.Fail:
                throw new GlyphOperationException("mapping-conflict", $"{Scalar(scalar)} is already mapped to glyph {id}; nothing was changed.");
            default:
                Note("kept-existing", Scalar(scalar), $"{Scalar(scalar)} is already mapped to glyph {id}; it was kept.");
                return null;
        }
    }

    /// <summary>A further character for an existing glyph: an alias. A mapped character is handled per <paramref name="existing"/>.</summary>
    public bool Alias(int scalar, int id, ExistingPolicy existing)
    {
        if (!Font.Glyphs.ContainsKey(id)) throw new GlyphOperationException("missing-source", $"Glyph {id} does not exist.");
        int? was = Font.Unicode.TryGetValue(scalar, out int old) ? old : null;
        if (was == id) return false;
        if (was != null)
        {
            if (existing == ExistingPolicy.Fail)
                throw new GlyphOperationException("mapping-conflict", $"{Scalar(scalar)} is already mapped to glyph {was}; nothing was changed.");
            if (existing == ExistingPolicy.Skip)
            {
                Note("kept-existing", Scalar(scalar), $"{Scalar(scalar)} is already mapped to glyph {was}; it was kept.");
                return false;
            }
        }
        Font = FontEdits.MapScalar(Font, scalar, id);
        _mappings.Add(new MappingChange(scalar, was, id));
        return true;
    }

    public OperationResult Result() => new(Before, Font, [.. _changed], [.. _added], [.. _mappings], [.. Findings],
        new SortedDictionary<int, Construction>(_constructions));

    public static string Scalar(int scalar) => $"U+{scalar:X4}";

    public static string Id(int id) => string.Create(CultureInfo.InvariantCulture, $"#{id}");
}
