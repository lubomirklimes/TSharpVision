using System.Globalization;
using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.ThemeDesigner.Editing;
using TSharpVision.ThemeDesigner.HelpSystem;
using TSharpVision.ThemeDesigner.Views;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.ThemeDesigner.Dialogs;

/// <summary>Where the editor goes after OK.</summary>
internal enum PickerStep
{
    Stay,
    Previous,
    Next,

    /// <summary>To <see cref="ColourDialog.GoTo"/>: the other colour of a pair.</summary>
    Pair,
}

/// <summary>The fields of the picker, in their Tab order.</summary>
internal enum PickerField
{
    Hex,
    Red,
    Green,
    Blue,
    Alpha,
    Hue,
    Saturation,
    Brightness,
}

/// <summary>
/// The colour picker of tokens and cell colours. It holds a <see cref="ColourCandidate"/> and changes nothing: the
/// editor sets the candidate after OK, as one step. A field that is not a value keeps its text, is named and blocks
/// OK; nothing is clamped or stripped, and no other field's edit overwrites it.
/// </summary>
internal sealed class ColourDialog : CentredDialog
{
    public const int DialogWidth = 76;
    public const int DialogHeight = 22;

    private const int LeftEnd = 49, Right = 50, RightEnd = DialogWidth - 2;
    private const int PairsTop = 15;
    private const int FieldCount = 8;
    // Room for what is pasted: a field that cut "1000" to "100" or a long HEX to a short one would make it valid.
    private const int FieldCapacity = 64;

    private static readonly (string Label, string Name, int Maximum, string About)[] s_fields =
    [
        ("~H~ex", "Hex", 0, "Type or paste a color (Ctrl+C copies, Ctrl+V pastes)."),
        ("~R~ed", "Red", 255, "Red, 0 to 255."),
        ("~G~reen", "Green", 255, "Green, 0 to 255."),
        ("~B~lue", "Blue", 255, "Blue, 0 to 255."),
        ("~A~lpha", "Alpha", 255, "Alpha: 0 is transparent, 255 is opaque."),
        ("H~u~e", "Hue", 360, "Hue, 0 to 360 degrees. No effect while Sat is 0."),
        ("~S~at", "Sat", 100, "Saturation, 0 to 100 percent."),
        ("~V~al", "Val", 100, "Brightness, 0 to 100 percent."),
    ];

    private readonly EditSession _session;
    private readonly ThemeProperty _row;
    private readonly ReportingInput?[] _inputs = new ReportingInput?[FieldCount];
    private readonly ChannelBar?[] _bars = new ChannelBar?[FieldCount];
    private readonly string?[] _errors = new string?[FieldCount];
    private readonly string? _now, _parent, _backdrop;
    private readonly IReadOnlyList<StyledThemeContrast> _before;
    private readonly int[] _shown; // the pairs of this colour, the worst first, and steady while editing
    private readonly ColourPreview _preview;
    private readonly PairSample _sampleBefore, _sampleAfter;
    private readonly TParamText _message, _outcome;

    private ColourTrial _trial;
    private TColorRGB _rgb;
    private byte _alpha = 255;
    private double _hue, _saturation, _brightness; // exact: the fields show them rounded
    private string _about = "";

