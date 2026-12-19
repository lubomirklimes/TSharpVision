// TV20-R4a: an action does what it was asked for or says why not. Moving the focus runs application code; what that code
// closes, disables or changes must not turn the action into one on something else.
#pragma warning disable TSVAUTO001
using System;
using System.Collections.Generic;
using System.Linq;
using TSharpVision;
using TSharpVision.Automation;
using TSharpVision.Constants;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.Tests.Automation;

[Collection("NonParallel")]
public sealed class AutomationActionSafetyTests : IDisposable
{
    private readonly DriverScope _driver = new(100, 40);
    private readonly TProgram _app;
    private readonly TAutomation _automation;
    private readonly RecordingWindow _window = new(new TRect(1, 1, 60, 30), "Main");
    private readonly LeavingInput _first = new(new TRect(2, 1, 20, 2));

    public AutomationActionSafetyTests()
    {
        TEventQueue.Resume();
        TEventQueue.ClearPosted();
        THistoryList.Clear();
        _app = new TProgram();
        _automation = new TAutomation(_app);
        _window.Insert(_first);
        _app.DeskTop!.Insert(_window);
    }

    public void Dispose()
    {
        THistoryList.Clear();
        TView.EnableCommand(Command);
        _app.ShutDown();
        TEventQueue.ClearPosted();
        _driver.Dispose();
    }

    private const ushort Command = 210;   // one that can be disabled

    private sealed class RecordingWindow(TRect bounds, string title) : TWindow(bounds, title, Views.wnNoNumber)
    {
        public List<ushort> Commands { get; } = new();

        public override void HandleEvent(ref TEvent ev)
        {
            if (ev.What == Events.evCommand && ev.message.command is Command or 2101)
            {
                Commands.Add(ev.message.command);
                ClearEvent(ref ev);
                return;
            }
            base.HandleEvent(ref ev);
        }
    }

    // Runs application code when the focus leaves it: the window between an action's checks and its effect.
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

    private sealed class Names : TListViewer
    {
        public Names(TRect bounds, params string[] items) : base(bounds, 1, null, null)
        {
            options |= Views.ofSelectable;
            Items = items.ToList();
            SetRange(Items.Count);
        }

        public List<string> Items;
        public List<int> Opened { get; } = new();
        public override string GetText(int item, int maxChars) => item < Items.Count ? Items[item] : "";
        public override void SelectItem(int item) => Opened.Add(item);

        public void Replace(params string[] items)
        {
            Items = items.ToList();
            SetRange(Items.Count);
        }
    }

    private AutomationNode Node(TView view) => _automation.Capture(view).Root;

    private T Add<T>(T view) where T : TView
    {
        _window.Insert(view);
        _first.Select();
        return view;
    }

    private void Pump()
    {
        for (int i = 0; i < 6; i++)
        {
            TEvent ev = default;
            _app.GetEvent(ref ev);
            if (ev.What != Events.evNothing) _app.HandleEvent(ref ev);
        }
    }

    // ── between check and effect ──────────────────────────────────────────────

    [Theory]
    [InlineData("shrink")]
    [InlineData("reload")]
    [InlineData("reorder")]
    public void AListThatChangesWhileItTakesTheFocusOpensNothing(string change)
    {
        Names list = Add(new Names(new TRect(2, 3, 20, 9), "Alpha", "Beta", "Gamma"));
        AutomationId target = Node(list).Children[2].Id;
        _first.Leaving = () =>
        {
            if (change == "shrink") list.Replace("Alpha");
            else if (change == "reload") list.Replace("One", "Two", "Three");
            else list.Replace("Gamma", "Beta", "Alpha");
        };
        AutomationResult r = _automation.Perform(target, AutomationActions.Invoke);
        Assert.Equal(AutomationStatus.Refused, r.Status);
        Assert.Empty(list.Opened);

        // Nothing changes meanwhile: the action works.
        _first.Select();
        Assert.True(_automation.Perform(Node(list).Children[0].Id, AutomationActions.Invoke).Succeeded);
        Assert.Equal(new[] { 0 }, list.Opened);
    }

