using TSharpVision.Constants;
namespace TSharpVision.Samples.TVDemo;

// Window minimization in TVDemo. Core supplies the lifecycle (TWindow.Minimize/Restore, wfMinimize,
// cmMinimize); TVDemo opts its modeless windows in and binds the Window List (Window > Window list..., Alt+0), the
// recovery path that works without a mouse and when every window is minimized.
// The Window List itself is Core's TWindowListDialog; TVDemo only opens it.

internal static class WindowListCmd
{
    // Sample command (TVDemo's own range); Views.cmMinimize is the Core command.
    public const ushort WindowList = 390;
}

internal static class DemoWindows
{
    // Opts a modeless desktop window in to minimization. TVDemo calls it where a window is inserted on the desktop;
    // modal dialogs never go through it (they run through ExecView).
    public static T AllowMinimize<T>(T view) where T : TView
    {
        if (view is TWindow window && (window.state & Views.sfModal) == 0)
            window.flags |= Views.wfMinimize;
        return view;
    }
}

public partial class TVDemoApp
{
    // Last outcome of a Window List action, for the status of a refused request (and for tests).
    internal string? LastWindowListMessage { get; private set; }

    // Test hook: when set, replaces the modal run of the Window List dialog and returns the command it would end with.
    internal Func<TWindowListDialog, ushort>? WindowListRunner { get; set; }

    // Last command the Window List ended with and the window it applied to (for tests and diagnostics).
    internal (ushort Result, TWindow? Window) LastWindowListAction { get; private set; }

    private void OpenWindowList()
    {
        if (DeskTop == null) return;
        // The same steps as TWindowListDialog.Run, kept apart only so tests can replace the modal run and observe the
        // chosen window: create, run modally, leave the desktop, then apply.
        var dialog = new TWindowListDialog(DeskTop);
        ushort result;
        TWindow? chosen;
        try
        {
            result = WindowListRunner != null ? WindowListRunner(dialog) : DeskTop.ExecView(dialog);
            chosen = dialog.Selected?.Window;
        }
        finally { dialog.ShutDown(); }
        ApplyWindowListAction(result, chosen);
        if (LastWindowListMessage != null && WindowListRunner == null)
            MsgBox.MessageBox(DeskTop, LastWindowListMessage, MsgBox.mfInformation | MsgBox.mfOKButton);
    }

    internal void ApplyWindowListAction(ushort result, TWindow? window)
    {
        LastWindowListAction = (result, window);
        LastWindowListMessage = DeskTop == null ? null : TWindowListDialog.ApplyAction(DeskTop, result, window);
    }

    private bool HandleWindowListCommand(ushort command)
    {
        if (command != WindowListCmd.WindowList) return false;
        OpenWindowList();
        return true;
    }
}
