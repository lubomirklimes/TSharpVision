namespace TSharpVision.DialogDesigner.Model;

/// <summary>Control kinds the designer can place in a dialog.</summary>
public enum DesignControlType
{
    Label,
    InputLine,
    InputLongint,
    Memo,
    StaticText,
    Button,
    ListBox,
    CheckBoxes,
    MultiCheckBoxes,
    RadioButtons,
    ScrollBar,
}

/// <summary>
/// Base class for the design-time data of one dialog control. Fields mirror the
/// <c>.trc</c> control statement; <c>null</c> means "attribute absent, runtime default".
/// </summary>
public abstract class DesignControlData
{
    /// <summary>Stable internal identity (selection, surface views, undo); never written to source.</summary>
    public string Id { get; set; } = DesignResource.NewId();

    /// <summary>Source name (<c>id=NAME</c>), used by links; empty when the control has none.</summary>
    public string Name { get; set; }

    /// <summary>Bounds relative to the dialog's top-left corner, frame included (as in <c>bounds=(…)</c>).</summary>
    public DesignRect Bounds { get; set; } = new DesignRect();

    /// <summary>Help context identifier or number (<c>help=</c>).</summary>
    public string Help { get; set; }

    /// <summary>Explicit TView fields (<c>options=</c>, <c>eventmask=</c>, <c>growmode=</c>, <c>dragmode=</c>).</summary>
    public int? Options   { get; set; }
    public int? EventMask { get; set; }
    public int? GrowMode  { get; set; }
    public int? DragMode  { get; set; }

    /// <summary>The control starts disabled (<c>disabled</c>).</summary>
    public bool Disabled { get; set; }

    /// <summary>Position in the dialog's control list (tab order); kept in step by <see cref="DesignDialogData.RenumberTabOrder"/>.</summary>
    public int TabOrder { get; set; }

    /// <summary>Source statement this control was read from; <c>null</c> for a new control.</summary>
    public SourceRef Origin { get; set; }

    /// <summary>
    /// Attributes present in the source that the compiler accepts but ignores for this
    /// control kind (for example <c>command=</c> on a static text). They are kept so the
    /// statement is written back unchanged; <c>null</c> when there are none.
    /// </summary>
    public DesignCarriedAttributes Carried { get; set; }

    public abstract DesignControlType ControlType { get; }

    /// <summary>Deep copy keeping <see cref="Id"/> and <see cref="Origin"/>.</summary>
    public DesignControlData Clone()
    {
        var copy = (DesignControlData)MemberwiseClone();
        copy.Bounds = Bounds.Clone();
        copy.Carried = Carried?.Clone();
        CloneLists(copy);
        return copy;
    }

    /// <summary>Copies list-valued fields so the clone does not share them.</summary>
    protected virtual void CloneLists(DesignControlData copy) { }

    /// <summary>Names of other controls this control refers to.</summary>
    public virtual IEnumerable<string> LinkedNames() => Array.Empty<string>();

    /// <summary>Replaces references to <paramref name="oldName"/> (null <paramref name="newName"/> removes them).</summary>
    public virtual void RenameLink(string oldName, string newName) { }
}

/// <summary><c>label "text" link=NAME</c>.</summary>
public sealed class DesignLabelData : DesignControlData
{
    public override DesignControlType ControlType => DesignControlType.Label;

    public string Text { get; set; } = string.Empty;

    /// <summary>Name of the control the label focuses.</summary>
    public string LinkedControl { get; set; }

    public override IEnumerable<string> LinkedNames()
        => string.IsNullOrEmpty(LinkedControl) ? Array.Empty<string>() : new[] { LinkedControl };

    public override void RenameLink(string oldName, string newName)
    {
        if (LinkedControl == oldName) LinkedControl = newName;
    }
}

/// <summary><c>static "text"</c>.</summary>
public sealed class DesignStaticTextData : DesignControlData
{
    public override DesignControlType ControlType => DesignControlType.StaticText;

    public string Text { get; set; } = string.Empty;
}

