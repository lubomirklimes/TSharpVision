using System.Text;
using TSharpVision.DialogDesigner.Document;
using TSharpVision.DialogDesigner.Editing;
using TSharpVision.DialogDesigner.Model;
using TSharpVision.ResourceCompiler;
using Xunit;

namespace TSharpVision.DialogDesigner.Tests;

/// <summary>
/// Saving through the designer keeps the text it did not change: comments, layout,
/// line endings, BOM and the order of everything else.
/// </summary>
public sealed class LosslessRoundTripTests
{
    public static IEnumerable<object[]> RepoScripts => RepoFiles.AllTrcData();

    // ── Real repository scripts ───────────────────────────────────────────

    [Fact]
    public void Repository_HasScriptsToTest()
        => Assert.True(RepoFiles.AllTrc().Count() >= 15, "expected the localization, sample and fixture scripts");

    [Theory]
    [MemberData(nameof(RepoScripts))]
    public void NoOpSave_IsByteIdentical(string relative)
    {
        using var dir = new TempDir();
        byte[] original = File.ReadAllBytes(RepoFiles.Full(relative));
        string path = dir.File(Path.GetFileName(relative));
        File.WriteAllBytes(path, original);

        var session = DesignDocumentSession.Open(path);
        session.CreateBackup = false;
        session.Save();

        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.False(session.IsDirty);
    }

    [Theory]
    [MemberData(nameof(RepoScripts))]
    public void Render_UnchangedModel_ReturnsSourceText(string relative)
    {
        var (source, doc) = TrcSource.Load(File.ReadAllBytes(RepoFiles.Full(relative)));
        Assert.Equal(source.Text, source.Render(doc).Text);
    }

    [Theory]
    [MemberData(nameof(RepoScripts))]
    public void CompiledOutput_OfDesignerText_EqualsCompilerOutputOfOriginal(string relative)
    {
        using var dir = new TempDir();
        string original = RepoFiles.Full(relative);
        string direct = dir.File("direct.tvr");
        Assert.True(Compiler.Compile(original, direct).Success);

        var session = DesignDocumentSession.Open(original);
        string viaDesigner = dir.File("designer.tvr");
        Assert.True(session.CompileTo(viaDesigner).Success);

        Assert.Equal(File.ReadAllBytes(direct), File.ReadAllBytes(viaDesigner));
    }

    [Theory]
    [MemberData(nameof(RepoScripts))]
    public void EditOneResource_LeavesOtherResourcesTextUntouched(string relative)
    {
        using var dir = new TempDir();
        string text = File.ReadAllText(RepoFiles.Full(relative));
        var (session, editor) = Scripts.Open(dir, text);
        var first = session.Document.Resources.First();
        string key = first.Key;
        editor.RenameResource(first.Id, key + ".renamed");
        string saved = session.RenderText();

        // Exactly one change: the first resource's key.
        string expected = ReplaceFirst(text, Quote(key), Quote(key + ".renamed"));
        Assert.Equal(expected, saved);
    }

    // ── Encodings and line endings ────────────────────────────────────────

    [Theory]
    [InlineData(false, "\r\n")]
    [InlineData(false, "\n")]
    [InlineData(true, "\r\n")]
    [InlineData(true, "\n")]
    public void BomAndLineEndings_ArePreserved_ByEditAndSave(bool bom, string newLine)
    {
        using var dir = new TempDir();
        string text = Scripts.Dialog.Replace("\r\n", "\n").Replace("\n", newLine);
        var (session, editor) = Scripts.Open(dir, text, bom: bom);
        session.CreateBackup = false;
        var dialog = session.Document.Dialogs.First();
        editor.MoveControls(dialog.Id, new[] { dialog.Controls[0].Id }, 1, 0);
        session.Save();

        byte[] bytes = File.ReadAllBytes(session.FilePath);
        bool hasBom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        Assert.Equal(bom, hasBom);
        string saved = Encoding.UTF8.GetString(bytes, hasBom ? 3 : 0, bytes.Length - (hasBom ? 3 : 0));
        if (newLine == "\n") Assert.DoesNotContain("\r", saved);
        else Assert.Equal(saved.Split('\n').Length - 1, CountOf(saved, "\r\n"));
        Assert.Contains("static \"~H~ello\" bounds=(3, 2, 31, 3);", saved);
    }

