using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.Import;
using TSharpVision.Tvf;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.FontDesigner.Dialogs;

/// <param name="Label">The label, with its hotkey.</param>
/// <param name="Value">The initial text.</param>
/// <param name="Capacity">The longest text.</param>
internal readonly record struct FormField(string Label, string Value, int Capacity = 64);

/// <summary>
/// A few labeled fields, optionally a choice, and a check that keeps the dialog open with what was typed until it
/// passes.
/// </summary>
internal sealed class FormDialog : TDialog
{
    private const int LabelWidth = 21;

    private readonly Action<FormDialog> _accept;
    private readonly TRadioButtons? _choice;

    private FormDialog(string title, ushort help, FormField[] fields, string note, string[] choices, Action<FormDialog> accept)
        : base(BoundsFor(fields.Length, note, choices.Length, out int noteRows), title)
    {
        options |= Tv.ofCentered;
        helpCtx = help;
        _accept = accept;
        int right = size.x - 3, y = 2;
        Fields = new TInputLine[fields.Length];
        for (int i = 0; i < fields.Length; i++)
        {
            var input = new TInputLine(new TRect(LabelWidth + 3, y, right, y + 1), fields[i].Capacity + 1);
            input.SetData(fields[i].Value);
            Fields[i] = input;
            Insert(input);
            Insert(new TLabel(new TRect(2, y, LabelWidth + 3, y + 1), fields[i].Label, input));
            y += 2;
        }
        if (choices.Length > 0)
        {
            TSItem? items = null;
            for (int i = choices.Length - 1; i >= 0; i--) items = new TSItem(choices[i], items);
            _choice = new TRadioButtons(new TRect(3, y, right, y + choices.Length), items!);
            Insert(_choice);
            y += choices.Length + 1;
        }
        if (noteRows > 0) Insert(new TStaticText(new TRect(3, y, right, y + noteRows), note));
        int buttons = size.y - 3;
        Insert(new TButton(new TRect(right - 29, buttons, right - 15, buttons + 2), "~O~K", Tv.cmOK, ButtonConstants.bfDefault));
        Insert(new TButton(new TRect(right - 14, buttons, right, buttons + 2), "~C~ancel", Tv.cmCancel, ButtonConstants.bfNormal));
        if (Fields.Length > 0) Fields[0].Select();
    }

    public TInputLine[] Fields { get; }

    public int Choice => (int)(_choice?.value ?? 0);

    public string Value(int field) => Fields[field].Data;

    /// <summary>A field as a whole number.</summary>
    /// <exception cref="FontEditException">It is none.</exception>
    public int Number(int field, string name) =>
        int.TryParse(Value(field), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int value)
            ? value
            : throw new FontEditException($"{name} must be a whole number.");

    /// <summary>Runs the dialog until <paramref name="accept"/> passes or it is canceled.</summary>
    public static bool Ask(TGroup host, string title, ushort help, FormField[] fields, string note, Action<FormDialog> accept,
        params string[] choices)
    {
        var dialog = new FormDialog(title, help, fields, note, choices, accept);
        try { return host.ExecView(dialog) == Tv.cmOK; }
        finally { dialog.ShutDown(); }
    }

    public override bool Valid(ushort command)
    {
        if (command != Tv.cmOK) return base.Valid(command);
        if (!base.Valid(command)) return false;
        try
        {
            _accept(this);
            return true;
        }
        catch (Exception ex) when (ex is FontEditException or FontImportException or TvfException)
        {
            if (owner != null) MsgBox.MessageBox(owner, ex.Message, (ushort)(MsgBox.mfError | MsgBox.mfOKButton));
            return false;
        }
    }

    private static TRect BoundsFor(int fields, string note, int choices, out int noteRows)
    {
        const int width = 70;
        noteRows = note.Length == 0 ? 0 : Math.Min(7, note.Split('\n').Sum(line => line.Length / (width - 12) + 1));
        return new TRect(0, 0, width, 2 + fields * 2 + (choices > 0 ? choices + 1 : 0) + noteRows + 4);
    }
}
