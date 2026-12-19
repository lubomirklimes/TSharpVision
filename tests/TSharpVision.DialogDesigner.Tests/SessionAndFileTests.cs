using TSharpVision.DialogDesigner.Document;
using TSharpVision.DialogDesigner.Editing;
using TSharpVision.DialogDesigner.Model;
using Xunit;

namespace TSharpVision.DialogDesigner.Tests;

/// <summary>Document lifecycle: dirty state, save, save as, reload, backups, failures.</summary>
public sealed class SessionAndFileTests
{
    // ── Dirty state ───────────────────────────────────────────────────────

    [Fact]
    public void OpenedDocument_IsClean()
    {
        using var dir = new TempDir();
        var (session, _) = Scripts.Open(dir, Scripts.Dialog);
        Assert.False(session.IsDirty);
        Assert.False(session.CanUndo);
        Assert.False(session.IsUntitled);
    }

    [Fact]
    public void Edit_MakesDirty_UndoToSavedState_MakesClean()
    {
        using var dir = new TempDir();
        var (session, editor) = Scripts.Open(dir, Scripts.Dialog);
        var dialog = session.Document.Dialogs.First();
        editor.MoveControls(dialog.Id, new[] { dialog.Controls[0].Id }, 1, 0);
        Assert.True(session.IsDirty);
        session.Undo();
        Assert.False(session.IsDirty);
        session.Redo();
        Assert.True(session.IsDirty);
    }

    [Fact]
    public void InspectingWithoutChange_DoesNotDirtyOrRecord()
    {
        using var dir = new TempDir();
        var (session, editor) = Scripts.Open(dir, Scripts.Dialog);
        var dialog = session.Document.Dialogs.First();
        var copy = dialog.Controls[0].Clone();
        Assert.False(editor.UpdateControl(dialog.Id, copy));
        Assert.False(session.IsDirty);
        Assert.False(session.CanUndo);
    }

    [Fact]
    public void MoveByZero_IsNotAnEdit()
    {
        using var dir = new TempDir();
        var (session, editor) = Scripts.Open(dir, Scripts.Dialog);
        var dialog = session.Document.Dialogs.First();
        Assert.False(editor.MoveControls(dialog.Id, new[] { dialog.Controls[0].Id }, 0, 0));
        Assert.False(session.IsDirty);
    }

    [Fact]
    public void AfterSave_UndoMakesDirty_RedoMakesCleanAgain()
    {
        using var dir = new TempDir();
        var (session, editor) = Scripts.Open(dir, Scripts.Dialog);
        session.CreateBackup = false;
        var dialog = session.Document.Dialogs.First();
        editor.MoveControls(dialog.Id, new[] { dialog.Controls[0].Id }, 1, 0);
        session.Save();
        Assert.False(session.IsDirty);
        session.Undo();
        Assert.True(session.IsDirty);
        session.Redo();
        Assert.False(session.IsDirty);
    }

    [Fact]
    public void NewDocument_IsCleanAndUntitled_WithOneDialog()
    {
        var session = DesignDocumentSession.CreateNew();
        Assert.True(session.IsUntitled);
        Assert.False(session.IsDirty);
        Assert.Single(session.Document.Dialogs);
    }

    [Fact]
    public void ImportedDocument_IsDirtyUntilSaved()
    {
        using var dir = new TempDir();
        var session = DesignDocumentSession.CreateFrom(DesignDocument.CreateDefault());
        Assert.True(session.IsDirty);
        session.SaveAs(dir.File("imported.trc"), overwrite: false);
        Assert.False(session.IsDirty);
    }

    [Fact]
    public void Changed_IsRaised_ForEditUndoRedoSaveReload()
    {
        using var dir = new TempDir();
        var (session, editor) = Scripts.Open(dir, Scripts.Dialog);
        session.CreateBackup = false;
        int count = 0;
        session.Changed += () => count++;
        editor.AddResource(DesignResourceKind.Menu);
        session.Undo();
        session.Redo();
        session.Save();
        session.Reload();
        Assert.Equal(5, count);
    }

    // ── Save, Save As ─────────────────────────────────────────────────────

    [Fact]
    public void Save_Untitled_Throws()
    {
        var session = DesignDocumentSession.CreateNew();
        Assert.Throws<InvalidOperationException>(() => session.Save());
    }

