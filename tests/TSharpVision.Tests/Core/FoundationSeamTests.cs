// Renderer-neutral internal hooks: frame observation, control geometry and lazy driver discovery.
// They are internal and inert in 1.x: nothing observes them, and each control's own drawing and hit testing goes
// through the same helper, so these tests pin the helpers to what the controls draw and how they hit-test.
using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.Tests.Core;

[Collection("NonParallel")]
public sealed class FoundationSeamTests : IDisposable
{
    private readonly DriverScope _driver = new(80, 25);
    private readonly SeamApp _app = new();

    public void Dispose()
    {
        _app.ShutDown();
        _driver.Dispose();
    }

    private sealed class SeamApp : TProgram
    {
        public TScreenChar Cell(int x, int y) => buffer!.Data[y * size.x + x];
    }

    private TDialog Dialog()
    {
        var dialog = new TDialog(new TRect(0, 0, 70, 20), "Seams");
        _app.DeskTop!.Insert(dialog);
        return dialog;
    }

    private TScreenChar At(TView view, int x, int y)
    {
        TPoint p = view.MakeGlobal(new TPoint(x, y));
        return _app.Cell(p.x, p.y);
    }

    // ── frame observation ──────────────────────────────────────────────────

    [Fact]
    public void ScreenGeneration_advances_on_writes_and_clears_but_not_on_repeated_caret_requests()
    {
        long start = ScreenGeneration.Current;
        Span<TScreenChar> row = stackalloc TScreenChar[4];
        TScreen.ScreenWrite(0, 0, row, 4);
        Assert.True(ScreenGeneration.Current > start);

        long afterWrite = ScreenGeneration.Current;
        TDisplay.ClearScreen(80, 25);
        Assert.True(ScreenGeneration.Current > afterWrite);

        TDisplay.SetCaretPosition(7, 3);
        TDisplay.SetCursorType(0x0C0D);
        long settled = ScreenGeneration.Current;
        for (int i = 0; i < 5; i++)
        {
            TDisplay.SetCaretPosition(7, 3);
            TDisplay.SetCursorType(0x0C0D);
        }
        Assert.Equal(settled, ScreenGeneration.Current);

        TDisplay.SetCaretPosition(8, 3);
        Assert.True(ScreenGeneration.Current > settled);
    }

    [Fact]
    public void No_scene_observer_is_registered_in_the_classic_presentation()
    {
        Assert.Equal(0, PixelGraphicsSynchronization.SceneObserverCount);
    }

    // ── control geometry ───────────────────────────────────────────────────

    [Fact]
    public void Button_press_rect_excludes_the_left_column_and_the_shadow_and_drawn_pressed_follows_DrawState()
    {
        TDialog dialog = Dialog();
        var button = new TButton(new TRect(2, 2, 14, 4), "~O~K", Views.cmOK, ButtonConstants.bfDefault);
        dialog.Insert(button);
        TRect press = button.PressRect();
        Assert.Equal(new TRect(1, 0, 11, 1), press);
        button.DrawState(true);
        Assert.True(button.DrawnPressed);
        button.DrawState(false);
        Assert.False(button.DrawnPressed);
    }

    [Fact]
    public void Cluster_item_geometry_round_trips_through_ItemAt()
    {
        TDialog dialog = Dialog();
        var boxes = new TCheckBoxes(new TRect(2, 2, 40, 4),
            new TSItem("~O~ne", new TSItem("~T~wo", new TSItem("T~h~ree", new TSItem("~F~our", null)))));
        dialog.Insert(boxes);
        for (int item = 0; item < 4; item++)
        {
            var cell = new TPoint(boxes.ItemColumn(item) + 1, boxes.ItemRow(item));
            Assert.Equal(item, boxes.ItemAt(cell));
        }
    }

    [Fact]
    public void List_viewer_item_at_local_uses_the_drawn_column_pitch()
    {
        TDialog dialog = Dialog();
        var bar = new TScrollBar(new TRect(41, 2, 42, 8));
        var list = new TListBox(new TRect(2, 2, 41, 8), 2, bar);
        var items = new TStringCollection();
        for (int i = 0; i < 20; i++) items.Insert("Item " + i);
        list.NewList(items);
        dialog.Insert(bar);
        dialog.Insert(list);
        Assert.Equal(39 / 2 + 1, list.ColumnWidth);
        Assert.Equal(0, list.ItemAtLocal(new TPoint(0, 0)));
        Assert.Equal(5, list.ItemAtLocal(new TPoint(0, 5)));
        Assert.Equal(6, list.ItemAtLocal(new TPoint(list.ColumnWidth, 0)));
    }

