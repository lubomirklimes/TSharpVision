using TSharpVision.FontDesigner.Editing;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Mapping;

/// <summary>What a noninteractive application does with a key that already shows another glyph.</summary>
internal enum MappingConflictPolicy
{
    /// <summary>Stop, and change nothing. The default.</summary>
    Fail,
    /// <summary>Keep the existing entry, as the review does until a row is chosen.</summary>
    Keep,
    /// <summary>Repoint the key to the profile's glyph.</summary>
    Replace,
}

/// <param name="Address">Where the positions are looked up, or null for what the profile declares.</param>
/// <param name="Conflicts">Keys that already show another glyph.</param>
/// <param name="Aliases">Also the optional aliases of the profile.</param>
/// <param name="ControlPictures">Also the optional pictures of control codes.</param>
/// <param name="Suspects">Also rows whose ink is not what the profile expects.</param>
/// <param name="AllowMismatch">Go on although the font is not what the profile describes.</param>
internal sealed record MappingOptions(
    MappingAddress? Address = null, MappingConflictPolicy Conflicts = MappingConflictPolicy.Fail, bool Aliases = false,
    bool ControlPictures = false, bool Suspects = false, bool AllowMismatch = false);

/// <summary>A noninteractive application that cannot go on: mismatches or conflicts, each named.</summary>
internal sealed class MappingRefusedException(string message, IReadOnlyList<string> mismatches, IReadOnlyList<MappingItem> blocking)
    : Exception(message)
{
    public IReadOnlyList<string> Mismatches { get; } = mismatches;

    public IReadOnlyList<MappingItem> Blocking { get; } = blocking;
}

/// <param name="Font">The font with the chosen entries, or the input when none is chosen.</param>
/// <param name="Proposal">The review that the choices were made in.</param>
/// <param name="Mismatches">What contradicts the profile, confirmed by the options.</param>
/// <param name="Kept">Keys that kept their glyph under <see cref="MappingConflictPolicy.Keep"/>.</param>
internal sealed record MappingOutcome(TvfFont Font, MappingProposal Proposal, IReadOnlyList<string> Mismatches,
    IReadOnlyList<MappingItem> Kept)
{
    public IEnumerable<MappingItem> Applied => Proposal.Items.Where(item => item.Selected && item.Scalar != null && item.GlyphId != null);
}

/// <summary>
/// A profile applied without a person: the same review as the wizard's (<see cref="MappingProposal"/>), with every
/// choice made by a stated rule instead of a key press. Only the Unicode map changes.
/// </summary>
internal static class MappingApplication
{
    /// <exception cref="MappingRefusedException">A mismatch that is not allowed, or a conflict under Fail.</exception>
    /// <exception cref="FontEditException">The font lacks the chosen map, or the result is no valid TVF.</exception>
    public static MappingOutcome Apply(TvfFont font, MappingProfile profile, MappingOptions options)
    {
        MappingAddress address = options.Address ?? MappingAddress.For(font, profile);
        var proposal = new MappingProposal(font, profile, address);
        IReadOnlyList<string> mismatches = MappingProposal.Mismatches(font, profile, address);
        if (mismatches.Count > 0 && !options.AllowMismatch)
            throw new MappingRefusedException(
                $"The font is not what profile {profile.Id} describes: {string.Join(" ", mismatches)} Confirm with --allow-mismatch.",
                mismatches, []);

        var blocking = new List<MappingItem>();
        var kept = new List<MappingItem>();
        // Two glyphs that claim one key, one of them perhaps holding it already, are a choice only a person can make.
        HashSet<int> torn = [.. proposal.Items
            .Where(i => i.State is MappingState.Conflict or MappingState.Unchanged && i.Scalar != null && i.GlyphId != null)
            .GroupBy(i => i.Scalar!.Value)
            .Where(g => g.Any(i => i.State == MappingState.Conflict) && g.Select(i => i.GlyphId).Distinct().Count() > 1)
            .Select(g => g.Key)];

        foreach (MappingItem item in proposal.Items)
        {
            switch (item.State)
            {
                case MappingState.Conflict when options.Conflicts == MappingConflictPolicy.Replace && !torn.Contains(item.Scalar!.Value):
                    // A conflict row is still an alias, a control picture or a suspect underneath: its option decides too.
                    if (Allowed(font, item, options)) Choose(proposal, item);
                    else kept.Add(item);
                    break;
                case MappingState.Conflict or MappingState.Collision when options.Conflicts == MappingConflictPolicy.Keep:
                    kept.Add(item);
                    break;
                case MappingState.Conflict or MappingState.Collision:
                    blocking.Add(item);
                    break;
                case MappingState.Suspect when options.Suspects:
                    Choose(proposal, item);
                    break;
                case MappingState.Optional when item.Slot?.Role == SlotRole.Control ? options.ControlPictures : options.Aliases:
                    Choose(proposal, item);
                    break;
            }
        }
        if (blocking.Count > 0)
            throw new MappingRefusedException(
                $"{blocking.Count} keys of profile {profile.Id} conflict with the font. Nothing was changed. "
                + "Choose --conflicts keep or --conflicts replace, or correct the font or the profile.",
                mismatches, blocking);
        return new MappingOutcome(proposal.Result(), proposal, mismatches, kept);
    }

    private static bool Allowed(TvfFont font, MappingItem item, MappingOptions options)
    {
        MappingSlot slot = item.Slot!;
        bool alias = item.Scalar != slot.Scalar;
        bool control = slot.Role == SlotRole.Control;
        bool suspect = item.GlyphId is { } id && font.Glyphs.TryGetValue(id, out TvfGlyph? glyph) && slot.Blank != glyph.IsBlank;
        return (!alias || options.Aliases) && (!control || options.ControlPictures) && (!suspect || options.Suspects);
    }

    private static void Choose(MappingProposal proposal, MappingItem item)
    {
        if (!item.Selected) proposal.Toggle(item);
    }

    public static string StateName(MappingState state) => state switch
    {
        MappingState.Conflict => "conflict",
        MappingState.Collision => "collision",
        MappingState.Suspect => "suspect",
        MappingState.Unresolved => "unresolved",
        MappingState.Missing => "missing",
        MappingState.NotDescribed => "not-described",
        MappingState.Add => "add",
        MappingState.Optional => "optional",
        MappingState.Unchanged => "unchanged",
        MappingState.Control => "control",
        _ => "excluded",
    };
}
