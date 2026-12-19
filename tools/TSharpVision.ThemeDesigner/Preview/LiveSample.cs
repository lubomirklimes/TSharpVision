using TSharpVision.Constants;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.ThemeDesigner.Preview;

/// <summary>
/// The live preview's content: an application's screen of stock views, in miniature. An emulator's settings dialog
/// between a menu bar and a status line, an open menu and an inactive window where there is room, and desktop for the
/// pattern and the logo.
/// </summary>
internal static class LiveSample
{
    private const int MenuWidth = 22;
    private const int DialogHeight = 15;
    private const int DetailsHeight = 9;

    /// <summary>Whether a sample of this size has room for the open menu and for the inactive window.</summary>
    public static (bool Menu, bool Details) Shows(int width, int height)
    {
        int desk = height - 2;
        bool wide = width >= 66, tall = desk >= DetailsHeight + DialogHeight;
        return (wide || tall, (wide && desk >= DetailsHeight + 8) || (tall && width >= MenuWidth + 18));
    }

    /// <summary>Fills an empty root.</summary>
    /// <param name="root">The preview's root.</param>
    /// <param name="helpFile">The file object the help viewer needs; its topic is made here.</param>
    public static void Compose(TGroup root, THelpFile helpFile)
    {
        int width = root.size.x, height = root.size.y, desk = height - 2;
        if (width < 12 || desk < 3) return;
        TView.DisableCommand(Cmd.SampleDisabled);
        TView.EnableCommand(Cmd.Sample);

        (bool menu, bool details) = Shows(width, height);
        bool wide = width >= 66;

        var status = new TStatusLine(new TRect(0, height - 1, width, height), new TStatusDef(0, 0xFFFF)
            + new TStatusItem("~F1~ Help", Keys.kbF1, Cmd.Sample)
            + new TStatusItem("~F7~ Pause", Keys.kbF7, Cmd.SampleDisabled)
            + new TStatusItem("~F10~ Menu", Keys.kbF10, Tv.cmMenu));
        root.Insert(status);
        var bar = new SampleBar(new TRect(0, 0, width, 1));
        root.Insert(bar);

        var desktop = new TDeskTop(new TRect(0, 1, width, height - 1));
        root.Insert(desktop);
        if (details)
        {
            int x = wide ? 0 : MenuWidth, y = wide ? 8 : 0;
            desktop.Insert(Details(new TRect(x, y, wide ? MenuWidth : width, y + DetailsHeight), helpFile));
        }
        int left = wide ? MenuWidth + 1 : 0;
        int top = !wide && menu ? DetailsHeight : 0;
        desktop.Insert(Settings(new TRect(left, top, left + Math.Min(44, width - left), top + Math.Min(DialogHeight, desk - top))));

        if (menu)
        {
            root.Insert(new OpenBox(new TRect(0, 1, MenuWidth, height - 1)));
            bar.ShowOpen();
        }
        desktop.Select();
    }

    private static TDialog Settings(TRect bounds)
    {
        var dialog = new SampleDialog(bounds);
        int w = dialog.size.x, right = w - 2, middle = Math.Min(19, w / 2);

        var rom = new TInputLine(new TRect(11, 1, right, 2), 64);
        rom.SetData("atarixl.rom");
        dialog.Insert(new TLabel(new TRect(1, 1, 11, 2), "~R~OM", rom));
        dialog.Insert(rom);
        var cartridge = new TInputLine(new TRect(11, 2, right, 3), 64);
        cartridge.SetData("Disabled field");
        dialog.Insert(new TLabel(new TRect(1, 2, 11, 3), "Cart", cartridge));
        dialog.Insert(cartridge);
        cartridge.SetState(Tv.sfDisabled, true);

        var checks = new TCheckBoxes(new TRect(1, 3, middle, 6), new TSItem("~B~ASIC", new TSItem("~S~tereo", null)));
        checks.value = 1;
        dialog.Insert(checks);
        var machine = new TRadioButtons(new TRect(middle, 3, right, 6),
            new TSItem("800~X~L", new TSItem("130X~E~", null)));
        dialog.Insert(machine);

        var listBar = new TScrollBar(new TRect(middle - 2, 6, middle - 1, 9));
        dialog.Insert(listBar);
        var list = new TListBox(new TRect(2, 6, middle - 2, 9), 1, listBar);
        var items = new TStringCollection();
        foreach (string drive in new[] { "D1: DOS 2.5", "D2: Games", "D3: Empty", "D4: Empty", "D5: Empty" })
            items.Insert(drive);
        list.NewList(items);
        list.FocusItem(1);
        dialog.Insert(list);

        var memo = new TMemo(new TRect(middle, 6, right, 9), null, null, null, 256);
        const string notes = "Notes\nSelected\nmemo text";
        var data = new TMemoData(256) { length = (uint)notes.Length };
        notes.CopyTo(0, data.buffer, 0, notes.Length);
        memo.SetData(data);
        dialog.Insert(memo);
        memo.SetSelect(6, 14, false);

        dialog.Insert(new TProgressBar(new TRect(2, 9, middle - 1, 10)) { Value = 60 });
        var speed = new TScrollBar(new TRect(middle, 9, right, 10));
        dialog.Insert(speed);
        speed.SetParams(30, 0, 100, 10, 1);

        dialog.Insert(new TButton(new TRect(1, 11, 10, 13), "O~K~", Cmd.Sample, ButtonConstants.bfDefault));
        dialog.Insert(new TButton(new TRect(10, 11, 21, 13), "~N~ormal", Cmd.Sample, ButtonConstants.bfNormal));
        var disabled = new TButton(new TRect(21, 11, Math.Min(34, w - 1), 13), "Disabled", Cmd.SampleDisabled, ButtonConstants.bfNormal);
        dialog.Insert(disabled);
        disabled.SetState(Tv.sfDisabled, true);

        var position = new TIndicator(new TRect(2, 13, Math.Min(18, right), 14));
        dialog.Insert(position);
        position.SetValue(new TPoint(8, 1), true);

        checks.Select(); // the focus ring; the memo shows a selection without the focus
        return dialog;
    }

