using TSharpVision.FontDesigner.HelpSystem;
using TSharpVision.FontDesigner.Import;
using TSharpVision.FontDesigner.Views;

namespace TSharpVision.FontDesigner.Wizard;

/// <summary>Step 2: the candidates, each already imported on a worker, so that moving the highlight compares them.</summary>
internal sealed class InterpretStep : WizardStep
{
    private const int ListBottom = 6;

    private readonly ImportDraft _draft;
    private readonly PreviewJobs _jobs;
    private readonly TParamText _why, _result;
    private readonly bool _built;

    public InterpretStep(TPoint room, ImportDraft draft) : base(room, 2, "Interpret", HelpTopics.ImportInterpret)
    {
        _draft = draft;
        _jobs = new PreviewJobs(this);
        FontSource source = draft.Source!;
        IReadOnlyList<ImportCandidate> candidates = draft.Detection.Candidates;
        string name = source.Name.Length > 30 ? source.Name[..29] + "…" : source.Name;

        var bar = new TScrollBar(new TRect(Right - 1, 2, Right, ListBottom));
        List = new RowList(new TRect(3, 2, Right - 1, ListBottom), bar,
            i => $"[{candidates[i].Confidence,-8}] {candidates[i].Title}") { Focused = _ => ShowCandidate() };
        Insert(new TLabel(new TRect(2, 1, Right, 2), $"~I~nterpretations of {name}, {source.Length} bytes", List));
        Insert(bar);
        Insert(List);
        _why = Text(3, ListBottom, Right, ListBottom + 4);

        int atlasTop = ListBottom + 4, atlasBottom = Bottom - 4;
        var atlasBar = new TScrollBar(new TRect(Right - 1, atlasTop, Right, atlasBottom));
        Atlas = new GlyphGrid(new TRect(3, atlasTop, Right - 1, atlasBottom), atlasBar, NoFont, () => { }) { EnterMoves = false };
        Insert(atlasBar);
        Insert(Atlas);
        _result = Text(3, atlasBottom, Right, atlasBottom + 2);
        AddNavigation(back: true, "~N~ext >");

        _built = true;
        _jobs.Start(draft.Registry, source, [.. candidates.Select(c => new ImportRequest(c, draft.SettingsOf(c)))]);
        List.Show(candidates.Count, Math.Max(0, draft.Selected));
        List.Select();
        ShowCandidate();
    }

    public RowList List { get; }

    public GlyphGrid Atlas { get; }

    private ImportCandidate? Highlighted =>
        (uint)List.focused < (uint)_draft.Detection.Candidates.Count ? _draft.Detection.Candidates[List.focused] : null;

    /// <summary>The preview of the highlighted candidate, or null while it is built.</summary>
    public ImportOutcome? Preview => _jobs[List.focused];

    // A preview that failed is no blocker: Configure may be exactly what fixes it.
    public override string? Blocker => Highlighted == null
        ? $"No interpretation is possible. {string.Join(' ', _draft.Detection.Notes)}".TrimEnd()
        : null;

    private void ShowCandidate()
    {
        if (!_built) return;
        string notes = string.Join(' ', _draft.Detection.Notes);
        if (Highlighted is not { } candidate)
        {
            _why.SetText(notes);
            ShowState("");
            return;
        }
        string warnings = string.Join(' ', candidate.Warnings);
        _why.SetText($"Why: {candidate.Reason}\n{notes}{(notes.Length > 0 ? " " : "")}{warnings}");
        ImportOutcome? preview = Preview;
        Atlas.Show(preview?.Result?.Font ?? NoFont, null);
        _result.SetText(preview switch
        {
            null => "Building the preview...",
            { Result: { } made } => Coverage(made.Font),
            _ => preview.Error ?? "Canceled.",
        });
        ShowState("Up and Down compare results. Next configures the highlighted one.");
    }

    protected override void PreviewArrived() => ShowCandidate();

    protected override void Leave()
    {
        if (Highlighted != null) _draft.Selected = List.focused;
    }

    public override void ShutDown()
    {
        _jobs.Dispose();
        base.ShutDown();
    }
}
