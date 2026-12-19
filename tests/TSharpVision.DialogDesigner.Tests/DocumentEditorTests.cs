using TSharpVision.DialogDesigner.Document;
using TSharpVision.DialogDesigner.Editing;
using TSharpVision.DialogDesigner.Model;
using Xunit;

namespace TSharpVision.DialogDesigner.Tests;

/// <summary>Resource and control operations, links, geometry and undo grouping.</summary>
public sealed class DocumentEditorTests
{
    private static (DesignDocumentSession Session, DocumentEditor Editor, DesignDialogData Dialog) NewDialog()
    {
        var session = DesignDocumentSession.CreateNew();
        var editor = new DocumentEditor(session);
        return (session, editor, session.Document.Dialogs.First());
    }

    private static string Add(DocumentEditor editor, string dialogId, DesignControlData control, string name, int x, int y, int w = 6, int h = 1)
    {
        control.Name = name;
        control.Bounds = new DesignRect(x, y, x + w, y + h);
        return editor.AddControl(dialogId, control);
    }

    // ── Resources ─────────────────────────────────────────────────────────

    [Theory]
    [InlineData(DesignResourceKind.Dialog, "dialog")]
    [InlineData(DesignResourceKind.Menu, "menu")]
    [InlineData(DesignResourceKind.StatusBar, "statusbar")]
    [InlineData(DesignResourceKind.Strings, "strings")]
    public void AddResource_UsesKindDefaultKey(DesignResourceKind kind, string key)
    {
        var (session, editor, _) = NewDialog();
        string id = editor.AddResource(kind);
        var r = session.Document.FindResource(id);
        Assert.Equal(kind, r.Kind);
        Assert.Equal(key, r.Key);
        Assert.True(session.IsDirty);
    }

    [Fact]
    public void AddResource_TwiceSameKind_GetsUniqueKeys()
    {
        var (session, editor, _) = NewDialog();
        string a = editor.AddResource(DesignResourceKind.Menu);
        string b = editor.AddResource(DesignResourceKind.Menu);
        Assert.Equal("menu", session.Document.FindResource(a).Key);
        Assert.Equal("menu2", session.Document.FindResource(b).Key);
    }

    [Fact]
    public void AddResource_DuplicateExplicitKey_IsRefused()
    {
        var (session, editor, dialog) = NewDialog();
        Assert.Throws<DesignEditException>(() => editor.AddResource(DesignResourceKind.Menu, dialog.Key));
        Assert.False(session.IsDirty);
    }

    [Fact]
    public void RenameResource_ToExistingKey_IsRefused()
    {
        var (session, editor, dialog) = NewDialog();
        editor.AddResource(DesignResourceKind.Menu, "menu.main");
        Assert.Throws<DesignEditException>(() => editor.RenameResource(dialog.Id, "menu.main"));
        Assert.Throws<DesignEditException>(() => editor.RenameResource(dialog.Id, string.Empty));
    }

    [Fact]
    public void RenameResource_IsUndoable()
    {
        var (session, editor, dialog) = NewDialog();
        string old = dialog.Key;
        editor.RenameResource(dialog.Id, "dialog.new");
        Assert.Equal("dialog.new", session.Document.FindResource(dialog.Id).Key);
        session.Undo();
        Assert.Equal(old, session.Document.FindResource(dialog.Id).Key);
    }

    [Fact]
    public void DeleteResource_UndoRestoresIt()
    {
        var (session, editor, dialog) = NewDialog();
        editor.DeleteResource(dialog.Id);
        Assert.Empty(session.Document.Resources);
        session.Undo();
        Assert.Equal(dialog.Key, Assert.Single(session.Document.Resources).Key);
    }

    [Fact]
    public void DuplicateResource_CopiesControlsWithNewIds()
    {
        var (session, editor, dialog) = NewDialog();
        Add(editor, dialog.Id, new DesignStaticTextData { Text = "x" }, "T1", 1, 1);
        string copyId = editor.DuplicateResource(dialog.Id);
        var copy = (DesignDialogData)session.Document.FindResource(copyId);
        var original = session.Document.Dialogs.First();

        Assert.Equal(original.Key + "_copy", copy.Key);
        Assert.Equal("T1", copy.Controls[0].Name);
        Assert.NotEqual(original.Controls[0].Id, copy.Controls[0].Id);
        Assert.Equal(1, session.Document.Resources.IndexOf(copy));
    }

