// The public TView.DescribeSurface. The views come from TSharpVision.TestSupport, to which the framework grants no
// InternalsVisibleTo, and from TVDemo: they use what any application can use.
using System.Runtime.CompilerServices;
using TSharpVision.Constants;
using TSharpVision.Samples.TVDemo;
using TSharpVision.Semantics;
using TSharpVision.Tests.Dialogs;
using TSharpVision.Tests.Infrastructure;
using Xunit;
using static TSharpVision.Tests.Semantics.SemanticTestSupport;

namespace TSharpVision.Tests.Semantics;

[Collection("NonParallel")]
public sealed class CustomSurfaceTests : IDisposable
{
    private readonly DriverScope _driver = new(80, 25);
    private readonly ComboApp _app;

    public CustomSurfaceTests()
    {
        ComboInput.ResetQueue();
        _app = new ComboApp();
    }

    public void Dispose()
    {
        _app.ShutDown();
        ComboInput.ResetQueue();
        _driver.Dispose();
    }

    private T Show<T>(T view, Action<SurfaceDescription>? describe = null) where T : TView
    {
        if (view is SurfaceConsumerView consumer) consumer.Describe = describe;
        _app.DeskTop!.Insert(view);
        return view;
    }

    private (SemanticNode Node, SemanticPart[] Parts) Read(TView view)
    {
        SemanticSnapshot snapshot = Capture(_app);
        SemanticNode node = Node(_app, snapshot, view);
        return (node, snapshot.PartsOf(node).ToArray());
    }

    private static TRect R(int x, int y, int width, int height) => new(x, y, x + width, y + height);

    [Fact]
    public void The_consumer_assembly_is_not_a_friend()
    {
        string[] friends = [.. typeof(TView).Assembly.GetCustomAttributes(typeof(InternalsVisibleToAttribute), false)
            .Cast<InternalsVisibleToAttribute>().Select(a => a.AssemblyName.Split(',')[0])];
        Assert.Contains("TSharpVision.Tests", friends);
        Assert.DoesNotContain(typeof(SurfaceConsumerView).Assembly.GetName().Name, friends);
        Assert.DoesNotContain("TSharpVision.Samples.TVDemo", friends);
    }

    [Theory]
    [InlineData(SurfaceRole.Panel, nameof(SemanticRole.CustomPanel))]
    [InlineData(SurfaceRole.List, nameof(SemanticRole.CustomList))]
    [InlineData(SurfaceRole.Document, nameof(SemanticRole.CustomDocument))]
    [InlineData(SurfaceRole.MenuBar, nameof(SemanticRole.MenuBar))]
    [InlineData(SurfaceRole.StatusLine, nameof(SemanticRole.StatusLine))]
    public void A_role_describes_the_whole_view_and_keeps_its_characters(SurfaceRole role, string expected)
    {
        var view = Show(new SurfaceConsumerView(R(5, 3, 20, 4)), s => s.SetRole(role));
        (SemanticNode node, SemanticPart[] parts) = Read(view);
        Assert.Equal((expected, CellTreatment.GlyphOnly, false), (node.Role.ToString(), node.Treatment, (node.State & SemanticState.Fallback) != 0));
        Assert.Equal(new CellRect(5, 4, 20, 4), node.Bounds);
        Assert.Empty(parts);
        Assert.Null(node.Content);
    }

    [Fact]
    public void Regions_keep_their_order_place_and_states()
    {
        var view = Show(new SurfaceConsumerView(R(5, 3, 20, 4)), s =>
        {
            Assert.True(s.IsEnabled);
            s.SetRole(SurfaceRole.List);
            s.AddRegion(SurfaceRegion.Heading, R(0, 0, 20, 1), SurfaceItemState.Current | SurfaceItemState.Disabled); // states are for items
            s.AddRegion(SurfaceRegion.Item, R(0, 1, 20, 1), SurfaceItemState.Current | SurfaceItemState.Active | SurfaceItemState.Marked);
            s.AddRegion(SurfaceRegion.Item, R(0, 2, 20, 1), SurfaceItemState.Marked | SurfaceItemState.Disabled);
            s.AddRegion(SurfaceRegion.OriginalColors, R(3, 2, 2, 1));
        });
        (_, SemanticPart[] parts) = Read(view);
        Assert.All(parts, p => Assert.Equal((SemanticRole.CustomRegion, null), (p.Role, p.Text)));
        Assert.Equal([SurfaceRegion.Heading, SurfaceRegion.Item, SurfaceRegion.Item, SurfaceRegion.OriginalColors], parts.Select(p => (SurfaceRegion)p.Value));
        Assert.Equal([SemanticState.Enabled,
            SemanticState.Enabled | SemanticState.Current | SemanticState.Focused | SemanticState.Selected,
            SemanticState.Selected, SemanticState.Enabled], parts.Select(p => p.State));
        Assert.Equal(new CellRect(8, 6, 2, 1), parts[3].Bounds);
        Assert.Equal([CellTreatment.GlyphOnly, CellTreatment.GlyphOnly, CellTreatment.GlyphOnly, CellTreatment.Keep], parts.Select(p => p.Treatment));
    }