    // Loads more rows when its last one gets the focus.
    private sealed class GrowingNames(TRect bounds) : TListViewer(bounds, 1, null, null)
    {
        public List<int> Opened { get; } = new();
        public override string GetText(int item, int maxChars) => "row " + item;
        public override void SelectItem(int item) => Opened.Add(item);

        public override void FocusItem(int item)
        {
            base.FocusItem(item);
            if (item == range - 1 && range < 9) SetRange(range + 2);
        }
    }

    [Fact]
    public void AListThatLoadsMoreRowsOnTheWayStillOpensTheItem()
    {
        var list = new GrowingNames(new TRect(2, 3, 20, 9));
        list.options |= Views.ofSelectable;
        list.SetRange(3);
        Add(list);
        AutomationId last = Node(list).Children[2].Id;
        Assert.True(_automation.Perform(last, AutomationActions.Invoke).Succeeded);
        Assert.Equal(5, list.range);
        Assert.Equal(new[] { 2 }, list.Opened);
    }

    private sealed class SelfDisablingBoxes(TRect bounds) : TCheckBoxes(bounds, new TSItem("One", new TSItem("Two", null)))
    {
        public override void MovedTo(int item)
        {
            base.MovedTo(item);
            SetButtonState(1u << item, false);
        }
    }

    [Fact]
    public void AnOptionDisabledWhenItIsReachedIsNotMarked()
    {
        SelfDisablingBoxes boxes = Add(new SelfDisablingBoxes(new TRect(2, 3, 20, 5)));
        AutomationResult r = _automation.Perform(Node(boxes).Children[1].Id, AutomationActions.Toggle);
        Assert.Equal(AutomationStatus.Disabled, r.Status);
        Assert.Equal(0u, boxes.value);
    }

    [Fact]
    public void AComboBoxWhoseItemsShrinkMeanwhileIsRefusedInsteadOfThrowing()
    {
        TComboBox combo = Add(new TComboBox(new TRect(2, 3, 20, 4), new List<string> { "Red", "Green", "Blue" }));
        AutomationId target = Node(combo).Children[2].Id;
        int before = combo.SelectedIndex;
        _first.Leaving = () => combo.SetItems(new List<string> { "Red" });
        Assert.Equal(AutomationStatus.Refused, _automation.Perform(target, AutomationActions.Select).Status);
        Assert.NotEqual(2, combo.SelectedIndex);
        Assert.True(combo.SelectedIndex <= Math.Max(before, 0));
    }

    [Fact]
    public void ATargetThatIsClosedDisabledOrHiddenMeanwhileIsReportedAndNotWritten()
    {
        foreach ((Action<TInputLine> change, AutomationStatus status) in new (Action<TInputLine>, AutomationStatus)[]
        {
            (l => l.ShutDown(), AutomationStatus.Stale),
            (l => l.SetState(Views.sfDisabled, true), AutomationStatus.Disabled),
            (l => l.Hide(), AutomationStatus.Hidden),
        })
        {
            TInputLine line = Add(new TInputLine(new TRect(2, 3, 20, 4), 20));
            AutomationId target = Node(line).Id;
            _first.Leaving = () => change(line);
            AutomationResult r = _automation.Perform(target, AutomationActions.SetText, "typed");
            Assert.Equal(status, r.Status);
            Assert.Equal("", line.Data);
            if (!line.IsAsyncClosed) line.ShutDown();
        }
    }

    [Fact]
    public void FocusOnAViewThatIsClosedMeanwhileIsStale()
    {
        TInputLine line = Add(new TInputLine(new TRect(2, 3, 20, 4), 20));
        AutomationId target = Node(line).Id;
        _first.Leaving = () => line.ShutDown();
        Assert.Equal(AutomationStatus.Stale, _automation.Perform(target, AutomationActions.Focus).Status);
    }

    [Fact]
    public void AnOptionThatIsDisabledMeanwhileIsNotMarked()
    {
        TCheckBoxes boxes = Add(new TCheckBoxes(new TRect(2, 3, 20, 5), new TSItem("Read", new TSItem("Write", null))));
        AutomationId target = Node(boxes).Children[1].Id;
        _first.Leaving = () => boxes.SetButtonState(0b10, false);
        Assert.Equal(AutomationStatus.Disabled, _automation.Perform(target, AutomationActions.Toggle).Status);
        Assert.Equal(0u, boxes.value);
    }

