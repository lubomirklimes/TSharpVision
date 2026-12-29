using TSharpVision.FontDesigner.Editing;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Mapping;

/// <summary>Where a profile's positions are looked up in the font.</summary>
/// <param name="Map">A legacy map, or null for glyph IDs.</param>
internal sealed record MappingAddress(string? Map)
{
    public static MappingAddress GlyphIds { get; } = new((string?)null);

    /// <summary>The place the profile declares, where the font has it; else the font's first, to be confirmed.</summary>
    public static MappingAddress For(TvfFont font, MappingProfile profile)
    {
        if (profile.Source.ByGlyphId) return GlyphIds;
        return (profile.Source.Maps.FirstOrDefault(font.LegacyMaps.ContainsKey) ?? font.LegacyMaps.Keys.FirstOrDefault()) is { } map
            ? new MappingAddress(map)
            : GlyphIds;
    }

    public override string ToString() => Map is { } name ? $"map {name}" : "glyph IDs";
}

/// <summary>What would happen to one proposed key or unmapped position, in the order the review lists them.</summary>
internal enum MappingState
{
    /// <summary>The key already shows another glyph. It is kept unless the row is chosen.</summary>
    Conflict,
    /// <summary>Several glyphs claim the key. None is taken unless one is chosen.</summary>
    Collision,
    /// <summary>The ink is not what the profile expects, so it starts off.</summary>
    Suspect,
    /// <summary>The profile is incomplete here.</summary>
    Unresolved,
    /// <summary>The font is incomplete here: no glyph, or no entry in the chosen map.</summary>
    Missing,
    /// <summary>The font has a position that the profile says nothing about.</summary>
    NotDescribed,
    Add,
    /// <summary>An alias or the picture of a control code: only when chosen.</summary>
    Optional,
    Unchanged,
    Control,
    Excluded,
}

/// <summary>One row of the review.</summary>
internal sealed class MappingItem(MappingState state, MappingSlot? slot, int? position, int? scalar, int? glyphId,
    int? currentId, string detail, int count = 1)
{
    public MappingState State { get; } = state;

    /// <summary>The profile's slot, or null for a position that it does not describe.</summary>
    public MappingSlot? Slot { get; } = slot;

    public int? Position { get; } = position;

    public int? Scalar { get; } = scalar;

    public int? GlyphId { get; } = glyphId;

    /// <summary>The glyph that the key shows now.</summary>
    public int? CurrentId { get; } = currentId;

    public string Detail { get; } = detail;

    /// <summary>The positions that the row stands for: an excluded range is one row.</summary>
    public int Count { get; } = count;

    public bool CanSelect => State is MappingState.Conflict or MappingState.Collision or MappingState.Suspect
        or MappingState.Add or MappingState.Optional;

    public bool Selected { get; internal set; } = state == MappingState.Add;

    public bool Repoints => Selected && CurrentId != null && CurrentId != GlyphId;
}

/// <summary>
/// A profile applied to a font as a list to review. Building it changes nothing, and <see cref="Result"/> gives one
/// font that differs only in its Unicode map, so the document gets all of it in one undo step.
/// </summary>
internal sealed class MappingProposal
{
    private readonly TvfLegacyMap? _map;
    private readonly ILookup<int, int> _names;
    private readonly List<MappingItem> _items = [];

    /// <exception cref="FontEditException">The font has no such map.</exception>
    public MappingProposal(TvfFont font, MappingProfile profile, MappingAddress address)
    {
        Font = font;
        Profile = profile;
        Address = address;
        _names = font.Unicode.ToLookup(entry => entry.Value, entry => entry.Key);
        if (address.Map is { } name)
            _map = font.LegacyMaps.GetValueOrDefault(name) ?? throw new FontEditException($"The font has no map '{name}'.");
        Build();
    }

    public TvfFont Font { get; }

    public MappingProfile Profile { get; }

    public MappingAddress Address { get; }

    /// <summary>What needs attention first, each group in the order of the profile's codes.</summary>
    public IReadOnlyList<MappingItem> Items => _items;

    public int Count(MappingState state) => _items.Where(item => item.State == state).Sum(item => item.Count);

    public int Additions => _items.Where(item => item.Selected && item.CurrentId == null).DistinctBy(item => item.Scalar).Count();