    [Fact]
    public void Regions_are_cut_to_the_view_whatever_their_coordinates()
    {
        var view = Show(new SurfaceConsumerView(R(5, 3, 20, 4)), s =>
        {
            s.SetRole(SurfaceRole.Panel);
            s.AddRegion(SurfaceRegion.Alert, new TRect(int.MinValue, int.MinValue, int.MaxValue, int.MaxValue));
            s.AddRegion(SurfaceRegion.Alert, new TRect(-3, 2, 2, 9));
            s.AddRegion(SurfaceRegion.Alert, new TRect(20, 0, 30, 1));
            s.AddRegion(SurfaceRegion.Alert, new TRect(5, 1, 5, 2));
            s.AddRegion(SurfaceRegion.Alert, new TRect(9, 1, 3, 2));
        });
        Assert.Equal([new CellRect(5, 4, 20, 4), new CellRect(5, 6, 2, 2)], Read(view).Parts.Select(p => p.Bounds));
    }

    [Fact]
    public void Nothing_described_is_the_view_without_the_override()
    {
        var empty = Show(new SurfaceConsumerView(R(1, 1, 10, 2)));
        Assert.Equal((SemanticRole.Unknown, CellTreatment.Keep), (Read(empty).Node.Role, Read(empty).Node.Treatment));
        Assert.Equal(2, empty.Calls);

        var window = Show(new TWindow(R(20, 1, 30, 10), "gray", 1) { palette = (short)Views.wpGrayWindow });
        var inside = new SurfaceConsumerView(R(1, 1, 10, 2));
        window.Insert(inside);
        Assert.True((Read(inside).Node.State & SemanticState.PanelSurface) != 0); // the rule for gray windows still holds
    }

    [Fact]
    public void A_failing_description_leaves_no_trace_of_itself_and_is_reported_once()
    {
        TextWriter error = Console.Error;
        var log = new StringWriter();
        Console.SetError(log);
        try
        {
            var custom = Show(new SurfaceConsumerView(R(1, 1, 10, 2)), s =>
            {
                s.SetRole(SurfaceRole.List);
                s.AddRegion(SurfaceRegion.Heading, R(0, 0, 5, 1));
                s.KeepTextColors(0x1E);
                throw new InvalidOperationException("consumer failure");
            });
            var memo = Show(new SurfaceConsumerFailingMemo(R(20, 1, 20, 4)));
            for (int i = 0; i < 3; i++)
            {
                (SemanticNode node, SemanticPart[] parts) = Read(custom);
                Assert.Equal((SemanticRole.Unknown, CellTreatment.Keep, 0), (node.Role, node.Treatment, parts.Length));
                Assert.Null(node.Content);
                Assert.Equal(SemanticRole.Memo, Read(memo).Node.Role); // still the stock control
            }
            string[] lines = log.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(2, lines.Length);
            Assert.Contains(lines, l => l.Contains(nameof(SurfaceConsumerView)) && l.Contains(nameof(InvalidOperationException)));
            Assert.DoesNotContain("consumer failure", log.ToString()); // a message may quote what the view shows
        }
        finally { Console.SetError(error); }
    }