    [Fact]
    public void SaveAs_NewDocument_WritesParsableScript()
    {
        using var dir = new TempDir();
        var session = DesignDocumentSession.CreateNew();
        string path = dir.File("new.trc");
        session.SaveAs(path, overwrite: false);

        Assert.Equal(Path.GetFullPath(path), session.FilePath);
        var reopened = DesignDocumentSession.Open(path);
        Assert.Equal(session.Document.Dialogs.First().Key, reopened.Document.Dialogs.First().Key);
    }

    [Fact]
    public void SaveAs_ExistingFile_WithoutOverwrite_Throws_AndKeepsFile()
    {
        using var dir = new TempDir();
        string other = dir.Write("other.trc", "// keep me\n");
        var (session, _) = Scripts.Open(dir, Scripts.Dialog);
        Assert.Throws<IOException>(() => session.SaveAs(other, overwrite: false));
        Assert.Equal("// keep me\n", File.ReadAllText(other));
    }

    [Fact]
    public void SaveAs_ExistingFile_WithOverwrite_Replaces_AndKeepsBackup()
    {
        using var dir = new TempDir();
        string other = dir.Write("other.trc", "// keep me\n");
        var (session, _) = Scripts.Open(dir, Scripts.Dialog);
        session.SaveAs(other, overwrite: true);
        Assert.Contains("dialog.about", File.ReadAllText(other));
        Assert.Equal("// keep me\n", File.ReadAllText(SafeFileWriter.BackupPathOf(other)));
    }

    [Fact]
    public void SaveAs_KeepsOriginalFileUntouched()
    {
        using var dir = new TempDir();
        var (session, editor) = Scripts.Open(dir, Scripts.Dialog);
        string original = File.ReadAllText(session.FilePath);
        string first = session.FilePath;
        editor.AddResource(DesignResourceKind.Menu);
        session.SaveAs(dir.File("copy.trc"), overwrite: false);

        Assert.Equal(original, File.ReadAllText(first));
        Assert.Contains("resource menu", File.ReadAllText(dir.File("copy.trc")));
        Assert.Equal(Path.GetFullPath(dir.File("copy.trc")), session.FilePath);
    }

    [Fact]
    public void Save_WithBackup_KeepsPreviousContent()
    {
        using var dir = new TempDir();
        var (session, editor) = Scripts.Open(dir, Scripts.Dialog);
        string before = File.ReadAllText(session.FilePath);
        editor.AddResource(DesignResourceKind.StatusBar);
        session.Save();

        Assert.Equal(before, File.ReadAllText(SafeFileWriter.BackupPathOf(session.FilePath)));
        Assert.Contains("resource statusbar", File.ReadAllText(session.FilePath));
    }

    [Fact]
    public void Save_WithoutBackup_LeavesNoBackup()
    {
        using var dir = new TempDir();
        var (session, editor) = Scripts.Open(dir, Scripts.Dialog);
        session.CreateBackup = false;
        editor.AddResource(DesignResourceKind.StatusBar);
        session.Save();
        Assert.False(File.Exists(SafeFileWriter.BackupPathOf(session.FilePath)));
    }

    [Fact]
    public void Save_LeavesNoTemporaryFiles()
    {
        using var dir = new TempDir();
        var (session, editor) = Scripts.Open(dir, Scripts.Dialog);
        editor.AddResource(DesignResourceKind.StatusBar);
        session.Save();
        Assert.Empty(Directory.GetFiles(dir.Path, "*.tmp"));
    }

    [Fact]
    public void Save_ToReadOnlyFile_Fails_AndKeepsFileAndDirtyState()
    {
        using var dir = new TempDir();
        var (session, editor) = Scripts.Open(dir, Scripts.Dialog);
        string before = File.ReadAllText(session.FilePath);
        editor.AddResource(DesignResourceKind.StatusBar);
        File.SetAttributes(session.FilePath, FileAttributes.ReadOnly);
        try
        {
            Assert.Throws<SafeFileWriteException>(() => session.Save());
            Assert.Equal(before, File.ReadAllText(session.FilePath));
            Assert.True(session.IsDirty);
            Assert.Empty(Directory.GetFiles(dir.Path, "*.tmp"));
        }
        finally
        {
            File.SetAttributes(session.FilePath, FileAttributes.Normal);
        }
    }