    public int Repoints => _items.Where(item => item.Repoints).DistinctBy(item => item.Scalar).Count();

    /// <summary>
    /// The chosen new keys of glyphs that already have a character. It is allowed, and it is also what a second
    /// profile over the first one's result looks like.
    /// </summary>
    public int NewAliases => _items
        .Where(item => item is { Selected: true, CurrentId: null, GlyphId: not null } && _names.Contains(item.GlyphId.Value))
        .DistinctBy(item => item.Scalar).Count();

    /// <summary>Why this profile may be the wrong one here. Empty: nothing contradicts it, which proves nothing.</summary>
    public static IReadOnlyList<string> Mismatches(TvfFont font, MappingProfile profile, MappingAddress address)
    {
        var found = new List<string>();
        (int? width, int? height, int? glyphs) = profile.Expected;
        if ((width != null && width != font.Width) || (height != null && height != font.Height))
            found.Add($"The cell is {font.Width}x{font.Height}; the profile expects "
                + $"{width?.ToString() ?? "any"}x{height?.ToString() ?? "any"}.");
        if (glyphs != null && glyphs != font.Glyphs.Count)
            found.Add($"The font has {font.Glyphs.Count} glyphs; the profile expects {glyphs}.");

        MappingSource source = profile.Source;
        if (source.ByGlyphId && address.Map != null)
            found.Add($"The profile counts glyph IDs, not codes of map {address.Map}.");
        else if (!source.ByGlyphId && address.Map == null)
            found.Add($"The profile reads codes of {MapList(source.Maps)}, not glyph IDs.");
        else if (address.Map is { } map && !source.Maps.Contains(map))
            found.Add($"It is made for {MapList(source.Maps)}; codes of {map} may be other characters.");
        return found;
    }

    public static string MapList(IReadOnlyList<string> maps)
    {
        string names = string.Join(" or ", maps);
        return $"map {(names.Length > 44 ? names[..43] + "…" : names)}";
    }

    private int? GlyphAt(int? position)
    {
        if (position is not { } at) return null;
        if (_map == null) return Font.Glyphs.ContainsKey(at) ? at : null;
        // Entries only: a code derived by inversion is the base glyph in another video mode, and no character.
        if (_map.InversePolicy == TvfInversePolicy.HighBitInverse && at >= 0x80) return null;
        return _map.Entries.TryGetValue(at, out int id) && Font.Glyphs.ContainsKey(id) ? id : null;
    }

    private string WhyMissing(int position)
    {
        if (_map == null) return $"The font has no glyph {FontComparison.DescribeId(position)}.";
        if (_map.InversePolicy == TvfInversePolicy.HighBitInverse && position >= 0x80)
            return $"Code {position:X2} of {_map.Name} is derived inverse video. It never gets a character of its own.";
        return _map.Entries.ContainsKey(position)
            ? $"Code {position:X2} of {_map.Name} names a glyph that the font lacks."
            : $"Map {_map.Name} has no entry for code {position:X2}. The font lacks it; the profile knows it.";
    }

