using TSharpVision.Constants;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.HelpSystem;
using TSharpVision.FontDesigner.Views;
using TSharpVision.Tvf;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.FontDesigner.Dialogs;

/// <summary>
/// The intended changes before any is made. A conflict has no default: Apply waits until each has a decision, and
/// asks once more before something is overwritten.
/// </summary>
internal sealed class MergeReviewDialog : TDialog
{
    private readonly TParamText _summary, _problem;
    private readonly GlyphPane _source, _current, _result;
    private readonly bool _built;

    private MergeReviewDialog(TPoint room, MergePlan plan)
        : base(new TRect(0, 0, Math.Clamp(room.x - 2, 78, 110), Math.Clamp(room.y, 23, 32)), "Review changes")
    {
        options |= Tv.ofCentered;
        helpCtx = HelpTopics.MergeReview;
        Plan = plan;

        int right = size.x - 3, middle = size.x / 2, h = size.y;
        Insert(new TStaticText(new TRect(3, 1, right, 2), plan.Scope));
        _summary = new TParamText(new TRect(3, 2, right, 3), "", 0);
        Insert(_summary);

        // The problem has the whole width: several conflicts of one item are several sentences.
        int listBottom = h - 14;
        var bar = new TScrollBar(new TRect(middle - 2, 4, middle - 1, listBottom));
        Items = new RowList(new TRect(3, 4, middle - 2, listBottom), bar, ItemText)
        {
            Focused = _ => ShowItem(),
            Chosen = _ => Choices!.Select(),
        };
        Insert(new TLabel(new TRect(2, 3, middle, 4), "Chan~g~es (! = conflict)", Items));
        Insert(bar);
        Insert(Items);

        int pane = (right - middle) / 3, paneBottom = listBottom;
        _source = Pane(middle, "Source");
        _current = Pane(middle + pane, "Target now");
        _result = Pane(middle + 2 * pane, "Result");
        _problem = new TParamText(new TRect(3, listBottom, right, h - 9), "", 0);
        Insert(_problem);

        var choiceBar = new TScrollBar(new TRect(right - 1, h - 8, right, h - 4));
        Choices = new RowList(new TRect(3, h - 8, right - 1, h - 4), choiceBar, ChoiceText)
        {
            Focused = _ => ShowPanes(),
            Chosen = Decide,
        };
        Insert(new TLabel(new TRect(2, h - 9, middle - 2, h - 8), "~R~esolution (Enter chooses)", Choices));
        Insert(choiceBar);
        Insert(Choices);

        Insert(new TButton(new TRect(3, h - 3, 25, h - 1), "For All A~l~ike", Cmd.ReviewAllAlike, ButtonConstants.bfNormal));
        Insert(new TButton(new TRect(right - 27, h - 3, right - 14, h - 1), "~A~pply", Tv.cmOK, ButtonConstants.bfDefault));
        Insert(new TButton(new TRect(right - 13, h - 3, right, h - 1), "~C~ancel", Tv.cmCancel, ButtonConstants.bfNormal));

        _built = true;
        int first = Enumerable.Range(0, plan.Items.Count).FirstOrDefault(i => plan.Items[i].Choice == null, 0);
        Items.Show(plan.Items.Count, first);
        ShowItem();
        (plan.Unresolved > 0 ? Choices : Items).Select();

        GlyphPane Pane(int left, string title)
        {
            Insert(new TStaticText(new TRect(left, 3, left + pane - 1, 4), title));
            var view = new GlyphPane(new TRect(left, 4, left + pane - 1, paneBottom));
            Insert(view);
            return view;
        }
    }

    public MergePlan Plan { get; }

    public RowList Items { get; }

    public RowList Choices { get; }

    /// <summary>The merged font, after Apply passed.</summary>
    public MergeResult? Result { get; private set; }