    /// <param name="session">The session, which measures candidates and is never changed from here.</param>
    /// <param name="row">A colour.</param>
    /// <param name="hasPrevious">The list has a colour above.</param>
    /// <param name="hasNext">The list has a colour below.</param>
    /// <param name="height">The rows there are.</param>
    public ColourDialog(EditSession session, ThemeProperty row, bool hasPrevious, bool hasNext, int height)
        : base(new TRect(0, 0, DialogWidth, Math.Clamp(height, PairsTop + 5, DialogHeight)), $"Color - {row.Label.Trim()}")
    {
        _session = session;
        _row = row;
        helpCtx = HelpTopics.ColorPicker;
        StyledThemeDocument document = session.Document;
        _now = document.GetColor(row.Key);
        _parent = document.GetInheritedColor(row.Key);
        _backdrop = session.Backdrop(row.Key);
        _before = document.GetContrast() ?? [];
        _shown = [.. Enumerable.Range(0, _before.Count)
            .Where(i => _before[i].ForegroundKey == row.Key || _before[i].BackgroundKey == row.Key)
            .OrderBy(i => _before[i].IsAdvisory)
            .ThenBy(i => _before[i].Ratio / _before[i].Minimum)];

        Candidate = new ColourCandidate(_now);
        _trial = new ColourTrial(_now != null, document.IsOverridden(row.Key), _before);
        if (Colours.TryParse(_now, out TColorRGB rgb, out byte alpha))
        {
            (_rgb, _alpha) = (rgb, alpha);
            (_hue, _saturation, _brightness) = Colours.ToHsv(rgb);
        }

        Caption(2, 1, RightEnd, row.IsCell ? $"{row.Key}, index {ThemeProperties.CellIndex(row.Key)}" : row.Key);
        Caption(2, 2, RightEnd, row.IsCell
            ? $"{session.DescribeSource(row)}. Every cell pair with this index changes."
            : $"{session.DescribeSource(row)}.");

        for (int i = 0; i < FieldCount; i++)
        {
            var field = (PickerField)i;
            int y = 3 + i;
            if (field == PickerField.Alpha && row.IsCell)
            {
                Caption(3, y, LeftEnd, "Alpha  none: a cell color is opaque");
                continue;
            }
            (string label, _, int maximum, string about) = s_fields[i];
            var input = new ReportingInput(new TRect(9, y, field == PickerField.Hex ? 21 : 15, y + 1), FieldCapacity,
                text => Typed(field, text)) { Entered = () => Describe(about) };
            _inputs[i] = input;
            Insert(new TLabel(new TRect(2, y, 9, y + 1), label, input));
            Insert(input);
            if (field == PickerField.Hex)
            {
                Caption(22, y, LeftEnd, row.Hint);
                continue;
            }
            string keys = $"{s_fields[i].Name} bar: arrows 1, PgUp/PgDn 16, Home/End.";
            var bar = new ChannelBar(new TRect(16, y, LeftEnd, y + 1), maximum, value => BarColour(field, value),
                value => Barred(field, value)) { Entered = () => Describe(keys) };
            _bars[i] = bar;
            Insert(bar);
        }

        Caption(Right, 3, RightEnd, "New");
        _preview = new ColourPreview(new TRect(Right, 4, RightEnd, 7));
        Insert(_preview);
        // A row apart, as in the editor, or equal colours would read as one block.
        Reference(8, "Now", _now);
        Reference(10, "Parent", _parent);
        _message = new TParamText(new TRect(2, 11, LeftEnd, 13), "", 0);
        Insert(_message);
        _sampleBefore = new PairSample(new TRect(Right, 11, RightEnd, 12));
        _sampleAfter = new PairSample(new TRect(Right, 12, RightEnd, 13));
        Insert(_sampleBefore);
        Insert(_sampleAfter);
        _outcome = new TParamText(new TRect(2, 13, RightEnd, 14), "", 0);
        Insert(_outcome);

        int buttons = size.y - 3;
        var pairBar = new TScrollBar(new TRect(RightEnd - 1, PairsTop, RightEnd, buttons));
        Insert(pairBar);
        PairList = new RowList(new TRect(2, PairsTop, RightEnd - 1, buttons), pairBar, PairText, _ => ShowPair(), FollowPair)
        {
            Entered = DescribePair,
            helpCtx = HelpTopics.Contrast,
        };
        Insert(new TLabel(new TRect(1, PairsTop - 1, RightEnd, PairsTop), "Contras~t~ (Enter: OK, then edit the other color)", PairList));
        Insert(PairList);

        Button(2, 11, "~O~K", Tv.cmOK, "OK sets the color, as one undo step.", ButtonConstants.bfDefault);
        Button(11, 23, "~C~ancel", Tv.cmCancel, "Cancel changes nothing.");
        Button(23, 43, "R~e~set to parent", Cmd.PickerReset, "Reset to parent. It happens on OK.");
        if (hasPrevious) Button(43, 59, "OK, ~p~revious", Cmd.PickerPrevious, "OK, then the color above in the list.");
        if (hasNext) Button(59, RightEnd, "OK, ~n~ext", Cmd.PickerNext, "OK, then the color below in the list.");

        // What was typed in the editor and is not a colour yet comes along, as typed.
        string entered = session.Text(row);
        Hex.SetData(entered);
        Derive(PickerField.Hex);
        if (entered != (_now ?? "") || _now == null) Typed(PickerField.Hex, entered);
        PairList.Show(Math.Max(1, _shown.Length), 0);
        Refresh();
        Hex.Select();
    }

