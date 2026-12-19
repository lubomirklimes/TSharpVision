// TV20-R4c.3: providers an application shares with every TAutomation of its program, and what stays private.
#pragma warning disable TSVAUTO001
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using TSharpVision;
using TSharpVision.Automation;
using TSharpVision.Constants;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.Tests.Automation;

[Collection("NonParallel")]
public sealed class AutomationSharedProviderTests : IDisposable
{
    private readonly DriverScope _driver = new(100, 40);
    private readonly TProgram _app;
    private readonly TAutomation _application, _tool;   // the application's own instance and that of a tool, made before anything is shared
    private readonly TWindow _window = new(new TRect(1, 1, 60, 30), "Main", Views.wnNoNumber);
    private readonly LeavingInput _first = new(new TRect(2, 1, 20, 2));

    public AutomationSharedProviderTests()
    {
        TEventQueue.Resume();
        TEventQueue.ClearPosted();
        _app = new TProgram();
        _application = new TAutomation(_app);
        _tool = new TAutomation(_app);
        _window.Insert(_first);
        _app.DeskTop!.Insert(_window);
    }

    public void Dispose()
    {
        _app.ShutDown();
        TEventQueue.ClearPosted();
        _driver.Dispose();
    }

    private sealed class LeavingInput(TRect bounds) : TInputLine(bounds, 20)
    {
        public Action? Leaving;

        public override void SetState(ushort aState, bool enable)
        {
            base.SetState(aState, enable);
            if (aState != Views.sfFocused || enable) return;
            Action? run = Leaving;
            Leaving = null;
            run?.Invoke();
        }
    }

    // A control the framework knows nothing of, with a derived one and one derived from that.
    private class Gauge : TView
    {
        public List<string> Marks { get; } = new() { "low", "half", "full" };
        public string? Chosen;
        public Gauge() : base(new TRect(2, 3, 20, 4)) => options |= Views.ofSelectable;
    }

    private class FineGauge : Gauge;

    private sealed class FinestGauge : FineGauge;

    private sealed class Marks(string name, object? held = null) : AutomationProvider
    {
        public readonly object? Held = held;
        public Exception? Fails;

        public override void Describe(TView view, AutomationNodeBuilder node)
        {
            node.Role = AutomationRole.Custom;
            node.Value = name;
            node.ItemCount = ((Gauge)view).Marks.Count;
            for (int i = 0; i < ((Gauge)view).Marks.Count; i++)
                if (node.AddItem(i.ToString(CultureInfo.InvariantCulture), AutomationRole.ListItem, "Mark") is { } item) item.Actions = AutomationActions.Invoke;
            if (Fails != null) throw Fails;
        }

        public override string? GetDataKey(TView view, string item) => ((Gauge)view).Marks.ElementAtOrDefault(int.Parse(item, CultureInfo.InvariantCulture));

        public override AutomationResult Perform(TView view, string? item, AutomationActions action, string? text)
        {
            if (Fails != null) throw Fails;
            if (item == null || action != AutomationActions.Invoke) return AutomationResult.Unsupported();
            view.Focus();
            if (CheckTarget(view) is { Succeeded: false } changed) return changed;
            ((Gauge)view).Chosen = GetDataKey(view, item);
            return AutomationResult.Success;
        }
    }

    private T Add<T>(T view) where T : TView
    {
        _window.Insert(view);
        _first.Select();
        return view;
    }

    private static string? DescribedBy(TAutomation automation, TView view) => automation.Capture(view).Root.Value;

    private static AutomationNode Mark(TAutomation automation, TView view, string key) =>
        automation.Capture(view).Root.Children.Single(n => n.DataKey == key);

    private static AutomationStatus Choose(TAutomation automation, AutomationNode node) =>
        automation.PerformVerified(node, AutomationActions.Invoke).Status;

    // ── what is private and what is shared ────────────────────────────────────