    [Fact]
    public void NewControl_UsesFileLineEndingAndIndent()
    {
        using var dir = new TempDir();
        string text = Scripts.Dialog.Replace("\r\n", "\n").Replace("\n", "\r\n");
        var (session, editor) = Scripts.Open(dir, text);
        var dialog = session.Document.Dialogs.First();
        editor.AddControl(dialog.Id, new DesignStaticTextData { Text = "New", Bounds = new DesignRect(2, 4, 10, 5) });
        string saved = session.RenderText();

        Assert.Contains("\r\n  static \"New\" bounds=(2, 4, 10, 5);\r\n}", saved);
        Assert.DoesNotContain("\n\n\n", saved.Replace("\r", string.Empty));
    }

    // ── Comments and layout ───────────────────────────────────────────────

    [Fact]
    public void Comments_AroundEditedControl_AreKept()
    {
        using var dir = new TempDir();
        var (session, editor) = Scripts.Open(dir, Scripts.Dialog);
        var dialog = session.Document.Dialogs.First();
        var button = dialog.Controls.OfType<DesignButtonData>().Single();
        var copy = (DesignButtonData)button.Clone();
        copy.Text = "~C~lose";
        editor.UpdateControl(dialog.Id, copy);
        string saved = session.RenderText();

        Assert.Contains("// the greeting", saved);
        Assert.Contains("button \"~C~lose\" bounds=(14, 8, 24, 10) command=cmOK default; // closes", saved);
        Assert.Contains("// Sample script", saved);
    }

    [Fact]
    public void DeletedControl_KeepsDetachedComment_DropsItsOwnLine()
    {
        using var dir = new TempDir();
        string text = """
            resource dialog "d" {
              bounds (0, 0, 40, 12);

              // section comment

              static "A" bounds=(1, 1, 5, 2);
              static "B" bounds=(1, 3, 5, 4);
            }
            """;
        var (session, editor) = Scripts.Open(dir, text);
        var dialog = session.Document.Dialogs.First();
        editor.DeleteControls(dialog.Id, new[] { dialog.Controls[0].Id });
        string saved = session.RenderText();

        Assert.Contains("// section comment", saved);
        Assert.DoesNotContain("\"A\"", saved);
        Assert.Contains("static \"B\" bounds=(1, 3, 5, 4);", saved);
    }

    [Fact]
    public void Whitespace_InUnchangedStatements_IsNotReformatted()
    {
        using var dir = new TempDir();
        string text = "resource dialog \"d\" {\n  bounds (0, 0, 40, 12);\n  static   \"A\"    bounds=( 1, 1, 5, 2 );\n  static \"B\" bounds=(1, 3, 5, 4);\n}\n";
        var (session, editor) = Scripts.Open(dir, text);
        var dialog = session.Document.Dialogs.First();
        editor.MoveControls(dialog.Id, new[] { dialog.Controls[1].Id }, 0, 1);
        string saved = session.RenderText();

        Assert.Contains("static   \"A\"    bounds=( 1, 1, 5, 2 );", saved);
        Assert.Contains("static \"B\" bounds=(1, 4, 5, 5);", saved);
    }

    [Fact]
    public void EditingStatementWithInnerComment_RefusesInsteadOfDroppingIt()
    {
        using var dir = new TempDir();
        string text = "resource dialog \"d\" {\n  bounds (0, 0, 40, 12);\n  static \"A\" /* keep */ bounds=(1, 1, 5, 2);\n}\n";
        var (session, editor) = Scripts.Open(dir, text);
        var dialog = session.Document.Dialogs.First();
        var copy = dialog.Controls[0].Clone();
        ((DesignStaticTextData)copy).Text = "Changed";
        copy.Bounds = new DesignRect(2, 2, 6, 3);
        copy.Help = "hcNoContext";
        editor.UpdateControl(dialog.Id, copy);

        string original = File.ReadAllText(session.FilePath);
        string rendered = null;
        var error = Record.Exception(() => rendered = session.RenderText());
        if (error == null)
            Assert.Contains("/* keep */", rendered);   // the writer patched around the comment
        else
            Assert.IsType<TrcWriteException>(error);
        Assert.Equal(original, File.ReadAllText(session.FilePath));
    }

