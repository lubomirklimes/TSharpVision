// TV20-R4a (R3d-5): a history never stores, returns or shows what was typed into a masked input line. The secrets are
// synthetic, and no assertion prints one.
#pragma warning disable TSVAUTO001
using System;
using System.IO;
using System.Linq;
using TSharpVision;
using TSharpVision.Automation;
using TSharpVision.Constants;
using TSharpVision.Semantics;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.Tests.Dialogs;

[Collection("NonParallel")]
public sealed class MaskedHistoryTests : IDisposable
{
    private const string Secret = "violet-anchor-93";
    private const ushort Id = 41;

    private readonly DriverScope _driver = new(80, 25);
    private readonly TProgram _app;

    public MaskedHistoryTests()
    {
        TEventQueue.Resume();
        TEventQueue.ClearPosted();
        THistoryList.Clear();
        _app = new TProgram();
    }

    public void Dispose()
    {
        THistoryList.Clear();
        _app.ShutDown();
        TEventQueue.ClearPosted();
        _driver.Dispose();
    }

    // Counts the lists that would open instead of running them.
    private sealed class ProbeHistory(TRect bounds, TInputLine link, ushort id) : THistory(bounds, link, id)
    {
        public int Opened;

        public override THistoryWindow InitHistoryWindow(TRect r)
        {
            Opened++;
            return null!;
        }
    }

    private sealed record Form(TDialog Dialog, TInputLine Line, TInputLine Other, ProbeHistory History, TButton Ok);

    private Form Open(char? mask, string text, ushort id = Id)
    {
        var dialog = new TDialog(new TRect(5, 3, 55, 15), "Form");
        var line = new TInputLine(new TRect(3, 2, 30, 3), 40) { PasswordChar = mask };
        var history = new ProbeHistory(new TRect(30, 2, 33, 3), line, id);
        var other = new TInputLine(new TRect(3, 4, 30, 5), 40);
        var ok = new TButton(new TRect(3, 8, 13, 10), "~O~K", Views.cmOK, ButtonConstants.bfDefault);
        dialog.Insert(line);
        dialog.Insert(history);
        dialog.Insert(other);
        dialog.Insert(ok);
        _app.DeskTop!.Insert(dialog);
        line.SetData(text);
        line.Select();
        return new Form(dialog, line, other, history, ok);
    }

    private static bool Stored(string text) =>
        Enumerable.Range(0, ushort.MaxValue + 1).Any(id =>
            Enumerable.Range(0, THistoryList.Count((ushort)id)).Any(i => THistoryList.Str((ushort)id, i).Contains(text, StringComparison.Ordinal)));

    private static void AssertNotStored() => Assert.False(Stored(Secret), "the masked text is in a history list");

    // Every way a history records: leaving the line, the OK button's broadcast, the mouse and the Down key.
    private void UseEverything(Form f)
    {
        f.Other.Select();
        f.Line.Select();
        f.Ok.Press();
        TEvent record = default;
        record.What = Events.evBroadcast;
        record.message.command = Views.cmRecordHistory;
        f.Dialog.HandleEvent(ref record);
        TEvent down = default;
        down.What = Events.evKeyDown;
        down.keyDown.keyCode = Keys.kbDown;
        f.Line.Select();
        f.Dialog.HandleEvent(ref down);
        TEvent mouse = default;
        mouse.What = Events.evMouseDown;
        mouse.mouse.buttons = 1;
        mouse.mouse.where = f.History.MakeGlobal(new TPoint(1, 0));
        f.History.HandleEvent(ref mouse);
    }

    [Fact]
    public void AnOrdinaryLineIsRecordedAndOpensItsListAsBefore()
    {
        Form f = Open(null, "ordinary");
        f.Other.Select();
        Assert.Equal("ordinary", THistoryList.Str(Id, 0));
        THistoryList.Clear();
        UseEverything(f);
        Assert.Equal(1, THistoryList.Count(Id));
        Assert.Equal("ordinary", THistoryList.Str(Id, 0));
        Assert.Equal(2, f.History.Opened);   // Down and the mouse
    }

    [Fact]
    public void AMaskedLineIsNeverRecordedAndItsListDoesNotOpen()
    {
        Form f = Open('*', Secret);
        UseEverything(f);
        AssertNotStored();
        Assert.Equal(0, THistoryList.Count(Id));
        Assert.Equal(0, f.History.Opened);
        Assert.True(f.Line.Data == Secret, "the line changed");
    }

    [Fact]
    public void AShowPasswordToggleDoesNotMakeTheTextRecordable()
    {
        Form f = Open('*', Secret);
        f.Line.PasswordChar = null;
        UseEverything(f);
        f.Line.PasswordChar = '*';
        UseEverything(f);
        AssertNotStored();
        Assert.Equal(0, f.History.Opened);
    }

    [Fact]
    public void EntriesOfOtherLinesWithTheSameIdAreKeptAndNotShownBesideAMaskedLine()
    {
        THistoryList.Add(Id, "from-another-dialog");
        Form masked = Open('*', Secret);
        UseEverything(masked);
        Assert.Equal(0, masked.History.Opened);
        Assert.Equal(1, THistoryList.Count(Id));
        Assert.Equal("from-another-dialog", THistoryList.Str(Id, 0));

        // An ordinary line with that ID goes on using the list.
        Form ordinary = Open(null, "new-entry");
        UseEverything(ordinary);
        Assert.True(new[] { "new-entry", "from-another-dialog" }
            .SequenceEqual(Enumerable.Range(0, THistoryList.Count(Id)).Select(i => THistoryList.Str(Id, i))), "the shared list changed");
        AssertNotStored();
    }

