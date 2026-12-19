using TSharpVision.Constants;
using TSharpVision.FontDesigner.Import;
using TSharpVision.Tvf;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.FontDesigner.Wizard;

internal enum ImportDestination
{
    NewDocument,
    Reference,
}

/// <summary>What the wizard collects. Nothing outside knows it until the last step is confirmed.</summary>
internal sealed class ImportDraft(ImportDestination destination)
{
    private readonly Dictionary<string, ImportSettings> _settings = new(StringComparer.Ordinal);

    public string Path { get; set; } = "";

    public bool Compatibility { get; private set; }

    public FontSource? Source { get; private set; }

    public ImportRegistry Registry { get; private set; } = ImportRegistry.CreateDefault();

    public Detection Detection { get; private set; } = Detection.Nothing;

    public int Selected { get; set; }

    public ImportCandidate? Candidate =>
        (uint)Selected < (uint)Detection.Candidates.Count ? Detection.Candidates[Selected] : null;

    /// <summary>The preview that Configure accepted.</summary>
    public ImportOutcome? Accepted { get; set; }

    public ImportDestination Destination { get; set; } = destination;

    /// <summary>A new source or other detectors start the interpretations again; the same ones keep their settings.</summary>
    public void Take(FontSource source, bool compatibility)
    {
        if (Source is { } held && compatibility == Compatibility && held.Name == source.Name && held.Span.SequenceEqual(source.Span))
            return;
        Source = source;
        Compatibility = compatibility;
        Registry = ImportRegistry.CreateDefault(compatibility);
        Detection = Registry.Detect(source);
        _settings.Clear();
        Selected = 0;
        Accepted = null;
    }

    public ImportSettings SettingsOf(ImportCandidate candidate) => _settings.GetValueOrDefault(candidate.Key, candidate.Defaults);

    public void Keep(ImportCandidate candidate, ImportSettings settings) => _settings[candidate.Key] = settings;
}

/// <summary>
/// The import jobs of one step. Workers only write results here and post to the step; a step that is gone gets no
/// post, and a newer start leaves the older results to nobody.
/// </summary>
internal sealed class PreviewJobs(TView receiver) : IDisposable
{
    private ImportOutcome?[] _results = [];
    private CancellationTokenSource? _cancel;

    public void Start(ImportRegistry registry, FontSource source, IReadOnlyList<ImportRequest> requests)
    {
        _cancel?.Cancel();
        var results = new ImportOutcome?[requests.Count];
        _results = results;
        var cancel = _cancel = new CancellationTokenSource();
        _ = registry.RunAsync(source, requests, cancel.Token, (index, outcome) =>
        {
            Volatile.Write(ref results[index], outcome);
            receiver.Post(Cmd.PreviewReady);
        });
    }

    /// <summary>Forgets the results, as when the settings cannot be read.</summary>
    public void Stop()
    {
        _cancel?.Cancel();
        _results = [];
    }

    public ImportOutcome? this[int index] =>
        (uint)index < (uint)_results.Length ? Volatile.Read(ref _results[index]) : null;

    public void Dispose() => _cancel?.Cancel();
}

/// <summary>One step: Back, Next or Finish, and Cancel, with the reason when Next is not possible.</summary>
internal abstract class WizardStep : TDialog
{
    /// <summary>What a preview without glyphs shows.</summary>
    protected static readonly TvfFont NoFont = new() { Width = 8, Height = 8, Baseline = 7, Metadata = new TvfMetadata("None") };

    private TParamText? _state;

    protected WizardStep(TPoint room, int number, string name, ushort help, string workflow = "Import Font")
        : base(BoundsFor(room), $"{workflow} - {number} of 4: {name}")
    {
        options |= Tv.ofCentered;
        helpCtx = help;
    }

    protected int Right => size.x - 3;

    protected int Bottom => size.y - 3;

    /// <summary>Why Next is not possible now, or null.</summary>
    public abstract string? Blocker { get; }

    public string StateText { get; private set; } = "";

    /// <summary>Takes the step's values into the draft before it ends.</summary>
    protected virtual void Leave() { }

    protected virtual void PreviewArrived() { }

    protected TParamText Text(int ax, int ay, int bx, int by, string text = "")
    {
        var view = new TParamText(new TRect(ax, ay, bx, by), text, 0);
        Insert(view);
        return view;
    }

    /// <summary>The navigation, inserted last so that Tab ends there.</summary>
    /// <returns>Next, or Finish.</returns>
    protected TButton AddNavigation(bool back, string next)
    {
        _state = Text(3, Bottom - 2, Right, Bottom);
        if (back)
            Insert(new TButton(new TRect(Right - 43, Bottom, Right - 29, Bottom + 2), "< Bac~k~", Cmd.WizardBack, ButtonConstants.bfNormal));
        var forward = new TButton(new TRect(Right - 28, Bottom, Right - 14, Bottom + 2), next, Cmd.WizardNext, ButtonConstants.bfDefault);
        Insert(forward);
        Insert(new TButton(new TRect(Right - 13, Bottom, Right, Bottom + 2), "~C~ancel", Tv.cmCancel, ButtonConstants.bfNormal));
        return forward;
    }

    protected void ShowState(string ready)
    {
        StateText = Blocker is { } why ? $"Cannot continue: {why}" : ready;
        _state?.SetText(StateText);
    }

    public override void HandleEvent(ref TEvent @event)
    {
        base.HandleEvent(ref @event);
        if (@event.What != Events.evCommand) return;
        switch (@event.message.command)
        {
            case Cmd.WizardNext or Cmd.WizardBack when (state & Tv.sfModal) != 0:
                EndModal(@event.message.command);
                break;
            case Cmd.PreviewReady:
                PreviewArrived();
                break;
            default:
                return;
        }
        ClearEvent(ref @event);
    }

    public override bool Valid(ushort command)
    {
        if (!base.Valid(command)) return false;
        if (command == Cmd.WizardNext && Blocker is { } why)
        {
            if (owner != null) MsgBox.MessageBox(owner, why, (ushort)(MsgBox.mfInformation | MsgBox.mfOKButton));
            return false;
        }
        if (command is Cmd.WizardNext or Cmd.WizardBack) Leave();
        return true;
    }

    /// <summary>What a preview holds, in a line or two.</summary>
    protected static string Coverage(TvfFont font)
    {
        int blank = font.Glyphs.Values.Count(glyph => glyph.IsBlank);
        int ascii = Enumerable.Range(0x20, 95).Count(font.Unicode.ContainsKey);
        int czech = Editing.CzechDiacritics.Letters.Count(letter => font.Unicode.ContainsKey(letter));
        string glyphs = $"{font.Glyphs.Count} glyphs {font.Width}x{font.Height}";
        return font.Unicode.IsEmpty
            ? $"{glyphs}, baseline {font.Baseline}, {blank} blank. Unicode coverage: none."
            : $"{glyphs}, {blank} blank; {font.Unicode.Count} Unicode: ASCII {ascii}/95, Czech {czech}/{Editing.CzechDiacritics.Letters.Length}.";
    }

    private static TRect BoundsFor(TPoint room) =>
        new(0, 0, Math.Clamp(room.x - 2, 78, 110), Math.Clamp(room.y, 23, 32));
}