    [Fact]
    public void WhatAnInstanceRegistersStaysPrivate()
    {
        var gauge = Add(new Gauge());
        _application.Register<Gauge>(new Marks("own"));
        Assert.Equal("own", DescribedBy(_application, gauge));
        foreach (TAutomation other in new[] { _tool, new TAutomation(_app) })
        {
            AutomationNode node = other.Capture(gauge).Root;
            Assert.Equal((AutomationRole.Unknown, null, 0), (node.Role, node.Value, node.Children.Count));
        }
        Assert.False(_tool.Unregister(typeof(Gauge)));
        Assert.False(_app.UnregisterSharedAutomationProvider(typeof(Gauge)));
        Assert.Equal("own", DescribedBy(_application, gauge));
    }

    [Fact]
    public void ASharedProviderServesInstancesMadeBeforeAndAfterAndTheirVerifiedActions()
    {
        var gauge = Add(new Gauge());
        AutomationNode before = _tool.Capture(gauge).Root;
        _app.RegisterSharedAutomationProvider<Gauge>(new Marks("shared"));
        foreach (TAutomation automation in new[] { _application, _tool, new TAutomation(_app) })
        {
            gauge.Chosen = null;
            _first.Select();
            AutomationNode half = Mark(automation, gauge, "half");
            Assert.Equal(("shared", AutomationItemIdentity.Exact), (half.Parent!.Value, half.ItemIdentity));
            Assert.Equal(AutomationStatus.Success, Choose(automation, half));
            Assert.Equal("half", gauge.Chosen);
            gauge.Marks.Reverse(0, 2);
            Assert.Equal(AutomationStatus.Stale, Choose(automation, half));
            gauge.Marks.Reverse(0, 2);
        }
        // The view is the same, but what described it is not.
        Assert.Equal(AutomationStatus.Stale, _tool.PerformVerified(before, AutomationActions.Focus).Status);
    }

    [Fact]
    public void AProgramSharesNothingWithAnother()
    {
        var gauge = Add(new Gauge());
        _app.RegisterSharedAutomationProvider<Gauge>(new Marks("first program"));
        var other = new TProgram();
        try
        {
            var window = new TWindow(new TRect(1, 1, 40, 20), "Other", Views.wnNoNumber);
            var theirs = new Gauge();
            window.Insert(theirs);
            other.DeskTop!.Insert(window);
            var automation = new TAutomation(other);
            Assert.Equal(AutomationRole.Unknown, automation.Capture(theirs).Root.Role);
            Assert.False(other.UnregisterSharedAutomationProvider(typeof(Gauge)));
            other.RegisterSharedAutomationProvider<Gauge>(new Marks("second program"));   // no duplicate: another program
            Assert.Equal("second program", DescribedBy(automation, theirs));
            Assert.Equal("first program", DescribedBy(_tool, gauge));
            Assert.True(other.UnregisterSharedAutomationProvider(typeof(Gauge)));
            Assert.Equal("first program", DescribedBy(_tool, gauge));
        }
        finally { other.ShutDown(); }
    }

    // ── which provider serves a view ──────────────────────────────────────────

    // Registrations as "type=origin"; the view is always the most derived control.
    [Theory]
    [InlineData("", null)]
    [InlineData("S:Gauge", "S:Gauge")]
    [InlineData("L:Gauge", "L:Gauge")]
    [InlineData("L:Gauge S:Gauge", "L:Gauge")]
    [InlineData("L:FinestGauge S:FinestGauge", "L:FinestGauge")]
    [InlineData("L:Gauge S:FineGauge", "S:FineGauge")]
    [InlineData("S:Gauge L:FineGauge", "L:FineGauge")]
    [InlineData("L:TView S:Gauge", "S:Gauge")]
    [InlineData("S:TView L:Gauge", "L:Gauge")]
    [InlineData("L:Gauge S:FineGauge L:FineGauge", "L:FineGauge")]
    [InlineData("S:Gauge L:Gauge S:FinestGauge", "S:FinestGauge")]
    public void TheMostDerivedTypeDecidesAndThenTheInstanceItself(string registrations, string? expected)
    {
        var gauge = Add(new FinestGauge());
        Type[] types = [typeof(TView), typeof(Gauge), typeof(FineGauge), typeof(FinestGauge)];
        string[] all = registrations.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (string[] order in new[] { all, all.Reverse().ToArray() })                   // the order of registering means nothing
        {
            foreach (string one in order)
            {
                Type type = types.Single(t => t.Name == one[2..]);
                if (one[0] == 'L') _tool.Register(type, new Marks(one)); else _app.RegisterSharedAutomationProvider(type, new Marks(one));
            }
            Assert.Equal(expected, DescribedBy(_tool, gauge));
            // Another instance knows only what is shared.
            Assert.Equal(all.Where(r => r[0] == 'S').OrderByDescending(r => Array.FindIndex(types, t => t.Name == r[2..])).FirstOrDefault(), DescribedBy(_application, gauge));
            foreach (Type type in types)
            {
                _tool.Unregister(type);
                _app.UnregisterSharedAutomationProvider(type);
            }
        }
    }