    [Fact]
    public void MoveResource_ChangesOrder_AndStopsAtEnds()
    {
        var (session, editor, dialog) = NewDialog();
        string menu = editor.AddResource(DesignResourceKind.Menu);
        editor.MoveResource(menu, -1);
        Assert.Equal(menu, session.Document.Resources[0].Id);
        Assert.False(session.Edit("x", "x", _ => { }));
        editor.MoveResource(menu, -1);
        Assert.Equal(menu, session.Document.Resources[0].Id);
    }

    [Fact]
    public void SetConstants_RejectsDuplicatesAndBadNames()
    {
        var (_, editor, _) = NewDialog();
        Assert.Throws<DesignEditException>(() => editor.SetConstants(new[]
        {
            new DesignConstItem { Name = "cmA", Value = 1 }, new DesignConstItem { Name = "cmA", Value = 2 },
        }));
        Assert.Throws<DesignEditException>(() => editor.SetConstants(new[] { new DesignConstItem { Name = "1bad", Value = 1 } }));
    }

    [Fact]
    public void SetConstants_ReplacesList()
    {
        var (session, editor, _) = NewDialog();
        editor.SetConstants(new[] { new DesignConstItem { Name = "cmA", Value = 1000 } });
        Assert.Equal("cmA", Assert.Single(session.Document.Constants).Name);
    }

    [Fact]
    public void ReplaceResource_WithKeyOfAnother_IsRefused()
    {
        var (session, editor, dialog) = NewDialog();
        editor.AddResource(DesignResourceKind.Menu, "menu.main");
        var copy = (DesignDialogData)dialog.Clone();
        copy.Key = "menu.main";
        Assert.Throws<DesignEditException>(() => editor.ReplaceResource(copy, "x"));
    }

    // ── Controls ──────────────────────────────────────────────────────────

    [Fact]
    public void AddControl_AppendsInTabOrder()
    {
        var (session, editor, dialog) = NewDialog();
        Add(editor, dialog.Id, new DesignStaticTextData { Text = "a" }, "A", 1, 1);
        Add(editor, dialog.Id, new DesignStaticTextData { Text = "b" }, "B", 1, 2);
        var controls = session.Document.Dialogs.First().Controls;
        Assert.Equal(new[] { "A", "B" }, controls.Select(c => c.Name));
        Assert.Equal(new[] { 0, 1 }, controls.Select(c => c.TabOrder));
    }

    [Fact]
    public void DeleteControl_RemovesLinksToIt()
    {
        var (session, editor, dialog) = NewDialog();
        string input = Add(editor, dialog.Id, new DesignInputLineData(), "Name", 10, 1, 10);
        Add(editor, dialog.Id, new DesignLabelData { Text = "~N~ame", LinkedControl = "Name" }, "NameLabel", 1, 1);
        string bar = Add(editor, dialog.Id, new DesignScrollBarData(), "Bar", 30, 2, 1, 4);
        Add(editor, dialog.Id, new DesignListBoxData { VerticalScrollBar = "Bar" }, "List", 10, 2, 20, 4);

        editor.DeleteControls(dialog.Id, new[] { input, bar });
        var d = session.Document.Dialogs.First();
        Assert.Null(((DesignLabelData)d.FindControlByName("NameLabel")).LinkedControl);
        Assert.Null(((DesignListBoxData)d.FindControlByName("List")).VerticalScrollBar);

        session.Undo();
        d = session.Document.Dialogs.First();
        Assert.Equal("Name", ((DesignLabelData)d.FindControlByName("NameLabel")).LinkedControl);
        Assert.Equal("Bar", ((DesignListBoxData)d.FindControlByName("List")).VerticalScrollBar);
    }

