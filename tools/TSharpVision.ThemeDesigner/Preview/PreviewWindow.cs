using TSharpVision.Constants;
using TSharpVision.ThemeDesigner.HelpSystem;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.ThemeDesigner.Preview;

/// <summary>
/// The sample the previewed theme is shown on: real controls drawn by the SDL GPU renderer like any application's.
/// Closing it (gadget, Esc, Close, F8) asks the designer to put the editor's own look back.
/// </summary>
internal sealed class PreviewWindow : TDialog
{
    public const int Width = 72;
    public const int Height = 23;

    private readonly Action _closed;
    private readonly FileStream _helpStream;
    private bool _shutDown;

    /// <param name="name">The theme's name.</param>
    /// <param name="closed">Called when the window is gone.</param>
    /// <param name="scratchDirectory">Where the sample's empty help file goes.</param>
    /// <param name="withLogo">The theme has a logo: the cell palette makes room for a patch of desktop to show it.</param>
    public PreviewWindow(string name, Action closed, string scratchDirectory, bool withLogo)
        : base(new TRect(0, 0, Width, Height), $"Preview - {name}")
    {
        _closed = closed;
        helpCtx = HelpTopics.ApplySaved;
        HasLogo = withLogo;
        flags = (byte)(Tv.wfMove | Tv.wfClose | Tv.wfZoom | Tv.wfMinimize);

        Insert(new SampleMenuBar(new TRect(1, 1, Width - 1, 2), SampleMenu()));

        var input = new TInputLine(new TRect(2, 4, 24, 5), 64);
        input.SetData("Editable text");
        Insert(new TLabel(new TRect(1, 3, 24, 4), "Te~x~t", input));
        Insert(input);
        var disabled = new TInputLine(new TRect(2, 6, 24, 7), 64);
        disabled.SetData("Disabled field");
        Insert(disabled);
        disabled.SetState(Tv.sfDisabled, true);

        var checks = new TCheckBoxes(new TRect(2, 8, 24, 10), new TSItem("Chec~k~ed", new TSItem("Unchecked", null)));
        checks.value = 1;
        Insert(checks);

        var bar = new TScrollBar(new TRect(43, 4, 44, 10));
        Insert(bar);
        var list = new TListBox(new TRect(26, 4, 43, 10), 1, bar);
        var items = new TStringCollection();
        foreach (string item in new[] { "First row", "Selected row", "Third row", "Fourth row", "Fifth row", "Sixth row", "Seventh row", "Eighth row" })
            items.Insert(item);
        list.NewList(items);
        list.FocusItem(1);
        Insert(new TLabel(new TRect(25, 3, 43, 4), "~L~ist", list));
        Insert(list);

        var box = new TGroupBox(new TRect(46, 3, 70, 10), "Group");
        var radio = new TRadioButtons(new TRect(2, 1, 22, 3), new TSItem("~O~ne", new TSItem("~T~wo", null)));
        box.Insert(radio);
        box.Insert(new TProgressBar(new TRect(2, 4, 22, 5)) { Value = 60 });
        Insert(box);

        Insert(new TButton(new TRect(2, 11, 16, 13), "~D~efault", Cmd.Sample, ButtonConstants.bfDefault));
        Insert(new TButton(new TRect(17, 11, 31, 13), "~N~ormal", Cmd.Sample, ButtonConstants.bfNormal));
        var disabledButton = new TButton(new TRect(32, 11, 47, 13), "Disabled", Cmd.SampleDisabled, ButtonConstants.bfNormal);
        Insert(disabledButton);
        disabledButton.SetState(Tv.sfDisabled, true);
        Insert(new TButton(new TRect(56, 11, 70, 13), "~C~lose", Tv.cmCancel, ButtonConstants.bfNormal));

        Insert(new TStaticText(new TRect(2, 13, 40, 14), "Cell palette"));
        // The editor covers the desktop, and the list's bar is the only other one: without these two, the desktop
        // pattern and the horizontal bar's height could not be judged here.
        Insert(new TStaticText(new TRect(48, 10, 56, 11), "Desktop"));
        Insert(new TBackground(new TRect(48, 11, 55, 13), ' ') { growMode = 0 });
        var across = new TScrollBar(new TRect(42, 13, 70, 14));
        across.SetParams(30, 0, 100, 10, 1);
        Insert(across);
        Insert(new PaletteSample(new TRect(2, 14, withLogo ? 58 : 70, 18)));
        if (withLogo) Insert(new TBackground(new TRect(59, 14, 70, 18), ' ') { growMode = 0 });

        // The help viewer needs a help file object. An empty one that deletes itself is enough: the topic is built here.
        _helpStream = new FileStream(Path.Combine(scratchDirectory, $".sample-{Guid.NewGuid():N}.hlp"),
            FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 4096, FileOptions.DeleteOnClose);
        THelpFile.RegisterStreamableTypes();
        Insert(new HelpSample(new TRect(2, 19, 70, 22), new THelpFile(new Fpstream(_helpStream)), SampleTopic()));

        input.Select();
    }