    [Fact]
    public void ATreeNodeThatMovedMeanwhileIsNotReplacedByItsNeighbour()
    {
        var docs = new TNode("docs");
        var root = new TNode("root", docs, null, true);
        TOutline tree = Add(new TOutline(new TRect(2, 3, 30, 12), null, null, root));
        AutomationId target = Node(tree).Children[0].Children[0].Id;
        int before = tree.foc;
        _first.Leaving = () =>
        {
            root.childList = new TNode("src", null, docs, false);
            tree.Update();
        };
        Assert.Equal(AutomationStatus.Refused, _automation.Perform(target, AutomationActions.Select).Status);
        Assert.Equal(before, tree.foc);
    }

    // ── buttons, menus, commands ──────────────────────────────────────────────

    [Fact]
    public void AButtonInABackgroundWindowActsInItsOwnWindow()
    {
        TButton button = Add(new TButton(new TRect(2, 3, 12, 5), "~D~o", 2101, ButtonConstants.bfNormal));
        var front = new RecordingWindow(new TRect(20, 5, 70, 25), "Front");
        _app.DeskTop!.Insert(front);
        Assert.True(front.GetState(Views.sfActive));
        Assert.True(_automation.Perform(Node(button).Id, AutomationActions.Invoke).Succeeded);
        Pump();
        Assert.Equal(new ushort[] { 2101 }, _window.Commands);
        Assert.Empty(front.Commands);
    }

    [Fact]
    public void AButtonWhoseWindowCannotComeForwardIsRefused()
    {
        TButton button = Add(new TButton(new TRect(2, 3, 12, 5), "~D~o", 2101, ButtonConstants.bfNormal));
        var front = new RecordingWindow(new TRect(20, 5, 70, 25), "Front");
        front.options |= Views.ofValidate;
        var guarded = new TInputLine(new TRect(2, 2, 20, 3), 10) { Validator = new Never() };
        guarded.options |= Views.ofValidate;
        front.Insert(guarded);
        _app.DeskTop!.Insert(front);
        guarded.Select();
        AutomationResult r = _automation.Perform(Node(button).Id, AutomationActions.Invoke);
        Assert.Equal(AutomationStatus.Refused, r.Status);
        Pump();
        Assert.Empty(_window.Commands);
        Assert.Empty(front.Commands);
    }

    private sealed class Never : TValidator
    {
        public override bool IsValid(string? s) => false;
        public override void Error() { }
    }

    [Fact]
    public void AButtonWhoseCommandWasJustDisabledDoesNotFire()
    {
        TButton button = Add(new TButton(new TRect(2, 3, 12, 5), "~D~o", Command, ButtonConstants.bfNormal));
        AutomationId target = Node(button).Id;
        TView.DisableCommand(Command);
        Assert.Equal(AutomationStatus.Disabled, _automation.Perform(target, AutomationActions.Invoke).Status);
        TView.EnableCommand(Command);
        Pump();
        Assert.Empty(_window.Commands);
        Assert.True(_automation.Perform(target, AutomationActions.Invoke).Succeeded);
        Pump();
        Assert.Equal(new[] { Command }, _window.Commands);
    }

    [Fact]
    public void AMenuSeparatorIsNoItem()
    {
        var menu = new TMenuBar(new TRect(0, 0, 40, 1), new TMenu(new TMenuItem("~F~ile", Keys.kbNoKey, new TMenu(
            new TMenuItem("~O~pen", 2101, Keys.kbNoKey, 0, null, TMenuItem.NewLine())))));
        _app.Insert(menu);
        var separator = new AutomationId(Node(menu).Id.View, "0/1");
        Assert.Equal(AutomationStatus.NotFound, _automation.Perform(separator, AutomationActions.Invoke).Status);
    }

