using TSharpVision;
using TSharpVision.Constants;

namespace TSharpVision.DialogDesigner.Properties;

/// <summary>
/// A modal dialog showing a <see cref="PropertySheet"/>: one labeled input line per text
/// field, one check box per flag, a small editor per list. OK applies the values only
/// when all are valid; otherwise the problems are shown and the dialog stays open.
/// </summary>
internal sealed class PropertyDialog : TDialog
{
    public const ushort CmAdvanced = 590;

    private const int Width = 66;
    private readonly PropertySheet _sheet;
    private TProgram _app;
    private readonly List<TView> _editors = new();
    private TCheckBoxes _flags;
    private readonly List<int> _flagFields = new();
    private readonly Dictionary<string, Action> _pickers = new(StringComparer.Ordinal);

    /// <summary>The dialog being shown by <see cref="Run"/> (tests drive pickers through it).</summary>
    internal static PropertyDialog Current { get; private set; }

    /// <summary>Opens the picker of the field labelled <paramref name="label"/>, as its button would.</summary>
    internal void OpenPicker(string label) => _pickers[label]();

    /// <summary>The editor view of a field (input line, value box, check boxes …).</summary>
    internal TView EditorOf(string label)
    {
        int i = _sheet.Fields.FindIndex(f => f.Label.Replace("~", string.Empty) == label);
        return i < 0 ? null : _editors[i];
    }

    private PropertyDialog(TRect bounds, PropertySheet sheet) : base(bounds, sheet.Title)
    {
        _sheet = sheet;
        options |= Views.ofCentered;
    }

    /// <summary>Builds the dialog for <paramref name="sheet"/> sized for its fields.</summary>
    public static PropertyDialog Build(PropertySheet sheet, TRect desktop)
    {
        int labelWidth = Math.Min(24, sheet.Fields.Max(f => f.Label.Replace("~", string.Empty).Length) + 1);
        int rows = 0;
        foreach (var f in sheet.Fields)
            rows += f switch { LinesField l => l.Height + 1, FlagField => 0, ChoiceField c => c.Options.Count, _ => 1 };
        int flagCount = sheet.Fields.Count(f => f is FlagField);
        rows += flagCount;
        int height = Math.Min(desktop.b.y - desktop.a.y, rows + 6);

        var dlg = new PropertyDialog(new TRect(0, 0, Width, height), sheet);
        int x = 2 + labelWidth + 1, right = Width - 3, y = 2;
        var values = sheet.ReadValues();

        for (int i = 0; i < sheet.Fields.Count; i++)
        {
            var field = sheet.Fields[i];
            switch (field)
            {
                case TextField { Picker: { } picker } t:
                {
                    // The field and its picker button (" ↓ ") together are as wide as an input line.
                    int w = right - x - 3;
                    TView editor;
                    Func<string> read;
                    Action<string> write;
                    if (picker.ReadOnly)
                    {
                        var box = new ValueBox(new TRect(x, y, x + w, y + 1), picker.Display) { Value = (string)values[i] };
                        editor = box;
                        read = () => box.Value;
                        write = v => box.Value = v;
                    }
                    else
                    {
                        var input = new TInputLine(new TRect(x, y, x + w, y + 1), Math.Max(t.MaxLength, 255));
                        input.SetData((string)values[i]);
                        editor = input;
                        read = () => input.Data ?? string.Empty;
                        write = v =>
                        {
                            input.SetData(v);
                            input.DrawView();
                        };
                    }
                    var button = new PickerButton(new TRect(x + w, y, x + w + 3, y + 1), editor);
                    void Open()
                    {
                        string chosen = picker.Pick?.Invoke(dlg._app, read());
                        if (chosen != null) write(chosen);
                        editor.Select();
                    }
                    button.Activate = Open;
                    if (editor is ValueBox vb) vb.Activate = Open;
                    dlg.Insert(editor);
                    dlg.Insert(button);
                    dlg.Insert(new TLabel(new TRect(2, y, x - 1, y + 1), field.Label, editor));
                    dlg._editors.Add(editor);
                    dlg._pickers[field.Label.Replace("~", string.Empty)] = Open;
                    y++;
                    break;
                }
                case TextField t:
                {
                    // Every input line has the same width, so the fields line up.
                    int w = right - x;
                    var input = new TInputLine(new TRect(x, y, x + w, y + 1), Math.Max(t.MaxLength, 255));
                    input.SetData((string)values[i]);
                    dlg.Insert(input);
                    dlg.Insert(new TLabel(new TRect(2, y, x - 1, y + 1), field.Label, input));
                    dlg._editors.Add(input);
                    y++;
                    break;
                }
                case ChoiceField c:
                {
                    TSItem items = null;
                    for (int k = c.Options.Count - 1; k >= 0; k--) items = new TSItem(c.Options[k], items);
                    var radio = new TRadioButtons(new TRect(x, y, right, y + c.Options.Count), items)
                    {
                        value = (uint)(int)values[i],
                    };
                    dlg.Insert(radio);
                    dlg.Insert(new TLabel(new TRect(2, y, x - 1, y + 1), field.Label, radio));
                    dlg._editors.Add(radio);
                    y += c.Options.Count;
                    break;
                }
                case LinesField l:
                {
                    var vsb = new TScrollBar(new TRect(right - 1, y + 1, right, y + 1 + l.Height));
                    var memo = new TMemo(new TRect(x, y + 1, right - 1, y + 1 + l.Height), null, vsb, null, 8192);
                    string text = string.Join("\r", (List<string>)values[i]);
                    if (text.Length > 0)
                    {
                        var data = new TMemoData(8192) { length = (uint)text.Length };
                        text.CopyTo(0, data.buffer, 0, text.Length);
                        memo.SetData(data);
                    }
                    dlg.Insert(vsb);
                    dlg.Insert(memo);
                    dlg.Insert(new TLabel(new TRect(2, y, x - 1, y + 1), field.Label, memo));
                    dlg.Insert(new TStaticText(new TRect(x, y, right, y + 1), "(one per line)"));
                    dlg._editors.Add(memo);
                    y += l.Height + 1;
                    break;
                }
                case FlagField:
                    dlg._editors.Add(null);
                    dlg._flagFields.Add(i);
                    break;
            }
        }

        if (dlg._flagFields.Count > 0)
        {
            TSItem items = null;
            for (int k = dlg._flagFields.Count - 1; k >= 0; k--)
                items = new TSItem(sheet.Fields[dlg._flagFields[k]].Label, items);
            dlg._flags = new TCheckBoxes(new TRect(x, y, right, y + dlg._flagFields.Count), items);
            uint value = 0;
            for (int k = 0; k < dlg._flagFields.Count; k++)
                if ((bool)values[dlg._flagFields[k]]) value |= 1u << k;
            dlg._flags.value = value;
            dlg.Insert(dlg._flags);
            y += dlg._flagFields.Count;
        }

        int by = height - 3;
        int bx = 2;
        dlg.Insert(new TButton(new TRect(bx, by, bx + 10, by + 2), "O~K~", Views.cmOK, ButtonConstants.bfDefault));
        bx += 12;
        dlg.Insert(new TButton(new TRect(bx, by, bx + 12, by + 2), "Cancel", Views.cmCancel, ButtonConstants.bfNormal));
        bx += 14;
        if (sheet.Advanced != null)
            dlg.Insert(new TButton(new TRect(bx, by, bx + 18, by + 2), "~V~iew fields...", CmAdvanced, ButtonConstants.bfNormal));

        dlg.SelectNext(false);
        return dlg;
    }