    [Fact]
    public void RenameControl_UpdatesLinks()
    {
        var (session, editor, dialog) = NewDialog();
        string input = Add(editor, dialog.Id, new DesignInputLineData(), "Name", 10, 1, 10);
        Add(editor, dialog.Id, new DesignLabelData { Text = "~N~ame", LinkedControl = "Name" }, "NameLabel", 1, 1);
        var copy = session.Document.Dialogs.First().FindControl(input).Clone();
        copy.Name = "UserName";
        editor.UpdateControl(dialog.Id, copy);
        Assert.Equal("UserName", ((DesignLabelData)session.Document.Dialogs.First().FindControlByName("NameLabel")).LinkedControl);
    }

    [Theory]
    [InlineData("1abc")]
    [InlineData("has space")]
    public void UpdateControl_InvalidName_IsRefused(string name)
    {
        var (session, editor, dialog) = NewDialog();
        string id = Add(editor, dialog.Id, new DesignStaticTextData { Text = "a" }, "A", 1, 1);
        var copy = session.Document.Dialogs.First().FindControl(id).Clone();
        copy.Name = name;
        Assert.Throws<DesignEditException>(() => editor.UpdateControl(dialog.Id, copy));
        Assert.Equal("A", session.Document.Dialogs.First().FindControl(id).Name);
    }

    [Fact]
    public void UpdateControl_DuplicateName_IsRefused()
    {
        var (session, editor, dialog) = NewDialog();
        Add(editor, dialog.Id, new DesignStaticTextData { Text = "a" }, "A", 1, 1);
        string b = Add(editor, dialog.Id, new DesignStaticTextData { Text = "b" }, "B", 1, 2);
        var copy = session.Document.Dialogs.First().FindControl(b).Clone();
        copy.Name = "A";
        Assert.Throws<DesignEditException>(() => editor.UpdateControl(dialog.Id, copy));
    }

    [Fact]
    public void UpdateControl_OutOfRangeBounds_AreClampedIntoDialog()
    {
        var (session, editor, dialog) = NewDialog();
        string id = Add(editor, dialog.Id, new DesignStaticTextData { Text = "a" }, "A", 1, 1);
        var copy = session.Document.Dialogs.First().FindControl(id).Clone();
        copy.Bounds = new DesignRect(500, 500, 506, 501);
        editor.UpdateControl(dialog.Id, copy);
        var d = session.Document.Dialogs.First();
        var b = d.FindControl(id).Bounds;
        Assert.True(b.Left >= 1 && b.Top >= 1 && b.Right <= d.Width - 1 && b.Bottom <= d.Height - 1);
    }

    [Fact]
    public void MoveControls_StayInsideFrame()
    {
        var (session, editor, dialog) = NewDialog();
        string id = Add(editor, dialog.Id, new DesignStaticTextData { Text = "a" }, "A", 1, 1);
        editor.MoveControls(dialog.Id, new[] { id }, -10, -10);
        Assert.Equal(new DesignRect(1, 1, 7, 2).ToString(), session.Document.Dialogs.First().FindControl(id).Bounds.ToString());
        editor.MoveControls(dialog.Id, new[] { id }, 1000, 1000);
        var d = session.Document.Dialogs.First();
        var b = d.FindControl(id).Bounds;
        Assert.Equal(d.Width - 1, b.Right);
        Assert.Equal(d.Height - 1, b.Bottom);
    }

    [Fact]
    public void ResizeControl_KeepsAtLeastOneCell()
    {
        var (session, editor, dialog) = NewDialog();
        string id = Add(editor, dialog.Id, new DesignStaticTextData { Text = "a" }, "A", 1, 1);
        editor.ResizeControl(dialog.Id, id, -20, -20);
        var b = session.Document.Dialogs.First().FindControl(id).Bounds;
        Assert.Equal(1, b.Width);
        Assert.Equal(1, b.Height);
    }

    [Fact]
    public void RepeatedNudges_WithGroupKey_AreOneUndoStep()
    {
        var (session, editor, dialog) = NewDialog();
        string id = Add(editor, dialog.Id, new DesignStaticTextData { Text = "a" }, "A", 1, 1);
        for (int i = 0; i < 5; i++) editor.MoveControls(dialog.Id, new[] { id }, 1, 0, "nudge");
        Assert.Equal(6, session.Document.Dialogs.First().FindControl(id).Bounds.Left);
        session.Undo();
        Assert.Equal(1, session.Document.Dialogs.First().FindControl(id).Bounds.Left);
    }