    public bool HasLogo { get; }

    public override void HandleEvent(ref TEvent @event)
    {
        if (@event.What == Events.evCommand && (state & Tv.sfModal) == 0)
        {
            switch (@event.message.command)
            {
                case Tv.cmCancel:
                    ClearEvent(ref @event);
                    Close();
                    return;
                case Cmd.Sample:
                    ClearEvent(ref @event);
                    return;
            }
        }
        base.HandleEvent(ref @event);
    }

    public override void ShutDown()
    {
        if (_shutDown) return;
        _shutDown = true;
        base.ShutDown();
        _helpStream.Dispose();
        _closed();
    }

    private static TMenu SampleMenu()
    {
        var disabled = new TMenuItem("Disabled", Cmd.SampleDisabled, Keys.kbNoKey) { Disabled = true };
        var menu = new TMenuItem("Sa~m~ple", Keys.kbNoKey,
            new TMenu(new TMenuItem("~F~irst item", Cmd.Sample, Keys.kbNoKey, Tv.hcNoContext, "Ctrl+1",
                new TMenuItem("~S~econd item", Cmd.Sample, Keys.kbNoKey, Tv.hcNoContext, null, disabled))));
        menu.Next = new TMenuItem("Men~u~ item", Cmd.Sample, Keys.kbNoKey);
        return new TMenu(menu);
    }

    private static THelpTopic SampleTopic()
    {
        const string text = " Help-style document text on the list surface.\n See the linked topic, or press Esc to close.";
        const string link = "linked topic";
        var topic = new THelpTopic();
        topic.AddParagraph(new TParagraph { wrap = false, Text = text });
        topic.AddCrossRef(new TCrossRef { @ref = 1, offset = text.IndexOf(link, StringComparison.Ordinal), length = (byte)link.Length });
        return topic;
    }

    // Alt+M opens it; F10 stays the designer's own menu.
    private sealed class SampleMenuBar : TMenuBar
    {
        public SampleMenuBar(TRect bounds, TMenu menu) : base(bounds, menu) { }

        public override void HandleEvent(ref TEvent @event)
        {
            if (@event.What == Events.evCommand && @event.message.command == Tv.cmMenu) return;
            base.HandleEvent(ref @event);
        }
    }

    // A real help viewer (document surface and link colour) that does not navigate.
    private sealed class HelpSample : THelpViewer
    {
        public HelpSample(TRect bounds, THelpFile file, THelpTopic sample) : base(bounds, null, null, file, 0)
        {
            topic = sample;
            topic.SetWidth(size.x);
            selected = 0;
            options = (ushort)(options & ~Tv.ofSelectable);
        }

        public override void HandleEvent(ref TEvent @event) { }
    }

    // The 16 colour indices as Keep content, so the theme's cell palette colours them, not the designer.
    private sealed class PaletteSample : TView
    {
        private static readonly string[] s_names =
        [
            "black", "blue", "green", "cyan", "red", "magenta", "brown", "lightGray",
            "darkGray", "lightBlue", "lightGreen", "lightCyan", "lightRed", "lightMagenta", "yellow", "white",
        ];

        public PaletteSample(TRect bounds) : base(bounds) { }

        public override void Draw()
        {
            Span<TScreenChar> row = stackalloc TScreenChar[Math.Max(1, size.x)];
            var buffer = new TDrawBuffer(row);
            int width = size.x / 4;
            for (int y = 0; y < size.y; y++)
            {
                buffer.moveChar(0, ' ', GetColor(6), size.x);
                for (int column = 0; column < 4 && y < 4; column++)
                {
                    int index = y * 4 + column;
                    // Not 0x70: the renderer would take black on light gray for plain panel surface.
                    int ink = index switch { <= 6 or 8 or 9 => 15, 7 => 1, _ => 0 };
                    var attr = (ushort)(index << 4 | ink);
                    buffer.moveChar(column * width, ' ', attr, width - 1);
                    buffer.moveStr(column * width + 1, s_names[index], attr);
                }
                WriteLine(0, y, size.x, 1, buffer);
            }
        }
    }
}