    /// <summary>The values currently entered, in field order.</summary>
    public List<object> CollectValues()
    {
        var values = new List<object>();
        for (int i = 0; i < _sheet.Fields.Count; i++)
        {
            switch (_sheet.Fields[i])
            {
                case TextField:
                    values.Add(_editors[i] switch
                    {
                        ValueBox box => box.Value,
                        TInputLine input => input.Data ?? string.Empty,
                        _ => string.Empty,
                    });
                    break;
                case ChoiceField:
                    values.Add((int)((TRadioButtons)_editors[i]).value);
                    break;
                case LinesField:
                {
                    var memo = (TMemo)_editors[i];
                    var data = new TMemoData(8192);
                    memo.GetData(data);
                    string text = new string(data.buffer, 0, (int)data.length);
                    values.Add(text.Replace("\r\n", "\r").Replace('\n', '\r')
                                   .Split('\r').Select(s => s.TrimEnd()).Where(s => s.Length > 0).ToList());
                    break;
                }
                case FlagField:
                {
                    int k = _flagFields.IndexOf(i);
                    values.Add((_flags.value & (1u << k)) != 0);
                    break;
                }
            }
        }
        return values;
    }

    public override bool Valid(ushort command)
    {
        if (command != Views.cmOK) return base.Valid(command);
        var errors = _sheet.TryApply(CollectValues());
        if (errors.Count == 0) return base.Valid(command);
        MsgBox.MessageBox(owner, string.Join("\n", errors.Take(4)), MsgBox.mfError | MsgBox.mfOKButton);
        return false;
    }

    public override void HandleEvent(ref TEvent ev)
    {
        base.HandleEvent(ref ev);
        if (ev.What == Events.evCommand && ev.message.command == CmAdvanced && _sheet.Advanced != null)
        {
            ClearEvent(ref ev);
            Run(_app, _sheet.Advanced);
        }
    }

    /// <summary>Shows the sheet modally on the desktop; true when OK applied valid values.</summary>
    public static bool Run(TProgram app, PropertySheet sheet)
    {
        var host = app?.DeskTop;
        if (host == null) return false;
        var dlg = Build(sheet, host.GetExtent());
        dlg._app = app;
        if (app.ValidView(dlg) == null) return false;
        var outer = Current;
        Current = dlg;
        try
        {
            return host.ExecView(dlg) == Views.cmOK;
        }
        finally
        {
            Current = outer;
        }
    }
}