    private static TWindow Details(TRect bounds, THelpFile helpFile)
    {
        var window = new TWindow(bounds, "Details", Tv.wnNoNumber) { palette = (short)Tv.wpGrayWindow };
        int right = window.size.x - 1;
        window.Insert(new LinkSample(new TRect(1, 1, right, 2), helpFile));
        window.Insert(new CellSample(new TRect(1, 2, right, window.size.y - 1)));
        return window;
    }

    private sealed class SampleDialog : TDialog
    {
        public SampleDialog(TRect bounds) : base(bounds, "Settings")
        {
            flags = (byte)(Tv.wfMove | Tv.wfClose | Tv.wfZoom | Tv.wfMinimize);
        }

        // The gadget is there to be seen. Nothing could bring the sample's dialog back.
        public override bool Minimize() => false;
    }

    private static TMenu MachineMenu() => new(new TMenuItem("~R~eset", Cmd.Sample, Keys.kbNoKey, Tv.hcNoContext, "F5",
        new TMenuItem("~C~old start", Cmd.Sample, Keys.kbNoKey, Tv.hcNoContext, null,
            TMenuItemLine(new TMenuItem("~O~ptions", Keys.kbNoKey,
                new TMenu(new TMenuItem("~V~ideo...", Cmd.Sample, Keys.kbNoKey))) { Next = DisabledItem() }))));

    private static TMenuItem TMenuItemLine(TMenuItem after)
    {
        TMenuItem line = TMenuItem.NewLine();
        line.Next = after;
        return line;
    }

    private static TMenuItem DisabledItem() => new("Save state", Cmd.SampleDisabled, Keys.kbNoKey) { Disabled = true };

    private static TMenu BarMenu()
    {
        var machine = new TMenuItem("~M~achine", Keys.kbAltM, MachineMenu());
        machine.Next = new TMenuItem("~T~ools", Keys.kbNoKey, new TMenu(new TMenuItem("~M~onitor", Cmd.Sample, Keys.kbNoKey)));
        return new TMenu(machine);
    }

    private sealed class SampleBar(TRect bounds) : TMenuBar(bounds, BarMenu())
    {
        public void ShowOpen()
        {
            Current = Menu?.Items;
            DrawView();
        }
    }

    // The menu as it looks while open. The bar above opens the real one.
    private sealed class OpenBox : TMenuBox
    {
        public OpenBox(TRect bounds) : base(bounds, MachineMenu())
        {
            options = 0;
            eventMask = 0;
            Current = Menu?.Items;
        }
    }

    // A real help viewer (document surface and link colour) that does not navigate.
    private sealed class LinkSample : THelpViewer
    {
        public LinkSample(TRect bounds, THelpFile file) : base(bounds, null, null, file, 0)
        {
            const string text = " Help link";
            topic = new THelpTopic();
            topic.AddParagraph(new TParagraph { wrap = false, Text = text });
            topic.AddCrossRef(new TCrossRef { @ref = 1, offset = 1, length = (byte)(text.Length - 1) });
            topic.SetWidth(size.x);
            selected = 0;
            options = (ushort)(options & ~Tv.ofSelectable);
        }

        public override void HandleEvent(ref TEvent @event) { }
    }

    // Content cells, so that the theme's cell palette colours them: editor pairs, then the 16 colours.
    private sealed class CellSample(TRect bounds) : TView(bounds)
    {
        private static readonly (byte Attribute, string Text)[] s_lines =
            [(0x1E, "editor text"), (0x1F, "bright text"), (0x17, "plain text"), (0x3E, "cyan window")];

        public override void Draw()
        {
            Span<TScreenChar> row = stackalloc TScreenChar[Math.Max(1, size.x)];
            var buffer = new TDrawBuffer(row);
            int cell = Math.Max(1, size.x / 8);
            for (int y = 0; y < size.y; y++)
            {
                if (y < 2)
                {
                    buffer.moveChar(0, ' ', (ushort)0x70, size.x);
                    for (int i = 0; i < 8; i++)
                    {
                        int index = y * 8 + i, at = i * cell;
                        if (at + cell > size.x) break;
                        buffer.moveChar(at, ' ', (ushort)(index << 4 | index), cell);
                    }
                }
                else
                {
                    (byte attribute, string text) = s_lines[(y - 2) % s_lines.Length];
                    buffer.moveChar(0, ' ', (ushort)attribute, size.x);
                    buffer.moveStr(1, text[..Math.Min(text.Length, Math.Max(0, size.x - 1))], (ushort)attribute);
                }
                WriteLine(0, y, size.x, 1, buffer);
            }
        }
    }
}
