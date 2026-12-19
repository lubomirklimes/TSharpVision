using TSharpVision.DialogDesigner.Document;
using TSharpVision.DialogDesigner.Model;
using TSharpVision.ResourceCompiler;

namespace TSharpVision.DialogDesigner.Metadata;

/// <summary>
/// The values a control or dialog gets at run time when the script does not set
/// <c>options</c>, <c>eventmask</c>, <c>growmode</c> or <c>dragmode</c>. They are read from
/// the real object the resource compiler builds, so they are exactly the runtime defaults
/// of TSharpVision for that control kind and its other attributes.
/// </summary>
public static class RuntimeDefaults
{
    /// <summary>The default of <paramref name="group"/> for <paramref name="control"/>, or null when it cannot be built.</summary>
    public static int? ForControl(DesignControlData control, FlagGroupId group)
    {
        var copy = control.Clone();
        copy.Options = copy.EventMask = copy.GrowMode = copy.DragMode = null;
        copy.Help = null;
        copy.Name = null;
        // Links are irrelevant for the view fields and would need their targets.
        if (copy is DesignMemoData m) { m.HorizontalScrollBar = null; m.VerticalScrollBar = null; }
        if (copy is DesignListBoxData lb) { lb.HorizontalScrollBar = null; lb.VerticalScrollBar = null; }
        if (copy is DesignButtonData b) b.Command = null;
        if (copy is DesignInputLineData i) i.Command = null;
        if (copy is DesignClusterData cl) cl.Command = null;
        copy.Carried = null;
        if (copy is DesignLabelData label) label.LinkedControl = null;
        copy.Bounds = new DesignRect(1, 1, 1 + Math.Max(1, control.Bounds.Width), 1 + Math.Max(1, control.Bounds.Height));

        var dialog = new DesignDialogData
        {
            Key = "defaults",
            Bounds = new DesignRect(0, 0, Math.Max(copy.Bounds.Right + 1, 20), Math.Max(copy.Bounds.Bottom + 1, 6)),
            Title = string.Empty,
        };
        dialog.Controls.Add(copy);
        return Read(dialog, group, controlView: true);
    }

    /// <summary>The default of <paramref name="group"/> for a dialog, or null when it cannot be built.</summary>
    public static int? ForDialog(FlagGroupId group)
    {
        var dialog = new DesignDialogData { Key = "defaults", Bounds = new DesignRect(0, 0, 20, 6), Title = string.Empty };
        return Read(dialog, group, controlView: false);
    }

    private static int? Read(DesignDialogData dialog, FlagGroupId group, bool controlView)
    {
        var doc = new DesignDocument();
        doc.Resources.Add(dialog);
        var diagnostics = new List<Diagnostic>();
        TDialog built = null;
        try
        {
            var objects = new Builder(diagnostics).Build(TrcModelMapper.ToAst(doc));
            built = objects.Count == 1 ? objects[0].obj as TDialog : null;
            if (built == null) return null;
            TView view = built;
            if (controlView)
            {
                view = null;
                var first = built.First();
                var p = first;
                do
                {
                    if (p is not TFrame) { view = p; break; }
                    p = p.Next;
                } while (p != null && !ReferenceEquals(p, first));
                if (view == null) return null;
            }
            return group switch
            {
                FlagGroupId.Options   => view.options,
                FlagGroupId.EventMask => view.eventMask,
                FlagGroupId.GrowMode  => view.growMode,
                _                     => view.dragMode,
            };
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
        finally
        {
            built?.ShutDown();
        }
    }
}