    /// <summary>Reviews a plan. Nothing is changed by it: the caller commits the result, as one step.</summary>
    public static MergeResult? Ask(TGroup host, MergePlan plan)
    {
        var dialog = new MergeReviewDialog(host.size, plan);
        try { return host.ExecView(dialog) == Tv.cmOK ? dialog.Result : null; }
        finally { dialog.ShutDown(); }
    }

    private MergeItem? Item => (uint)Items.focused < (uint)Plan.Items.Count ? Plan.Items[Items.focused] : null;

    private string ItemText(int index)
    {
        MergeItem item = Plan.Items[index];
        string done = item.Choice?.Act switch
        {
            null => "decide",
            MergeAct.Skip => "skip",
            MergeAct.NewGlyph => "new glyph",
            MergeAct.NewAtId => "new ID",
            MergeAct.Link => $"glyph 0x{item.Choice.TargetId:X2}",
            _ => "replace",
        };
        // The decision first: a long map name may then run out of the list without hiding it.
        return $"{(item.Conflict != MergeConflict.None ? '!' : '+')} {done,-11} {item.Label}";
    }

    private string ChoiceText(int index) =>
        Item is { } item && index < item.Choices.Count
            ? $"{(item.Selected == index ? "(*)" : "( )")} {item.Choices[index].Text}"
            : "";

    private void ShowItem()
    {
        if (!_built || Item is not { } item) return;
        Choices.Show(item.Choices.Count, item.Selected ?? 0);
        _problem.SetText(item.Problem.Length > 0 ? item.Problem : "No conflict.");
        _summary.SetText(Plan.Summary());
        ShowPanes();
    }

    private void ShowPanes()
    {
        if (!_built || Item is not { } item) return;
        FontComparison compare = Plan.Comparison;
        _source.Show(item.Source.Glyph, compare.Source.Baseline);
        _current.Show(item.Current?.Glyph, compare.Target.Baseline);
        MergeChoice? shown = (uint)Choices.focused < (uint)item.Choices.Count ? item.Choices[Choices.focused] : null;
        TvfGlyph? result = Plan.ResultOf(item, shown);
        _result.Show(result, compare.Target.Baseline);
    }

    private void Decide(int choice)
    {
        if (Item is not { } item) return;
        item.Choose(choice);
        Items.DrawView();
        Choices.DrawView();
        _summary.SetText(Plan.Summary());
        // On to the next open conflict; with none left, back to the list, where Tab leads to Apply.
        for (int step = 1; step <= Plan.Items.Count; step++)
        {
            int at = (Items.focused + step) % Plan.Items.Count;
            if (Plan.Items[at].Choice != null) continue;
            Items.Show(Plan.Items.Count, at);
            return;
        }
        Items.Select();
    }

    public override void HandleEvent(ref TEvent @event)
    {
        base.HandleEvent(ref @event);
        if (@event.What != Events.evCommand || @event.message.command != Cmd.ReviewAllAlike) return;
        ClearEvent(ref @event);
        if (Item is not { } item) return;
        if (item.Choice == null)
        {
            MsgBox.MessageBox(owner, "Choose a resolution first (Enter or Space on it). For All Alike repeats that choice for the same kind of conflict.",
                (ushort)(MsgBox.mfInformation | MsgBox.mfOKButton));
            return;
        }
        Plan.ResolveAlike(item);
        Items.DrawView();
        _summary.SetText(Plan.Summary());
    }

    public override bool Valid(ushort command)
    {
        if (!base.Valid(command)) return false;
        if (command != Tv.cmOK) return true;
        try
        {
            MergeResult result = Plan.Apply();
            if (Plan.Overwrites is > 0 and var count
                && MsgBox.MessageBox(owner, $"Overwrite {count} existing glyph(s) or mapping(s)?\nOne Undo restores them.",
                    (ushort)(MsgBox.mfConfirmation | MsgBox.mfOKCancel)) != Tv.cmOK)
                return false;
            Result = result;
            return true;
        }
        catch (FontEditException ex)
        {
            MsgBox.MessageBox(owner, ex.Message, (ushort)(MsgBox.mfError | MsgBox.mfOKButton));
            return false;
        }
    }
}
