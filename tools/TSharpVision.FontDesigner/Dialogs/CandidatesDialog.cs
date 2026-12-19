using System.Text;
using TSharpVision.Constants;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.HelpSystem;
using TSharpVision.FontDesigner.Views;
using TSharpVision.Tvf;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.FontDesigner.Dialogs;

/// <summary>
/// The proposed Czech letters with their bitmaps. Only checked ones are added, as new glyphs; a candidate that had to
/// cut or touch its letter starts unchecked.
/// </summary>
internal sealed class CandidatesDialog : TDialog
{
    private const int DialogWidth = 76, DialogHeight = 23;
    private const ushort CheckAll = 2160, CheckNone = 2161;

    private readonly TvfFont _font;
    private readonly IReadOnlyList<DiacriticCandidate> _candidates;
    private readonly bool[] _checked;
    private readonly GlyphPane _original, _made;
    private readonly TParamText _note;

    public CandidatesDialog(TvfFont font, IReadOnlyList<DiacriticCandidate> candidates)
        : base(new TRect(0, 0, DialogWidth, DialogHeight), "Generate Czech letters")
    {
        options |= Tv.ofCentered;
        helpCtx = HelpTopics.Diacritics;
        _font = font;
        _candidates = candidates;
        _checked = [.. candidates.Select(c => c.IsSafe)];

        Insert(new TStaticText(new TRect(3, 1, DialogWidth - 3, 2), "Space accepts or rejects. No existing glyph is changed."));
        var bar = new TScrollBar(new TRect(27, 3, 28, 15));
        Insert(bar);
        List = new RowList(new TRect(3, 3, 27, 15), bar, Row) { Focused = Show };
        Insert(List);
        Insert(new TStaticText(new TRect(31, 2, 51, 3), "Original"));
        Insert(new TStaticText(new TRect(53, 2, 73, 3), "Candidate"));
        _original = new GlyphPane(new TRect(31, 3, 51, 15));
        _made = new GlyphPane(new TRect(53, 3, 73, 15));
        Insert(_original);
        Insert(_made);
        _note = new TParamText(new TRect(3, 16, DialogWidth - 3, 18), "", 0);
        Insert(_note);
        Insert(new TButton(new TRect(3, 20, 16, 22), "~A~ll", CheckAll, ButtonConstants.bfNormal));
        Insert(new TButton(new TRect(17, 20, 30, 22), "~N~one", CheckNone, ButtonConstants.bfNormal));
        Insert(new TButton(new TRect(44, 20, 58, 22), "~O~K", Tv.cmOK, ButtonConstants.bfDefault));
        Insert(new TButton(new TRect(59, 20, 73, 22), "~C~ancel", Tv.cmCancel, ButtonConstants.bfNormal));
        List.Show(candidates.Count);
        List.Select();
    }

    public RowList List { get; }

    public IEnumerable<DiacriticCandidate> Accepted => _candidates.Where((_, i) => _checked[i]);

    private string Row(int item)
    {
        DiacriticCandidate candidate = _candidates[item];
        string check = _checked[item] ? "[x]" : "[ ]";
        return $"{check} {new Rune(candidate.Scalar)} U+{candidate.Scalar:X4}{(candidate.IsSafe ? "" : " check")}";
    }

    private void Show(int item)
    {
        if (item < 0 || item >= _candidates.Count) return;
        DiacriticCandidate candidate = _candidates[item];
        _original.Show(_font.Glyphs[candidate.BaseId]);
        _made.Show(candidate.Glyph);
        _note.SetText($"From glyph {candidate.BaseId}. {candidate.Note}");
    }

    public override void HandleEvent(ref TEvent @event)
    {
        bool space = @event.What == Events.evKeyDown && (List.state & Tv.sfSelected) != 0
            && (@event.keyDown.charScan.charCode == ' ' || @event.keyDown.text == " ");
        if (space && List.focused < _checked.Length)
        {
            _checked[List.focused] = !_checked[List.focused];
            List.DrawView();
            ClearEvent(ref @event);
            return;
        }
        if (@event.What == Events.evCommand && @event.message.command is CheckAll or CheckNone)
        {
            Array.Fill(_checked, @event.message.command == CheckAll);
            List.DrawView();
            ClearEvent(ref @event);
            return;
        }
        base.HandleEvent(ref @event);
    }
}
