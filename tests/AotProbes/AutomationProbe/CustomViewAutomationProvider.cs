using System.Globalization;
using TSharpVision;
using TSharpVision.Automation;

namespace AutomationProbe;

/// <summary>Describes a <see cref="Gauge"/>: its level as the value and its marks as items with keys of the application.</summary>
internal sealed class GaugeProvider(string unit = "%") : AutomationProvider
{
    public override void Describe(TView view, AutomationNodeBuilder node)
    {
        var gauge = (Gauge)view;
        node.Role = AutomationRole.Custom;
        node.Name ??= "Level";
        node.Value = gauge.Level.ToString(CultureInfo.InvariantCulture) + unit;
        node.ItemCount = gauge.Marks.Count;
        for (int i = 0; i < gauge.Marks.Count; i++)
        {
            AutomationNodeBuilder? mark = node.AddItem(i.ToString(CultureInfo.InvariantCulture), AutomationRole.ListItem, "Mark " + gauge.Marks[i].Key);
            if (mark == null) return;      // the limit of the snapshot; it says so itself
            mark.States = AutomationStates.Visible | AutomationStates.Enabled;
            mark.Actions = AutomationActions.Invoke;
        }
    }

    public override string? GetDataKey(TView view, string item) =>
        TryMark((Gauge)view, item, out (string Key, int Level) mark) ? mark.Key : null;

    public override AutomationResult Perform(TView view, string? item, AutomationActions action, string? text)
    {
        var gauge = (Gauge)view;
        if (item == null || action != AutomationActions.Invoke) return AutomationResult.Unsupported();
        if (!TryMark(gauge, item, out (string Key, int Level) mark)) return new(AutomationStatus.NotFound, "There is no such mark.");
        if (!gauge.Focus()) return new(AutomationStatus.Refused, "The gauge did not get the focus.");
        AutomationResult still = CheckTarget(view);      // moving the focus ran code of the application
        if (!still.Succeeded) return still;
        gauge.SetLevel(mark.Level);
        return AutomationResult.Success;
    }

    private static bool TryMark(Gauge gauge, string item, out (string Key, int Level) mark)
    {
        bool found = int.TryParse(item, NumberStyles.None, CultureInfo.InvariantCulture, out int i) && i < gauge.Marks.Count;
        mark = found ? gauge.Marks[i] : default;
        return found;
    }
}

/// <summary>Adds the order numbers to the framework's description of the list.</summary>
internal sealed class OrderProvider : BuiltInAutomationProvider
{
    public override string? GetDataKey(TView view, string item) =>
        view is OrderList list && int.TryParse(item, NumberStyles.None, CultureInfo.InvariantCulture, out int i) && i < list.Orders.Count
            ? list.Orders[i].Id : null;
}

internal enum Trouble { None, Throw, CaptureAgain, SameKeys, ListPart }

/// <summary>A provider that makes one mistake, or lists only a part and says so.</summary>
internal sealed class TroubleProvider : AutomationProvider
{
    public Trouble Trouble;
    public TAutomation? Automation;

    public override void Describe(TView view, AutomationNodeBuilder node)
    {
        node.Role = AutomationRole.Custom;
        if (Trouble == Trouble.Throw) throw new NotSupportedException("the provider failed");
        if (Trouble == Trouble.CaptureAgain) Automation!.Capture(view);
        if (Trouble is not (Trouble.SameKeys or Trouble.ListPart)) return;
        node.AddItem("0", AutomationRole.Text, "first");
        node.AddItem("1", AutomationRole.Text, "second");
        if (Trouble == Trouble.ListPart) node.ItemCount = 5;
    }

    public override string? GetDataKey(TView view, string item) => Trouble == Trouble.SameKeys ? "same" : null;
}

/// <summary>Tells everything it can read of the masked field, in every way a provider has.</summary>
internal sealed class CarelessProvider : BuiltInAutomationProvider
{
    public bool Throws;

    public override void Describe(TView view, AutomationNodeBuilder node)
    {
        base.Describe(view, node);
        string text = ((TInputLine)view).Data;
        node.Name = node.Value = text;
        node.ItemCount = text.Length;
        node.AddItem("0", AutomationRole.Text, text);
        if (Throws) throw new FormatException("cannot describe " + text);
    }

    public override string? GetDataKey(TView view, string item) => ((TInputLine)view).Data;

    public override AutomationResult Perform(TView view, string? item, AutomationActions action, string? text) =>
        new(AutomationStatus.Refused, "not while it is " + ((TInputLine)view).Data);
}