    [Fact]
    public void Save_ToMissingFolder_Fails()
    {
        using var dir = new TempDir();
        var session = DesignDocumentSession.CreateNew();
        Assert.Throws<SafeFileWriteException>(() => session.SaveAs(Path.Combine(dir.Path, "missing", "x.trc"), overwrite: false));
        Assert.True(session.IsUntitled);
    }

    [Fact]
    public void SafeFileWriter_FailedValidation_LeavesDestination()
    {
        using var dir = new TempDir();
        string path = dir.Write("a.txt", "old");
        var ex = Assert.Throws<SafeFileWriteException>(() =>
            SafeFileWriter.Write(path, "new"u8.ToArray(), backup: true, _ => "not good"));
        Assert.Equal("not good", ex.Message);
        Assert.Equal("old", File.ReadAllText(path));
        Assert.False(File.Exists(SafeFileWriter.BackupPathOf(path)));
        Assert.Single(Directory.GetFiles(dir.Path));
    }

    [Fact]
    public void SafeFileWriter_NewFile_IsCreated()
    {
        using var dir = new TempDir();
        string path = dir.File("n.txt");
        SafeFileWriter.Write(path, "data"u8.ToArray(), backup: true);
        Assert.Equal("data", File.ReadAllText(path));
        Assert.False(File.Exists(SafeFileWriter.BackupPathOf(path)));
    }

