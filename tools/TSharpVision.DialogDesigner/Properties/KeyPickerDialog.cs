using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.DialogDesigner.Metadata;

namespace TSharpVision.DialogDesigner.Properties;

/// <summary>
/// The key picker of the Key field of menu items and status items: the keys the resource
/// compiler accepts (<see cref="KeyCatalog"/>), grouped by family. The left list chooses
/// the family, the right list the key, shown as its readable name and the name written in
/// the <c>.trc</c> file. Select returns the <c>.trc</c> name ("" for no shortcut);
/// Press key... captures a key press instead (<see cref="KeyCaptureDialog"/>).
/// </summary>
internal sealed class KeyPickerDialog : TDialog
{
    public const ushort CmSelect = 570, CmCapture = 571;

    private const int Width = 72;
    private const int Height = 20;
    private const int KeysLeft = 26, KeysRight = 54;

    private readonly TProgram _app;
    private readonly TListBox _families;
    private readonly TListBox _keys;
    private readonly InfoLine _info;
    private readonly bool _constructed;
    private int _lastFamily = -1;
    private int _lastKey = -1;

    /// <summary>The keys listed on the right, in list order (one "no shortcut" row for that family).</summary>
    internal List<KeyEntry> Rows { get; } = new();

    /// <summary>After Select or a confirmed capture: the chosen <c>.trc</c> name, "" for no shortcut.</summary>
    public string Selected { get; private set; }

    /// <summary>The capture used by Press key...; tests replace it to drive the capture dialog.</summary>
    internal Func<TProgram, string> CaptureHandler { get; set; } = KeyCaptureDialog.Capture;

    public KeyPickerDialog(TProgram app, string current) : base(new TRect(0, 0, Width, Height), "Select Key")
    {
        _app = app;
        options |= Views.ofCentered;

        Insert(new InfoLine(new TRect(3, 1, Width - 3, 2), "Keys the resource compiler accepts for key=\"...\"."));

        var families = new TStringCollection();
        foreach (var f in KeyCatalog.Families) families.Insert(KeyCatalog.FamilyName(f));
        _families = new TListBox(new TRect(3, 4, KeysLeft - 2, 4 + KeyCatalog.Families.Count), 1, null);
        _families.NewList(families);
        Insert(_families);
        Insert(new TLabel(new TRect(3, 3, KeysLeft - 2, 4), "~G~roup", _families));

        var vsb = new TScrollBar(new TRect(KeysRight, 4, KeysRight + 1, 16));
        Insert(vsb);
        _keys = new TListBox(new TRect(KeysLeft, 4, KeysRight, 16), 1, vsb);
        Insert(_keys);
        // The label and the heading line up with the two columns of the rows (list text starts at column 1).
        Insert(new TLabel(new TRect(KeysLeft, 3, KeysLeft + 16, 4), "~K~ey", _keys));
        Insert(new InfoLine(new TRect(KeysLeft + 16, 3, KeysRight, 4), ".trc name"));

        int bx = KeysRight + 2, by = 4;
        void Button(string title, ushort cmd, byte flags = ButtonConstants.bfNormal)
        {
            Insert(new TButton(new TRect(bx, by, Width - 2, by + 2), title, cmd, flags));
            by += 2;
        }
        Button("~S~elect", CmSelect, ButtonConstants.bfDefault);
        Button("~P~ress key...", CmCapture);
        Button("Cancel", Views.cmCancel);

        _info = new InfoLine(new TRect(3, 16, Width - 3, Height - 1));   // three rows: notes wrap
        Insert(_info);

        var entry = KeyCatalog.Find(current);
        ShowFamily(entry?.Family ?? KeyFamily.None, entry);
        _constructed = true;
        _keys.Select();
        UpdateInfo();
    }

    /// <summary>The family listed on the right.</summary>
    internal KeyFamily Family => KeyCatalog.Families[Math.Clamp(_families.focused, 0, KeyCatalog.Families.Count - 1)];

    /// <summary>The key focused on the right; null on the "no shortcut" row.</summary>
    internal KeyEntry FocusedKey => Rows.Count == 0 ? null : Rows[Math.Clamp(_keys.focused, 0, Rows.Count - 1)];

    /// <summary>The text of a key row: readable name and <c>.trc</c> name.</summary>
    internal static string Format(KeyEntry e) => e == null ? "(no shortcut)" : $"{e.Display,-15}{e.Name}";

