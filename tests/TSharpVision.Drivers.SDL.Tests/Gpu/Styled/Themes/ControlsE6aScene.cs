using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Semantics;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-6a: a 96x33 program with a real menu bar and status line (<see cref="ModernDialogApp"/>) that shows one stock
/// control family at a time, as TVDemo and the stock dialogs leave it on screen (drawn, not executed):
/// <list type="bullet">
/// <item><see cref="ShowGroupBoxes"/>: TVDemo's "Group boxes" dialog (<c>GroupBoxDemo.cs</c> geometry: left, centred,
/// right titles, a nested group, a borderless group) and the "Nested range validation" group of the Validated Input
/// demo;</item>
/// <item><see cref="ShowProgress"/>: TVDemo's "Progress Bars" dialog (<c>ProgressDemo.cs</c>: a determinate bar with
/// percentage, an indeterminate bar) plus a disabled and a narrow bar;</item>
/// <item><see cref="ShowFileDialog"/>: the stock <see cref="TFileDialog"/> over a temporary folder of fixed files and
/// timestamps (its <see cref="TFileInfoPane"/>), optionally with the stock <see cref="THistoryWindow"/> open, placed by
/// <see cref="THistory"/>'s own rule;</item>
/// <item><see cref="ShowEditor"/>: a <see cref="TEditWindow"/> (its <see cref="TIndicator"/> in the bottom frame row).</item>
/// </list>
/// Disposing restores <see cref="TDisplay.driver"/> and the event queue and deletes the temporary folder.
/// </summary>
internal sealed class ControlsE6aScene : IDisposable
{
    public const ushort HistoryId = 211;
    /// <summary>Fixed file timestamps (Unix seconds): 2026-03-14 09:26:40 UTC and 2025-12-31 23:59:00 UTC.</summary>
    public const long Time1 = 1773480400, Time2 = 1767225540;

    private readonly IDriver? _previousDriver;
    private string? _folder;
    public readonly NullDriver Driver;
    public readonly ModernDialogApp App;
    public TDialog? Dialog;
    public TGroupBox[] Groups = [];
    public TProgressBar[] Bars = [];
    public TFileDialog? Files;
    public TFileInfoPane? InfoPane;
    public THistory? History;
    public THistoryWindow? HistoryWindow;
    public TEditWindow? Editor;
    public TWindow? Other;

    public ControlsE6aScene(ushort cols = 96, ushort rows = 33)
    {
        _previousDriver = TDisplay.driver;
        Driver = new NullDriver(cols, rows);
        Driver.Initialize();
        TDisplay.driver = Driver;
        TScreen.ScreenBuffer = Driver.AllocateScreenBuffer();
        StyledTestScene.ResetQueue();
        App = new ModernDialogApp();
    }

    private TDeskTop Desk => App.DeskTop!;

    /// <summary>Removes whatever the previous state put on the desktop.</summary>
    public void Clear()
    {
        foreach (TView? v in new TView?[] { HistoryWindow, Dialog, Files, Editor, Other })
        {
            if (v?.owner is TGroup owner) owner.Remove(v);
            v?.ShutDown();
        }
        HistoryWindow = null; Dialog = null; Files = null; Editor = null; Other = null; InfoPane = null; History = null;
        Groups = []; Bars = [];
        App.Redraw();
    }

    private TDialog Center(TDialog d)
    {
        d.MoveTo(Math.Max(0, (Desk.size.x - d.size.x) / 2), Math.Max(0, (Desk.size.y - d.size.y) / 2));
        return d;
    }