    [Fact]
    public void SaveRefused_LeavesFileAndDirtyStateUnchanged()
    {
        using var dir = new TempDir();
        string text = "resource statusbar \"s\" {\n  range 0 /* low */ 100 {\n    item \"~F1~ Help\" command=cmHelp key=\"F1\";\n  }\n}\n";
        var (session, editor) = Scripts.Open(dir, text);
        var bar = (DesignStatusBarData)session.Document.Resources[0].Clone();
        bar.Ranges[0].Max = 200;
        editor.ReplaceResource(bar, "Edit range");

        Assert.Throws<TrcWriteException>(() => session.Save());
        Assert.Equal(text, File.ReadAllText(session.FilePath));
        Assert.True(session.IsDirty);
    }

    // ── Resource kinds ────────────────────────────────────────────────────

    [Fact]
    public void StringTable_EditValue_ChangesOnlyThatLiteral()
    {
        using var dir = new TempDir();
        var (session, editor) = Scripts.Open(dir, Scripts.Dialog);
        var table = (DesignStringTableData)session.Document.Resources.Single(r => r.Kind == DesignResourceKind.Strings).Clone();
        table.Entries[1].Value = "Good \"bye\"\n";
        editor.ReplaceResource(table, "Edit String");
        string saved = session.RenderText();

        Assert.Equal(ReplaceFirst(File.ReadAllText(session.FilePath), "\"Bye\"", "\"Good \\\"bye\\\"\\n\""), saved);
    }

    [Fact]
    public void StringTable_AddAndRemoveEntries()
    {
        using var dir = new TempDir();
        var (session, editor) = Scripts.Open(dir, Scripts.Dialog);
        var table = (DesignStringTableData)session.Document.Resources.Single(r => r.Kind == DesignResourceKind.Strings).Clone();
        table.Entries.RemoveAt(0);
        table.Entries.Add(new DesignStringEntry { Key = "Third", Value = "3" });
        editor.ReplaceResource(table, "Edit Strings");
        string saved = session.RenderText();

        Assert.DoesNotContain("Greeting", saved);
        Assert.Contains("  Farewell = \"Bye\";\n  Third = \"3\";\n}".Replace("\n", NewLineOf(saved)), saved);
    }

    [Fact]
    public void NestedMenu_EditInnerItem_KeepsEverythingElse()
    {
        using var dir = new TempDir();
        string text = File.ReadAllText(RepoFiles.Full(Path.Combine("tests", "TSharpVision.ResourceCompiler.Tests", "Fixtures", "menu.trc")));
        var (session, editor) = Scripts.Open(dir, text);
        var menu = (DesignMenuData)session.Document.Resources[0].Clone();
        menu.Items[1].Children[0].KeyText = "Ctrl+X";
        editor.ReplaceResource(menu, "Edit Menu");

        string expected = ReplaceFirst(text, "command=cmCut   key=\"Shift+Del\"", "command=cmCut   key=\"Ctrl+X\"");
        Assert.Equal(expected, session.RenderText());
    }

    [Fact]
    public void NestedMenu_AddSubmenuInsideSubmenu_ParsesBack()
    {
        using var dir = new TempDir();
        string text = File.ReadAllText(RepoFiles.Full(Path.Combine("tests", "TSharpVision.ResourceCompiler.Tests", "Fixtures", "menu.trc")));
        var (session, editor) = Scripts.Open(dir, text);
        var menu = (DesignMenuData)session.Document.Resources[0].Clone();
        menu.Items[0].Children.Insert(2, new DesignMenuEntry
        {
            Kind = DesignMenuEntryKind.Submenu,
            Title = "~R~ecent",
            Children = { new DesignMenuEntry { Title = "~1~ a.trc", Command = "cmOpen" } },
        });
        editor.ReplaceResource(menu, "Add Submenu");
        string saved = session.RenderText();

        var (ast, diagnostics) = TrcSource.Parse(saved);
        Assert.Empty(diagnostics);
        Assert.Contains("    submenu \"~R~ecent\" {", saved);
        Assert.Contains("      item \"~1~ a.trc\" command=cmOpen;", saved);
        Assert.Contains("item \"E~x~it\" command=cmQuit key=\"Alt+X\";", saved);
    }

