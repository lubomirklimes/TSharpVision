namespace TSharpVision.ThemeDesigner.Dialogs;

/// <summary>A dialog of fixed size that stays in the middle when the screen changes its size.</summary>
internal abstract class CentredDialog : TDialog
{
    private TView? _over;

    protected CentredDialog(TRect bounds, string title) : base(bounds, title) => options |= Constants.Views.ofCentered;

    /// <summary>
    /// Centres across a view of the same owner that is narrower than it: the editor with a preview at its right,
    /// which the dialog then leaves in sight.
    /// </summary>
    public void CentreOver(TView view)
    {
        if (view.owner is not { } host || view.size.x >= host.size.x || view.size.x < size.x) return;
        _over = view;
        options = (ushort)(options & ~Constants.Views.ofCenterX);
        origin.x = Across(host);
    }

    private int Across(TGroup host)
    {
        TView? over = _over is { owner: { } } view && view.size.x >= size.x ? view : null;
        return Math.Max(0, over != null ? over.origin.x + (over.size.x - size.x) / 2 : (host.size.x - size.x) / 2);
    }

    public override void CalcBounds(ref TRect bounds, TPoint delta)
    {
        if (owner is not { } host)
        {
            base.CalcBounds(ref bounds, delta);
            return;
        }
        int x = Across(host), y = Math.Max(0, (host.size.y - size.y) / 2);
        bounds = new TRect(x, y, x + size.x, y + size.y);
    }
}