    /// <summary>TVDemo's group box demo (64x19) and, to its right edge, the validated-input nested group.</summary>
    public ControlsE6aScene ShowGroupBoxes()
    {
        Clear();
        var dialog = new TDialog(new TRect(0, 0, 70, 25), "Group boxes");
        dialog.Insert(new TStaticText(new TRect(2, 1, 61, 2), "Tab / Shift+Tab move; Alt+D or Alt+N jumps across groups"));
        var disks = new TGroupBox(new TRect(2, 3, 30, 11), "Disk to Compress:");
        disks.Insert(new TRadioButtons(new TRect(2, 2, 25, 5),
            new TSItem("C:  ~S~ystem", new TSItem("~D~:  Data", new TSItem("~E~:  Archive", null)))));
        disks.Insert(new TCheckBoxes(new TRect(2, 6, 25, 7), new TSItem("Verify after copy", null)));
        dialog.Insert(disks);
        var options = new TGroupBox(new TRect(32, 3, 61, 11), "Options") { TitleAlignment = TGroupBoxTitleAlignment.Center };
        var label = new TGroupBox(new TRect(2, 2, 27, 6), "Popis svazku") { TitleAlignment = TGroupBoxTitleAlignment.Right };
        var input = new TInputLine(new TRect(8, 2, 23, 3), 40);
        input.SetData("Sample archive");
        label.Insert(input);
        label.Insert(new TLabel(new TRect(1, 2, 8, 3), "~N~ame:", input));
        options.Insert(label);
        options.Insert(new TCheckBoxes(new TRect(2, 6, 26, 7), new TSItem("Keep original files", null)));
        dialog.Insert(options);
        var logical = new TGroupBox(new TRect(2, 12, 61, 13), "") { ShowBorder = false };
        logical.Insert(new TCheckBoxes(new TRect(0, 0, 28, 1), new TSItem("Details (borderless)", null)));
        logical.Insert(new TCheckBoxes(new TRect(31, 0, 58, 1), new TSItem("Remember selection", null)));
        dialog.Insert(logical);
        // ValidatedInputDemo.cs: the nested range group.
        var range = new TGroupBox(new TRect(2, 14, 67, 17), "Nested range validation");
        var line = new TInputLine(new TRect(16, 1, 36, 2), 20);
        line.SetData("42");
        range.Insert(line);
        range.Insert(new TLabel(new TRect(1, 1, 15, 2), "~R~ange:", line));
        range.Insert(new TStaticText(new TRect(38, 1, 62, 2), "1 .. 100"));
        dialog.Insert(range);
        // Edge cases: an empty title, a title longer than the box, a narrow box and a disabled box.
        var empty = new TGroupBox(new TRect(2, 18, 16, 21), "");
        var longTitle = new TGroupBox(new TRect(17, 18, 31, 21), "A very long group box title");
        var narrow = new TGroupBox(new TRect(32, 18, 36, 21), "Narrow");
        var disabled = new TGroupBox(new TRect(37, 18, 61, 21), "Disabled group");
        disabled.Insert(new TCheckBoxes(new TRect(1, 1, 22, 2), new TSItem("~O~ff", null)));
        foreach (TGroupBox g in new[] { empty, longTitle, narrow, disabled }) dialog.Insert(g);
        disabled.SetState(Views.sfDisabled, true);
        dialog.Insert(new TButton(new TRect(26, 22, 38, 24), "~C~lose", Views.cmCancel, ButtonConstants.bfDefault));
        dialog.SetCurrent(disks, TView.selectMode.normalSelect);
        Groups = [disks, options, label, logical, range, empty, longTitle, narrow, disabled];
        Desk.Insert(Center(dialog));
        Dialog = dialog;
        App.Redraw();
        return this;
    }

    /// <summary>TVDemo's progress dialog (58x11, 40 % and an advanced activity block) with a disabled and a narrow bar.</summary>
    public ControlsE6aScene ShowProgress(long percentOfTotal = 40, int activitySteps = 5)
    {
        Clear();
        const long total = 250L * 1024 * 1024;
        var dialog = new TDialog(new TRect(0, 0, 58, 15), "Progress Bars");
        dialog.Insert(new TStaticText(new TRect(2, 2, 40, 3), "Reading (determinate, 250 MiB):"));
        var reading = new TProgressBar(new TRect(2, 3, 56, 4), 0, total) { ShowPercentage = true };
        reading.Value = total * percentOfTotal / 100;
        dialog.Insert(reading);
        dialog.Insert(new TStaticText(new TRect(2, 5, 40, 6), "Scanning (indeterminate):"));
        var activity = new TProgressBar(new TRect(2, 6, 56, 7)) { IsIndeterminate = true };
        for (int i = 0; i < activitySteps; i++) activity.Advance();
        dialog.Insert(activity);
        dialog.Insert(new TStaticText(new TRect(2, 8, 40, 9), "Disabled (75 %), narrow (2 of 3):"));
        var disabled = new TProgressBar(new TRect(2, 9, 30, 10)) { ShowPercentage = true, Value = 75 };
        dialog.Insert(disabled);
        disabled.SetState(Views.sfDisabled, true);
        var narrow = new TProgressBar(new TRect(32, 9, 35, 10), 0, 3) { Value = 2 };
        dialog.Insert(narrow);
        var tall = new TProgressBar(new TRect(37, 9, 56, 11)) { ShowPercentage = true, Value = 100 };
        dialog.Insert(tall);
        dialog.Insert(new TButton(new TRect(2, 12, 12, 14), "~S~tep", 340, ButtonConstants.bfDefault));
        dialog.Insert(new TButton(new TRect(46, 12, 56, 14), "~C~lose", Views.cmCancel, ButtonConstants.bfNormal));
        Bars = [reading, activity, disabled, narrow, tall];
        Desk.Insert(Center(dialog));
        Dialog = dialog;
        App.Redraw();
        return this;
    }