    [Fact]
    public void ADialogReadFromAStreamAndThenMaskedIsNotRecorded()
    {
        StreamableRegistration.RegisterAll();
        // The mask is not part of the stream format, so an application sets it after loading.
        var source = new TDialog(new TRect(5, 3, 55, 15), "Stored");
        var line = new TInputLine(new TRect(3, 2, 30, 3), 40);
        source.Insert(line);
        source.Insert(new THistory(new TRect(30, 2, 33, 3), line, Id));
        source.Insert(new TInputLine(new TRect(3, 4, 30, 5), 40));
        using var stream = new MemoryStream();
        new Opstream(stream).WritePointer(source).Flush();
        stream.Position = 0;
        var loaded = Assert.IsType<TDialog>(new Ipstream(stream).ReadPointer());
        _app.DeskTop!.Insert(loaded);

        THistory history = Descendants(loaded).OfType<THistory>().Single();
        TInputLine linked = history.Link!;
        linked.PasswordChar = '*';
        linked.SetData(Secret);
        linked.Select();
        Descendants(loaded).OfType<TInputLine>().Single(l => !ReferenceEquals(l, linked)).Select();
        TEvent record = default;
        record.What = Events.evBroadcast;
        record.message.command = Views.cmRecordHistory;
        loaded.HandleEvent(ref record);
        AssertNotStored();
    }

    [Fact]
    public void TheArrowBesideAMaskedLineLooksDisabledInBothPresentations()
    {
        Form ordinary = Open(null, "text", 1);
        (SemanticState enabledState, ushort enabledCell) = Arrow(ordinary);
        Assert.True((enabledState & SemanticState.Enabled) != 0);
        ordinary.Dialog.ShutDown();

        Form masked = Open('*', Secret, 1);
        (SemanticState state, ushort cell) = Arrow(masked);
        Assert.Equal(SemanticState.None, state & (SemanticState.Enabled | SemanticState.Highlighted));
        Assert.NotEqual(enabledCell, cell);
        masked.History.SetState(Views.sfDisabled, true);
        Assert.Equal(cell, Arrow(masked).Cell);   // the look of a disabled button
    }

    [Fact]
    public void TheArrowFollowsWhenALineOnScreenIsMaskedLater()
    {
        Form f = Open(null, "text", 1);
        _app.Redraw();
        TPoint at = f.History.MakeGlobal(new TPoint(1, 0));
        ushort before = RootScreenCopy.CopyRoot()[at.x, at.y].Attr;
        f.Line.PasswordChar = '*';
        ushort after = RootScreenCopy.CopyRoot()[at.x, at.y].Attr;
        Assert.NotEqual(before, after);
        Assert.Equal(Arrow(f).Cell, after);   // as a full redraw draws it
    }

    // The arrow's state for the styled renderer and the attribute of the cell the classic drawing wrote.
    private (SemanticState State, ushort Cell) Arrow(Form f)
    {
        SemanticSnapshot snapshot = SemanticCapture.Capture(_app);
        SemanticNode node = snapshot.Nodes.ToArray().Single(n => n.Role == SemanticRole.DropDownButton);
        SemanticPart part = snapshot.PartsOf(node).ToArray().Single();
        _app.Redraw();
        TPoint at = f.History.MakeGlobal(new TPoint(1, 0));
        return (part.State, RootScreenCopy.CopyRoot()[at.x, at.y].Attr);
    }

    [Fact]
    public void AutomationFindsNoSecretInTheDialogOrTheHistoryOfAnotherOne()
    {
        var automation = new TAutomation(_app);
        Form masked = Open('*', string.Empty);
        AutomationNode pin = automation.Capture().FindAll(AutomationRole.InputLine).Single(n => n.Has(AutomationStates.Password));
        Assert.True(automation.Perform(pin.Id, AutomationActions.SetText, Secret).Succeeded);
        UseEverything(masked);
        AssertNotStored();

        // What the list of an ordinary line with the same ID would offer.
        var window = new THistoryWindow(new TRect(1, 1, 30, 10), Id);
        _app.DeskTop!.Insert(window);
        Assert.False(automation.Capture().Root.DescendantsAndSelf().Any(n =>
            (n.Name ?? "").Contains(Secret, StringComparison.Ordinal) || (n.Value ?? "").Contains(Secret, StringComparison.Ordinal)),
            "automation exported the masked text");
        Assert.False(window.GetSelection().Contains(Secret, StringComparison.Ordinal), "the list returned the masked text");
    }

    private static System.Collections.Generic.IEnumerable<TView> Descendants(TGroup group)
    {
        TView? first = group.First(), p = first;
        while (p != null)
        {
            yield return p;
            if (p is TGroup inner) foreach (TView v in Descendants(inner)) yield return v;
            p = p.Next;
            if (ReferenceEquals(p, first)) yield break;
        }
    }
}