    [Fact]
    public void Escapes_InTitles_RoundTrip()
    {
        using var dir = new TempDir();
        string text = "resource dialog \"d\" {\n  bounds (0, 0, 40, 12);\n  title \"Say \\\"hi\\\"\\tnow\";\n  static \"back\\\\slash\" bounds=(1, 1, 12, 2);\n}\n";
        var (session, editor) = Scripts.Open(dir, text);
        var dialog = session.Document.Dialogs.First();
        Assert.Equal("Say \"hi\"\tnow", dialog.Title);
        Assert.Equal("back\\slash", ((DesignStaticTextData)dialog.Controls[0]).Text);

        session.CreateBackup = false;
        session.Save();
        Assert.Equal(text, File.ReadAllText(session.FilePath));

        var copy = (DesignDialogData)dialog.Clone();
        copy.Title = "A \"new\" one";
        editor.ReplaceResource(copy, "Title");
        Assert.Contains("title \"A \\\"new\\\" one\";", session.RenderText());
    }

    // ── Adding and removing resources ─────────────────────────────────────

    [Fact]
    public void AddResource_AppendsAfterExisting_WithBlankLine()
    {
        using var dir = new TempDir();
        var (session, editor) = Scripts.Open(dir, Scripts.Dialog);
        string original = session.RenderText();
        editor.AddResource(DesignResourceKind.Menu, "menu.main");
        string saved = session.RenderText();

        Assert.StartsWith(original.TrimEnd('\r', '\n'), saved);
        Assert.Contains(NewLineOf(saved) + NewLineOf(saved) + "resource menu \"menu.main\" {", saved);
        Assert.Empty(TrcSource.Parse(saved).Diagnostics);
    }

    [Fact]
    public void RemoveResource_KeepsOthersVerbatim()
    {
        using var dir = new TempDir();
        var (session, editor) = Scripts.Open(dir, Scripts.Dialog);
        string original = session.RenderText();
        var table = session.Document.Resources.Single(r => r.Kind == DesignResourceKind.Strings);
        editor.DeleteResource(table.Id);
        string saved = session.RenderText();

        Assert.DoesNotContain("app.strings", saved);
        int end = original.IndexOf("resource strings", StringComparison.Ordinal);
        Assert.StartsWith(original[..end].TrimEnd(), saved);
    }

    [Fact]
    public void AddConstant_GoesAfterExistingConstants()
    {
        using var dir = new TempDir();
        var (session, editor) = Scripts.Open(dir, Scripts.Dialog);
        var list = session.Document.Constants.Select(c => c.Clone()).ToList();
        list.Add(new DesignConstItem { Name = "cmBye", Value = 1001 });
        editor.SetConstants(list);
        string saved = session.RenderText();

        string nl = NewLineOf(saved);
        Assert.Contains("const cmGreet = 1000;" + nl + "const cmBye = 1001;", saved);
    }

    [Fact]
    public void DuplicateResource_WritesCopyAfterOriginal()
    {
        using var dir = new TempDir();
        var (session, editor) = Scripts.Open(dir, Scripts.Dialog);
        var dialog = session.Document.Dialogs.First();
        editor.DuplicateResource(dialog.Id);
        string saved = session.RenderText();

        int a = saved.IndexOf("\"dialog.about\"", StringComparison.Ordinal);
        int b = saved.IndexOf("\"dialog.about_copy\"", StringComparison.Ordinal);
        int c = saved.IndexOf("\"app.strings\"", StringComparison.Ordinal);
        Assert.True(a >= 0 && a < b && b < c);
        Assert.Equal(2, CountOf(saved, "static \"~H~ello\""));
    }

    // ── Undo and redo ─────────────────────────────────────────────────────