    private string Folder()
    {
        if (_folder != null) return _folder;
        _folder = Path.Combine(Path.GetTempPath(), "tsv-e6a-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_folder);
        Directory.CreateDirectory(Path.Combine(_folder, "docs"));
        (string Name, int Size, long Time)[] files =
        [
            ("alpha.txt", 1234, Time1), ("beta-notes.txt", 56789, Time2), ("gamma.txt", 0, Time1),
            ("Ünïcode žluťoučký.txt", 4321, Time2), ("delta.txt", 42, Time1),
        ];
        foreach ((string name, int size, long time) in files)
        {
            string p = Path.Combine(_folder, name);
            File.WriteAllBytes(p, new byte[size]);
            File.SetLastWriteTimeUtc(p, DateTimeOffset.FromUnixTimeSeconds(time).UtcDateTime);
        }
        return _folder;
    }

    /// <summary>The stock Open dialog over the fixture folder, with the file list's item <paramref name="focus"/> focused.</summary>
    public ControlsE6aScene ShowFileDialog(int focus = 1, bool history = false)
    {
        Clear();
        string folder = Folder();
        var dialog = new TFileDialog(Path.Combine(folder, "*.txt"), "Open a file", "~N~ame", FileDialogOptions.fdOpenButton, (byte)HistoryId);
        Desk.Insert(Center(dialog));
        Files = dialog;
        dialog.ForEachView(v => { InfoPane ??= v as TFileInfoPane; History ??= v as THistory; });
        if (dialog.fileList is { } list && list.range > focus)
        {
            list.Select();
            list.FocusItem(focus);
        }
        if (history) OpenHistory();
        App.Redraw();
        return this;
    }

    /// <summary>The history popup exactly where <see cref="THistory"/> puts it, active, with its viewer focused.</summary>
    public THistoryWindow OpenHistory()
    {
        THistory h = History!;
        foreach (string s in new[] { "alpha.txt", "beta-notes.txt", "a-rather-long-history-entry-that-is-wider-than-the-popup.txt", "gamma.txt" })
            THistoryList.Add(HistoryId, s);
        TInputLine link = h.Link!;
        link.Select();
        TRect r = link.GetBounds();
        r.a.x--; r.b.x++;
        r.b.y += 7;
        r.a.y--;
        TRect p = h.owner!.GetExtent();
        r.Intersect(p);
        r.b.y--;
        HistoryWindow = h.InitHistoryWindow(r);
        h.owner.Insert(HistoryWindow);
        HistoryWindow.Select();
        App.Redraw();
        return HistoryWindow;
    }

    /// <summary>An editor window (TVDemo DemoBounds(72, 19)) with 40 lines, the caret at line <paramref name="line"/>, column <paramref name="column"/>.</summary>
    public ControlsE6aScene ShowEditor(int line = 12, int column = 5, bool modified = true, bool inactive = false)
    {
        Clear();
        int w = Math.Min(72, Desk.size.x - 2), h = Math.Min(19, Desk.size.y - 2);
        int x = (Desk.size.x - w) / 2, y = (Desk.size.y - h) / 2;
        Editor = new TEditWindow(new TRect(x, y, x + w, y + h), null, 1);
        Desk.Insert(Editor);
        Editor.editor!.InsertText(string.Join("\n", Enumerable.Range(1, 40).Select(i =>
            i % 4 == 0 ? $"// line {i}: a long line that runs past the right edge of the editor window to need a horizontal scroll" : $"line {i}")));
        TEditor ed = Editor.editor;
        ed.SetCurPtr(ed.LineMove(0, -1000), 0);
        for (int i = 1; i < line; i++) ed.SetCurPtr(ed.LineMove(ed.curPtr, 1), 0);
        ed.SetCurPtr(ed.curPtr + (uint)(column - 1), 0);
        ed.TrackCursor(false);
        if (!modified) ed.modified = false;
        ed.Update(1);
        if (inactive)
        {
            Other = new TWindow(new TRect(2, 1, 30, 8), "Other", 2);
            Desk.Insert(Other);
        }
        App.Redraw();
        return this;
    }

    public TIndicator? Indicator => Editor?.editor?.indicator;

    public SemanticSnapshot Capture() => SemanticCapture.BuilderFor(App).Capture(App, ScreenGeneration.Current);

    public ScreenBuffer Screen => TScreen.ScreenBuffer!;

    public (int X, int Y, ushort Type) Caret()
    {
        TView? v = App.current;
        while (v is TGroup g && g.current != null) v = g.current;
        if (v == null || (v.state & Views.sfCursorVis) == 0 || (v.state & Views.sfFocused) == 0) return (-1, -1, 0);
        TPoint p = v.MakeGlobal(v.cursor);
        ushort type = (v.state & Views.sfCursorIns) != 0 ? (ushort)100 : (ushort)20;
        return (p.x, p.y, type);
    }

    public void Dispose()
    {
        TDisplay.driver = Driver;
        try { Clear(); } catch { /* best effort */ }
        App.ShutDown();
        StyledTestScene.ResetQueue();
        TDisplay.driver = _previousDriver;
        if (_folder != null) try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }
}