    [Fact]
    public void Nudges_SeparatedByBreak_AreSeparateUndoSteps()
    {
        var (session, editor, dialog) = NewDialog();
        string id = Add(editor, dialog.Id, new DesignStaticTextData { Text = "a" }, "A", 1, 1);
        editor.MoveControls(dialog.Id, new[] { id }, 1, 0, "nudge");
        session.BreakUndoGroup();
        editor.MoveControls(dialog.Id, new[] { id }, 1, 0, "nudge");
        session.Undo();
        Assert.Equal(2, session.Document.Dialogs.First().FindControl(id).Bounds.Left);
    }

    [Fact]
    public void DuplicateControls_OffsetsAndRenames()
    {
        var (session, editor, dialog) = NewDialog();
        string id = Add(editor, dialog.Id, new DesignButtonData { Text = "O~K~", Command = "cmOK" }, "Button1", 1, 1, 10, 2);
        var copies = editor.DuplicateControls(dialog.Id, new[] { id });
        var copy = session.Document.Dialogs.First().FindControl(Assert.Single(copies));
        Assert.Equal("Button2", copy.Name);
        Assert.Equal(2, copy.Bounds.Left);
        Assert.Equal(2, copy.Bounds.Top);
        Assert.Null(copy.Origin);
    }

    [Fact]
    public void SetTabOrder_ReordersControls()
    {
        var (session, editor, dialog) = NewDialog();
        string a = Add(editor, dialog.Id, new DesignStaticTextData { Text = "a" }, "A", 1, 1);
        string b = Add(editor, dialog.Id, new DesignStaticTextData { Text = "b" }, "B", 1, 2);
        string c = Add(editor, dialog.Id, new DesignStaticTextData { Text = "c" }, "C", 1, 3);
        editor.SetTabOrder(dialog.Id, new[] { c, a });
        Assert.Equal(new[] { "C", "A", "B" }, session.Document.Dialogs.First().Controls.Select(x => x.Name));
        Assert.Equal(new[] { 0, 1, 2 }, session.Document.Dialogs.First().Controls.Select(x => x.TabOrder));
    }

    [Fact]
    public void SetTabOrder_SurvivesSaveAndReopen()
    {
        using var dir = new TempDir();
        var (session, editor) = Scripts.Open(dir, Scripts.Dialog);
        var dialog = session.Document.Dialogs.First();
        editor.SetTabOrder(dialog.Id, dialog.Controls.Select(c => c.Id).Reverse().ToList());
        session.Save();
        var reopened = DesignDocumentSession.Open(session.FilePath);
        Assert.IsType<DesignButtonData>(reopened.Document.Dialogs.First().Controls[0]);
    }

    [Fact]
    public void ResizeDialog_KeepsMinimumAndClampsControls()
    {
        var (session, editor, dialog) = NewDialog();
        string id = Add(editor, dialog.Id, new DesignStaticTextData { Text = "a" }, "A", 30, 10);
        editor.ResizeDialog(dialog.Id, 2, 2);
        var d = session.Document.Dialogs.First();
        Assert.Equal(Geometry.MinDialogWidth, d.Bounds.Width);
        Assert.Equal(Geometry.MinDialogHeight, d.Bounds.Height);
        var b = d.FindControl(id).Bounds;
        Assert.True(b.Left >= 1 && b.Top >= 1 && b.Right <= d.Width - 1 && b.Bottom <= d.Height - 1);
        session.Undo();
        Assert.Equal(30, session.Document.Dialogs.First().FindControl(id).Bounds.Left);
    }

    [Fact]
    public void FailedEdit_RestoresDocument()
    {
        var (session, editor, dialog) = NewDialog();
        Assert.Throws<DesignEditException>(() => editor.MoveControls("missing", new[] { "x" }, 1, 1));
        Assert.False(session.IsDirty);
        Assert.False(session.CanUndo);
    }