    [Fact]
    public void ASharedProviderReplacesTheBuiltInDescriptionOfACoreControl()
    {
        var button = Add(new TButton(new TRect(2, 6, 12, 8), "OK", Views.cmOK, 0));
        _app.RegisterSharedAutomationProvider<TButton>(new Silent());
        Assert.Equal(AutomationRole.Custom, _tool.Capture(button).Root.Role);
        _tool.Register<TButton>(new BuiltInAutomationProvider());                          // a tool can have the original back, for itself
        Assert.Equal(AutomationRole.Button, _tool.Capture(button).Root.Role);
        Assert.Equal(AutomationRole.Custom, _application.Capture(button).Root.Role);
    }

    private sealed class Silent : AutomationProvider
    {
        public override void Describe(TView view, AutomationNodeBuilder node) => node.Role = AutomationRole.Custom;
    }

    // ── twice, replaced, taken away ───────────────────────────────────────────

    [Fact]
    public void ATypeIsSharedOnceAndWrongArgumentsAreRefused()
    {
        var gauge = Add(new Gauge());
        var provider = new Marks("one");
        _app.RegisterSharedAutomationProvider(typeof(Gauge), provider);
        Assert.Throws<InvalidOperationException>(() => _app.RegisterSharedAutomationProvider<Gauge>(new Marks("two")));
        Assert.Throws<InvalidOperationException>(() => _app.RegisterSharedAutomationProvider<Gauge>(provider));   // the same one neither
        Assert.Equal("one", DescribedBy(_tool, gauge));
        _app.RegisterSharedAutomationProvider<FineGauge>(provider);                        // one provider may serve several types
        _tool.Register<Gauge>(provider);                                                 // and an instance may have its own registration
        Assert.Throws<InvalidOperationException>(() => _tool.Register<Gauge>(provider));

        Assert.Throws<ArgumentException>(() => _app.RegisterSharedAutomationProvider(typeof(string), provider));
        Assert.Throws<ArgumentNullException>(() => _app.RegisterSharedAutomationProvider(null!, provider));
        Assert.Throws<ArgumentNullException>(() => _app.RegisterSharedAutomationProvider<TView>(null!));
        Assert.Throws<ArgumentNullException>(() => ((TProgram)null!).RegisterSharedAutomationProvider<TView>(provider));
        Assert.Throws<ArgumentNullException>(() => _app.UnregisterSharedAutomationProvider(null!));
        Assert.Throws<ArgumentNullException>(() => ((TProgram)null!).UnregisterSharedAutomationProvider(typeof(TView)));
    }

    [Fact]
    public void AReplacedOrRemovedProviderMakesItsNodesStaleForEveryInstance()
    {
        var gauge = Add(new Gauge());
        _app.RegisterSharedAutomationProvider<Gauge>(new Marks("old"));
        var nodes = new[] { _application, _tool }.Select(a => (Automation: a, Item: Mark(a, gauge, "half"), View: a.Capture(gauge).Root)).ToArray();

        Assert.False(_app.UnregisterSharedAutomationProvider(typeof(TView)));              // exactly the type
        Assert.True(_app.UnregisterSharedAutomationProvider(typeof(Gauge)));
        Assert.False(_app.UnregisterSharedAutomationProvider(typeof(Gauge)));
        AllStale();
        Assert.Null(DescribedBy(_tool, gauge));

        _app.RegisterSharedAutomationProvider<Gauge>(new Marks("old"));                    // an equal one is another one
        AllStale();
        Assert.Null(gauge.Chosen);
        Assert.Equal(AutomationStatus.Success, Choose(_tool, Mark(_tool, gauge, "half")));

        void AllStale() => Assert.All(nodes, n =>
        {
            Assert.Equal(AutomationStatus.Stale, Choose(n.Automation, n.Item));
            Assert.Equal(AutomationStatus.Stale, n.Automation.PerformVerified(n.View, AutomationActions.Focus).Status);
        });
    }