    [Fact]
    public void Wrong_use_throws_and_the_object_ends_with_the_call()
    {
        SurfaceDescription? kept = null;
        var seen = new List<Type?>();
        var view = Show(new SurfaceConsumerView(R(1, 1, 10, 2)), s =>
        {
            kept = s;
            seen.Add(Record.Exception(() => s.AddRegion(SurfaceRegion.Item, R(0, 0, 1, 1)))?.GetType());
            seen.Add(Record.Exception(() => s.KeepTextColors(7))?.GetType());
            seen.Add(Record.Exception(() => s.SetRole((SurfaceRole)99))?.GetType());
            seen.Add(Record.Exception(() => { s.SetRole(SurfaceRole.MenuBar); s.KeepTextColors(7); })?.GetType());
            seen.Add(Record.Exception(() => s.AddRegion((SurfaceRegion)99, R(0, 0, 1, 1)))?.GetType());
        });
        Assert.Equal(SemanticRole.MenuBar, Read(view).Node.Role);
        Assert.Equal([typeof(InvalidOperationException), typeof(InvalidOperationException), typeof(ArgumentOutOfRangeException),
            typeof(InvalidOperationException), typeof(ArgumentOutOfRangeException)], seen);
        Assert.Throws<InvalidOperationException>(() => kept!.IsEnabled);
        Assert.Throws<InvalidOperationException>(() => kept!.SetRole(SurfaceRole.List));
        Assert.Throws<InvalidOperationException>(() => kept!.UseBuiltInRole());
    }

    [Fact]
    public void A_later_class_that_draws_must_describe_itself_again()
    {
        var redrawn = Show(new SurfaceConsumerRedrawn(R(1, 1, 10, 2)), s => s.SetRole(SurfaceRole.List));
        var redescribed = Show(new SurfaceConsumerRedescribed(R(1, 5, 10, 2)), s => s.SetRole(SurfaceRole.List));
        SemanticNode node = Read(redrawn).Node;
        Assert.Equal((SemanticRole.Unknown, true, 0), (node.Role, (node.State & SemanticState.Fallback) != 0, redrawn.Calls));
        Assert.Equal(SemanticRole.CustomList, Read(redescribed).Node.Role);
    }

    [Fact]
    public void The_role_of_the_control_comes_back_where_its_characters_stay()
    {
        var list = Show(new SurfaceConsumerList(R(1, 1, 20, 4)));
        var items = new TStringCollection();
        items.Insert("one");
        items.Insert("two");
        list.NewList(items);
        (SemanticNode node, SemanticPart[] parts) = Read(list);
        Assert.True(list.BuiltIn);
        Assert.Equal((SemanticRole.ListBox, CellTreatment.GlyphOnly), (node.Role, node.Treatment));
        Assert.Contains(parts, p => p.Role == SemanticRole.ListRow);

        var button = Show(new SurfaceConsumerButton(R(30, 1, 10, 2)));
        node = Read(button).Node;
        Assert.False(button.BuiltIn);
        Assert.Equal((SemanticRole.Unknown, CellTreatment.Keep, true), (node.Role, node.Treatment, (node.State & SemanticState.Fallback) != 0));

        bool? plain = null;
        Show(new SurfaceConsumerView(R(1, 10, 10, 2)), s => plain = s.UseBuiltInRole());
        Capture(_app);
        Assert.False(plain);
    }

    // Every kind of control that the documentation of UseBuiltInRole names, on both sides.
    private sealed class Input(TRect r) : TInputLine(r, 20) { public override void Draw() => base.Draw(); protected override void DescribeSurface(SurfaceDescription s) => Answers[GetType()] = s.UseBuiltInRole(); }
    private sealed class Editor(TRect r) : TEditor(r, null, null, null, 256) { public override void Draw() => base.Draw(); protected override void DescribeSurface(SurfaceDescription s) => Answers[GetType()] = s.UseBuiltInRole(); }
    private sealed class Memo(TRect r) : TMemo(r, null, null, null, 256) { public override void Draw() => base.Draw(); protected override void DescribeSurface(SurfaceDescription s) => Answers[GetType()] = s.UseBuiltInRole(); }
    private sealed class Text(TRect r) : TStaticText(r, "text") { public override void Draw() => base.Draw(); protected override void DescribeSurface(SurfaceDescription s) => Answers[GetType()] = s.UseBuiltInRole(); }
    private sealed class Tree(TRect r) : TOutline(r, null, null, new TNode("root")) { public override void Draw() => base.Draw(); protected override void DescribeSurface(SurfaceDescription s) => Answers[GetType()] = s.UseBuiltInRole(); }
    private sealed class Window(TRect r) : TWindow(r, "window", 1) { public override void Draw() => base.Draw(); protected override void DescribeSurface(SurfaceDescription s) => Answers[GetType()] = s.UseBuiltInRole(); }
    private sealed class Checks(TRect r) : TCheckBoxes(r, new TSItem("one", null)) { public override void Draw() => base.Draw(); protected override void DescribeSurface(SurfaceDescription s) => Answers[GetType()] = s.UseBuiltInRole(); }
    private sealed class Radios(TRect r) : TRadioButtons(r, new TSItem("one", null)) { public override void Draw() => base.Draw(); protected override void DescribeSurface(SurfaceDescription s) => Answers[GetType()] = s.UseBuiltInRole(); }
    private sealed class Caption(TRect r) : TLabel(r, "label", null) { public override void Draw() => base.Draw(); protected override void DescribeSurface(SurfaceDescription s) => Answers[GetType()] = s.UseBuiltInRole(); }
    private sealed class Scroll(TRect r) : TScrollBar(r) { public override void Draw() => base.Draw(); protected override void DescribeSurface(SurfaceDescription s) => Answers[GetType()] = s.UseBuiltInRole(); }
    private sealed class Border(TRect r) : TFrame(r) { public override void Draw() => base.Draw(); protected override void DescribeSurface(SurfaceDescription s) => Answers[GetType()] = s.UseBuiltInRole(); }
    private sealed class Progress(TRect r) : TProgressBar(r) { public override void Draw() => base.Draw(); protected override void DescribeSurface(SurfaceDescription s) => Answers[GetType()] = s.UseBuiltInRole(); }
    private sealed class Box(TRect r) : TGroupBox(r, "box") { public override void Draw() => base.Draw(); protected override void DescribeSurface(SurfaceDescription s) => Answers[GetType()] = s.UseBuiltInRole(); }
    private static readonly Dictionary<Type, bool> Answers = [];