/// <summary><c>button "text" command=ID [default] [flags=N]</c>.</summary>
public sealed class DesignButtonData : DesignControlData
{
    public override DesignControlType ControlType => DesignControlType.Button;

    public string Text    { get; set; } = string.Empty;

    /// <summary>Command identifier (<c>cmOK</c>, a <c>const</c> name, or a number).</summary>
    public string Command { get; set; }

    /// <summary>The button is the dialog's default button (<c>default</c>).</summary>
    public bool IsDefault { get; set; }

    /// <summary>
    /// Additional button flags (<c>flags=</c>: <c>bfLeftJust</c> = 2, <c>bfBroadcast</c> = 4,
    /// <c>bfGrabFocus</c> = 8); <c>null</c> when absent.
    /// </summary>
    public int? Flags { get; set; }
}

/// <summary><c>input "title" [maxlen=N] [validator=…]</c>.</summary>
public sealed class DesignInputLineData : DesignControlData
{
    public override DesignControlType ControlType => DesignControlType.InputLine;

    /// <summary>
    /// The statement's title string. Kept for round trip; the 1.4 compiler does not
    /// use it, so the designer does not offer it as a property.
    /// </summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>Maximum length (<c>maxlen=</c>); <c>null</c> uses the width-based default.</summary>
    public int? MaxLength { get; set; }

    /// <summary>Command identifier kept for round trip (not compiled).</summary>
    public string Command { get; set; }

    /// <summary>Validator attached to the input line.</summary>
    public DesignValidator Validator { get; set; } = new();

    protected override void CloneLists(DesignControlData copy)
        => ((DesignInputLineData)copy).Validator = Validator.Clone();
}

/// <summary>An input line validator (<c>validator=filter("…")</c>, <c>range(MIN, MAX)</c>, <c>picture("…")</c>).</summary>
public sealed class DesignValidator
{
    public DesignValidatorKind Kind { get; set; } = DesignValidatorKind.None;

    /// <summary>Valid characters of a filter validator or the mask of a picture validator.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>Bounds of a range validator.</summary>
    public long Min { get; set; }
    public long Max { get; set; }

    public DesignValidator Clone() => (DesignValidator)MemberwiseClone();
}

/// <summary>Source attributes kept for round trip on control kinds that ignore them.</summary>
public sealed class DesignCarriedAttributes
{
    public string          Command   { get; set; }
    public bool            IsDefault { get; set; }
    public List<string>    Items     { get; set; }
    public DesignValidator Validator { get; set; }

    public bool IsEmpty => Command == null && !IsDefault && Items == null && Validator == null;

    public DesignCarriedAttributes Clone() => new()
    {
        Command   = Command,
        IsDefault = IsDefault,
        Items     = Items == null ? null : new List<string>(Items),
        Validator = Validator?.Clone(),
    };
}

/// <summary><c>inputlong range=(MIN, MAX) [maxlen=N]</c>: an input line accepting a long integer in a range.</summary>
public sealed class DesignInputLongData : DesignControlData
{
    public override DesignControlType ControlType => DesignControlType.InputLongint;

    /// <summary>Optional title string (kept for round trip; used as the field label in documentation).</summary>
    public string Text { get; set; }

    public int?  MaxLength { get; set; }
    public long? Min       { get; set; }
    public long? Max       { get; set; }
}

/// <summary><c>memo "text" [hscroll=] [vscroll=] [bufsize=N]</c>.</summary>
public sealed class DesignMemoData : DesignControlData
{
    public override DesignControlType ControlType => DesignControlType.Memo;

    /// <summary>Initial text; <c>null</c> when the statement has no title.</summary>
    public string Text { get; set; }

    public string HorizontalScrollBar { get; set; }
    public string VerticalScrollBar   { get; set; }
    public int?   BufferSize          { get; set; }

    public override IEnumerable<string> LinkedNames()
        => new[] { HorizontalScrollBar, VerticalScrollBar }.Where(n => !string.IsNullOrEmpty(n));

    public override void RenameLink(string oldName, string newName)
    {
        if (HorizontalScrollBar == oldName) HorizontalScrollBar = newName;
        if (VerticalScrollBar   == oldName) VerticalScrollBar   = newName;
    }
}