    [Fact]
    public void SafeFileWriter_LockedDestination_Fails_WithoutPartialWrite()
    {
        using var dir = new TempDir();
        string path = dir.Write("locked.txt", "old");
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Throws<SafeFileWriteException>(() => SafeFileWriter.Write(path, "new"u8.ToArray(), backup: false));
        }
        Assert.Equal("old", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(dir.Path));
    }

    // ── RD15-10: one contract on Windows, Linux and macOS ─────────────────

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SafeFileWriter_ReadOnlyDestination_IsRefused_BeforeAnythingIsWritten(bool backup)
    {
        using var dir = new TempDir();
        string path = dir.Write("ro.txt", "old");
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            bool replaceCalled = false;
            var ex = Assert.Throws<SafeFileWriteException>(() =>
                SafeFileWriter.Write(path, "new"u8.ToArray(), backup, null, (_, _, _) => replaceCalled = true));
            Assert.Contains("read-only", ex.Message);
            Assert.False(replaceCalled);
            Assert.Equal("old", File.ReadAllText(path));
            Assert.Single(Directory.GetFiles(dir.Path));
            Assert.True((File.GetAttributes(path) & FileAttributes.ReadOnly) != 0);
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }
    }

    [Fact]
    public void SafeFileWriter_ReadOnlyBackup_IsRefused()
    {
        using var dir = new TempDir();
        string path = dir.Write("a.txt", "old");
        string bak = dir.Write("a.txt.bak", "older");
        File.SetAttributes(bak, FileAttributes.ReadOnly);
        try
        {
            var ex = Assert.Throws<SafeFileWriteException>(() => SafeFileWriter.Write(path, "new"u8.ToArray(), backup: true));
            Assert.Contains("backup", ex.Message);
            Assert.Equal("old", File.ReadAllText(path));
            Assert.Equal("older", File.ReadAllText(bak));
            Assert.Equal(2, Directory.GetFiles(dir.Path).Length);
        }
        finally
        {
            File.SetAttributes(bak, FileAttributes.Normal);
        }
    }

    [Fact]
    public void SafeFileWriter_ReadOnlyBackup_DoesNotMatter_WithoutBackup()
    {
        using var dir = new TempDir();
        string path = dir.Write("a.txt", "old");
        string bak = dir.Write("a.txt.bak", "older");
        File.SetAttributes(bak, FileAttributes.ReadOnly);
        try
        {
            SafeFileWriter.Write(path, "new"u8.ToArray(), backup: false);
            Assert.Equal("new", File.ReadAllText(path));
            Assert.Equal("older", File.ReadAllText(bak));
        }
        finally
        {
            File.SetAttributes(bak, FileAttributes.Normal);
        }
    }

    [Fact]
    public void SafeFileWriter_SharedReadHandle_BlocksReplacement()
    {
        using var dir = new TempDir();
        string path = dir.Write("open.txt", "old");
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            Assert.Throws<SafeFileWriteException>(() => SafeFileWriter.Write(path, "new"u8.ToArray(), backup: true));
        }
        Assert.Equal("old", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(dir.Path));
    }

    [Fact]
    public void SafeFileWriter_ValidatorThrowsIOException_BeforeReplacement_CleansUp()
    {
        using var dir = new TempDir();
        string path = dir.Write("a.txt", "old");
        var ex = Assert.Throws<SafeFileWriteException>(() =>
            SafeFileWriter.Write(path, "new"u8.ToArray(), backup: true, _ => throw new IOException("disk gone")));
        Assert.IsType<IOException>(ex.InnerException);
        Assert.Equal("old", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(dir.Path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SafeFileWriter_ReplacementFails_KeepsDestination_RemovesTemp(bool backup)
    {
        using var dir = new TempDir();
        string path = dir.Write("a.txt", "old");
        string seenTemp = null;
        var ex = Assert.Throws<SafeFileWriteException>(() =>
            SafeFileWriter.Write(path, "new"u8.ToArray(), backup, null, (temp, _, _) =>
            {
                seenTemp = temp;
                Assert.Equal("new", File.ReadAllText(temp));   // complete and verified before the swap
                throw new IOException("rename failed");
            }));
        Assert.IsType<IOException>(ex.InnerException);
        Assert.Equal("old", File.ReadAllText(path));
        Assert.False(File.Exists(seenTemp));
        Assert.Single(Directory.GetFiles(dir.Path));
    }

    [Fact]
    public void SafeFileWriter_ReplacementFailsAfterMovingDestinationToBackup_RestoresOldContent()
    {
        using var dir = new TempDir();
        string path = dir.Write("a.txt", "old");
        Assert.Throws<SafeFileWriteException>(() =>
            SafeFileWriter.Write(path, "new"u8.ToArray(), backup: true, null, (_, dest, bak) =>
            {
                File.Move(dest, bak);   // what Windows ReplaceFile can leave behind (ERROR_UNABLE_TO_MOVE_REPLACEMENT_2)
                throw new IOException("unable to move replacement");
            }));
        Assert.Equal("old", File.ReadAllText(path));
        Assert.Equal("old", File.ReadAllText(SafeFileWriter.BackupPathOf(path)));
        Assert.Equal(2, Directory.GetFiles(dir.Path).Length);
    }

    [Fact]
    public void SafeFileWriter_ReplacementFailsAfterRemovingDestination_InstallsCompleteNewContent()
    {
        using var dir = new TempDir();
        string path = dir.Write("a.txt", "old");
        Assert.Throws<SafeFileWriteException>(() =>
            SafeFileWriter.Write(path, "new"u8.ToArray(), backup: false, null, (_, dest, _) =>
            {
                File.Delete(dest);      // ERROR_UNABLE_TO_MOVE_REPLACEMENT without a backup
                throw new IOException("unable to move replacement");
            }));
        Assert.Equal("new", File.ReadAllText(path));   // never missing, never partial
        Assert.Single(Directory.GetFiles(dir.Path));
    }

    [Fact]
    public void SafeFileWriter_DestinationCreatedMeanwhile_IsNotOverwritten()
    {
        using var dir = new TempDir();
        string path = dir.File("late.txt");
        Assert.Throws<SafeFileWriteException>(() =>
            SafeFileWriter.Write(path, "new"u8.ToArray(), backup: false, _ =>
            {
                File.WriteAllText(path, "someone else");
                return null;
            }));
        Assert.Equal("someone else", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(dir.Path));
    }

    [Fact]
    public void SafeFileWriter_Replacement_KeepsPermissions()
    {
        using var dir = new TempDir();
        string path = dir.Write("p.txt", "old");
        if (OperatingSystem.IsWindows())
        {
            File.SetAttributes(path, FileAttributes.Hidden);
            SafeFileWriter.Write(path, "new"u8.ToArray(), backup: true);
            Assert.True((File.GetAttributes(path) & FileAttributes.Hidden) != 0);
        }
        else
        {
            const UnixFileMode Private = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            File.SetUnixFileMode(path, Private);
            SafeFileWriter.Write(path, "new"u8.ToArray(), backup: true);
            Assert.Equal(Private, File.GetUnixFileMode(path));
        }
        Assert.Equal("new", File.ReadAllText(path));
        Assert.Equal("old", File.ReadAllText(SafeFileWriter.BackupPathOf(path)));
    }

    [Fact]
    public void Save_ReadOnlyBackup_Fails_AndKeepsFileAndDirtyState()
    {
        using var dir = new TempDir();
        var (session, editor) = Scripts.Open(dir, Scripts.Dialog);
        string before = File.ReadAllText(session.FilePath);
        string bak = dir.Write(Path.GetFileName(SafeFileWriter.BackupPathOf(session.FilePath)), "// old backup\n");
        File.SetAttributes(bak, FileAttributes.ReadOnly);
        editor.AddResource(DesignResourceKind.StatusBar);
        try
        {
            Assert.Throws<SafeFileWriteException>(() => session.Save());
            Assert.Equal(before, File.ReadAllText(session.FilePath));
            Assert.Equal("// old backup\n", File.ReadAllText(bak));
            Assert.True(session.IsDirty);
            Assert.Empty(Directory.GetFiles(dir.Path, "*.tmp"));
        }
        finally
        {
            File.SetAttributes(bak, FileAttributes.Normal);
        }
    }

    [Fact]
    public void SaveAs_ReadOnlyOtherFile_WithOverwrite_Fails_AndKeepsDocumentFile()
    {
        using var dir = new TempDir();
        string other = dir.Write("other.trc", "// keep me\n");
        File.SetAttributes(other, FileAttributes.ReadOnly);
        var (session, editor) = Scripts.Open(dir, Scripts.Dialog);
        string first = session.FilePath;
        editor.AddResource(DesignResourceKind.Menu);
        try
        {
            Assert.Throws<SafeFileWriteException>(() => session.SaveAs(other, overwrite: true));
            Assert.Equal("// keep me\n", File.ReadAllText(other));
            Assert.Equal(first, session.FilePath);
            Assert.True(session.IsDirty);
        }
        finally
        {
            File.SetAttributes(other, FileAttributes.Normal);
        }
    }

    [Fact]
    public void SaveAs_NameDifferingOnlyInCase_FollowsTheFileSystem()
    {
        using var dir = new TempDir();
        var (session, _) = Scripts.Open(dir, Scripts.Dialog, name: "case.trc");
        string upper = dir.File("CASE.trc");
        if (File.Exists(upper))
        {
            // Case-insensitive file system (Windows, macOS default): it is the same file.
            session.SaveAs(upper, overwrite: false);
            Assert.Single(Directory.GetFiles(dir.Path, "*.trc"));
        }
        else
        {
            // Case-sensitive file system (Linux): another file, which needs the user's consent.
            File.WriteAllText(upper, "// other\n");
            Assert.Throws<IOException>(() => session.SaveAs(upper, overwrite: false));
            Assert.Equal("// other\n", File.ReadAllText(upper));
        }
    }

    [Fact]
    public void CompileTo_ReadOnlyOutput_ReportsError_AndKeepsIt()
    {
        using var dir = new TempDir();
        var (session, _) = Scripts.Open(dir, Scripts.Dialog);
        string tvr = dir.File("out.tvr");
        Assert.True(session.CompileTo(tvr).Success);
        byte[] good = File.ReadAllBytes(tvr);
        File.WriteAllBytes(tvr, new byte[] { 1, 2, 3 });
        File.SetAttributes(tvr, FileAttributes.ReadOnly);
        try
        {
            var result = session.CompileTo(tvr);
            Assert.False(result.Success);
            Assert.Contains(result.Diagnostics, d => d.Message.Contains("read-only"));
            Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(tvr));
            Assert.Empty(Directory.GetFiles(dir.Path, "*.tmp"));
        }
        finally
        {
            File.SetAttributes(tvr, FileAttributes.Normal);
        }
        Assert.NotEmpty(good);
    }

    // ── Reload and reopen ─────────────────────────────────────────────────

    [Fact]
    public void Reload_DiscardsChangesAndHistory()
    {
        using var dir = new TempDir();
        var (session, editor) = Scripts.Open(dir, Scripts.Dialog);
        editor.AddResource(DesignResourceKind.Menu);
        session.Reload();
        Assert.False(session.IsDirty);
        Assert.False(session.CanUndo);
        Assert.Equal(2, session.Document.Resources.Count);
    }

    [Fact]
    public void Reload_OfBrokenFile_Throws_AndKeepsDocument()
    {
        using var dir = new TempDir();
        var (session, editor) = Scripts.Open(dir, Scripts.Dialog);
        editor.AddResource(DesignResourceKind.Menu);
        File.WriteAllText(session.FilePath, "resource dialog {");
        Assert.Throws<TrcLoadException>(() => session.Reload());
        Assert.Equal(3, session.Document.Resources.Count);
        Assert.True(session.IsDirty);
    }

    [Fact]
    public void SavedFile_Reopens_AsSameDesign()
    {
        using var dir = new TempDir();
        var (session, editor) = Scripts.Open(dir, Scripts.Dialog);
        var dialog = session.Document.Dialogs.First();
        editor.AddControl(dialog.Id, new DesignListBoxData
        {
            Name = "List1", Bounds = new DesignRect(2, 4, 20, 7), Items = { "a", "b" }, Columns = 2,
        });
        editor.AddControl(dialog.Id, new DesignScrollBarData { Name = "Bar1", Bounds = new DesignRect(20, 4, 21, 7) });
        var list = (DesignListBoxData)session.Document.Dialogs.First().Controls.Single(c => c.Name == "List1").Clone();
        list.VerticalScrollBar = "Bar1";
        editor.UpdateControl(dialog.Id, list);
        session.Save();

        var reopened = DesignDocumentSession.Open(session.FilePath);
        var l = (DesignListBoxData)reopened.Document.Dialogs.First().Controls.Single(c => c.Name == "List1");
        Assert.Equal(new[] { "a", "b" }, l.Items);
        Assert.Equal(2, l.Columns);
        Assert.Equal("Bar1", l.VerticalScrollBar);
    }

    // ── Compile ───────────────────────────────────────────────────────────

    [Fact]
    public void CompileTo_WritesTvr_IncludingUnsavedEdits_WithoutTouchingSource()
    {
        using var dir = new TempDir();
        var (session, editor) = Scripts.Open(dir, Scripts.Dialog);
        string source = File.ReadAllText(session.FilePath);
        editor.AddResource(DesignResourceKind.Menu, "menu.main");
        var result = session.CompileTo(dir.File("out.tvr"));

        Assert.True(result.Success);
        Assert.Equal(3, result.ItemsEmitted);
        Assert.Equal(source, File.ReadAllText(session.FilePath));
        Assert.True(session.IsDirty);
    }

    [Fact]
    public void CompileTo_Failure_KeepsExistingOutput()
    {
        using var dir = new TempDir();
        var (session, editor) = Scripts.Open(dir, Scripts.Dialog);
        string tvr = dir.File("out.tvr");
        Assert.True(session.CompileTo(tvr).Success);
        byte[] good = File.ReadAllBytes(tvr);

        var dialog = session.Document.Dialogs.First();
        var button = (DesignButtonData)dialog.Controls.OfType<DesignButtonData>().Single().Clone();
        button.Command = "cmDoesNotExist";
        editor.UpdateControl(dialog.Id, button);
        var result = session.CompileTo(tvr);

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, d => d.Message.Contains("cmDoesNotExist"));
        Assert.Equal(good, File.ReadAllBytes(tvr));
        Assert.Single(Directory.GetFiles(dir.Path, "*.tvr"));
        Assert.Empty(Directory.GetFiles(dir.Path, "*.tmp"));
    }

    [Fact]
    public void CompileTo_MissingFolder_ReportsError()
    {
        using var dir = new TempDir();
        var (session, _) = Scripts.Open(dir, Scripts.Dialog);
        var result = session.CompileTo(Path.Combine(dir.Path, "nope", "x.tvr"));
        Assert.False(result.Success);
    }

    [Fact]
    public void Validate_ReportsUndefinedCommand_WithLine()
    {
        using var dir = new TempDir();
        var (session, editor) = Scripts.Open(dir, Scripts.Dialog);
        var dialog = session.Document.Dialogs.First();
        var button = (DesignButtonData)dialog.Controls.OfType<DesignButtonData>().Single().Clone();
        button.Command = "cmMissing";
        editor.UpdateControl(dialog.Id, button);
        var diagnostics = session.Validate();
        var d = Assert.Single(diagnostics);
        Assert.True(d.Line > 0);
    }

    [Fact]
    public void Validate_CleanDocument_HasNoDiagnostics()
    {
        using var dir = new TempDir();
        var (session, _) = Scripts.Open(dir, Scripts.Dialog);
        Assert.Empty(session.Validate());
    }
}
