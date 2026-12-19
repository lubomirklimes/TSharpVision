// TV20-R4b.1: Focused, Current, Selected and Checked are four things; the snapshot names the modal view that blocks
// actions; a capture inside a capture is rejected and leaves nothing behind.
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
public sealed class AutomationStatesAndModalTests : IDisposable
{
    private const AutomationStates Kinds =
        AutomationStates.Focused | AutomationStates.Current | AutomationStates.Selected | AutomationStates.Checked;

    private readonly DriverScope _driver = new(100, 40);
    private readonly TProgram _app;
    private readonly TAutomation _automation;
    private readonly TWindow _window = new(new TRect(1, 1, 60, 30), "Main", Views.wnNoNumber);
    private readonly TInputLine _first = new(new TRect(2, 1, 20, 2), 20);

    public AutomationStatesAndModalTests()
    {
        TEventQueue.Resume();
        TEventQueue.ClearPosted();
        _app = new TProgram();
        _automation = new TAutomation(_app);
        _window.Insert(_first);
        _app.DeskTop!.Insert(_window);
    }

    public void Dispose()
    {
        _app.ShutDown();
        TEventQueue.ClearPosted();
        _driver.Dispose();
    }

    private Exception? _failure;

    // Runs in the loop of the modal view opened next. A failure ends that loop and is thrown by Rethrow, so no test hangs.
    private void InLoop(Action run) => _app.Post(() =>
    {
        try { run(); }
        catch (Exception ex)
        {
            _failure ??= ex;
            (TView.ModalTopView as TGroup)?.EndModal(Views.cmCancel);
        }
    });