    [Fact]
    public void AProviderTakenAwayDuringAnActionIsNoticedBeforeTheEffect()
    {
        var gauge = Add(new Gauge());
        _app.RegisterSharedAutomationProvider<Gauge>(new Marks("shared"));
        AutomationNode half = Mark(_tool, gauge, "half");
        _first.Leaving = () => _app.UnregisterSharedAutomationProvider(typeof(Gauge));
        Assert.Equal(AutomationStatus.Stale, Choose(_tool, half));
        Assert.Null(gauge.Chosen);
    }

    [Fact]
    public void ARegistrationOfTheInstanceTakesOverAndGivesBack()
    {
        var gauge = Add(new Gauge());
        var shared = new Marks("shared");
        _app.RegisterSharedAutomationProvider<Gauge>(shared);
        AutomationNode half = Mark(_tool, gauge, "half");
        _tool.Register<Gauge>(new Marks("own"));
        Assert.Equal(AutomationStatus.Stale, Choose(_tool, half));                         // another provider serves the view now
        Assert.Equal(("own", "shared"), (DescribedBy(_tool, gauge), DescribedBy(_application, gauge)));
        Assert.True(_tool.Unregister(typeof(Gauge)));
        Assert.Equal("shared", DescribedBy(_tool, gauge));
        Assert.Equal(AutomationStatus.Success, Choose(_tool, half));                       // the one that described it serves it again

        _tool.Register<Gauge>(shared);                                                   // the same object, by another way
        Assert.Equal(AutomationStatus.Success, Choose(_tool, half));
        Assert.True(_app.UnregisterSharedAutomationProvider(typeof(Gauge)));               // the instance keeps its own registration
        Assert.Equal(("shared", null), (DescribedBy(_tool, gauge), DescribedBy(_application, gauge)));
    }

    // ── what instances do not share ───────────────────────────────────────────

    [Fact]
    public void InstancesKeepTheirOwnLimitsNumbersAndSnapshots()
    {
        var gauge = Add(new Gauge());
        _app.RegisterSharedAutomationProvider<Gauge>(new Marks("shared"));
        _tool.MaxItemsPerCollection = 1;
        AutomationNode small = _tool.Capture(gauge).Root, whole = _application.Capture(gauge).Root;
        Assert.Equal((1, 3), (small.Children.Count, whole.Children.Count));
        Assert.True(small.Has(AutomationStates.Truncated));
        Assert.False(whole.Has(AutomationStates.Truncated));
        Assert.Equal(200, _application.MaxItemsPerCollection);

        Assert.NotEqual(small.Id.View, whole.Id.View);
        Assert.Equal(AutomationStatus.NotFound, _tool.Perform(whole.Id, AutomationActions.Focus).Status);
        Assert.Equal(AutomationStatus.Stale, Choose(_tool, whole.Children[1]));             // a node of the other one, shared provider or not
        Assert.Null(gauge.Chosen);
        Assert.Equal(AutomationStatus.Success, Choose(_application, whole.Children[1]));
    }

    // ── life time ─────────────────────────────────────────────────────────────

    [Fact]
    public void AutomationWithoutSharingMakesNoRegistry()
    {
        _application.Register<Gauge>(new Marks("own"));
        _application.Capture();
        Assert.False(_app.UnregisterSharedAutomationProvider(typeof(Gauge)));
        Assert.Null(AutomationProgramExtensions.SharedProvidersOf(_app));
    }