    [Fact]
    public void Scroll_bar_part_codes_match_the_classic_regions()
    {
        var extent = new TRect(0, 0, 1, 10);
        Assert.Equal(Views.sbUpArrow, TScrollBar.PartCodeAt(new TPoint(0, 0), extent, 4, 9, vertical: true));
        Assert.Equal(Views.sbPageUp, TScrollBar.PartCodeAt(new TPoint(0, 2), extent, 4, 9, vertical: true));
        Assert.Equal(Views.sbIndicator, TScrollBar.PartCodeAt(new TPoint(0, 4), extent, 4, 9, vertical: true));
        Assert.Equal(Views.sbPageDown, TScrollBar.PartCodeAt(new TPoint(0, 6), extent, 4, 9, vertical: true));
        Assert.Equal(Views.sbDownArrow, TScrollBar.PartCodeAt(new TPoint(0, 9), extent, 4, 9, vertical: true));
        Assert.Equal(-1, TScrollBar.PartCodeAt(new TPoint(3, 3), extent, 4, 9, vertical: true));
        Assert.Equal(Views.sbLeftArrow, TScrollBar.PartCodeAt(new TPoint(0, 0), new TRect(0, 0, 10, 1), 4, 9, vertical: false));
    }

    [Fact]
    public void Status_line_item_spans_follow_the_drawn_layout_including_empty_texts()
    {
        var status = new TStatusLine(new TRect(0, 24, 80, 25), new TStatusDef(0, 0xFFFF,
            new TStatusItem("~Alt+X~ Exit", Keys.kbAltX, Views.cmQuit,
            new TStatusItem("", Keys.kbF5, Views.cmZoom,
            new TStatusItem("~F6~ Next", Keys.kbF6, Views.cmNext)))));
        TStatusItem? walk = status.Items;
        int i = 0;
        var spans = new List<(ushort Command, int Start, int End)>();
        while (TStatusLine.NextItemSpan(ref walk, ref i, out TStatusItem item, out int start, out int end))
            spans.Add((item.Command, start, end));
        Assert.Equal(new[] { (Views.cmQuit, 0, 12), (Views.cmZoom, 12, 14), (Views.cmNext, 14, 23) }, spans);
        Assert.Equal(Views.cmZoom, status.StatusItemAtLocal(new TPoint(13, 0))!.Command);
        Assert.Null(status.StatusItemAtLocal(new TPoint(30, 0)));
        Assert.Null(status.StatusItemAtLocal(new TPoint(1, 1)));
        status.ShutDown();
    }

    [Fact]
    public void Group_box_title_block_is_where_the_title_is_drawn()
    {
        TDialog dialog = Dialog();
        var group = new TGroupBox(new TRect(2, 2, 40, 8), "Centered") { TitleAlignment = TGroupBoxTitleAlignment.Center };
        dialog.Insert(group);
        group.DrawView();
        Assert.True(group.TryGetTitleBlock(out int start, out int block, out int length, out int cells));
        Assert.Equal(8, length);
        Assert.Equal(8, cells);
        Assert.Equal(cells + 2, block);
        Assert.Equal((38 - block) / 2, start);
        Assert.Equal('C', At(group, start + 1, 0).Character);
        Assert.Equal('d', At(group, start + cells, 0).Character);
    }

    [Fact]
    public void Input_line_selection_columns_are_the_drawn_selection()
    {
        TDialog dialog = Dialog();
        var input = new TInputLine(new TRect(2, 2, 30, 3), 64);
        dialog.Insert(input);
        input.SetData("abcdefgh");
        input.Select();
        input.SelectAll(true);
        (int left, int right) = input.SelectionColumns();
        Assert.Equal((0, 8), (left, right));
        byte selected = (byte)input.GetColor(3);
        for (int x = left; x < right; x++)
            Assert.Equal(selected, (byte)At(input, x + 1, 0).Attr);
        Assert.NotEqual(selected, (byte)At(input, right + 1, 0).Attr);
    }

    // ── lazy driver discovery ──────────────────────────────────────────────

    [Fact]
    public void Driver_discovery_does_not_run_for_configuration_or_title_access_and_runs_at_most_once()
    {
        int before = ScreenDriverFactory.DiscoveryRuns;

        _ = ScreenDriverFactory.WindowTitle;
        _ = ScreenDriverFactory.Configuration;

        Assert.Equal(before, ScreenDriverFactory.DiscoveryRuns);
        Assert.InRange(ScreenDriverFactory.DiscoveryRuns, 0, 1);
    }

    [Fact]
    public void The_Native_AOT_startup_error_names_the_explicit_driver_path()
    {
        InvalidOperationException error = ScreenDriverFactory.NoDiscoverableDriver(Platform.Windows);

        Assert.Contains("platform Windows", error.Message);
        Assert.Contains("TSharpVisionRuntime.UseDriver", error.Message);
        Assert.Contains("TDisplay.driver", error.Message);
        Assert.Contains("Native AOT", error.Message);
        Assert.Contains("AotDemo", error.Message);
    }
}
