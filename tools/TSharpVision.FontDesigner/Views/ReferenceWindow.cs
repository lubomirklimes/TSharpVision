using TSharpVision.FontDesigner.HelpSystem;
using TSharpVision.Tvf;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.FontDesigner.Views;

/// <summary>
/// A further font to compare with and copy from. It is only read: copying makes a new glyph in the edited font and
/// changes nothing here or on disk.
/// </summary>
internal sealed class ReferenceWindow : TDialog
{
    private readonly Action<ReferenceWindow, ushort> _copy;
    private readonly Action<ReferenceWindow> _closed;
    private bool _shutDown;

    public ReferenceWindow(TRect bounds, TvfFont font, string name, Action<ReferenceWindow, ushort> copy, Action<ReferenceWindow> closed)
        : base(bounds, $"Reference (read only) - {name}")
    {
        Font = font;
        SourceName = name;
        _copy = copy;
        _closed = closed;
        helpCtx = HelpTopics.Reference;
        flags = (byte)(Tv.wfMove | Tv.wfClose);
        int right = size.x - 2, buttons = size.y - 3;

        string family = font.Metadata.Family;
        if (family.Length > size.x - 18) family = family[..Math.Max(0, size.x - 18)];
        Insert(new TStaticText(new TRect(2, 1, right, 2), $"{family}, {font.Width}x{font.Height}"));
        var bar = new TScrollBar(new TRect(right - 1, 2, right, buttons - 2));
        Insert(bar);
        Grid = new GlyphGrid(new TRect(2, 2, right - 1, buttons - 2), bar, font, () => { });
        Insert(Grid);
        Insert(new TButton(new TRect(2, buttons - 2, right, buttons), "Compare / Merge...", Cmd.Compare, ButtonConstants.bfNormal));
        Insert(new TButton(new TRect(2, buttons, 17, buttons + 2), "Copy bitmap", Cmd.CopyFromReference, ButtonConstants.bfNormal));
        Insert(new TButton(new TRect(18, buttons, right, buttons + 2), "Copy + Unicode", Cmd.CopyWithUnicode, ButtonConstants.bfNormal));
        Grid.Select();
    }

    public TvfFont Font { get; }

    /// <summary>The file it came from, by name.</summary>
    public string SourceName { get; }

    public GlyphGrid Grid { get; }

    public override void HandleEvent(ref TEvent @event)
    {
        if (@event.What == Constants.Events.evCommand && @event.message.command is Cmd.CopyFromReference or Cmd.CopyWithUnicode)
        {
            ushort command = @event.message.command;
            ClearEvent(ref @event);
            _copy(this, command);
            return;
        }
        if (@event.What == Constants.Events.evCommand && @event.message.command == Tv.cmCancel && (state & Tv.sfModal) == 0)
        {
            ClearEvent(ref @event);
            Close();
            return;
        }
        base.HandleEvent(ref @event);
    }

    public override void ShutDown()
    {
        if (!_shutDown)
        {
            _shutDown = true;
            _closed(this);
        }
        base.ShutDown();
    }
}