    [Fact]
    public void AnEndedProgramIsCollectedThoughItsProviderRefersToIt()
    {
        WeakReference[] objects = Abandoned();
        for (int i = 0; i < 10 && objects.Any(o => o.IsAlive); i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        Assert.All(objects, o => Assert.False(o.IsAlive));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private WeakReference[] Abandoned()
    {
        var program = new TProgram();
        var provider = new Marks("shared", program);                                    // the worst case: a cycle through the registry
        program.RegisterSharedAutomationProvider<Gauge>(provider);
        var window = new TWindow(new TRect(1, 1, 40, 20), "Gone", Views.wnNoNumber);
        var gauge = new Gauge();
        window.Insert(gauge);
        program.DeskTop!.Insert(window);
        var automation = new TAutomation(program);
        Assert.Equal("shared", DescribedBy(automation, gauge));
        program.ShutDown();
        TEventQueue.ClearPosted();
        return new[] { new WeakReference(program), new WeakReference(provider), new WeakReference(gauge), new WeakReference(automation) };
    }

    [Fact]
    public void AfterTheEndRegisteringIsHarmlessAndCapturingIsRefused()
    {
        var gauge = Add(new Gauge());
        _app.RegisterSharedAutomationProvider<Gauge>(new Marks("shared"));
        AutomationNode half = Mark(_tool, gauge, "half");
        _app.ShutDown();
        Assert.Equal(AutomationStatus.Stale, Choose(_tool, half));
        Assert.ThrowsAny<InvalidOperationException>(() => _tool.Capture(gauge));
        Assert.True(_app.UnregisterSharedAutomationProvider(typeof(Gauge)));
        _app.RegisterSharedAutomationProvider<Gauge>(new Marks("late"));
    }

    // ── failures and secrets ──────────────────────────────────────────────────

    [Fact]
    public void AFailureReachesOnlyTheOneWhoAskedAndNothingStaysBroken()
    {
        var gauge = Add(new Gauge());
        var shared = new Marks("shared");
        _app.RegisterSharedAutomationProvider<Gauge>(shared);
        AutomationNode half = Mark(_tool, gauge, "half");
        _application.Register<Gauge>(new Marks("own"));
        shared.Fails = new NotSupportedException("the provider failed");
        Assert.Same(shared.Fails, Assert.Throws<NotSupportedException>(() => _tool.Capture()));
        Assert.Same(shared.Fails, Assert.Throws<NotSupportedException>(() => Choose(_tool, half)));
        Assert.Equal("own", DescribedBy(_application, gauge));                            // it does not use the shared one
        shared.Fails = null;
        Assert.Equal(AutomationStatus.Success, Choose(_tool, half));
        Assert.Equal("shared", DescribedBy(_tool, gauge));
    }

    private sealed class Careless : BuiltInAutomationProvider
    {
        public bool Throws;
        public int Asked;

        public override void Describe(TView view, AutomationNodeBuilder node)
        {
            base.Describe(view, node);
            string text = ((TInputLine)view).Data;
            node.Name = node.Value = text;
            node.ItemCount = text.Length;
            node.AddItem("0", AutomationRole.Text, text);
            if (Throws) throw new FormatException("cannot describe " + text);
        }

        public override string? GetDataKey(TView view, string item) { Asked++; return ((TInputLine)view).Data; }

        public override AutomationResult Perform(TView view, string? item, AutomationActions action, string? text) =>
            Throws ? throw new FormatException("cannot set " + ((TInputLine)view).Data) : new(AutomationStatus.Refused, "it is " + ((TInputLine)view).Data);
    }

    [Fact]
    public void ASharedProviderCannotTellAMaskedText()
    {
        const string Secret = "hunter2";
        var careless = new Careless();
        _app.RegisterSharedAutomationProvider<TInputLine>(careless);
        _first.SetData(Secret);
        Assert.Equal(Secret, _tool.Capture(_first).Root.Value);                          // it is this provider that is asked
        AutomationNode item = _tool.Capture(_first).Root.Children[0];
        Assert.Equal(AutomationItemIdentity.Exact, item.ItemIdentity);
        _first.PasswordChar = '*';
        careless.Asked = 0;
        foreach (TAutomation automation in new[] { _tool, _application })
        {
            AutomationNode node = automation.Capture(_first).Root;
            Assert.True(node.Has(AutomationStates.Password));
            Assert.Equal((null, null, null, 0), (node.Name, node.Value, node.ItemCount, node.Children.Count));
            Assert.DoesNotContain(Secret, automation.PerformVerified(node, AutomationActions.SetText, "x").ToString(), StringComparison.Ordinal);
            careless.Throws = true;
            foreach (Action act in new Action[] { () => automation.Capture(), () => automation.PerformVerified(node, AutomationActions.SetText, "x") })
                Assert.DoesNotContain(Secret, Assert.Throws<InvalidOperationException>(act).ToString(), StringComparison.Ordinal);
            careless.Throws = false;
        }
        Assert.Equal(AutomationStatus.Stale, _tool.PerformVerified(item, AutomationActions.Invoke).Status);   // it could be verified once
        Assert.Equal(0, careless.Asked);
    }

    // ── threads ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task ItMayBeSharedAndTakenAwayFromAnotherThreadWhileTheProgramIsCaptured()
    {
        var gauge = Add(new Gauge());
        using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        Task other = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                _app.RegisterSharedAutomationProvider<Gauge>(new Marks("shared"));
                Assert.True(_app.UnregisterSharedAutomationProvider(typeof(Gauge)));
            }
        });
        while (!other.IsCompleted) Assert.Contains(DescribedBy(_tool, gauge), new[] { null, "shared" });
        await other;
        Assert.Null(DescribedBy(_tool, gauge));
    }

    private sealed class Acting : AutomationProvider
    {
        public int Acted;
        public override void Describe(TView view, AutomationNodeBuilder node) => node.AddItem("0", AutomationRole.ListItem, "Item");
        public override string? GetDataKey(TView view, string item) => "key";
        public override AutomationResult Perform(TView view, string? item, AutomationActions action, string? text) { Acted++; return AutomationResult.Success; }
    }

    // One lookup said who acts and another who had described the item, so a change in between let the wrong one act.
    [Theory, InlineData(false), InlineData(true)]
    public async Task AVerifiedActionIsNeverDoneByAProviderThatDidNotDescribeTheItem(bool shared)
    {
        var gauge = Add(new Gauge());
        Acting right = new(), wrong = new();
        Exchange(right);
        AutomationNode item = Assert.Single(_tool.Capture(gauge).Root.Children);
        using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        Task other = Task.Run(() => { while (!stop.IsCancellationRequested) { Exchange(wrong); Exchange(right); } });
        int done = 0;
        while (!other.IsCompleted)
        {
            AutomationStatus status = _tool.PerformVerified(item, AutomationActions.Invoke).Status;
            Assert.Contains(status, new[] { AutomationStatus.Success, AutomationStatus.Stale });
            if (status == AutomationStatus.Success) done++;
        }
        await other;
        Assert.Equal(0, wrong.Acted);
        Assert.Equal(done, right.Acted);

        void Exchange(AutomationProvider provider)
        {
            if (shared)
            {
                _app.UnregisterSharedAutomationProvider(typeof(Gauge));
                _app.RegisterSharedAutomationProvider<Gauge>(provider);
            }
            else
            {
                _tool.Unregister(typeof(Gauge));
                _tool.Register<Gauge>(provider);
            }
        }
    }

    private static readonly Type[] s_types =
        typeof(TView).Assembly.GetTypes().Where(t => t.IsPublic && t.IsSubclassOf(typeof(TView))).Take(16).ToArray();

    // The first registrations of a program race for its registry, the others for its content; none may be lost.
    [Fact]
    public async Task RegistrationsFromManyThreadsAreAllKept()
    {
        Assert.Equal(16, s_types.Length);
        for (int round = 0; round < 40; round++)
        {
            using var app = new TProgram();
            using var start = new Barrier(s_types.Length);
            await Task.WhenAll(s_types.Select(type => Task.Factory.StartNew(() =>
            {
                start.SignalAndWait();
                app.RegisterSharedAutomationProvider(type, new Acting());
            }, TaskCreationOptions.LongRunning)));
            Assert.All(s_types, type => Assert.True(app.UnregisterSharedAutomationProvider(type), type.Name));
        }
    }

    [Fact]
    public async Task ManyWritersAndACaptureDoNotDisturbEachOther()
    {
        var gauge = Add(new Gauge());
        _app.RegisterSharedAutomationProvider<Gauge>(new Marks("shared"));
        using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        Task others = Task.WhenAll(s_types.Take(6).Select(type => Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                _app.RegisterSharedAutomationProvider(type, new Acting());
                Assert.True(_app.UnregisterSharedAutomationProvider(type));
            }
        })));
        while (!others.IsCompleted) Assert.Equal("shared", DescribedBy(_tool, gauge));
        await others;
    }
}