    /// <summary>Lists the keys of <paramref name="family"/> and focuses <paramref name="focus"/> (or the first).</summary>
    internal void ShowFamily(KeyFamily family, KeyEntry focus = null)
    {
        int index = Math.Max(0, IndexOf(family));
        if (_families.focused != index) _families.FocusItem(index);
        _lastFamily = index;
        Rows.Clear();
        if (family == KeyFamily.None) Rows.Add(null);
        else Rows.AddRange(KeyCatalog.InFamily(family));
        var items = new TStringCollection();
        foreach (var r in Rows) items.Insert(Format(r));
        _keys.NewList(items);
        int at = focus == null ? 0 : Math.Max(0, Rows.IndexOf(focus));
        _keys.FocusItem(at);
        _keys.DrawView();
        _families.DrawView();
        _lastKey = -1;
        UpdateInfo();
    }

    /// <summary>Shows the family of <paramref name="name"/> and focuses that key (tests and keyboard users).</summary>
    internal void Focus(string name)
    {
        var entry = KeyCatalog.Find(name);
        ShowFamily(entry?.Family ?? KeyFamily.None, entry);
    }

    private static int IndexOf(KeyFamily family)
    {
        for (int i = 0; i < KeyCatalog.Families.Count; i++)
            if (KeyCatalog.Families[i] == family) return i;
        return -1;
    }

    private void UpdateInfo()
    {
        if (_info == null) return;
        var key = FocusedKey;
        string text = key == null
            ? "No shortcut: the key attribute is left out of the item."
            : $"{key.Display}: written as key=\"{key.Name}\".";
        string note = KeyCatalog.UsageNote(key);
        _info.Text = note == null ? text : text + "\n" + note;
        _lastKey = _keys.focused;
    }

    public override void HandleEvent(ref TEvent ev)
    {
        base.HandleEvent(ref ev);
        // Inserting the views broadcasts to this dialog before the lists are filled.
        if (!_constructed) return;
        if (_families.focused != _lastFamily) ShowFamily(Family);
        if (_keys.focused != _lastKey) UpdateInfo();

        bool chosen = ev.What == Events.evBroadcast && ev.message.command == Views.cmListItemSelected;
        if (chosen && ReferenceEquals(ev.message.infoPtr, _families))
        {
            ClearEvent(ref ev);
            _keys.Select();
            return;
        }
        if (chosen && ReferenceEquals(ev.message.infoPtr, _keys))
        {
            ClearEvent(ref ev);
            Execute(CmSelect);
            return;
        }
        if (ev.What == Events.evCommand && ev.message.command is CmSelect or CmCapture)
        {
            ushort command = ev.message.command;
            ClearEvent(ref ev);
            Execute(command);
        }
    }

    /// <summary>Carries out a button's command.</summary>
    internal void Execute(ushort command)
    {
        switch (command)
        {
            case CmSelect:
                Selected = FocusedKey?.Name ?? string.Empty;
                EndModal(Views.cmOK);
                break;
            case CmCapture:
                string captured = CaptureHandler?.Invoke(_app);
                if (captured == null)
                {
                    _keys.Select();
                    break;
                }
                Focus(captured);
                Selected = captured;
                EndModal(Views.cmOK);
                break;
        }
    }

    /// <summary>Opens the picker: the chosen <c>.trc</c> key name ("" for none), or null when cancelled.</summary>
    public static string Pick(TProgram app, string current)
    {
        var dlg = new KeyPickerDialog(app, current);
        if (app.ValidView(dlg) == null) return null;
        ushort code = app.DeskTop.ExecView(dlg);
        string selected = dlg.Selected;
        dlg.ShutDown();
        return code == Views.cmOK ? selected : null;
    }
}

/// <summary>
/// Captures one key press for a shortcut. While it waits, the next key press is taken
/// before anything else sees it: the application's status line (whose accelerators turn
/// keys into designer commands), this dialog's own Esc and Enter handling and the buttons.
/// Esc can therefore be captured; the Cancel button (mouse) stops waiting without a key.
/// After a press the dialog shows the key, its <c>.trc</c> name or why it cannot be stored,
/// and works like any dialog again: Use (Enter) confirms a valid key, Retry waits again,
/// Cancel (Esc) closes without a key.
/// </summary>
internal sealed class KeyCaptureDialog : TDialog
{
    public const ushort CmRetry = 572;

    private const int Width = 68;
    private const int Height = 13;

