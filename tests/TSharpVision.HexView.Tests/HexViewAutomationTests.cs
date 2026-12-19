// TV20-R4b.3: the hex view's automation provider says where the view is and never what it shows.
#pragma warning disable TSVAUTO001
using TSharpVision.Automation;
using TSharpVision.Constants;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.HexView.Tests;

public sealed class HexViewAutomationTests : IDisposable
{
    private readonly SynchronizationContext? _savedContext = SynchronizationContext.Current;
    private readonly DriverScope _driver = new(100, 30);
    private readonly TProgram _app;
    private readonly TAutomation _automation;
    private readonly THexView _view;

    public HexViewAutomationTests()
    {
        // Reads run inline and post their pages; see HexHarness.
        SynchronizationContext.SetSynchronizationContext(null);
        TEventQueue.Resume();
        TEventQueue.ClearPosted();
        _app = new TProgram();
        var window = new TWindow(new TRect(0, 0, 90, 14), "Memory", 0);
        _view = new ScheduledHexView(new TRect(1, 1, 89, 13), null, HexPageCache.DefaultCapacity, work => work());
        window.Insert(_view);
        _app.DeskTop!.Insert(window);
        _automation = new TAutomation(_app);
        _automation.Register<THexView>(new HexViewAutomationProvider());
    }

    public void Dispose()
    {
        _app.ShutDown();
        TEventQueue.ClearPosted();
        _driver.Dispose();
        SynchronizationContext.SetSynchronizationContext(_savedContext);
    }

    private AutomationNode Node() => _automation.Capture(_view).Root;

    private void Show(IHexDataSource? source)
    {
        _view.SetDataSource(source);
        Settle();
    }

    private void Settle()
    {
        do _app.Redraw(); while (HexHarness.Pump());
    }

    private static string Items(AutomationNode node) => string.Join(", ", node.Children.Select(n => $"{n.Id.Item}:{n.Name}={n.Value}"));

    [Fact]
    public void WithoutTheProviderItIsAnUnknownView()
    {
        Assert.True(_automation.Unregister(typeof(THexView)));
        Show(new SyntheticSource(1000));
        Assert.Equal(AutomationRole.Unknown, Node().Role);
        Assert.Empty(Node().Children);
    }

    [Fact]
    public void SharedWithAToolItTellsTheSameAndNoByte()
    {
        Show(new SyntheticSource(100_000, _ => (byte)'Z'));
        var tool = new TAutomation(_app);
        Assert.Equal(AutomationRole.Unknown, tool.Capture(_view).Root.Role);   // the application registered it for itself only
        _app.RegisterSharedAutomationProvider<THexView>(new HexViewAutomationProvider());
        AutomationNode theirs = tool.Capture(_view).Root;
        Assert.Equal((Node().Role, Node().Value, Items(Node())), (theirs.Role, theirs.Value, Items(theirs)));
        string all = string.Join("|", tool.Capture().Root.DescendantsAndSelf().Select(n => $"{n}{n.Value}"));
        Assert.DoesNotContain("ZZ", all, StringComparison.Ordinal);
        Assert.DoesNotContain("5A", all, StringComparison.OrdinalIgnoreCase);
        // Its items are texts at a place, no objects of the view.
        Assert.Equal(AutomationStatus.Unsupported, tool.PerformVerified(theirs.Children[0], AutomationActions.Focus).Status);
        Assert.True(tool.PerformVerified(theirs, AutomationActions.Focus).Succeeded);
    }

    [Fact]
    public void ItTellsPlaceLengthAndStateAndNoByte()
    {
        Assert.Equal((AutomationRole.Custom, null, ""), (Node().Role, Node().Value, Items(Node())));
        Show(new SyntheticSource(100_000, _ => (byte)'Z'));
        Assert.Equal(("0", "length:Length=100000, state:State=Ready"), (Node().Value, Items(Node())));
        _view.ScrollToOffset(0x100);
        Settle();
        Assert.Equal("256", Node().Value);
        string all = string.Join("|", _automation.Capture().Root.DescendantsAndSelf().Select(n => $"{n}{n.Value}"));
        Assert.DoesNotContain("ZZ", all, StringComparison.Ordinal);
        Assert.DoesNotContain("5A", all, StringComparison.OrdinalIgnoreCase);
        Assert.False(_automation.Capture(_view).IsTruncated);
    }

    [Fact]
    public void ALengthThatIsNotKnownIsNamedSo()
    {
        Show(new SyntheticSource(10_000_000) { LengthIsKnown = false });
        AutomationNode length = Node().Children[0];
        Assert.Equal("Known length", length.Name);
        Assert.NotEqual("10000000", length.Value);
        Show(new SyntheticSource(100) { LengthIsKnown = false });
        Assert.Equal("length:Length=100, state:State=Ready", Items(Node()));      // the end was seen
        Show(new SyntheticSource(0));
        Assert.Equal("length:Length=0, state:State=Ready", Items(Node()));
    }

    [Fact]
    public void LoadingAndFailedReadsAreTold()
    {
        SynchronizationContext.SetSynchronizationContext(null);    // xUnit sets one after the constructor; see HexHarness
        var gated = new GatedSource(1000);
        Show(gated);
        Assert.Equal("Loading", Node().Children[1].Value);
        gated.Next().Completion.SetException(new IOException(@"C:\secret\path is locked"));
        Settle();
        Assert.Equal("Error", Node().Children[1].Value);
        Assert.DoesNotContain("secret", string.Join("|", Node().DescendantsAndSelf().Select(n => $"{n}{n.Value}")), StringComparison.Ordinal);
        Show(new SyntheticSource(1000));
        Assert.Equal("Ready", Node().Children[1].Value);
    }

    [Fact]
    public void FocusIsTheOnlyAction()
    {
        Show(new SyntheticSource(1000));
        AutomationNode node = Node();
        Assert.Equal(AutomationActions.Focus, node.Actions);
        Assert.All(node.Children, n => Assert.Equal(AutomationActions.None, n.Actions));
        Assert.Equal(AutomationResult.Success, _automation.PerformVerified(node, AutomationActions.Focus));
        Assert.True((_view.state & Views.sfFocused) != 0);
        foreach (AutomationActions action in new[] { AutomationActions.Invoke, AutomationActions.SetText, AutomationActions.Select })
        {
            Assert.Equal(AutomationStatus.Unsupported, _automation.Perform(node.Id, action, "0").Status);
            Assert.False(_automation.Perform(node.Children[0].Id, action, "0").Succeeded);
        }
        Assert.Equal(0, _view.TopOffset);
    }

    [Fact]
    public void AnItemCutByALimitIsNotTakenForAbsent()
    {
        Show(new SyntheticSource(1000));
        _automation.MaxItemsPerCollection = 1;
        AutomationSnapshot snapshot = _automation.Capture(_view);
        Assert.True(snapshot.IsTruncated);
        Assert.Equal(AutomationMatchStatus.Incomplete, snapshot.Resolve(new() { Name = "State" }).Status);
        _automation.MaxItemsPerCollection = 3;
        Assert.True(_automation.Capture(_view).Resolve(new() { Name = "State" }).IsFound);
    }
}