    public ReportingInput Hex => _inputs[(int)PickerField.Hex]!;

    public RowList PairList { get; }

    public PairSample SampleAfter => _sampleAfter;

    /// <summary>What OK would set.</summary>
    public ColourCandidate Candidate { get; private set; }

    public PickerStep Step { get; private set; }

    /// <summary>The colour to edit next, for <see cref="PickerStep.Pair"/>.</summary>
    public string? GoTo { get; private set; }

    /// <summary>The first field that is not a value, as the message says it; null when OK would be accepted.</summary>
    public string? Error => _errors.FirstOrDefault(error => error != null);

    public ReportingInput? Input(PickerField field) => _inputs[(int)field];

    public ChannelBar? Bar(PickerField field) => _bars[(int)field];

    public override void HandleEvent(ref TEvent @event)
    {
        if (@event.What == Events.evCommand)
        {
            switch (@event.message.command)
            {
                case Cmd.PickerReset:
                case Cmd.Reset: // F4, as in the editor
                    ClearEvent(ref @event);
                    ResetToParent();
                    return;
                case Cmd.PickerPrevious:
                case Cmd.PickerNext:
                    Finish(@event.message.command == Cmd.PickerNext ? PickerStep.Next : PickerStep.Previous);
                    ClearEvent(ref @event);
                    return;
                case Tv.cmOK:
                    Step = PickerStep.Stay;
                    break;
            }
        }
        base.HandleEvent(ref @event);
    }

    public override bool Valid(ushort command)
    {
        if (command != Tv.cmOK) return base.Valid(command);
        int wrong = Array.FindIndex(_errors, error => error != null);
        if (wrong < 0) return true;
        // No message box over the picker: the line says what is wrong, and the field is there to fix.
        Step = PickerStep.Stay;
        GoTo = null;
        _inputs[wrong]!.Focus();
        _message.SetText(_errors[wrong]!);
        return false;
    }

    private void Finish(PickerStep step, string? goTo = null)
    {
        Step = step;
        GoTo = goTo;
        EndModal(Tv.cmOK);
    }

    private void FollowPair(int index)
    {
        if (index >= _shown.Length) return;
        StyledThemeContrast pair = _before[_shown[index]];
        Finish(PickerStep.Pair, pair.ForegroundKey == _row.Key ? pair.BackgroundKey : pair.ForegroundKey);
    }

    private void ResetToParent()
    {
        Array.Clear(_errors);
        Candidate = new ColourCandidate(_parent, Inherit: true);
        _trial = _session.Try(_row, Candidate);
        if (Colours.TryParse(_parent, out TColorRGB rgb, out byte alpha)) Adopt(rgb, alpha);
        Hex.SetData(_parent ?? "");
        Derive(PickerField.Hex);
        Refresh();
        Hex.Focus();
        Hex.SelectAll(true);
    }

