using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.FontDesigner.HelpSystem;

/// <summary>
/// The manual, <c>Help/font-designer.hlp</c> beside the executable, in the framework's help window. Modal, so that
/// closing it returns to the control that had the focus, in a dialog too.
/// </summary>
internal sealed class FontDesignerHelp : IDisposable
{
    public const string FileName = "font-designer.hlp";

    private THelpCollection? _help;

    internal string ManualPath { get; set; } = Path.Combine(AppContext.BaseDirectory, "Help", FileName);

    public FontHelpWindow? Window { get; private set; }

    public void Show(TDeskTop desk, ushort context)
    {
        if (Window is { } open)
        {
            if (ReferenceEquals(desk.current, open)) open.Viewer?.NavigateTo(context);
            return;
        }
        if (Manual(desk) is not { } manual) return;
        if (manual.FindContext(context) == null) context = HelpTopics.Contents;
        var window = new FontHelpWindow(manual, context, desk.size);
        Window = window;
        try { desk.ExecView(window); }
        finally
        {
            Window = null;
            window.ShutDown();
        }
    }

    public void Dispose()
    {
        _help?.Dispose();
        _help = null;
    }

    private THelpCollection? Manual(TDeskTop desk)
    {
        if (_help != null) return _help;
        var help = new THelpCollection();
        try
        {
            help.Open(ManualPath, "Font Designer");
            return _help = help;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            help.Dispose();
            MsgBox.MessageBox(desk, $"Help cannot be opened. The Font Designer needs Help/{FileName} next to its executable.\n{ex.Message}",
                (ushort)(MsgBox.mfError | MsgBox.mfOKButton));
            return null;
        }
    }
}

/// <summary>The stock help window, larger, with a light page and a status line of its own.</summary>
internal sealed class FontHelpWindow : THelpWindow
{
    public FontHelpWindow(THelpCollection help, ushort context, TPoint room) : base(help, context)
    {
        Locate(new TRect(0, 0, Math.Clamp(room.x - 4, 50, 92), Math.Clamp(room.y - 2, 18, 40)));
        state |= Tv.sfShadow;
        helpCtx = HelpTopics.HelpWindow;
        if (Viewer is not { } viewer) return;
        viewer.Colors = THelpColors.LightYellow;
        viewer.Select();
    }
}
