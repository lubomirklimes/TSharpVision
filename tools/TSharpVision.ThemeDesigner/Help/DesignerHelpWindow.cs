using TSharpVision.Constants;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.ThemeDesigner.HelpSystem;

/// <summary>
/// The stock help window on the Designer's manual: larger, with Alt+C for Contents and a context of its own for its
/// status line. Viewer, links, history, index and search are the framework's.
/// </summary>
internal sealed class DesignerHelpWindow : THelpWindow
{
    private const int MaxWidth = 92, MaxHeight = 40;

    /// <param name="help">The manual.</param>
    /// <param name="context">The topic to show.</param>
    /// <param name="room">The desktop's cells.</param>
    /// <param name="colors">The page's colors, or null for the look's own.</param>
    public DesignerHelpWindow(THelpCollection help, ushort context, TPoint room, THelpColors? colors) : base(help, context)
    {
        Locate(new TRect(0, 0, Math.Clamp(room.x - 4, 50, MaxWidth), Math.Clamp(room.y - 2, 18, MaxHeight)));
        state |= Tv.sfShadow; // it lies over the editor or a dialog
        helpCtx = HelpTopics.HelpWindow;
        if (Viewer is not { } viewer) return;
        viewer.Colors = colors;
        if (colors != null)
        {
            // The page goes a column further on each side of the text, which starts in the viewer's first.
            TRect page = viewer.GetBounds();
            Insert(new Margin(new TRect(page.a.x - 1, page.a.y, page.a.x, page.b.y), colors.Background, Tv.gfGrowHiY));
            Insert(new Margin(new TRect(page.b.x, page.a.y, page.b.x + 1, page.b.y), colors.Background,
                (byte)(Tv.gfGrowLoX | Tv.gfGrowHiX | Tv.gfGrowHiY)));
        }
        viewer.Select();
    }

    public void Show(ushort context) => Viewer?.NavigateTo(context);

    public override void HandleEvent(ref TEvent @event)
    {
        if (@event.What == Events.evKeyDown && @event.keyDown.keyCode == Keys.kbAltC)
        {
            Show(HelpTopics.Contents);
            ClearEvent(ref @event);
            return;
        }
        base.HandleEvent(ref @event);
    }

    private sealed class Margin : TView
    {
        private readonly TColorRGB _color;

        public Margin(TRect bounds, TColorRGB color, byte grow) : base(bounds)
        {
            _color = color;
            growMode = grow;
            eventMask = 0;
        }

        public override void Draw()
        {
            if (size.x <= 0) return;
            Span<TScreenChar> row = stackalloc TScreenChar[size.x];
            var buffer = new TDrawBuffer(row);
            buffer.moveChar(0, ' ', GetColor(6), size.x);
            buffer.putRgbColors(0, null, _color, size.x);
            WriteLine(0, 0, size.x, size.y, buffer);
        }
    }
}
