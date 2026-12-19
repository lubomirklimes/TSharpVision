namespace TSharpVision.FontDesigner.Mapping;

/// <summary>What a profile says about a position.</summary>
internal enum SlotRole
{
    /// <summary>It is a character.</summary>
    Mapped,
    /// <summary>Its meaning is not established. It gets no character.</summary>
    Unresolved,
    /// <summary>A control code. It can have a picture, which is only applied when it is chosen.</summary>
    Control,
    /// <summary>An inverse-video variant, which is no character of its own.</summary>
    Inverse,
    Reserved,
}

internal enum MappingCompleteness
{
    Unspecified,
    Complete,
    Partial,
}

/// <summary>Where a rule is written.</summary>
/// <param name="ProfileId">The profile that has it, which can be an inherited one.</param>
/// <param name="Key">Its key in the file, such as <c>entries[3]</c>.</param>
/// <param name="Line">Its line in the file, from 1.</param>
internal sealed record MappingRule(string ProfileId, string Key, int Line)
{
    public override string ToString() => $"{ProfileId} {Key}, line {Line}";
}

/// <summary>Another character that can show the same glyph. It is never applied unless it is chosen.</summary>
internal sealed record MappingAlias(int Scalar, string Intent);

/// <summary>One position of a profile, with every range expanded.</summary>
/// <param name="Code">The code the profile is written in.</param>
/// <param name="Position">That code after the profile's transform, or null where it has no position.</param>
/// <param name="Role">What the position is.</param>
/// <param name="Scalar">Its character or, for a control, its picture.</param>
/// <param name="Aliases">Optional further characters.</param>
/// <param name="Reason">Why it is unmapped, or empty.</param>
/// <param name="Blank">Its glyph is expected without ink, as a space is.</param>
/// <param name="Rule">Where it comes from.</param>
internal sealed record MappingSlot(int Code, int? Position, SlotRole Role, int? Scalar, IReadOnlyList<MappingAlias> Aliases,
    string Reason, bool Blank, MappingRule Rule);

/// <param name="First">The first code of the segment.</param>
/// <param name="Last">The last code of it.</param>
/// <param name="To">The position of <paramref name="First"/>.</param>
internal readonly record struct CodeSegment(int First, int Last, int To);

/// <summary>A declared conversion from the codes a profile is written in to the positions of the font.</summary>
internal sealed record CodeTransform(string Name, IReadOnlyList<CodeSegment> Segments)
{
    public int? Apply(int code)
    {
        foreach (CodeSegment segment in Segments)
            if (code >= segment.First && code <= segment.Last)
                return segment.To + (code - segment.First);
        return null;
    }
}

/// <summary>The positions that a profile counts in.</summary>
/// <param name="ByGlyphId">Glyph IDs, else codes of a legacy map.</param>
/// <param name="Maps">The names of the maps whose codes it knows.</param>
internal sealed record MappingSource(bool ByGlyphId, IReadOnlyList<string> Maps);

/// <summary>What a font of this layout usually is. Another one is warned about, and can be confirmed.</summary>
internal sealed record MappingExpected(int? Width = null, int? Height = null, int? Glyphs = null);

/// <summary>
/// A mapping profile as it was read and validated: data only, with inheritance and ranges expanded into slots in
/// the order of their codes. See docs/font-mapping-profiles.md.
/// </summary>
internal sealed record MappingProfile
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    public required string Description { get; init; }

    public required MappingSource Source { get; init; }

    public required IReadOnlyList<MappingSlot> Slots { get; init; }

    public CodeTransform? Transform { get; init; }

    public MappingExpected Expected { get; init; } = new();

    public MappingCompleteness Completeness { get; init; }

    public string CompletenessNote { get; init; } = "";

    public string Language { get; init; } = "";

    public string Encoding { get; init; } = "";

    public string Layout { get; init; } = "";

    public string Attribution { get; init; } = "";

    public IReadOnlyList<string> References { get; init; } = [];
}
