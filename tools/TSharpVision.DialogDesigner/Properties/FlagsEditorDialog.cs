using System.Globalization;
using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.DialogDesigner.Metadata;

namespace TSharpVision.DialogDesigner.Properties;

/// <summary>
/// Edits a TView bit mask (<c>options</c>, <c>eventmask</c>, <c>growmode</c>,
/// <c>dragmode</c>) as one check box per known flag, with the resulting number shown
/// live. Bits the catalog does not name are shown separately and kept unless the user
/// clears "Keep unknown bits". OK returns the new value; Cancel leaves it unchanged;
/// "Default" removes the attribute so the control keeps its runtime default.
/// </summary>
internal sealed class FlagsEditorDialog : TDialog
{
    public const ushort CmUseDefault = 595;

    private const int Width = 66;

    private readonly FlagGroup _group;
    private readonly int? _default;
    private readonly bool _initiallyExplicit;
    private readonly int _unknown;
    private readonly TCheckBoxes _boxes;
    private readonly TCheckBoxes _keepUnknown;
    private readonly InfoLine _valueLine;
    private uint _lastBoxes;
    private uint _lastKeep;
    private bool _changed;
    private bool _constructed;

    /// <summary>The value when OK is pressed: null means "no explicit value" (runtime default).</summary>
    public int? Result { get; private set; }

    /// <param name="group">The flags of the field.</param>
    /// <param name="value">The current value; null when the script does not set it.</param>
    /// <param name="defaultValue">The runtime default of the control or dialog, shown when <paramref name="value"/> is null.</param>
    public FlagsEditorDialog(FlagGroup group, int? value, int? defaultValue)
        : base(new TRect(0, 0, Width, HeightFor(group, value)), group.Title)
    {
        _group = group;
        _default = defaultValue;
        _initiallyExplicit = value.HasValue;
        options |= Views.ofCentered;

        int start = value ?? defaultValue ?? 0;
        if (!group.InRange(start)) start = defaultValue ?? 0;
        _unknown = group.UnknownBits(start);

        int y = 1;
        _valueLine = new InfoLine(new TRect(3, y, Width - 3, y + 2));
        Insert(_valueLine);
        y += 3;

        TSItem items = null;
        for (int k = group.Flags.Count - 1; k >= 0; k--)
        {
            var f = group.Flags[k];
            items = new TSItem($"{f.Name,-18}{f.Description}", items);
        }
        _boxes = new TCheckBoxes(new TRect(3, y, Width - 3, y + group.Flags.Count), items);
        _boxes.value = ToBoxes(start);
        Insert(_boxes);
        Insert(new TLabel(new TRect(2, y - 1, 30, y), "~F~lags", _boxes));
        y += group.Flags.Count;

        if (_unknown != 0)
        {
            _keepUnknown = new TCheckBoxes(new TRect(3, y, Width - 3, y + 1),
                new TSItem($"~K~eep unknown bits {group.Hex(_unknown)} (not named by TSharpVision)", null)) { value = 1 };
            Insert(_keepUnknown);
            y++;
        }

        string composites = string.Join(", ", group.Composites.Select(c => $"{c.Name} = {c.Description}"));
        string defaultText = defaultValue is { } d ? $"Default: {group.Symbolic(d)} ({group.Hex(d)})" : "Default: runtime default";
        Insert(new InfoLine(new TRect(3, y, Width - 3, y + 2), defaultText));   // two rows: a long default wraps
        y += 2;
        if (composites.Length > 0)
        {
            Insert(new InfoLine(new TRect(3, y, Width - 3, y + 1), composites));
            y++;
        }

        int by = size.y - 3;
        Insert(new TButton(new TRect(3, by, 13, by + 2), "O~K~", Views.cmOK, ButtonConstants.bfDefault));
        Insert(new TButton(new TRect(15, by, 27, by + 2), "Cancel", Views.cmCancel, ButtonConstants.bfNormal));
        Insert(new TButton(new TRect(29, by, 42, by + 2), "~D~efault", CmUseDefault, ButtonConstants.bfNormal));

        _lastBoxes = _boxes.value;
        _lastKeep = _keepUnknown?.value ?? 1;
        _boxes.Select();
        _constructed = true;
        UpdateValueLine();
    }

    private static int HeightFor(FlagGroup group, int? value)
    {
        int rows = 3 + group.Flags.Count + 2 + (group.Composites.Count > 0 ? 1 : 0) + 3 + 2;
        if (value is { } v && group.InRange(v) && group.UnknownBits(v) != 0) rows++;
        return rows;
    }