    [Fact]
    public void UndoAll_ThenSave_IsByteIdentical()
    {
        using var dir = new TempDir();
        var (session, editor) = Scripts.Open(dir, Scripts.Dialog, bom: true);
        session.CreateBackup = false;
        byte[] original = File.ReadAllBytes(session.FilePath);
        var dialog = session.Document.Dialogs.First();
        editor.MoveControls(dialog.Id, new[] { dialog.Controls[0].Id }, 2, 1);
        editor.AddResource(DesignResourceKind.StatusBar);
        editor.DeleteControls(dialog.Id, new[] { dialog.Controls[1].Id });
        while (session.Undo()) { }

        Assert.False(session.IsDirty);
        session.Save();
        Assert.Equal(original, File.ReadAllBytes(session.FilePath));
    }

    [Fact]
    public void UndoRedo_ThenSave_EqualsSaveWithoutUndo()
    {
        using var dir = new TempDir();
        var (s1, e1) = Scripts.Open(dir, Scripts.Dialog, "one.trc");
        var (s2, e2) = Scripts.Open(dir, Scripts.Dialog, "two.trc");
        foreach (var (s, e) in new[] { (s1, e1), (s2, e2) })
        {
            var d = s.Document.Dialogs.First();
            e.MoveControls(d.Id, new[] { d.Controls[1].Id }, -3, 0);
            e.AddResource(DesignResourceKind.Menu, "menu.x");
        }
        s2.Undo();
        s2.Undo();
        s2.Redo();
        s2.Redo();

        Assert.Equal(s1.RenderText(), s2.RenderText());
    }

    [Fact]
    public void SaveUndoSave_RestoresOriginalBytes()
    {
        using var dir = new TempDir();
        var (session, editor) = Scripts.Open(dir, Scripts.Dialog);
        session.CreateBackup = false;
        byte[] original = File.ReadAllBytes(session.FilePath);
        var dialog = session.Document.Dialogs.First();
        editor.MoveControls(dialog.Id, new[] { dialog.Controls[0].Id }, 1, 1);
        session.Save();
        Assert.NotEqual(original, File.ReadAllBytes(session.FilePath));

        session.Undo();
        Assert.True(session.IsDirty);
        session.Save();
        Assert.Equal(original, File.ReadAllBytes(session.FilePath));
    }

    // ── Invalid input ─────────────────────────────────────────────────────

    [Fact]
    public void Open_InvalidSource_ReportsLineAndColumn()
    {
        using var dir = new TempDir();
        string path = dir.Write("bad.trc", "resource dialog \"d\" {\n  bounds (0, 0, 40;\n}\n");
        var ex = Assert.Throws<TrcLoadException>(() => DesignDocumentSession.Open(path));
        Assert.NotEmpty(ex.Diagnostics);
        Assert.Equal(2, ex.Diagnostics[0].Line);
    }

    [Fact]
    public void Open_InvalidUtf8_IsRefused()
    {
        using var dir = new TempDir();
        string path = dir.File("latin1.trc");
        File.WriteAllBytes(path, Encoding.Latin1.GetBytes("resource strings \"s\" { A = \"caf\u00e9\"; }\n"));
        var ex = Assert.Throws<TrcLoadException>(() => DesignDocumentSession.Open(path));
        Assert.Contains("UTF-8", ex.Message);
    }

    [Fact]
    public void Open_DialogWithoutBounds_IsRefusedWithPosition()
    {
        using var dir = new TempDir();
        string path = dir.Write("nobounds.trc", "resource dialog \"d\" {\n  title \"x\";\n}\n");
        var ex = Assert.Throws<TrcLoadException>(() => DesignDocumentSession.Open(path));
        Assert.Contains("bounds", ex.Message + string.Join(" ", ex.Diagnostics.Select(d => d.Message)), StringComparison.OrdinalIgnoreCase);
    }

    // ── Helpers ───────────────────────────────────────────────────────────

    private static string Quote(string s) => "\"" + s + "\"";

    private static string ReplaceFirst(string text, string find, string replace)
    {
        int i = text.IndexOf(find, StringComparison.Ordinal);
        Assert.True(i >= 0, $"'{find}' not found");
        return text[..i] + replace + text[(i + find.Length)..];
    }

    private static int CountOf(string text, string find)
    {
        int count = 0;
        for (int i = text.IndexOf(find, StringComparison.Ordinal); i >= 0; i = text.IndexOf(find, i + find.Length, StringComparison.Ordinal))
            count++;
        return count;
    }

    private static string NewLineOf(string text) => text.Contains("\r\n") ? "\r\n" : "\n";
}