    private void Rethrow()
    {
        if (_failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(_failure);
    }

    private T Add<T>(T view) where T : TView
    {
        _window.Insert(view);
        _first.Select();
        return view;
    }

    private AutomationStates[] States(TView view) =>
        _automation.Capture(view).Root.Children.Select(c => c.States & Kinds).ToArray();

    // ── states ────────────────────────────────────────────────────────────────

    [Fact]
    public void CurrentHasAFlagOfItsOwn()
    {
        Assert.Equal(1 << 14, (int)AutomationStates.Current);
        Assert.Equal(Enum.GetValues<AutomationStates>().Length, Enum.GetValues<AutomationStates>().Distinct().Count());
    }

    [Fact]
    public void ACheckBoxIsCurrentAndCheckedIndependently()
    {
        var boxes = Add(new TCheckBoxes(new TRect(32, 3, 50, 6), new TSItem("One", new TSItem("Two", new TSItem("Three", null)))));
        boxes.value = 0b110;
        boxes.sel = 1;
        Assert.Equal(new[] { AutomationStates.None, AutomationStates.Current | AutomationStates.Checked, AutomationStates.Checked }, States(boxes));
        boxes.Select();
        boxes.sel = 0;
        Assert.Equal(new[] { AutomationStates.Current | AutomationStates.Focused, AutomationStates.Checked, AutomationStates.Checked }, States(boxes));
    }

    [Fact]
    public void ARadioButtonThatIsChosenIsChecked()
    {
        var radio = Add(new TRadioButtons(new TRect(32, 3, 50, 5), new TSItem("One", new TSItem("Two", null))));
        radio.value = 1;
        radio.sel = 0;
        Assert.Equal(new[] { AutomationStates.Current, AutomationStates.Checked }, States(radio));
    }

    // A list that marks entries on its own, apart from the cursor, as TDirListBox does.
    private sealed class Marked : TListViewer
    {
        public Marked() : base(new TRect(2, 3, 20, 8), 1, null, null) => SetRange(3);
        public override string GetText(int item, int maxChars) => "Item " + item;
        public override bool IsSelected(int item) => item != 1;
    }

    [Fact]
    public void AListItemIsCurrentByTheCursorAndSelectedByTheListsOwnRule()
    {
        var list = Add(new Marked());
        list.FocusItem(1);
        Assert.Equal(new[] { AutomationStates.Selected, AutomationStates.Current, AutomationStates.Selected }, States(list));
        list.Select();
        list.FocusItem(2);
        Assert.Equal(new[] { AutomationStates.Selected, AutomationStates.None,
            AutomationStates.Selected | AutomationStates.Current | AutomationStates.Focused }, States(list));
    }

    [Fact]
    public void ATreeNodeIsCurrentWithAndWithoutTheFocus()
    {
        var tree = Add(new TOutline(new TRect(2, 3, 30, 12), null, null, new TNode("Root", new TNode("Leaf"), null)));
        tree.Focused(1);
        AutomationNode Leaf() => _automation.Capture(tree).Root.Children[0].Children[0];
        Assert.Equal(AutomationStates.Current | AutomationStates.Selected, Leaf().States & Kinds);
        tree.Select();
        Assert.Equal(AutomationStates.Current | AutomationStates.Selected | AutomationStates.Focused, Leaf().States & Kinds);
        Assert.False(_automation.Capture(tree).Root.Children[0].Has(AutomationStates.Current));
    }

    private sealed class Bar(TRect bounds, TMenu menu) : TMenuBar(bounds, menu)
    {
        public void Highlight(TMenuItem item) => Current = item;
    }

    [Fact]
    public void AMenuItemIsCurrentNotSelected()
    {
        var bar = new Bar(new TRect(0, 0, 40, 1),
            new TMenu(new TMenuItem("One", 300, Keys.kbNoKey) { Next = new TMenuItem("Two", 301, Keys.kbNoKey) }));
        _app.Insert(bar);
        Assert.Equal(new[] { AutomationStates.None, AutomationStates.None }, States(bar));
        bar.Highlight(bar.Menu!.Items!.Next!);
        Assert.Equal(new[] { AutomationStates.None, AutomationStates.Current }, States(bar));
        bar.state |= Views.sfFocused;
        Assert.Equal(new[] { AutomationStates.None, AutomationStates.Current | AutomationStates.Focused }, States(bar));
        bar.state &= unchecked((ushort)~Views.sfFocused);
        bar.ShutDown();
    }

    [Fact]
    public void TheChosenItemOfAComboBoxIsSelectedWhileTheHighlightOfItsDropDownIsCurrent()
    {
        var combo = Add(new TComboBox(new TRect(2, 14, 20, 15), new[] { "Red", "Green", "Blue" }));
        combo.SelectedIndex = 0;
        AutomationSnapshot? open = null;
        AutomationResult? field = null, item = null;
        InLoop(() =>
        {
            AutomationNode list = _automation.Capture().Find(AutomationRole.ListBox)!;
            _automation.Perform(list.Children[2].Id, AutomationActions.Select);
            open = _automation.Capture();
            field = _automation.Perform(open.Root.Find(AutomationRole.ComboBox)!.Id, AutomationActions.Focus);
            AutomationNode popup = open.Find(open.ModalView!.Value)!;
            item = _automation.Perform(popup.Id, AutomationActions.Collapse);
        });
        combo.OpenDropDown();
        Rethrow();
        AutomationNode box = open!.Root.Find(AutomationRole.ComboBox)!, highlight = open.Root.Find(AutomationRole.ListBox)!;
        Assert.Equal(new[] { AutomationStates.Selected, AutomationStates.None, AutomationStates.None }, box.Children.Select(c => c.States & Kinds));
        Assert.Equal("Blue", highlight.Children.Single(c => c.Has(AutomationStates.Current | AutomationStates.Focused)).Name);
        Assert.Equal(nameof(TComboBoxDropDown), open.Find(open.ModalView!.Value)!.TypeName);
        Assert.Equal(AutomationStatus.Blocked, field?.Status);
        Assert.Equal(AutomationStatus.Success, item?.Status);
        Assert.Equal(0, combo.SelectedIndex);
    }

    // ── the modal view ────────────────────────────────────────────────────────

    [Fact]
    public void TheSnapshotNamesTheTopModalViewAndActionsAgree()
    {
        Assert.Null(_automation.Capture().ModalView);
        var outer = new TDialog(new TRect(5, 5, 50, 25), "Outer");
        var outerInput = new TInputLine(new TRect(2, 2, 20, 3), 10);
        outer.Insert(outerInput);
        var inner = new TDialog(new TRect(10, 10, 45, 20), "Inner");
        var innerInput = new TInputLine(new TRect(2, 2, 20, 3), 10);
        inner.Insert(innerInput);
        var seen = new List<string>();

        void Look(string when)
        {
            AutomationSnapshot all = _automation.Capture();
            AutomationNode modal = all.Find(all.ModalView!.Value)!;
            Assert.True(modal.Has(AutomationStates.Modal));
            // A capture of a part names it as well, although its node lies outside.
            Assert.Equal(all.ModalView, _automation.Capture(_first).ModalView);
            foreach (AutomationNode input in all.FindAll(AutomationRole.InputLine))
            {
                bool inside = modal.DescendantsAndSelf().Contains(input);
                AutomationStatus status = _automation.Perform(input.Id, AutomationActions.Focus).Status;
                Assert.Equal(inside ? AutomationStatus.Success : AutomationStatus.Blocked, status);
            }
            seen.Add(when + " " + modal.Name);
        }

        InLoop(() =>
        {
            Look("first");
            InLoop(() => { Look("nested"); inner.EndModal(Views.cmCancel); });
            _app.DeskTop!.ExecView(inner);
            Look("back");
            outer.EndModal(Views.cmCancel);
        });
        _app.DeskTop!.ExecView(outer);
        Rethrow();
        Assert.Equal(new[] { "first Outer", "nested Inner", "back Outer" }, seen);
        Assert.Null(_automation.Capture().ModalView);
        Assert.Equal(AutomationStatus.Success, _automation.Perform(_automation.Capture(_first).Root.Id, AutomationActions.Focus).Status);
    }

    // ── recursive capture ─────────────────────────────────────────────────────

    private sealed class Capturing(Action again, bool catches) : AutomationProvider
    {
        public bool Off;
        public int Calls;

        public override void Describe(TView view, AutomationNodeBuilder node)
        {
            Calls++;
            node.Role = AutomationRole.Custom;
            if (Off) return;
            try { again(); }
            catch (InvalidOperationException ex) when (catches) { node.Value = ex.Message; }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACaptureInsideACaptureIsRejectedAndTheNextOneWorks(bool otherInstance)
    {
        TAutomation inner = otherInstance ? new TAutomation(_app) : _automation;
        var provider = new Capturing(() => inner.Capture(), catches: false);
        _automation.Register<TInputLine>(provider);
        if (otherInstance) inner.Register<TInputLine>(provider);
        Assert.Throws<InvalidOperationException>(() => _automation.Capture());
        Assert.Equal(1, provider.Calls);
        provider.Off = true;
        Assert.NotNull(_automation.Capture().Find(AutomationRole.Custom));
        Assert.NotNull(inner.Capture().Find(AutomationRole.Custom));
    }

    [Fact]
    public void AProviderThatCatchesTheRejectionDoesNotSpoilTheOuterCapture()
    {
        _automation.Register<TInputLine>(new Capturing(() => _automation.Capture(), catches: true));
        AutomationSnapshot ui = _automation.Capture();
        Assert.NotNull(ui.Find(AutomationRole.Custom)!.Value);
        Assert.Equal("Main", ui.Find(AutomationRole.Window)!.Name);
        Assert.NotNull(_automation.Capture());
    }

    [Fact]
    public void AnExceptionOfAProviderReachesTheCallerAndTheNextCaptureWorks()
    {
        var failure = new FormatException("mine");
        var provider = new Capturing(() => throw failure, catches: false);
        AutomationId known = _automation.Capture(_first).Root.Id;
        _automation.Register<TInputLine>(provider);
        Assert.Same(failure, Assert.Throws<FormatException>(() => _automation.Capture()));
        provider.Off = true;
        Assert.Equal(known, _automation.Capture(_first).Root.Id);      // identities survive a failed capture
        Assert.NotNull(new TAutomation(_app).Capture());
    }
}