/// <summary><c>listbox items=(…) [columns=N] [vscroll=] [hscroll=]</c>.</summary>
public sealed class DesignListBoxData : DesignControlData
{
    public override DesignControlType ControlType => DesignControlType.ListBox;

    /// <summary>Optional title string (kept for round trip).</summary>
    public string Text { get; set; }

    public List<string> Items               { get; set; } = new();
    public int?         Columns             { get; set; }
    public string       VerticalScrollBar   { get; set; }
    public string       HorizontalScrollBar { get; set; }

    protected override void CloneLists(DesignControlData copy)
        => ((DesignListBoxData)copy).Items = new List<string>(Items);

    public override IEnumerable<string> LinkedNames()
        => new[] { HorizontalScrollBar, VerticalScrollBar }.Where(n => !string.IsNullOrEmpty(n));

    public override void RenameLink(string oldName, string newName)
    {
        if (HorizontalScrollBar == oldName) HorizontalScrollBar = newName;
        if (VerticalScrollBar   == oldName) VerticalScrollBar   = newName;
    }
}

/// <summary>Common data of check boxes, radio buttons and multi-state check boxes.</summary>
public abstract class DesignClusterData : DesignControlData
{
    /// <summary>The statement's title string (kept for round trip; clusters show only their items).</summary>
    public string Text { get; set; } = string.Empty;

    public List<string> Items { get; set; } = new();

    /// <summary>Initial cluster value (<c>value=</c>); <c>null</c> = 0.</summary>
    public long? Value { get; set; }

    /// <summary>Command identifier kept for round trip (not compiled).</summary>
    public string Command { get; set; }

    protected override void CloneLists(DesignControlData copy)
        => ((DesignClusterData)copy).Items = new List<string>(Items);
}

/// <summary><c>checkbox "title" items=(…)</c>.</summary>
public sealed class DesignCheckBoxesData : DesignClusterData
{
    public override DesignControlType ControlType => DesignControlType.CheckBoxes;
}

/// <summary><c>radio "title" items=(…)</c>.</summary>
public sealed class DesignRadioButtonsData : DesignClusterData
{
    public override DesignControlType ControlType => DesignControlType.RadioButtons;
}

/// <summary><c>multicheck "title" items=(…) [states="…"] [selrange=N] [flags=N]</c>.</summary>
public sealed class DesignMultiCheckBoxesData : DesignClusterData
{
    public override DesignControlType ControlType => DesignControlType.MultiCheckBoxes;

    /// <summary>State characters (one per state); <c>null</c> uses <c>" X"</c>.</summary>
    public string States { get; set; }

    public int? SelRange { get; set; }

    /// <summary>Bits-per-item flags (<c>cfOneBit</c> = 257, <c>cfTwoBits</c> = 515, …).</summary>
    public int? Flags { get; set; }
}

/// <summary><c>scrollbar [range=(MIN, MAX)] [value=N]</c>; orientation follows the bounds.</summary>
public sealed class DesignScrollBarData : DesignControlData
{
    public override DesignControlType ControlType => DesignControlType.ScrollBar;

    /// <summary>Optional title string (kept for round trip).</summary>
    public string Text { get; set; }

    /// <summary>
    /// Orientation, which Turbo Vision derives from the size: a bar one column wide and
    /// more than one row high is vertical, every other bar is horizontal.
    /// </summary>
    public DesignScrollBarOrientation Orientation => OrientationOf(Bounds);

    /// <summary>Range (<c>range=(MIN, MAX)</c>); both <c>null</c> when absent.</summary>
    public long? MinValue { get; set; }
    public long? MaxValue { get; set; }

    /// <summary>Initial position (<c>value=</c>).</summary>
    public long? Value    { get; set; }

    /// <summary>Orientation Turbo Vision derives from a scroll bar's size.</summary>
    public static DesignScrollBarOrientation OrientationOf(DesignRect bounds)
        => bounds.Width == 1 && bounds.Height > 1
            ? DesignScrollBarOrientation.Vertical
            : DesignScrollBarOrientation.Horizontal;
}