    [Fact]
    public void The_controls_that_keep_their_role_are_the_documented_ones()
    {
        Answers.Clear();
        TRect r = R(1, 1, 12, 4);
        var window = Show(new TWindow(R(0, 0, 40, 20), "host", 1));
        TView[] keep = [new Input(R(1, 1, 12, 1)), new Editor(r), new Memo(r), new Text(r), new Tree(r)];
        TView[] refuse = [new Checks(r), new Radios(r), new Caption(R(1, 1, 12, 1)), new Scroll(R(1, 1, 1, 6)), new Progress(R(1, 1, 12, 1)), new Box(r), new Border(r)];
        foreach (TView view in keep.Concat(refuse)) window.Insert(view);
        var own = Show(new Window(R(2, 2, 20, 8)));
        SemanticSnapshot snapshot = Capture(_app);
        foreach (TView view in keep.Append(own))
        {
            Assert.True(Answers[view.GetType()], view.GetType().Name);
            Assert.NotEqual(SemanticRole.Unknown, Node(_app, snapshot, view).Role);
        }
        foreach (TView view in refuse)
        {
            Assert.False(Answers[view.GetType()], view.GetType().Name);
            Assert.Equal((SemanticRole.Unknown, CellTreatment.Keep), (Node(_app, snapshot, view).Role, Node(_app, snapshot, view).Treatment));
        }
    }

    [Fact]
    public void Unknown_state_bits_have_no_effect()
    {
        var view = Show(new SurfaceConsumerView(R(5, 3, 20, 4)), s =>
        {
            s.SetRole(SurfaceRole.List);
            s.AddRegion(SurfaceRegion.Item, R(0, 0, 20, 1), (SurfaceItemState)0x70);
        });
        Assert.Equal(SemanticState.Enabled, Read(view).Parts[0].State);
    }

    [Fact]
    public void Bars_with_their_own_Draw_keep_items_without_text()
    {
        CustomSurfacesScreen screen = Screen();
        (SemanticNode bar, SemanticPart[] titles) = Read(screen.Bar);
        Assert.Equal((SemanticRole.MenuBar, CellTreatment.GlyphOnly), (bar.Role, bar.Treatment));
        SemanticPart[] items = [.. titles.Where(p => p.Role == SemanticRole.MenuItem)];
        Assert.Equal([true, false], items.Select(p => (p.State & SemanticState.Enabled) != 0)); // Search is disabled
        Assert.All(items, p => Assert.Equal((CellTreatment.GlyphOnly, (string?)null), (p.Treatment, p.Text)));
        Assert.Equal(SemanticRole.CustomRegion, titles[^1].Role);
        TMenuItem file = screen.Bar.Menu!.Items!;
        TRect r = screen.Bar.GetItemRect(file);
        Assert.Equal(new CellRect(r.a.x, 0, r.b.x - r.a.x, 1), items[0].Bounds);

        (SemanticNode line, SemanticPart[] keys) = Read(screen.Status);
        Assert.Equal((SemanticRole.StatusLine, CellTreatment.GlyphOnly), (line.Role, line.Treatment));
        Assert.Equal(4, keys.Length);
        Assert.All(keys, p => Assert.Equal((SemanticRole.StatusItem, (string?)null), (p.Role, p.Text)));
        Assert.True((keys[0].State & SemanticState.Enabled) != 0);
    }

