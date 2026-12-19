using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.DialogDesigner.Model;

namespace TSharpVision.DialogDesigner.Designer;

/// <summary>
/// Creates the live Turbo Vision view of a design control, the same view class the
/// compiled resource produces, so the surface shows the control as it will look.
/// </summary>
internal static class DesignControlRenderer
{
    /// <summary>
    /// Creates a view for <paramref name="ctrl"/> at <paramref name="r"/> (coordinates of the
    /// host it will be inserted into). Returns <c>null</c> for an empty rectangle.
    /// </summary>
    public static TView CreateView(DesignControlData ctrl, TRect r)
    {
        if (r.b.x <= r.a.x || r.b.y <= r.a.y)
            return null;

        return ctrl switch
        {
            DesignLabelData d           => new TLabel(r, d.Text ?? string.Empty, null),
            DesignStaticTextData d      => new TStaticText(r, d.Text ?? string.Empty),
            DesignButtonData d          => new TButton(r, d.Text ?? string.Empty, Views.cmOK,
                                               (byte)((d.IsDefault ? ButtonConstants.bfDefault : 0) | (d.Flags ?? 0))),
            DesignInputLineData d       => CreateInput(r, d.MaxLength ?? Math.Max(r.b.x - r.a.x, 2), string.Empty),
            DesignInputLongData d       => CreateInput(r, d.MaxLength ?? 11, d.Min is > 0 ? d.Min.Value.ToString() : "0"),
            DesignMemoData d            => CreateMemo(r, d),
            DesignListBoxData d         => CreateListBox(r, d),
            DesignMultiCheckBoxesData d => CreateMultiCheck(r, d),
            DesignCheckBoxesData d      => WithValue(new TCheckBoxes(r, ToItems(d.Items)), d.Value),
            DesignRadioButtonsData d    => WithValue(new TRadioButtons(r, ToItems(d.Items)), d.Value),
            DesignScrollBarData d       => CreateScrollBar(r, d),
            _                           => new TStaticText(r, ctrl.ControlType.ToString()),
        };
    }

    private static TView CreateInput(TRect r, int maxLen, string text)
    {
        var input = new TInputLine(r, Math.Max(maxLen, 1));
        if (!string.IsNullOrEmpty(text)) input.SetData(text);
        return input;
    }

    private static TView CreateMemo(TRect r, DesignMemoData d)
    {
        string text = d.Text ?? string.Empty;
        uint size = (uint)Math.Max(Math.Max(d.BufferSize ?? 1024, text.Length), 1);
        var memo = new TMemo(r, null, null, null, size);
        if (text.Length > 0)
        {
            var data = new TMemoData(size) { length = (uint)text.Length };
            text.CopyTo(0, data.buffer, 0, text.Length);
            memo.SetData(data);
        }
        return memo;
    }

    private static TView CreateListBox(TRect r, DesignListBoxData d)
    {
        var lb = new TListBox(r, (ushort)Math.Clamp(d.Columns ?? 1, 1, 255), null);
        var sc = new TStringCollection();
        foreach (var item in d.Items) sc.Insert(item);
        lb.NewList(sc);
        return lb;
    }

    private static TView CreateMultiCheck(TRect r, DesignMultiCheckBoxesData d)
    {
        string states = string.IsNullOrEmpty(d.States) ? " X" : d.States;
        byte selRange = (byte)Math.Clamp(d.SelRange ?? states.Length, 1, 255);
        ushort flags = (ushort)(d.Flags ?? 0x0203);
        return WithValue(new TMultiCheckBoxes(r, ToItems(d.Items), selRange, flags, states), d.Value);
    }

    private static TView CreateScrollBar(TRect r, DesignScrollBarData d)
    {
        var sb = new TScrollBar(r);
        int min = (int)Math.Clamp(d.MinValue ?? 0, int.MinValue, int.MaxValue);
        int max = (int)Math.Clamp(d.MaxValue ?? Math.Max(min, 0), min, int.MaxValue);
        int value = (int)Math.Clamp(d.Value ?? min, min, max);
        sb.SetParams(value, min, max, 1, 1);
        return sb;
    }

    private static TView WithValue(TCluster cluster, long? value)
    {
        if (value.HasValue) cluster.value = unchecked((uint)value.Value);
        return cluster;
    }

    private static TSItem ToItems(IEnumerable<string> items)
    {
        TSItem head = null;
        foreach (var s in items.Reverse())
            head = new TSItem(s, head);
        return head ?? new TSItem(string.Empty, null);
    }
}