    private void Typed(PickerField field, string text)
    {
        int index = (int)field;
        (_, string name, int maximum, _) = s_fields[index];
        if (field == PickerField.Hex)
        {
            var typed = new ColourCandidate(text);
            ColourTrial trial = _session.Try(_row, typed); // the document's rules, and no other
            if (!trial.IsValid || !Colours.TryParse(text, out TColorRGB rgb, out byte alpha))
            {
                _errors[index] = _row.IsCell && text.Length == 9 && Colours.TryParse(text, out _, out _)
                    ? "Hex: a cell color has no alpha. Use #RRGGBB."
                    : $"Hex: not a color. It is {_row.Hint}.";
                Refresh();
                return;
            }
            _errors[index] = null;
            Candidate = typed;
            _trial = trial;
            Adopt(rgb, alpha);
            Derive(field);
        }
        else if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value) && value <= maximum)
        {
            _errors[index] = null;
            Set(field, value);
        }
        else _errors[index] = $"{name}: a whole number from 0 to {maximum}.";
        Refresh();
    }

    private void Barred(PickerField field, int value)
    {
        int index = (int)field;
        _errors[index] = null; // the bar is an entry of this very field
        _inputs[index]!.SetData(value.ToString(CultureInfo.InvariantCulture));
        _inputs[index]!.DrawView();
        Set(field, value);
        Refresh();
    }

    // One channel is new, and the others stay exactly as they are.
    private void Set(PickerField field, int value)
    {
        byte channel = (byte)Math.Min(value, 255);
        switch (field)
        {
            case PickerField.Red: Adopt(new TColorRGB(channel, _rgb.G, _rgb.B), _alpha); break;
            case PickerField.Green: Adopt(new TColorRGB(_rgb.R, channel, _rgb.B), _alpha); break;
            case PickerField.Blue: Adopt(new TColorRGB(_rgb.R, _rgb.G, channel), _alpha); break;
            case PickerField.Alpha: _alpha = channel; break;
            default:
                if (field == PickerField.Hue) _hue = value;
                else if (field == PickerField.Saturation) _saturation = value;
                else _brightness = value;
                _rgb = Colours.FromHsv(_hue, _saturation, _brightness);
                break;
        }
        Candidate = new ColourCandidate(Colours.Format(_rgb, _alpha));
        _trial = _session.Try(_row, Candidate);
        Derive(field);
    }

    private void Adopt(TColorRGB rgb, byte alpha)
    {
        _alpha = alpha;
        if (rgb == _rgb) return;
        _rgb = rgb;
        (double hue, double saturation, double brightness) = Colours.ToHsv(rgb);
        // Gray has no hue and black no saturation: those stay where the user left them.
        if (saturation > 0) _hue = hue;
        if (brightness > 0) _saturation = saturation;
        _brightness = brightness;
    }

    // The other fields follow. One that is not a value keeps what was typed in it.
    private void Derive(PickerField from)
    {
        for (int i = 0; i < FieldCount; i++)
        {
            var field = (PickerField)i;
            if (_inputs[i] is not { } input) continue;
            _bars[i]?.Show(ValueOf(field));
            if (field == from || _errors[i] != null) continue;
            string text = field == PickerField.Hex
                ? Colours.Format(_rgb, _alpha)
                : ValueOf(field).ToString(CultureInfo.InvariantCulture);
            if (input.Data == text) continue;
            input.SetData(text);
            input.DrawView();
        }
    }

    private int ValueOf(PickerField field) => field switch
    {
        PickerField.Red => _rgb.R,
        PickerField.Green => _rgb.G,
        PickerField.Blue => _rgb.B,
        PickerField.Alpha => _alpha,
        PickerField.Hue => (int)Math.Round(_hue),
        PickerField.Saturation => (int)Math.Round(_saturation),
        PickerField.Brightness => (int)Math.Round(_brightness),
        _ => 0,
    };

    private TColorRGB BarColour(PickerField field, int value) => field switch
    {
        // The value it has is the colour itself, not its rounded percent: a click there changes nothing.
        PickerField.Hue or PickerField.Saturation or PickerField.Brightness when value == ValueOf(field) => _rgb,
        PickerField.Red => new TColorRGB((byte)value, _rgb.G, _rgb.B),
        PickerField.Green => new TColorRGB(_rgb.R, (byte)value, _rgb.B),
        PickerField.Blue => new TColorRGB(_rgb.R, _rgb.G, (byte)value),
        PickerField.Alpha => Colours.Shown(Colours.Format(_rgb, (byte)value), _backdrop)!.Value,
        PickerField.Hue => Colours.FromHsv(value, _saturation, _brightness),
        PickerField.Saturation => Colours.FromHsv(_hue, value, _brightness),
        _ => Colours.FromHsv(_hue, _saturation, value),
    };

    private void Refresh()
    {
        foreach (ChannelBar? bar in _bars) bar?.DrawView(); // each shows colours of the others
        string under = _row.Key switch
        {
            "colors.desktop" => "black",
            "colors.panel" => "desktop",
            _ => "panel",
        };
        _preview.Show(Candidate.Text, _backdrop, under);
        // A live preview keeps the last valid candidate, and has to say so.
        if (Error is { } error) _session.CandidateTried?.Invoke(null, error);
        _message.SetText(Error ?? _about);
        _outcome.SetText(Outcome());
        PairList.DrawView();
        ShowSamples();
    }

    private void Describe(string about)
    {
        _about = about;
        _message?.SetText(Error ?? about);
    }

    private string Outcome()
    {
        if (Error != null) return "OK is blocked until every field is a value.";
        bool wasOwn = _session.Document.IsOverridden(_row.Key);
        if (Candidate.Inherit)
        {
            return wasOwn ? $"On OK: own value removed, inherited {_parent ?? "color"}." : "On OK: no change, it is inherited.";
        }
        if (Colours.Same(Candidate.Text, _now))
        {
            return wasOwn ? "On OK: no change, the own value stays." : "On OK: no change, it stays inherited.";
        }
        if (!_trial.IsOwn) return "On OK: equal to the parent, so it is inherited.";
        return Colours.Same(Candidate.Text, _parent)
            ? "On OK: an own value that is equal to the parent."
            : $"On OK: own value {Colours.Format(_rgb, _alpha)}.";
    }

    private StyledThemeContrast? After(int index) =>
        _trial.Pairs is { } pairs && pairs.Count == _before.Count ? pairs[index] : null;

    private string PairText(int index)
    {
        if (_before.Count == 0) return "Contrast is unavailable until the theme's errors are fixed.";
        if (_shown.Length == 0) return "The contrast check has no pair with this color.";
        StyledThemeContrast before = _before[_shown[index]];
        StyledThemeContrast? after = After(_shown[index]);
        string ratio = $"{ContrastReport.Number(before.Ratio)}→{(after == null ? "?" : ContrastReport.Number(after.Ratio))}";
        string verdict = ContrastReport.Verdict(after ?? before);
        string row = $"{verdict,-4} {ratio,-11} needs {ContrastReport.Number(before.Minimum),-3}  "
            + $"{ContrastReport.Relation(before)}  {ContrastReport.Meaning(before)}";
        int room = PairList.size.x - 1;
        return row.Length <= room ? row : row[..(room - 1)] + "…";
    }

    private void ShowPair()
    {
        ShowSamples();
        if (PairList != null && (PairList.state & Tv.sfFocused) != 0) DescribePair();
    }

    private void DescribePair()
    {
        if (PairList == null) return;
        int index = PairList.focused;
        Describe(index >= 0 && index < _shown.Length
            ? $"Pair: {ContrastReport.Meaning(_before[_shown[index]])}."
            : "The contrast pairs of this color.");
    }

    private void ShowSamples()
    {
        if (_sampleBefore == null || PairList == null) return; // while being built
        int index = PairList.focused;
        if (index < 0 || index >= _shown.Length)
        {
            _sampleBefore.Show("", null, null);
            _sampleAfter.Show("", null, null);
            return;
        }
        StyledThemeContrast pair = _before[_shown[index]];
        Sample(_sampleBefore, "Before", _now);
        Sample(_sampleAfter, "After", Candidate.Text);

        void Sample(PairSample view, string caption, string? edited)
        {
            string? ink = pair.ForegroundKey == _row.Key ? edited : _session.Document.GetColor(pair.ForegroundKey);
            string? paper = pair.BackgroundKey == _row.Key ? edited : _session.Document.GetColor(pair.BackgroundKey);
            (TColorRGB Ink, TColorRGB Paper)? colours = Colours.Pair(ink, paper);
            // A translucent surface lies on layers that only the driver knows: its ratio is shown, not a guessed sample.
            view.Show(caption, colours?.Ink, colours?.Paper);
        }
    }

    private void Reference(int y, string name, string? colour)
    {
        Caption(Right, y, RightEnd - 6, $"{name,-6} {colour ?? "-"}");
        Insert(new Swatch(new TRect(RightEnd - 5, y, RightEnd, y + 1)) { Colour = Colours.Shown(colour, _backdrop) });
    }

    private void Caption(int x, int y, int right, string text) => Insert(new TStaticText(new TRect(x, y, right, y + 1), text));

    private void Button(int x, int right, string title, ushort command, string about, ushort flags = ButtonConstants.bfNormal) =>
        Insert(new PickerButton(new TRect(x, size.y - 3, right, size.y - 1), title, command, flags, () => Describe(about)));

    private sealed class PickerButton(TRect bounds, string title, ushort command, ushort flags, Action entered)
        : TButton(bounds, title, command, flags)
    {
        public override void SetState(ushort aState, bool enable)
        {
            base.SetState(aState, enable);
            if (enable && (aState & Tv.sfFocused) != 0) entered();
        }
    }
}