    [Fact]
    public void The_list_follows_focus_cursor_and_marks()
    {
        CustomSurfacesScreen screen = Screen();
        const SemanticState Mask = SemanticState.Current | SemanticState.Focused | SemanticState.Selected;
        SemanticState[] Items() => [.. Read(screen.Files).Parts.Where(p => p.Value == (int)SurfaceRegion.Item).Select(p => p.State & Mask)];

        Assert.Equal(SemanticRole.CustomList, Read(screen.Files).Node.Role);
        Assert.Equal(SemanticState.Current | SemanticState.Focused, Items()[2]);
        Assert.Equal(SemanticState.Selected, Items()[3]);
        screen.Files.MoveTo(3);
        Assert.Equal((SemanticState.None, Mask), (Items()[2], Items()[3])); // the cursor on a marked row: both
        screen.Document.Select();
        Assert.Equal(SemanticState.Current | SemanticState.Selected, Items()[3]);
        SemanticNode document = Read(screen.Document).Node;
        Assert.Equal((SemanticRole.CustomDocument, true, 0x1E), (document.Role, (document.State & SemanticState.Focused) != 0, document.Content!.Number));
    }

    [Fact]
    public void What_a_description_says_never_holds_the_text_of_the_view()
    {
        CustomSurfacesScreen screen = Screen();
        screen.Prompt.Input.SetData("secret-word");
        SemanticSnapshot snapshot = Capture(_app);
        foreach (TView view in new TView[] { screen.Bar, screen.Status, screen.Files, screen.Document, screen.Prompt })
        {
            SemanticNode node = Node(_app, snapshot, view);
            Assert.Null(node.Content?.Text);
            Assert.All(snapshot.PartsOf(node).ToArray(), p => Assert.Null(p.Text));
        }
        SemanticNode input = Node(_app, snapshot, screen.Prompt.Input);
        Assert.Equal(SemanticRole.InputLine, input.Role);
    }

    [Fact]
    public void A_view_above_and_a_new_size_cut_the_regions()
    {
        var view = Show(new SurfaceConsumerView(R(5, 3, 20, 4)));
        view.Describe = s =>
        {
            s.SetRole(SurfaceRole.List);
            s.AddRegion(SurfaceRegion.Item, new TRect(0, 0, view.size.x, 1), SurfaceItemState.Current);
        };
        Show(new TDialog(R(15, 2, 20, 8), "above"));
        SemanticSnapshot snapshot = Capture(_app);
        SemanticPart row = snapshot.PartsOf(Node(_app, snapshot, view))[0];
        Assert.Equal(new CellRect(5, 4, 20, 1), row.Bounds);
        Assert.Equal([new CellRect(5, 4, 10, 1)], snapshot.VisibleOf(row).ToArray());

        view.GrowTo(8, 2);
        Assert.Equal(new CellRect(5, 4, 8, 1), Read(view).Parts[0].Bounds);
    }

    [Fact]
    public void A_disabled_view_says_so_to_its_description()
    {
        bool? enabled = null;
        var view = Show(new SurfaceConsumerView(R(5, 3, 20, 4)), s =>
        {
            enabled = s.IsEnabled;
            s.SetRole(SurfaceRole.List);
            s.AddRegion(SurfaceRegion.Item, R(0, 0, 20, 1), SurfaceItemState.Current);
        });
        view.SetState(Views.sfDisabled, true);
        (SemanticNode node, SemanticPart[] parts) = Read(view);
        Assert.False(enabled);
        Assert.Equal(SemanticState.None, (node.State | parts[0].State) & SemanticState.Enabled);
    }

    [Fact]
    public void Drawing_never_asks_for_a_description()
    {
        var view = Show(new SurfaceConsumerView(R(5, 3, 20, 4)), s => s.SetRole(SurfaceRole.List));
        _app.Redraw();
        byte[] before = ScreenBytes();
        Assert.Equal(0, view.Calls); // classic, software, console and terminal output: no snapshot, no call
        Capture(_app);
        Assert.Equal(1, view.Calls);
        Assert.Equal(before, ScreenBytes());
        view.Describe = null;
        _app.Redraw();
        Assert.Equal(before, ScreenBytes()); // the cells do not depend on it
    }

    private CustomSurfacesScreen Screen()
    {
        var screen = new CustomSurfacesScreen(_app.GetExtent());
        _app.Insert(screen);
        return screen;
    }
}
