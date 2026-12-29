// TV20-R4b.2: names the application gives its views (SetAutomationName), and how long they live.
#pragma warning disable TSVAUTO001
using System;
using System.Linq;
using System.Runtime.CompilerServices;
using TSharpVision;
using TSharpVision.Automation;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.Tests.Automation;

[Collection("NonParallel")]
public sealed class AutomationNameTests : IDisposable
{
    private readonly DriverScope _driver = new(80, 25);
    private readonly TProgram _app;
    private readonly TAutomation _automation;
    private readonly TWindow _window = new(new TRect(1, 1, 60, 20), "Main", 0);

    public AutomationNameTests()
    {
        TEventQueue.Resume();
        TEventQueue.ClearPosted();
        _app = new TProgram();
        _automation = new TAutomation(_app);
        _app.DeskTop!.Insert(_window);
    }

    public void Dispose()
    {
        _app.ShutDown();
        TEventQueue.ClearPosted();
        _driver.Dispose();
    }

    private static Relabeled Button(string title) => new(title);

    private sealed class Relabeled(string title) : TButton(new TRect(2, 2, 16, 4), title, 200, 0)
    {
        public void Relabel(string text) => Title = text;
    }

    [Fact]
    public void ANameIsAssignedBeforeInsertionChangedAndTakenAway()
    {
        TButton button = Button("~L~ogin");
        Assert.Null(button.GetAutomationName());
        button.SetAutomationName("login.submit");                  // no TAutomation knows the view yet
        _window.Insert(button);
        AutomationSnapshot first = _automation.Capture();
        AutomationNode node = first.Find(AutomationRole.Button)!;
        Assert.Equal("login.submit", node.AssignedName);
        Assert.Equal("Login", node.Name);
        Assert.Equal(nameof(Relabeled), node.TypeName);

        button.SetAutomationName("login.go");
        Assert.Equal("login.go", _automation.Capture(button).Root.AssignedName);
        button.SetAutomationName(null);
        button.SetAutomationName(null);
        Assert.Null(_automation.Capture(button).Root.AssignedName);
        Assert.Null(button.GetAutomationName());
        Assert.Equal("login.submit", node.AssignedName);           // the snapshot is what it was
        Assert.Same(node, first.Resolve(new() { AssignedName = "login.submit" }).Node);
        Assert.Equal(node.Id, _automation.Capture(button).Root.Id); // the name has no part in the identity
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \t")]
    public void AnEmptyNameIsRefusedAndTheOldOneStays(string name)
    {
        TButton button = Button("OK");
        button.SetAutomationName("ok");
        Assert.Throws<ArgumentException>(() => button.SetAutomationName(name));
        Assert.Equal("ok", button.GetAutomationName());
        Assert.Throws<ArgumentNullException>(() => ((TView)null!).SetAutomationName("x"));
        Assert.Throws<ArgumentNullException>(() => ((TView)null!).GetAutomationName());
    }

    [Fact]
    public void ANameBelongsToOneObjectAndSurvivesRelabelingAndReinsertion()
    {
        Relabeled one = Button("Save"), two = Button("Save");
        one.SetAutomationName("save");
        _window.Insert(one);
        _window.Insert(two);
        Assert.Null(two.GetAutomationName());
        one.Relabel("Uložit");                                     // another language
        _window.Remove(one);
        _window.Insert(one);
        AutomationNode node = _automation.Capture().Resolve(new() { AssignedName = "save" }).Node!;
        Assert.Equal("Uložit", node.Name);
        Assert.Equal(_automation.Capture(one).Root.Id, node.Id);
    }

    [Fact]
    public void EveryAutomationInstanceSeesTheSameNameAndItemsHaveNone()
    {
        var boxes = new TCheckBoxes(new TRect(2, 5, 30, 7), new TSItem("One", new TSItem("Two", null)));
        boxes.SetAutomationName("options");
        _window.Insert(boxes);
        foreach (TAutomation automation in new[] { _automation, new TAutomation(_app) })
        {
            AutomationNode node = automation.Capture().Resolve(new() { AssignedName = "options" }).Node!;
            Assert.Equal(2, node.Children.Count);
            Assert.All(node.Children, item => Assert.Null(item.AssignedName));
        }
    }

    [Fact]
    public void ProvidersNeitherSetNorHideAName()
    {
        _automation.Register<TButton>(new Silent());
        TButton button = Button("OK");
        button.SetAutomationName("ok");
        _window.Insert(button);
        Assert.Equal("ok", _automation.Capture(button).Root.AssignedName);
    }

    private sealed class Silent : AutomationProvider
    {
        public override void Describe(TView view, AutomationNodeBuilder node) { }
    }

    [Fact]
    public void ANameKeepsNoViewAliveNeitherNamedNorCapturedNorRemoved()
    {
        WeakReference[] views = Make();
        for (int i = 0; i < 10 && views.Any(v => v.IsAlive); i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        Assert.All(views, v => Assert.False(v.IsAlive));

        [MethodImpl(MethodImplOptions.NoInlining)]
        WeakReference[] Make()
        {
            TButton never = Button("A"), removed = Button("B");
            never.SetAutomationName("a");
            removed.SetAutomationName("b");
            _window.Insert(removed);
            Assert.True(_automation.Capture().Resolve(new() { AssignedName = "b" }).IsFound);
            _window.Remove(removed);
            Assert.Equal(AutomationMatchStatus.NotFound, _automation.Capture().Resolve(new() { AssignedName = "b" }).Status);
            return new[] { new WeakReference(never), new WeakReference(removed) };
        }
    }
}
