using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.Mapping;
using TSharpVision.FontDesigner.Views;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Wizard;

/// <summary>What the mapping wizard collects. The font is the one it started with, and is never written.</summary>
internal sealed class MappingDraft(TvfFont font, MappingCatalog catalog)
{
    public TvfFont Font { get; } = font;

    public MappingCatalog Catalog { get; } = catalog;

    public MappingChoice? Chosen { get; private set; }

    public MappingProfile Profile => Chosen!.Profile!;

    public MappingAddress Address { get; private set; } = MappingAddress.GlyphIds;

    /// <summary>The user confirmed the mismatches of this profile at this address.</summary>
    public bool Confirmed { get; set; }

    /// <summary>The rows with the user's choices. They stay through Back and Next.</summary>
    public MappingProposal? Proposal { get; private set; }

    public void Choose(MappingChoice choice)
    {
        if (ReferenceEquals(choice, Chosen)) return;
        Chosen = choice;
        Address = MappingAddress.For(Font, choice.Profile!);
        Confirmed = false;
        Proposal = null;
    }

    public void Use(MappingAddress address)
    {
        if (address != Address)
        {
            Address = address;
            Proposal = null;
        }
        Proposal ??= new MappingProposal(Font, Profile, Address);
    }
}

/// <summary>
/// Four modal steps over one draft, with the import wizard's frame. The document is touched only by <c>commit</c>,
/// after Finish.
/// </summary>
internal static class MappingWizard
{
    /// <param name="host">The desktop.</param>
    /// <param name="font">The font as it is now.</param>
    /// <param name="catalog">The profiles.</param>
    /// <param name="browse">The file dialog.</param>
    /// <param name="commit">Takes the proposal and the font that Finish accepted.</param>
    public static void Run(TGroup host, TvfFont font, MappingCatalog catalog, Func<string?> browse,
        Action<MappingProposal, TvfFont> commit)
    {
        var draft = new MappingDraft(font, catalog);
        List<MappingChoice> found = catalog.Discover();
        // What fits the layout first, and a complete table before a partial variant of it: without that the file
        // names would decide what is highlighted. Which one is right, only the user knows.
        List<MappingChoice> choices =
            [.. found.OrderBy(Rank).ThenBy(choice => choice.Profile?.Completeness == MappingCompleteness.Partial)];
        int at = 1;
        while (true)
        {
            WizardStep step = at switch
            {
                1 => new ProfileStep(host.size, draft, choices, browse),
                2 => new MatchStep(host.size, draft),
                3 => new MappingReviewStep(host.size, draft),
                _ => new MappingApplyStep(host.size, draft),
            };
            ushort ended;
            try { ended = host.ExecView(step); }
            finally { step.ShutDown(); }

            if (ended == Cmd.WizardBack) at = Math.Max(1, at - 1);
            else if (ended != Cmd.WizardNext) return; // Cancel, Esc, or the application quits
            else if (at < 4) at++;
            else
            {
                commit(draft.Proposal!, ((MappingApplyStep)step).Result);
                return;
            }
        }

        int Rank(MappingChoice choice) =>
            choice.Profile == null ? 2 : MappingStep.FitsLayout(font, choice.Profile) ? 0 : 1;
    }
}

/// <summary>What the four steps share.</summary>
internal abstract class MappingStep : WizardStep
{
    public const string English = "Hello 0123";
    public const string Czech = "Příliš žluťoučký";

    protected MappingStep(TPoint room, int number, string name, ushort help)
        : base(room, number, name, help, "Unicode Mapping")
    {
    }

    /// <summary>Nothing contradicts the profile where it would be applied by default.</summary>
    public static bool FitsLayout(TvfFont font, MappingProfile profile) =>
        MappingProposal.Mismatches(font, profile, MappingAddress.For(font, profile)).Count == 0;

    protected static string Short(string text, int most) => text.Length > most ? text[..(most - 1)] + "…" : text;

    protected static string Covered(TvfFont font, string sample)
    {
        int[] all = [.. sample.EnumerateRunes().Select(rune => rune.Value).Distinct()];
        return $"{all.Count(font.Unicode.ContainsKey)}/{all.Length}";
    }

    /// <summary>English and Czech side by side, as a font would draw them.</summary>
    protected (PreviewStrip English, PreviewStrip Czech) AddSamples(int top, int bottom)
    {
        int middle = 3 + (Right - 3) * 2 / 5;
        var english = new PreviewStrip(new TRect(3, top, middle - 1, bottom));
        var czech = new PreviewStrip(new TRect(middle, top, Right, bottom));
        Insert(english);
        Insert(czech);
        return (english, czech);
    }

    protected static void Show((PreviewStrip English, PreviewStrip Czech) strips, TvfFont font)
    {
        strips.English.Show(font, PreviewGlyph.OfText(font, English));
        strips.Czech.Show(font, PreviewGlyph.OfText(font, Czech));
    }

    protected static string GlyphText(int? id) => id is { } glyph ? $"glyph {FontComparison.DescribeId(glyph)}" : "no glyph";
}
