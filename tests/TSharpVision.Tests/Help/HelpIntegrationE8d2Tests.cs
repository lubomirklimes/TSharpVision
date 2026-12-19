// Help integration: links at line starts, index navigation, back position, modal cancel, page colors, allocation-free drawing.
#pragma warning disable TSVHELP001
using System.IO;
using System.Text;
using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.Semantics;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.Tests.Help;

[Collection("NonParallel")]
public sealed class HelpIntegrationE8d2Tests : IDisposable
{
    private static readonly string[] Names =
        ["Alpha", "Bravo", "Charlie", "Delta", "Echo", "Foxtrot", "Golf", "Hotel", "India", "Juliet", "Kilo", "Lima"];

    private readonly StreamableRegistryScope _streams = new();
    private readonly TempDirectory _tmp = new();
    private readonly DriverScope _driver = new();
    private readonly Fpstream _stream;
    private readonly THelpFile _file;

    public HelpIntegrationE8d2Tests()
    {
        THelpFile.RegisterStreamableTypes();
        string path = Path.Combine(_tmp.Path, "e8d2.hlp");
        var output = new Fpstream(path);
        var writer = new THelpFile(output);

        var index = new THelpTopic();
        var text = new StringBuilder();
        for (int i = 0; i < Names.Length; i++)
        {
            index.AddCrossRef(new TCrossRef { @ref = i + 2, offset = text.Length, length = (byte)Names[i].Length });
            text.Append(Names[i]).Append('\n');
        }
        index.AddParagraph(new TParagraph { wrap = false, Text = text.ToString() });
        writer.RecordPositionInIndex(THelpViewer.IndexContext);
        writer.PutTopic(index);
        for (int i = 0; i < Names.Length; i++)
        {
            var topic = new THelpTopic();
            topic.AddParagraph(new TParagraph { wrap = false, Text = Names[i] + " topic\n" });
            writer.RecordPositionInIndex(i + 2);
            writer.PutTopic(topic);
        }
        writer.Flush();
        output.Close();
        _stream = new Fpstream(path);
        _file = new THelpFile(_stream);
    }

    public void Dispose()
    {
        _stream.Close();
        _driver.Dispose();
        _tmp.Dispose();
        _streams.Dispose();
    }

    private THelpWindow Window(ushort context = THelpViewer.IndexContext) =>
        new(new TRect(0, 0, 30, 7), _file, context); // five lines in sight

    private static void Key(THelpViewer viewer, ushort code)
    {
        TEvent key = default;
        key.What = Events.evKeyDown;
        key.keyDown.keyCode = code;
        key.keyDown.charScan = new CharScanType(code);
        viewer.HandleEvent(ref key);
    }

    private static void Type(THelpViewer viewer, string text)
    {
        foreach (char c in text)
        {
            TEvent key = default;
            key.What = Events.evKeyDown;
            key.keyDown.keyCode = c;
            key.keyDown.charScan = new CharScanType((byte)c, 0);
            key.keyDown.text = c.ToString();
            viewer.HandleEvent(ref key);
        }
    }

    private static TPoint LinkAt(THelpTopic topic, int index)
    {
        TPoint at = default;
        topic.GetCrossRef(index, ref at, out _, out _);
        return at;
    }

    // ── Positions ─────────────────────────────────────────────────────────

    [Fact]
    public void A_link_at_a_lines_start_is_on_that_line()
    {
        var topic = new THelpTopic();
        topic.AddParagraph(new TParagraph { wrap = false, Text = "First\nSecond\n" });
        topic.AddParagraph(new TParagraph { wrap = false, Text = "Third\n" });
        foreach ((int offset, int length) in new[] { (0, 5), (6, 6), (13, 5) })
            topic.AddCrossRef(new TCrossRef { @ref = 2, offset = offset, length = (byte)length });
        topic.SetWidth(40);

        for (int i = 0; i < 3; i++)
        {
            TPoint at = LinkAt(topic, i);
            Assert.Equal((0, i + 1), (at.x, at.y));
        }
    }

    [Fact]
    public void A_link_that_wrapping_puts_at_a_lines_start_is_on_that_line()
    {
        var topic = new THelpTopic();
        topic.AddParagraph(new TParagraph { wrap = true, Text = "one two three four five six seven " });
        topic.AddCrossRef(new TCrossRef { @ref = 2, offset = 14, length = 4 }); // "four"
        topic.SetWidth(14);

        TPoint at = LinkAt(topic, 0);
        Assert.Equal((0, 2), (at.x, at.y));
    }

    [Fact]
    public void Positions_are_the_same_in_any_order_and_after_a_resize()
    {
        THelpTopic topic = _file.GetTopic(THelpViewer.IndexContext);
        topic.SetWidth(30);
        Assert.Equal(12, LinkAt(topic, 11).y);
        Assert.Equal(3, LinkAt(topic, 2).y);
        Assert.Equal(8, LinkAt(topic, 7).y);
        topic.SetWidth(12);
        Assert.Equal(8, LinkAt(topic, 7).y);
    }

    // ── Index and history ─────────────────────────────────────────────────

    [Fact]
    public void Typing_in_the_index_selects_by_prefix_and_keeps_it_in_sight()
    {
        using var app = new Owned(Window());
        THelpViewer viewer = app.Viewer;
        Type(viewer, "ju");
        Assert.Equal(10, viewer.selected);
        Assert.InRange(LinkAt(viewer.topic, 9).y, viewer.delta.y + 1, viewer.delta.y + viewer.size.y);
        Type(viewer, "e"); // no "jue": the letter starts another word
        Assert.Equal(5, viewer.selected);
        Type(viewer, "z"); // nothing: the selection stays
        Assert.Equal(5, viewer.selected);
    }