    private readonly TProgram _app;
    private readonly InfoLine _prompt;
    private readonly InfoLine _pressed;
    private readonly InfoLine _result;
    private readonly TButton _use;

    /// <summary>True while the dialog waits for a key press.</summary>
    internal bool Waiting { get; private set; } = true;

    /// <summary>The last press, interpreted (null before the first press or after Retry).</summary>
    internal KeyCapture Captured { get; private set; }

    public KeyCaptureDialog(TProgram app) : base(new TRect(0, 0, Width, Height), "Press Shortcut")
    {
        _app = app;
        options |= Views.ofCentered;
        _prompt = new InfoLine(new TRect(3, 2, Width - 3, 4));
        Insert(_prompt);
        Insert(new InfoLine(new TRect(3, 5, 14, 6), "Pressed:"));
        _pressed = new InfoLine(new TRect(14, 5, Width - 3, 6));
        Insert(_pressed);
        _result = new InfoLine(new TRect(3, 6, Width - 3, 9));   // name or the reason; may wrap
        Insert(_result);

        int by = Height - 3;
        _use = new TButton(new TRect(3, by, 15, by + 2), "~U~se", Views.cmOK, ButtonConstants.bfDefault);
        Insert(_use);
        Insert(new TButton(new TRect(17, by, 29, by + 2), "~R~etry", CmRetry, ButtonConstants.bfNormal));
        Insert(new TButton(new TRect(31, by, 43, by + 2), "Cancel", Views.cmCancel, ButtonConstants.bfNormal));
        Wait();
    }

    /// <summary>Starts waiting for a key press (also Retry).</summary>
    internal void Wait()
    {
        Waiting = true;
        Captured = null;
        _prompt.Text = "Press the shortcut now. Every key is captured, Esc included;\nclick Cancel to stop without a key.";
        _pressed.Text = "(waiting)";
        _result.Text = string.Empty;
    }

    private void Take(in KeyDownEvent key)
    {
        var capture = KeyCatalog.Interpret(key);
        if (capture == null) return;   // a modifier alone: keep waiting
        Waiting = false;
        Captured = capture;
        _pressed.Text = capture.Pressed;
        if (capture.IsValid)
        {
            string text = $"Stored as key=\"{capture.Entry.Name}\". Enter uses it, Alt+R tries another key.";
            _result.Text = capture.Note == null ? text : text + "\n" + capture.Note;
        }
        else
        {
            _result.Text = capture.Problem + "\nAlt+R tries another key, Esc cancels.";
        }
        _prompt.Text = capture.IsValid ? "Captured. Keys work normally again." : "This key cannot be used.";
        _use.Select();
    }

    /// <summary>
    /// While waiting, reads the next event with the application's status line out of the
    /// way and keeps a key press for itself, so neither the status line, this dialog nor
    /// its buttons act on it. Mouse events and posted work are handled as usual.
    /// </summary>
    public override void GetEvent(ref TEvent ev)
    {
        if (!Waiting)
        {
            base.GetEvent(ref ev);
            return;
        }
        var status = _app?.StatusLine;
        if (status != null) _app.StatusLine = null;
        try
        {
            base.GetEvent(ref ev);
        }
        finally
        {
            if (status != null && _app.StatusLine == null) _app.StatusLine = status;
        }
        if (Waiting && ev.What == Events.evKeyDown)
        {
            Take(ev.keyDown);
            ev.What = Events.evNothing;
        }
    }

    public override void HandleEvent(ref TEvent ev)
    {
        base.HandleEvent(ref ev);
        if (ev.What == Events.evCommand && ev.message.command == CmRetry)
        {
            ClearEvent(ref ev);
            Wait();
        }
    }

    public override bool Valid(ushort command)
    {
        if (command != Views.cmOK) return base.Valid(command);
        if (Captured?.IsValid == true) return base.Valid(command);
        _result.Text = Captured == null
            ? "Press a key first."
            : Captured.Problem + "\nAlt+R tries another key, Esc cancels.";
        return false;
    }

    /// <summary>Opens the capture: the <c>.trc</c> name of the confirmed key, or null when cancelled.</summary>
    public static string Capture(TProgram app)
    {
        var dlg = new KeyCaptureDialog(app);
        if (app.ValidView(dlg) == null) return null;
        ushort code = app.DeskTop.ExecView(dlg);
        string name = code == Views.cmOK ? dlg.Captured?.Entry?.Name : null;
        dlg.ShutDown();
        return name;
    }
}