    [Fact]
    public void UniqueControlName_SkipsUsedNumbers()
    {
        var dialog = DesignDialogData.CreateDefault("d");
        dialog.Controls.Add(new DesignButtonData { Name = "Button1" });
        dialog.Controls.Add(new DesignButtonData { Name = "Button2" });
        Assert.Equal("Button3", DocumentEditor.UniqueControlName(dialog, "Button"));
        Assert.Equal("Button3", DocumentEditor.UniqueControlName(dialog, "Button1"));
    }

    [Fact]
    public void UndoLabels_DescribeOperations()
    {
        var (session, editor, dialog) = NewDialog();
        Add(editor, dialog.Id, new DesignButtonData { Text = "x" }, "B", 1, 1, 8, 2);
        Assert.Equal("Add Button", session.UndoLabel);
        session.Undo();
        Assert.Equal("Add Button", session.RedoLabel);
    }
}

/// <summary>The generic undo history.</summary>
public sealed class DocumentHistoryTests
{
    [Fact]
    public void CommitThenUndoRedo_ReturnsStates()
    {
        var h = new DocumentHistory<string>();
        h.Begin("k", "Edit", null, "a");
        h.Commit();
        Assert.Equal("a", h.Undo("b"));
        Assert.Equal("b", h.Redo("a"));
    }

    [Fact]
    public void NewCommit_ClearsRedo()
    {
        var h = new DocumentHistory<string>();
        h.Begin("k", "1", null, "a"); h.Commit();
        h.Undo("b");
        h.Begin("k", "2", null, "a"); h.Commit();
        Assert.False(h.CanRedo);
    }

    [Fact]
    public void SameGroupKey_Merges_DifferentKeyDoesNot()
    {
        var h = new DocumentHistory<string>();
        h.Begin("move", "Move", "g", "a"); h.Commit();
        h.Begin("move", "Move", "g", "b"); h.Commit();
        Assert.Equal(1, h.UndoCount);
        h.Begin("move", "Move", "other", "c"); h.Commit();
        Assert.Equal(2, h.UndoCount);
    }

    [Fact]
    public void MergeAfterUndo_DoesNotHappen()
    {
        var h = new DocumentHistory<string>();
        h.Begin("move", "Move", "g", "a"); h.Commit();
        h.Undo("b");
        h.Begin("move", "Move", "g", "a"); h.Commit();
        Assert.Equal(1, h.UndoCount);
        Assert.Equal("a", h.Undo("x"));
    }

    [Fact]
    public void SavedBaseline_TracksUndoAndRedo()
    {
        var h = new DocumentHistory<string>();
        Assert.True(h.IsAtSavedBaseline);
        h.Begin("k", "1", null, "a"); h.Commit();
        Assert.False(h.IsAtSavedBaseline);
        h.MarkSaved();
        Assert.True(h.IsAtSavedBaseline);
        h.Undo("b");
        Assert.False(h.IsAtSavedBaseline);
        h.Redo("a");
        Assert.True(h.IsAtSavedBaseline);
    }

    [Fact]
    public void MergedStepAfterSave_IsNotAtBaseline()
    {
        var h = new DocumentHistory<string>();
        h.Begin("move", "Move", "g", "a"); h.Commit();
        h.MarkSaved();
        h.Begin("move", "Move", "g", "b"); h.Commit();
        Assert.False(h.IsAtSavedBaseline);
    }

    [Fact]
    public void Cancel_RecordsNothing()
    {
        var h = new DocumentHistory<string>();
        h.Begin("k", "1", null, "a");
        Assert.True(h.InTransaction);
        h.Cancel();
        Assert.False(h.InTransaction);
        Assert.False(h.CanUndo);
    }

    [Fact]
    public void Depth_IsLimited()
    {
        var h = new DocumentHistory<string>();
        for (int i = 0; i < DocumentHistory<string>.MaxDepth + 20; i++)
        {
            h.Begin("k", "e", null, i.ToString());
            h.Commit();
        }
        Assert.Equal(DocumentHistory<string>.MaxDepth, h.UndoCount);
    }

    [Fact]
    public void Clear_ResetsEverything()
    {
        var h = new DocumentHistory<string>();
        h.Begin("k", "1", null, "a"); h.Commit();
        h.Clear();
        Assert.False(h.CanUndo);
        Assert.True(h.IsAtSavedBaseline);
    }
}