    [Fact]
    public void InvokingAHistoryEntryTakesIt()
    {
        THistoryList.Add(7, "older");
        THistoryList.Add(7, "newer");
        THistory history = Add(new THistory(new TRect(20, 1, 23, 2), _first, 7));
        _first.Select();
        AutomationStatus? status = null;
        _app.Post(() =>
        {
            AutomationNode list = _automation.Capture().Find(AutomationRole.ListBox)!;
            status = _automation.Perform(list.Children.Single(c => c.Name == "older").Id, AutomationActions.Invoke).Status;
        });
        TEvent down = default;
        down.What = Events.evKeyDown;
        down.keyDown.keyCode = Keys.kbDown;
        history.HandleEvent(ref down);
        Assert.Equal(AutomationStatus.Success, status);
        Assert.Equal("older", _first.Data);
    }

    // ── arguments, names, providers ───────────────────────────────────────────

    [Theory]
    [InlineData("a\nb")]
    [InlineData("a\tb")]
    [InlineData("a\0b")]
    [InlineData("\u001b[2J")]
    [InlineData("a\u2028b")]
    [InlineData("\u0085")]
    public void TextThatCannotBeTypedIsInvalid(string text)
    {
        TInputLine line = Add(new TInputLine(new TRect(2, 3, 20, 4), 20));
        TComboBox combo = Add(new TComboBox(new TRect(2, 5, 20, 6), new List<string> { "one" }, editable: true));
        foreach (TView view in new TView[] { line, combo })
        {
            AutomationResult r = _automation.Perform(Node(view).Id, AutomationActions.SetText, text);
            Assert.Equal(AutomationStatus.InvalidArgument, r.Status);
            Assert.DoesNotContain(text, r.Message);
        }
        Assert.Equal("", line.Data);
    }

    [Fact]
    public void SurrogatePairsAreTextAndTheirHalvesAreNot()
    {
        TInputLine line = Add(new TInputLine(new TRect(2, 3, 20, 4), 20));
        AutomationId target = Node(line).Id;
        Assert.True(_automation.Perform(target, AutomationActions.SetText, "ok \U0001F600 \u017elu\u0165").Succeeded);
        Assert.Equal("ok \U0001F600 \u017elu\u0165", line.Data);
        foreach (string half in new[] { "x\uD83D", "\uDE00x", "\uD83D\uD83D\uDE00" })
            Assert.Equal(AutomationStatus.InvalidArgument, _automation.Perform(target, AutomationActions.SetText, half).Status);
        Assert.Equal("ok \U0001F600 \u017elu\u0165", line.Data);
    }

    [Fact]
    public void ATildeIsPartOfANameWhereTheControlDrawsIt()
    {
        Names list = Add(new Names(new TRect(2, 3, 20, 9), "BACKUP~1.TXT", "~$draft"));
        AutomationNode node = Node(list);
        Assert.Equal(new[] { "BACKUP~1.TXT", "~$draft" }, node.Children.Select(c => c.Name));
        Assert.Equal("BACKUP~1.TXT", node.Value);
        Assert.Equal("a~b~c", Node(Add(new TStaticText(new TRect(2, 10, 20, 11), "a~b~c"))).Name);
        Assert.Equal("Name", Node(Add(new TLabel(new TRect(2, 11, 20, 12), "~N~ame", list))).Name);
    }

    private sealed class DescribeOnly : AutomationProvider
    {
        public override void Describe(TView view, AutomationNodeBuilder node) => node.Role = AutomationRole.Custom;
    }

    [Fact]
    public void AProviderThatOnlyDescribesKeepsTheOfferedFocus()
    {
        TInputLine line = Add(new TInputLine(new TRect(2, 3, 20, 4), 20));
        _automation.Register<TInputLine>(new DescribeOnly());
        AutomationNode node = Node(line);
        Assert.Equal(AutomationActions.Focus, node.Actions);
        Assert.True(_automation.Perform(node.Id, AutomationActions.Focus).Succeeded);
        Assert.True(line.GetState(Views.sfFocused));
        Assert.Equal(AutomationStatus.Unsupported, _automation.Perform(node.Id, AutomationActions.SetText, "x").Status);
    }
}