    /// <summary>The value the check boxes and the unknown-bit option stand for now.</summary>
    public int CurrentValue
    {
        get
        {
            int v = 0;
            for (int k = 0; k < _group.Flags.Count; k++)
                if ((_boxes.value & (1u << k)) != 0) v |= _group.Flags[k].Mask;
            if (_keepUnknown == null || (_keepUnknown.value & 1) != 0) v |= _unknown;
            return v;
        }
    }

    /// <summary>The check box states for a value (item k = flag k).</summary>
    private uint ToBoxes(int value)
    {
        uint boxes = 0;
        for (int k = 0; k < _group.Flags.Count; k++)
            if ((value & _group.Flags[k].Mask) != 0) boxes |= 1u << k;
        return boxes;
    }

    /// <summary>Ticks or clears the flag named <paramref name="name"/> (tests and scripting).</summary>
    public void SetFlag(string name, bool on)
    {
        int k = _group.Flags.ToList().FindIndex(f => f.Name == name);
        if (k < 0) throw new ArgumentException($"No flag named '{name}'.", nameof(name));
        if (on) _boxes.value |= 1u << k;
        else _boxes.value &= ~(1u << k);
        _boxes.DrawView();
        Refresh();
    }

    /// <summary>The text of the value line.</summary>
    public string ValueText => _valueLine.Text;

    /// <summary>The flag check boxes (item k = flag k), for tests.</summary>
    internal TCheckBoxes Boxes => _boxes;

    /// <summary>The "keep unknown bits" check box, or null when the value has none (tests).</summary>
    internal TCheckBoxes KeepUnknown => _keepUnknown;

    private void UpdateValueLine()
    {
        int v = CurrentValue;
        string state = !_changed && !_initiallyExplicit ? "  (not set: default)" : string.Empty;
        // One text over the two rows, so a long list of flags wraps into the second row.
        _valueLine.Text = $"Value: {_group.Hex(v)} = {v.ToString(CultureInfo.InvariantCulture)}{state}: " +
                          _group.Symbolic(v);
    }

    private void Refresh()
    {
        // Inserting the views broadcasts focus changes to this dialog before the
        // constructor has recorded the starting state: those are not changes.
        if (!_constructed) return;
        uint keep = _keepUnknown?.value ?? 1;
        if (_boxes.value == _lastBoxes && keep == _lastKeep) return;
        _lastBoxes = _boxes.value;
        _lastKeep = keep;
        _changed = true;
        UpdateValueLine();
    }

    public override void HandleEvent(ref TEvent ev)
    {
        if (ev.What == Events.evCommand && ev.message.command == CmUseDefault)
        {
            ClearEvent(ref ev);
            Result = null;
            EndModal(CmUseDefault);
            return;
        }
        base.HandleEvent(ref ev);
        Refresh();
    }

    public override bool Valid(ushort command)
    {
        if (command == Views.cmOK)
        {
            int v = CurrentValue;
            string problem = _group.Validate(v);
            if (problem != null) return false;
            // Opening on "not set" and pressing OK without a change keeps it not set.
            Result = _changed || _initiallyExplicit ? v : null;
        }
        return base.Valid(command);
    }

    /// <summary>
    /// Shows the editor for <paramref name="text"/> (the field's number, empty when not set).
    /// Returns the new text, or null when cancelled.
    /// </summary>
    public static string Edit(TProgram app, FlagGroup group, string text, int? defaultValue)
    {
        var host = app?.DeskTop;
        if (host == null) return null;
        int? value = null;
        var (ok, parsed, _) = PropertyParsers.OptionalInt(text ?? string.Empty);
        if (ok) value = parsed;
        else if (!string.IsNullOrWhiteSpace(text))
            value = int.MinValue;   // not a number: handled as out of range below

        if (value is { } v && !group.InRange(v))
        {
            string shown = value == int.MinValue ? $"'{text}'" : v.ToString(CultureInfo.InvariantCulture);
            ushort answer = MsgBox.MessageBox(host,
                $"The {group.Attribute} value {shown} does not fit the {group.Bits}-bit field, " +
                "so it cannot be shown as flags.\n\nRemove it and use the default?",
                MsgBox.mfWarning | MsgBox.mfYesButton | MsgBox.mfNoButton);
            return answer == Views.cmYes ? string.Empty : null;
        }

        var dlg = new FlagsEditorDialog(group, value, defaultValue);
        if (app.ValidView(dlg) == null) return null;
        ushort code = host.ExecView(dlg);
        int? result = dlg.Result;
        dlg.ShutDown();
        return code switch
        {
            Views.cmOK   => result?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            CmUseDefault => string.Empty,
            _            => null,
        };
    }
}