    private void Build()
    {
        var claims = new List<(MappingSlot Slot, int Scalar, MappingAlias? Alias)>();
        var excluded = new List<(MappingSlot Slot, int Count)>();
        var described = new HashSet<int>();
        MappingRule? last = null;
        foreach (MappingSlot slot in Profile.Slots)
        {
            if (slot.Position is { } at) described.Add(at);
            if (slot.Role is SlotRole.Inverse or SlotRole.Reserved)
            {
                if (last == slot.Rule) excluded[^1] = (excluded[^1].Slot, excluded[^1].Count + 1);
                else excluded.Add((slot, 1));
                last = slot.Rule;
                continue;
            }
            if (slot.Scalar is { } scalar)
            {
                claims.Add((slot, scalar, null));
                claims.AddRange(slot.Aliases.Select(alias => (slot, alias.Scalar, (MappingAlias?)alias)));
            }
            else
            {
                _items.Add(new MappingItem(slot.Role == SlotRole.Control ? MappingState.Control : MappingState.Unresolved,
                    slot, slot.Position, null, GlyphAt(slot.Position), null, slot.Reason));
            }
        }

        var claimants = new Dictionary<int, HashSet<int>>();
        foreach ((MappingSlot slot, int scalar, _) in claims)
        {
            if (GlyphAt(slot.Position) is not { } id) continue;
            if (!claimants.TryGetValue(scalar, out HashSet<int>? ids)) claimants.Add(scalar, ids = []);
            ids.Add(id);
        }

        foreach ((MappingSlot slot, int scalar, MappingAlias? alias) in claims)
        {
            int? current = Font.Unicode.TryGetValue(scalar, out int now) ? now : null;
            int? glyph = GlyphAt(slot.Position);
            (MappingState state, string detail) = Classify(slot, scalar, alias, glyph, current, claimants);
            _items.Add(new MappingItem(state, slot, slot.Position, scalar, glyph, current, detail));
        }

        foreach ((MappingSlot slot, int count) in excluded)
            _items.Add(new MappingItem(MappingState.Excluded, slot, slot.Position, null, null, null,
                $"{slot.Reason} ({count} codes; no Unicode)", count));

        foreach (int position in _map?.Entries.Keys ?? Font.Glyphs.Keys)
            if (!described.Contains(position))
                _items.Add(new MappingItem(MappingState.NotDescribed, null, position, null, GlyphAt(position), null,
                    "The profile says nothing about this position, so it gets no character."));

        MappingItem[] ordered = [.. _items.OrderBy(item => item.State)]; // a stable sort
        _items.Clear();
        _items.AddRange(ordered);
    }

    private (MappingState, string) Classify(MappingSlot slot, int scalar, MappingAlias? alias, int? glyph, int? current,
        Dictionary<int, HashSet<int>> claimants)
    {
        if (glyph is not { } id) return (MappingState.Missing, WhyMissing(slot.Position!.Value));
        if (current == id) return (MappingState.Unchanged, "Already mapped to this glyph.");
        if (current is { } other)
            return (MappingState.Conflict, $"It shows glyph {FontComparison.DescribeId(other)} now and is kept. "
                + $"Space chooses glyph {FontComparison.DescribeId(id)} instead.");
        if (claimants[scalar] is { Count: > 1 } several)
            return (MappingState.Collision, $"Glyphs {string.Join(", ", several.Take(3).Select(FontComparison.DescribeId))} "
                + "claim this key. Space chooses this one.");
        if (slot.Blank != Font.Glyphs[id].IsBlank)
            return (MappingState.Suspect, slot.Blank
                ? "The profile expects a blank glyph and this one has ink. Is it the wrong profile or map?"
                : "The glyph is blank. Mapped, it would hide the fallback character. Space maps it anyway.");
        if (alias != null) return (MappingState.Optional, $"Alias, only if chosen: {alias.Intent}");
        if (slot.Role == SlotRole.Control) return (MappingState.Optional, $"Control picture, only if chosen: {slot.Reason}");
        return (MappingState.Add, _names.Contains(id)
            ? $"A further character of a glyph that is already {FontComparison.DescribeScalar(_names[id].First())}. "
              + "After a wrong profile, Cancel and undo that one first."
            : slot.Reason);
    }

    /// <summary>Chooses or drops a row. One key has one glyph, so choosing drops that key's other rows.</summary>
    /// <returns>False where the row has nothing to choose.</returns>
    public bool Toggle(MappingItem item)
    {
        if (!item.CanSelect) return false;
        bool on = !item.Selected;
        if (on)
        {
            foreach (MappingItem other in _items)
                if (other.Scalar == item.Scalar)
                    other.Selected = false;
        }
        item.Selected = on;
        return true;
    }

    /// <summary>The font with the chosen mappings, or the font itself when none is chosen.</summary>
    /// <exception cref="FontEditException">They do not fit a TVF. Nothing is changed.</exception>
    public TvfFont Result()
    {
        if (!_items.Any(item => item is { Selected: true, Scalar: not null, GlyphId: not null })) return Font;
        try
        {
            return Font.Edit(builder =>
            {
                foreach (MappingItem item in _items)
                    if (item is { Selected: true, Scalar: { } scalar, GlyphId: { } id })
                        builder.MapUnicode(scalar, id);
            });
        }
        catch (TvfException ex) { throw new FontEditException($"The mappings cannot be saved as TVF: {ex.Message}."); }
    }
}