    [Fact]
    public void Arrows_and_pages_move_the_selected_link_in_the_index()
    {
        using var app = new Owned(Window());
        THelpViewer viewer = app.Viewer;
        for (int i = 0; i < 6; i++) Key(viewer, Keys.kbDown);
        Assert.Equal(7, viewer.selected);
        Key(viewer, Keys.kbUp);
        Assert.Equal(6, viewer.selected);
        for (int i = 0; i < 5; i++) Key(viewer, Keys.kbPgDn);
        Assert.Equal(12, viewer.selected);
        for (int i = 0; i < 5; i++) Key(viewer, Keys.kbPgUp);
        Assert.Equal(1, viewer.selected);
    }

    [Fact]
    public void Outside_the_index_letters_and_arrows_are_not_taken()
    {
        using var app = new Owned(Window(context: 4));
        foreach (ushort code in new ushort[] { Keys.kbDown, 'c' })
        {
            TEvent key = default;
            key.What = Events.evKeyDown;
            key.keyDown.keyCode = code;
            key.keyDown.charScan = new CharScanType(code);
            app.Viewer.HandleEvent(ref key);
            Assert.Equal(Events.evKeyDown, key.What);
        }
    }

    [Fact]
    public void Back_returns_to_the_link_and_line_that_were_left()
    {
        using var app = new Owned(Window());
        THelpViewer viewer = app.Viewer;
        Type(viewer, "kilo");
        int top = viewer.delta.y;
        Assert.True(top > 0);
        Key(viewer, Keys.kbEnter);
        Assert.Equal(0, viewer.delta.y);
        Key(viewer, Keys.kbBack);
        Assert.Equal((11, top), (viewer.selected, viewer.delta.y));
    }

    // ── Modal, colors, cost ───────────────────────────────────────────────

    [Fact]
    public void Cancel_ends_modal_help_as_close_does()
    {
        using var app = new Owned(Window());
        app.Window.SetState(Views.sfModal, true);
        TEvent cancel = default;
        cancel.What = Events.evCommand;
        cancel.message.command = Views.cmCancel;
        app.Viewer.HandleEvent(ref cancel);
        Assert.Equal(Events.evNothing, cancel.What);
        app.Window.SetState(Views.sfModal, false);
    }

    [Fact]
    public void Cancel_leaves_nonmodal_help_alone()
    {
        using var app = new Owned(Window());
        TEvent cancel = default;
        cancel.What = Events.evCommand;
        cancel.message.command = Views.cmCancel;
        app.Viewer.HandleEvent(ref cancel);
        Assert.Equal(Events.evCommand, cancel.What);
    }

    [Fact]
    public void Page_colors_are_explicit_cells_and_the_adapter_keeps_them()
    {
        using var app = new Owned(Window());
        THelpViewer viewer = app.Viewer;
        TScreenChar Cell(int x, int y)
        {
            TPoint at = viewer.MakeGlobal(new TPoint(x, y));
            return TScreen.ScreenBuffer!.GetChar((uint)at.x, (uint)at.y);
        }

        Assert.Null(Cell(0, 1).BackgroundRgb);
        Assert.Equal(CellTreatment.GlyphOnly, Node(app.Program).Treatment);

        THelpColors page = THelpColors.LightYellow;
        viewer.Colors = page;
        Assert.Equal(page.SelectedBackground, Cell(0, 0).BackgroundRgb); // the selected first link
        Assert.Equal(page.SelectedText, Cell(0, 0).ForegroundRgb);
        Assert.Equal(page.Link, Cell(0, 1).ForegroundRgb);
        Assert.Equal(page.Background, Cell(0, 1).BackgroundRgb);
        Assert.Equal(page.Text, Cell(20, 1).ForegroundRgb);
        Assert.Equal(CellTreatment.Keep, Node(app.Program).Treatment);

        viewer.Colors = null;
        Assert.Null(Cell(0, 1).BackgroundRgb);
        Assert.Equal(CellTreatment.GlyphOnly, Node(app.Program).Treatment);
    }

    private static SemanticNode Node(TProgram program)
    {
        SemanticSnapshot snapshot = SemanticCapture.BuilderFor(program).Capture(program, TSharpVision.Drivers.ScreenGeneration.Current);
        return snapshot.Nodes.ToArray().Single(node => node.Role == SemanticRole.HelpText);
    }

    [Fact]
    public void Drawing_a_static_topic_allocates_nothing()
    {
        using var app = new Owned(Window());
        THelpViewer viewer = app.Viewer;
        viewer.Colors = THelpColors.LightYellow;
        for (int i = 0; i < 200; i++) viewer.Draw();
        long best = long.MaxValue;
        for (int round = 0; round < 5 && best != 0; round++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++) viewer.Draw();
            best = Math.Min(best, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.Equal(0, best);
    }

    private sealed class Owned : IDisposable
    {
        public Owned(THelpWindow window)
        {
            Program = new TProgram();
            Window = window;
            Program.DeskTop!.Insert(window);
            Viewer.Select();
            Program.Redraw();
        }

        public TProgram Program { get; }

        public THelpWindow Window { get; }

        public THelpViewer Viewer => Window.Viewer!;

        public void Dispose() => Program.ShutDown();
    }
}
