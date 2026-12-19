using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.DialogDesigner.Document;
using TSharpVision.DialogDesigner.Editing;
using TSharpVision.DialogDesigner.Metadata;
using TSharpVision.DialogDesigner.Model;
using TSharpVision.DialogDesigner.Properties;
using TSharpVision.DialogDesigner.Workspace;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.DialogDesigner.Tests;

/// <summary>
/// RD15-08: constants created from a picker inside a property dialog are provisional
/// (<see cref="ConstantStage"/>), and the constant category and numbering policy.
/// Editor-level tests; the same flows through the running designer are in
/// <see cref="PropertyTransactionUiTests"/>.
/// </summary>
[Collection("NonParallel")]
public sealed class PropertyTransactionTests : IDisposable
{
    private readonly DriverScope _driver = new();
    private readonly TempDir _dir = new();

    public void Dispose()
    {
        _dir.Dispose();
        _driver.Dispose();
    }

    private (DesignDocumentSession Session, DocumentEditor Editor) Open(string text = ConstantsAndFlagsTests.Script)
        => Scripts.Open(_dir, text, "tx.trc");

    private static DesignButtonData Greet(DesignDocumentSession s)
        => (DesignButtonData)s.Document.Dialogs.First().Controls.First(c => c is DesignButtonData b && b.Text == "~G~reet");

    // ── Staged constants ──────────────────────────────────────────────────

    [Fact]
    public void Stage_DoesNotTouchTheDocument_AndIsDroppedWhenNotCommitted()
    {
        var (session, editor) = Open();
        string before = session.RenderText();
        var stage = new ConstantStage(editor);
        stage.Add("cmCommand", editor.AllocateValue(ConstantCategory.Command, stage.View), ConstantCategory.Command);

        Assert.Equal(before, session.RenderText());
        Assert.Null(editor.FindConstant("cmCommand"));
        Assert.Equal(0, session.UndoCount);
        Assert.False(session.IsDirty);
        // The property sheet's view of the constants includes it, so a field may name it.
        Assert.Contains(stage, c => c.Name == "cmCommand");
        Assert.Contains(stage.View.Constants, c => c.Name == "cmCommand" && c.Value == 1010);
        // A second staged constant is numbered after the first.
        Assert.Equal(1011, editor.AllocateValue(ConstantCategory.Command, stage.View));
    }

    [Fact]
    public void Commit_DeclaresTheUsedConstantWithTheEdit_InOneUndoStep()
    {
        var (session, editor) = Open();
        string before = session.RenderText();
        var stage = new ConstantStage(editor);
        stage.Add("cmCommand", 1010, ConstantCategory.Command);
        var copy = (DesignButtonData)Greet(session).Clone();
        copy.Command = "cmCommand";

        Assert.True(editor.UpdateControl(session.Document.Dialogs.First().Id, copy, stage));
        Assert.Equal(1, session.UndoCount);
        string after = session.RenderText();
        Assert.Contains("const cmCommand = 1010;", after);
        Assert.Contains("command=cmCommand", after);
        Assert.Empty(ConstantRules.CheckReferences(session.Document));

        // One undo takes back both; one redo brings back both.
        Assert.True(session.Undo());
        Assert.Equal(before, session.RenderText());
        Assert.False(session.IsDirty);
        Assert.True(session.Redo());
        Assert.Equal(after, session.RenderText());
    }

    [Fact]
    public void Commit_LeavesOutAStagedConstantTheEditDoesNotUse()
    {
        var (session, editor) = Open();
        var stage = new ConstantStage(editor);
        stage.Add("cmCommand", 1010, ConstantCategory.Command);
        stage.Add("cmCommand2", 1011, ConstantCategory.Command);
        var copy = (DesignButtonData)Greet(session).Clone();
        copy.Command = "cmCommand2";

        editor.UpdateControl(session.Document.Dialogs.First().Id, copy, stage);
        Assert.Null(editor.FindConstant("cmCommand"));
        Assert.Equal(1011, editor.FindConstant("cmCommand2").Value);
        Assert.Equal(1, session.UndoCount);
    }

    [Fact]
    public void RefusedEdit_AppliesNeitherTheConstantNorTheProperty()
    {
        var (session, editor) = Open();
        string dialogId = session.Document.Dialogs.First().Id;
        var ok = session.Document.Dialogs.First().Controls.First(c => c is DesignButtonData b && b.Text == "O~K~").Clone();
        ok.Name = "btnOk";
        editor.UpdateControl(dialogId, ok);
        string before = session.RenderText();
        int undo = session.UndoCount;

        var stage = new ConstantStage(editor);
        stage.Add("cmCommand", 1010, ConstantCategory.Command);
        var copy = (DesignButtonData)Greet(session).Clone();
        copy.Command = "cmCommand";
        copy.Name = "btnOk";   // taken by the OK button: the editor refuses the edit

        Assert.Throws<DesignEditException>(() => editor.UpdateControl(dialogId, copy, stage));
        Assert.Equal(before, session.RenderText());
        Assert.Null(editor.FindConstant("cmCommand"));
        Assert.Equal(undo, session.UndoCount);
    }

    [Fact]
    public void ReplaceResource_WithAStage_CommitsAMenuItemAndItsConstantTogether()
    {
        var (session, editor) = Open();
        var menu = (DesignMenuData)session.Document.Resources.First(r => r is DesignMenuData).Clone();
        var stage = new ConstantStage(editor);
        stage.Add("cmPrint", 1010, ConstantCategory.Command);
        menu.Items[0].Children[1].Command = "cmPrint";

        editor.ReplaceResource(menu, "Edit Menu Entry", stage: stage);
        Assert.Equal(1, session.UndoCount);
        Assert.Contains("const cmPrint = 1010;", session.RenderText());
        Assert.Contains("item \"~B~ye\" command=cmPrint;", session.RenderText());
        Assert.True(session.Undo());
        Assert.Null(editor.FindConstant("cmPrint"));
    }

    [Fact]
    public void Stage_RefusesADuplicateOrReservedConstant()
    {
        var (_, editor) = Open();
        var stage = new ConstantStage(editor);
        stage.Add("cmCommand", 1010, ConstantCategory.Command);
        Assert.Throws<DesignEditException>(() => stage.Add("cmCommand", 1011, ConstantCategory.Command));   // staged name
        Assert.Throws<DesignEditException>(() => stage.Add("cmOther", 1010, ConstantCategory.Command));     // staged value
        Assert.Throws<DesignEditException>(() => stage.Add("cmGreet", 1012, ConstantCategory.Command));     // document name
        Assert.Throws<DesignEditException>(() => stage.Add("cmLow", 42, ConstantCategory.Command));        // reserved
        Assert.Single(stage.Staged);
    }

    [Fact]
    public void StandaloneAddConstant_StaysImmediate()
    {
        var (session, editor) = Open();
        editor.AddConstant("cmLater", 3000, ConstantCategory.Command);
        Assert.Equal(1, session.UndoCount);
        Assert.NotNull(editor.FindConstant("cmLater"));
    }

    // ── Category policy ───────────────────────────────────────────────────

    [Fact]
    public void Category_IsDerivedFromTheScriptOnly_SameAfterSaveAndReopen()
    {
        var (session, editor) = Open();
        // Created as a command, but neither used nor prefixed: Other now and after reopening.
        editor.AddConstant("Greeting", 3000, ConstantCategory.Command);
        editor.AddConstant("cmSpare", 3001, ConstantCategory.Command);
        editor.AddConstant("hcLater", 30, ConstantCategory.HelpContext);
        var before = Categories(session.Document);
        Assert.Equal(ConstantCategory.Other, before["Greeting"]);
        Assert.Equal(ConstantCategory.Command, before["cmSpare"]);
        Assert.Equal(ConstantCategory.HelpContext, before["hcLater"]);
        Assert.Equal(ConstantCategory.Command, before["cmGreet"]);
        Assert.Equal(ConstantCategory.Other, before["Limit"]);

        session.Save();
        var reopened = DesignDocumentSession.Open(session.FilePath);
        Assert.Equal(before, Categories(reopened.Document));
    }

    [Fact]
    public void Category_FollowsUse_ForLegacyNamesWithoutAPrefix()
    {
        var (session, editor) = Open(ConstantsAndFlagsTests.Script
            .Replace("const Limit = 5;", "const Limit = 5;\nconst OKAY = 2000;\nconst Topic = 40;")
            .Replace("command=cmFarewell", "command=OKAY")
            .Replace("help hcAbout;", "help Topic;"));
        var doc = session.Document;
        Assert.Equal((ConstantCategory.Command, CategoryReason.Use), ConstantReferences.Classify(doc, "OKAY"));
        Assert.Equal((ConstantCategory.HelpContext, CategoryReason.Use), ConstantReferences.Classify(doc, "Topic"));
        Assert.Equal((ConstantCategory.Command, CategoryReason.Prefix), ConstantReferences.Classify(doc, "cmFarewell"));
        Assert.Equal((ConstantCategory.Other, CategoryReason.NoClue), ConstantReferences.Classify(doc, "Limit"));
        Assert.Contains("uses it as one", ConstantReferences.Explain(doc, "OKAY"));
        Assert.Contains("not used yet", ConstantReferences.Explain(doc, "cmFarewell"));
        Assert.Contains("no cm/hc prefix", ConstantReferences.Explain(doc, "Limit"));
        // Legacy names stay valid: no identifier problems, and renaming keeps working.
        Assert.Empty(ConstantRules.CheckReferences(doc));
        editor.RenameConstant("OKAY", "Okay2");
        Assert.Equal(ConstantCategory.Command, ConstantReferences.Classify(session.Document, "Okay2").Category);
    }

    [Fact]
    public void Category_MixedUseWithoutPrefix_IsOther_AndExplained()
    {
        var (session, editor) = Open(ConstantsAndFlagsTests.Script
            .Replace("const Limit = 5;", "const Limit = 5;\nconst Both = 2000;")
            .Replace("command=cmFarewell", "command=Both")
            .Replace("help hcAbout;", "help Both;"));
        Assert.Equal((ConstantCategory.Other, CategoryReason.MixedUse), ConstantReferences.Classify(session.Document, "Both"));
        Assert.Contains("both", ConstantReferences.Explain(session.Document, "Both"));
        Assert.Contains(ConstantRules.CheckReferences(session.Document), p => p.Identifier == "Both");
    }

    [Theory]
    [InlineData("Greeting", ConstantCategory.Command, true)]
    [InlineData("cmGreeting", ConstantCategory.Command, false)]
    [InlineData("hcGreeting", ConstantCategory.Command, true)]
    [InlineData("hcTopic", ConstantCategory.HelpContext, false)]
    [InlineData("Topic", ConstantCategory.HelpContext, true)]
    [InlineData("Limit", ConstantCategory.Other, false)]
    [InlineData("cmLimit", ConstantCategory.Other, true)]
    [InlineData("cmd", ConstantCategory.Other, false)]    // "cmd": no capital after cm, so no prefix
    public void CategoryNote_ExplainsWhenTheNameWillNotKeepTheKind(string name, ConstantCategory intended, bool note)
    {
        string text = ConstantReferences.CategoryNote(name, intended);
        Assert.Equal(note, text != null);
        if (note) Assert.Contains("stores no category", text);
        if (note && intended == ConstantCategory.Command) Assert.Contains("'cm'", text);
    }

    private static Dictionary<string, ConstantCategory> Categories(DesignDocument doc)
        => doc.Constants.ToDictionary(c => c.Name, c => ConstantReferences.Classify(doc, c));

    // ── Numbering ─────────────────────────────────────────────────────────

    [Fact]
    public void Allocate_FromACustomStart_SkipsFrameworkAndScriptValues()
    {
        var (session, editor) = Open();
        var doc = session.Document;
        Assert.Equal(1010, ConstantRules.Allocate(doc, ConstantCategory.Command));   // default start (100), after cmFarewell
        Assert.Equal(2000, ConstantRules.Allocate(doc, ConstantCategory.Command, new ConstantNumbering(CommandStart: 2000)));
        // Script commands above the start: numbering continues after the highest of them.
        Assert.Equal(1010, ConstantRules.Allocate(doc, ConstantCategory.Command, new ConstantNumbering(CommandStart: 500)));
        // A start inside the framework range moves past it.
        Assert.Equal(1010, ConstantRules.Allocate(doc, ConstantCategory.Command, new ConstantNumbering(CommandStart: 1002)));
        Assert.Equal(50, ConstantRules.Allocate(doc, ConstantCategory.HelpContext, new ConstantNumbering(HelpContextStart: 50)));
        // A start below the reserved values is raised to the first free one.
        Assert.Equal(IdentifierCatalog.FirstUserCommand, new ConstantNumbering(CommandStart: 5).StartFor(ConstantCategory.Command));

        editor.Numbering = new ConstantNumbering(CommandStart: 2000);
        Assert.Equal(2000, editor.AllocateValue(ConstantCategory.Command));
        editor.AddConstant("cmFirst", 2000, ConstantCategory.Command);
        Assert.Equal(2001, editor.AllocateValue(ConstantCategory.Command));
    }

    [Fact]
    public void Allocate_NeverReusesTheValueOfAnUncategorizedConstant()
    {
        // "Spare" has no prefix and no use: it may be meant as a command, so 1010 is skipped.
        var (session, _) = Open(ConstantsAndFlagsTests.Script.Replace("const Limit = 5;", "const Limit = 5;\nconst Spare = 1010;"));
        Assert.Equal(ConstantCategory.Other, ConstantReferences.Classify(session.Document, "Spare").Category);
        Assert.Equal(1011, ConstantRules.Allocate(session.Document, ConstantCategory.Command));
    }

    [Fact]
    public void Allocate_AtTheTopOfTheRange_FallsBackOrRefuses()
    {
        var (session, _) = Open(ConstantsAndFlagsTests.Script.Replace("const Limit = 5;", "const Limit = 5;\nconst cmTop = 65535;"));
        // After the highest (65535) nothing is left above: the lowest free value from the start.
        Assert.Equal(100, ConstantRules.Allocate(session.Document, ConstantCategory.Command));
        Assert.Equal(65534, ConstantRules.Allocate(session.Document, ConstantCategory.Command, new ConstantNumbering(CommandStart: 65534)));
        var ex = Assert.Throws<DesignEditException>(() =>
            ConstantRules.Allocate(session.Document, ConstantCategory.Command, new ConstantNumbering(CommandStart: 65535)));
        Assert.Contains("Constant numbering", ex.Message);
    }

    [Theory]
    [InlineData(ConstantCategory.Command, 100L, true)]
    [InlineData(ConstantCategory.Command, 99L, false)]
    [InlineData(ConstantCategory.Command, 65535L, true)]
    [InlineData(ConstantCategory.Command, 65536L, false)]
    [InlineData(ConstantCategory.HelpContext, 2L, true)]
    [InlineData(ConstantCategory.HelpContext, 1L, false)]
    public void CheckStart_KeepsTheReservedAndUShortLimits(ConstantCategory category, long start, bool ok)
        => Assert.Equal(ok, ConstantRules.CheckStart(category, start) == null);

    [Fact]
    public void ReservedAndOverflowChecks_StillApplyToExplicitValues()
    {
        var (session, editor) = Open();
        string before = session.RenderText();
        Assert.Throws<DesignEditException>(() => editor.AddConstant("cmA", 99, ConstantCategory.Command));
        Assert.Throws<DesignEditException>(() => editor.AddConstant("cmA", 1005, ConstantCategory.Command));
        Assert.Throws<DesignEditException>(() => editor.AddConstant("cmA", 65536, ConstantCategory.Command));
        Assert.Throws<DesignEditException>(() => editor.AddConstant("hcA", 1, ConstantCategory.HelpContext));
        Assert.Throws<DesignEditException>(() => editor.AddConstant("A", 1L + int.MaxValue, ConstantCategory.Other));
        Assert.Equal(before, session.RenderText());
    }

    [Fact]
    public void NumberingAndCategories_DoNotChangeTheScriptOrTheGeneratedCSharp()
    {
        var (session, editor) = Open();
        var settings = Generation.CSharpGeneratorSettings.DefaultFor(session.FilePath, "\n");
        string generated = Generation.CSharpIdentifierGenerator.Generate(session.Document, settings, "tx.trc");
        string text = session.RenderText();

        editor.Numbering = new ConstantNumbering(CommandStart: 4000, HelpContextStart: 400);
        foreach (var c in session.Document.Constants) _ = ConstantReferences.Explain(session.Document, c.Name);

        Assert.Equal(text, session.RenderText());
        Assert.False(session.IsDirty);
        Assert.Equal(generated, Generation.CSharpIdentifierGenerator.Generate(session.Document, settings, "tx.trc"));
    }
}

/// <summary>
/// RD15-08 in the running designer (80×25, headless): the property dialogs with a constant
/// created from their pickers, cancelled or confirmed, nested, repeated and refused; the
/// Constants Manager's category note; Options ▸ Constant numbering. Real key events
/// through the nested modal loops (<see cref="ModalScript"/>).
/// </summary>
[Collection("NonParallel")]
public sealed class PropertyTransactionUiTests : DesignerAppFixture
{
    private readonly TempDir _dir;
    private readonly string _path;
    private ushort _answer = Views.cmYes;

    public PropertyTransactionUiTests() : this(new TempDir()) { }

    private PropertyTransactionUiTests(TempDir dir) : this(dir, dir.Write("ui.trc", ConstantsAndFlagsTests.Script)) { }

    private PropertyTransactionUiTests(TempDir dir, string path) : base(path)
    {
        _dir = dir;
        _path = path;
        _app.MessageBoxHandler = (text, _) =>
        {
            _messages.Add(text);
            return _answer;
        };
    }

    public override void Dispose()
    {
        base.Dispose();
        _dir.Dispose();
    }

    private string Text => _app.Session.RenderText();
    private int UndoCount => _app.Session.UndoCount;

    private DesignButtonData Greet => (DesignButtonData)Dialog.Controls.First(c => c is DesignButtonData b && b.Text == "~G~reet");

    private ModalScript Script() => new(_app);

    private void EditGreet() => _app.EditControl(Surface.DialogId, Greet.Id);

    private static bool IsControlSheet(PropertyDialog p) => p.EditorOf("Command") != null && p.EditorOf("Key") == null;
    private static bool IsViewFields(PropertyDialog p) => p.EditorOf("Event mask") != null;
    private static bool IsNewSheet(PropertyDialog p) => p.EditorOf("Kind") != null;
    private static string Data(PropertyDialog p, string label) => ((TInputLine)p.EditorOf(label)).Data;

    private static TEvent Enter => Key(Keys.kbEnter);
    private static TEvent Esc => Key(Keys.kbEsc);
    private static TEvent[] Type(string text) => text.Select(Char).ToArray();

    /// <summary>Steps: open the command picker, New, accept the proposed constant, select it.</summary>
    private void CreateCommandInPicker(ModalScript s, string expectName, int expectValue, string prefix = "")
    {
        s.On<ConstantsDialog>(prefix + "picker", c => c.Stage != null && c.FocusedRow?.Name != expectName, c =>
        {
            Assert.DoesNotContain(c.Rows, r => r.Name == expectName);
            s.Send(Command(ConstantsDialog.CmNew));
        });
        s.On<PropertyDialog>(prefix + "new constant", IsNewSheet, p =>
        {
            Assert.Equal(expectName, Data(p, "Name"));
            s.Send(Enter);
        });
        s.On<ConstantsDialog>(prefix + "created", c => c.FocusedRow?.Name == expectName, c =>
        {
            Assert.Equal(expectValue, c.FocusedRow.Value);
            Assert.True(c.Stage.IsStaged(expectName));
            Assert.Null(_app.Editor.FindConstant(expectName));   // provisional: not in the document
            s.Send(Enter);                                       // Select
        });
    }

    [Fact]
    public void CreateConstant_ThenCancelTheProperties_LeavesNothingBehind()
    {
        string original = Text;
        var s = Script();
        s.On<PropertyDialog>("button sheet", IsControlSheet, _ => s.Send(Key(Keys.kbAltC), Key(Keys.kbDown)));
        CreateCommandInPicker(s, "cmCommand", 1010);
        s.On<PropertyDialog>("chosen", p => IsControlSheet(p) && Data(p, "Command") == "cmCommand", _ => s.Send(Esc));
        s.Start();
        EditGreet();

        s.AssertCompleted();
        Assert.Equal(original, Text);
        Assert.Null(_app.Editor.FindConstant("cmCommand"));
        Assert.Equal("cmGreet", Greet.Command);
        Assert.Equal(0, UndoCount);
        Assert.False(_app.Session.IsDirty);
    }

    [Fact]
    public void CreateConstant_ThenConfirm_IsOneUndoStep_AndPersists()
    {
        string original = Text;
        var s = Script();
        s.On<PropertyDialog>("button sheet", IsControlSheet, _ => s.Send(Key(Keys.kbAltC), Key(Keys.kbDown)));
        CreateCommandInPicker(s, "cmCommand", 1010);
        s.On<PropertyDialog>("chosen", p => IsControlSheet(p) && Data(p, "Command") == "cmCommand", _ => s.Send(Enter));
        s.Start();
        EditGreet();

        s.AssertCompleted();
        Assert.Equal("cmCommand", Greet.Command);
        Assert.Equal(1010, _app.Editor.FindConstant("cmCommand").Value);
        Assert.Equal(1, UndoCount);
        string edited = Text;

        // One undo takes back the constant and the command.
        Assert.True(_app.Execute(Cmd.Undo));
        Assert.Equal(original, Text);
        Assert.Null(_app.Editor.FindConstant("cmCommand"));
        Assert.Equal("cmGreet", Greet.Command);
        Assert.True(_app.Execute(Cmd.Redo));
        Assert.Equal(edited, Text);

        // Saved and reopened: declared, used, and a command by use.
        Assert.True(_app.Execute(Cmd.Save));
        var reopened = DesignDocumentSession.Open(_path);
        Assert.Contains(reopened.Document.Constants, c => c.Name == "cmCommand" && c.Value == 1010);
        Assert.Equal((ConstantCategory.Command, CategoryReason.Use), ConstantReferences.Classify(reopened.Document, "cmCommand"));
        Assert.Empty(ConstantRules.CheckReferences(reopened.Document));
    }

    [Fact]
    public void RepeatedSessions_ReflectOnlyCommittedChanges()
    {
        // First session: create and cancel.
        var s = Script();
        s.On<PropertyDialog>("button sheet", IsControlSheet, _ => s.Send(Key(Keys.kbAltC), Key(Keys.kbDown)));
        CreateCommandInPicker(s, "cmCommand", 1010);
        s.On<PropertyDialog>("chosen", p => IsControlSheet(p) && Data(p, "Command") == "cmCommand", _ => s.Send(Esc));
        s.Start();
        EditGreet();
        s.AssertCompleted();

        // Second session: the picker no longer lists it, the field shows the committed value,
        // and the same name and value are proposed again.
        s = Script();
        s.On<PropertyDialog>("button sheet again", p => IsControlSheet(p) && Data(p, "Command") == "cmGreet",
            _ => s.Send(Key(Keys.kbAltC), Key(Keys.kbDown)));
        CreateCommandInPicker(s, "cmCommand", 1010, "2: ");
        // Within one session a second constant is numbered after the staged one; only the one chosen is kept.
        s.On<PropertyDialog>("chosen once", p => IsControlSheet(p) && Data(p, "Command") == "cmCommand",
            _ => s.Send(Key(Keys.kbAltC), Key(Keys.kbDown)));
        s.On<ConstantsDialog>("picker lists the staged one", c => c.FocusedRow?.Name == "cmCommand", c =>
        {
            Assert.Contains(c.Rows, r => r.Name == "cmCommand");
            s.Send(Command(ConstantsDialog.CmNew));
        });
        s.On<PropertyDialog>("second new", IsNewSheet, p =>
        {
            Assert.Equal("cmCommand2", Data(p, "Name"));
            s.Send(Enter);
        });
        s.On<ConstantsDialog>("second created", c => c.FocusedRow?.Name == "cmCommand2", c =>
        {
            Assert.Equal(1011, c.FocusedRow.Value);
            s.Send(Enter);
        });
        s.On<PropertyDialog>("chosen twice", p => IsControlSheet(p) && Data(p, "Command") == "cmCommand2", _ => s.Send(Enter));
        s.Start();
        EditGreet();

        s.AssertCompleted();
        Assert.Null(_app.Editor.FindConstant("cmCommand"));
        Assert.Equal(1011, _app.Editor.FindConstant("cmCommand2").Value);
        Assert.Equal("cmCommand2", Greet.Command);
        Assert.Equal(1, UndoCount);
    }

    [Fact]
    public void NestedHelpPicker_ConfirmedInside_CancelledOutside_LeavesNothing()
    {
        string original = Text;
        var s = Script();
        s.On<PropertyDialog>("button sheet", IsControlSheet, _ => s.Send(Command(PropertyDialog.CmAdvanced)));
        s.On<PropertyDialog>("view fields", IsViewFields, _ => s.Send(Key(Keys.kbAltH), Key(Keys.kbDown)));
        s.On<ConstantsDialog>("help picker", c => c.Stage != null, c =>
        {
            // No Edit, Rename or Delete here: those would change the document at once.
            Assert.Null(c.FindButton(ConstantsDialog.CmEdit));
            Assert.Null(c.FindButton(ConstantsDialog.CmRename));
            Assert.Null(c.FindButton(ConstantsDialog.CmDelete));
            Assert.NotNull(c.FindButton(ConstantsDialog.CmNew));
            s.Send(Command(ConstantsDialog.CmNew));
        });
        s.On<PropertyDialog>("new help context", IsNewSheet, p =>
        {
            Assert.Equal("hcTopic", Data(p, "Name"));
            s.Send(Enter);
        });
        s.On<ConstantsDialog>("created", c => c.FocusedRow?.Name == "hcTopic", c =>
        {
            Assert.Equal(11, c.FocusedRow.Value);
            s.Send(Enter);
        });
        s.On<PropertyDialog>("view fields chosen", p => IsViewFields(p) && Data(p, "Help context") == "hcTopic", _ => s.Send(Enter));
        s.On<PropertyDialog>("button sheet again", IsControlSheet, _ => s.Send(Esc));
        s.Start();
        EditGreet();

        s.AssertCompleted();
        Assert.Equal(original, Text);
        Assert.Null(_app.Editor.FindConstant("hcTopic"));
        Assert.Equal(0, UndoCount);
    }

    [Fact]
    public void NestedHelpPicker_ConfirmedTwice_CommitsBothInOneStep()
    {
        var s = Script();
        s.On<PropertyDialog>("button sheet", IsControlSheet, _ => s.Send(Command(PropertyDialog.CmAdvanced)));
        s.On<PropertyDialog>("view fields", IsViewFields, _ => s.Send(Key(Keys.kbAltH), Key(Keys.kbDown)));
        s.On<ConstantsDialog>("help picker", c => c.Stage != null, _ => s.Send(Command(ConstantsDialog.CmNew)));
        s.On<PropertyDialog>("new help context", IsNewSheet, _ => s.Send(Enter));
        s.On<ConstantsDialog>("created", c => c.FocusedRow?.Name == "hcTopic", _ => s.Send(Enter));
        s.On<PropertyDialog>("view fields chosen", p => IsViewFields(p) && Data(p, "Help context") == "hcTopic", _ => s.Send(Enter));
        s.On<PropertyDialog>("button sheet again", IsControlSheet, _ => s.Send(Enter));
        s.Start();
        EditGreet();

        s.AssertCompleted();
        Assert.Equal("hcTopic", Greet.Help);
        Assert.Equal(11, _app.Editor.FindConstant("hcTopic").Value);
        Assert.Equal(1, UndoCount);
        Assert.Contains("help=hcTopic", Text);
    }

    [Fact]
    public void RefusedEdit_AfterCreatingAConstant_AppliesNothing()
    {
        // The OK button gets a name; the Greet button is then given the same name.
        var ok = Dialog.Controls.First(c => c is DesignButtonData b && b.Text == "O~K~").Clone();
        ok.Name = "btnOk";
        _app.Editor.UpdateControl(Surface.DialogId, ok);
        string before = Text;

        var s = Script();
        s.On<PropertyDialog>("button sheet", IsControlSheet, _ => s.Send(Key(Keys.kbAltC), Key(Keys.kbDown)));
        CreateCommandInPicker(s, "cmCommand", 1010);
        s.On<PropertyDialog>("chosen", p => IsControlSheet(p) && Data(p, "Command") == "cmCommand",
            _ => s.Send(new[] { Key(Keys.kbAltN) }.Concat(Type("btnOk")).Append(Enter).ToArray()));
        s.Start();
        EditGreet();

        s.AssertCompleted();
        Assert.Contains(_messages, m => m.Contains("already named"));
        Assert.Equal(before, Text);
        Assert.Null(_app.Editor.FindConstant("cmCommand"));
        Assert.Equal(1, UndoCount);
    }

    [Fact]
    public void InvalidField_KeepsTheDialogOpen_AndCancelLeavesNothing()
    {
        string original = Text;
        var s = Script();
        s.On<PropertyDialog>("button sheet", IsControlSheet, _ => s.Send(Key(Keys.kbAltC), Key(Keys.kbDown)));
        CreateCommandInPicker(s, "cmCommand", 1010);
        s.On<PropertyDialog>("chosen", p => IsControlSheet(p) && Data(p, "Command") == "cmCommand",
            _ => s.Send(new[] { Key(Keys.kbAltP) }.Concat(Type("x")).Append(Enter).ToArray()));
        s.On<TDialog>("error box", d => d is not PropertyDialog && d is not ConstantsDialog, _ => s.Send(Enter));
        s.On<PropertyDialog>("still open", IsControlSheet, _ => s.Send(Esc));
        s.Start();
        EditGreet();

        s.AssertCompleted();
        Assert.Equal(original, Text);
        Assert.Null(_app.Editor.FindConstant("cmCommand"));
        Assert.Equal(0, UndoCount);
    }

    [Fact]
    public void MenuItemEditor_CreateCancel_ThenCreateConfirm()
    {
        string original = Text;
        string menuId = _app.Session.Document.Resources.First(r => r is DesignMenuData).Id;
        _app.Explorer.SelectResource(menuId);
        Assert.True(_app.Execute(Cmd.OpenResource));
        var list = _app.ListWindows[menuId];
        int bye = list.Rows.ToList().FindIndex(r => r.Text.Contains("~B~ye"));
        list.FocusRow(bye);

        static bool IsItemSheet(PropertyDialog p) => p.EditorOf("Command") != null && p.EditorOf("Key") != null;

        var s = Script();
        s.On<PropertyDialog>("item sheet", IsItemSheet, _ => s.Send(Key(Keys.kbAltC), Key(Keys.kbDown)));
        CreateCommandInPicker(s, "cmCommand", 1010);
        s.On<PropertyDialog>("chosen", p => IsItemSheet(p) && Data(p, "Command") == "cmCommand", _ => s.Send(Esc));
        s.Start();
        list.Execute(ResourceListWindow.CmEditRow);
        s.AssertCompleted();
        Assert.Equal(original, Text);
        Assert.Equal(0, UndoCount);

        s = Script();
        s.On<PropertyDialog>("item sheet", IsItemSheet, _ => s.Send(Key(Keys.kbAltC), Key(Keys.kbDown)));
        CreateCommandInPicker(s, "cmCommand", 1010, "2: ");
        s.On<PropertyDialog>("chosen", p => IsItemSheet(p) && Data(p, "Command") == "cmCommand", _ => s.Send(Enter));
        s.Start();
        list.FocusRow(bye);
        list.Execute(ResourceListWindow.CmEditRow);
        s.AssertCompleted();
        Assert.Contains("item \"~B~ye\" command=cmCommand;", Text);
        Assert.Contains("const cmCommand = 1010;", Text);
        Assert.Equal(1, UndoCount);
        Assert.True(_app.Execute(Cmd.Undo));
        Assert.Equal(original, Text);
    }

    [Fact]
    public void ConstantsManager_NewCustomName_ExplainsTheCategory_AndStaysImmediate()
    {
        _answer = Views.cmNo;
        var s = Script();
        s.On<ConstantsDialog>("manager", c => c.Stage == null, c =>
        {
            Assert.NotNull(c.FindButton(ConstantsDialog.CmEdit));
            s.Send(Command(ConstantsDialog.CmNew));
        });
        s.On<PropertyDialog>("new sheet", IsNewSheet,
            _ => s.Send(new[] { Key(Keys.kbAltN) }.Concat(Type("Greeting")).Append(Enter).ToArray()));
        s.On<PropertyDialog>("asked again after No", p => IsNewSheet(p) && _messages.Count == 1, _ =>
        {
            _answer = Views.cmYes;
            s.Send(Enter);
        });
        s.On<ConstantsDialog>("created", c => c.FocusedRow?.Name == "Greeting", c =>
        {
            Assert.Equal(ConstantCategory.Other, c.FocusedRow.Category);
            Assert.Equal(1010, c.FocusedRow.Value);
            s.Send(Esc);
        });
        s.Start();
        Dispatch(Command(Cmd.Constants));

        s.AssertCompleted();
        Assert.Equal(2, _messages.Count);
        Assert.Contains("stores no category", _messages[0]);
        Assert.Contains("cmGreeting", _messages[0]);
        // Immediate: in the document as soon as the manager created it.
        Assert.Equal(1010, _app.Editor.FindConstant("Greeting").Value);
        Assert.Equal(1, UndoCount);
        Assert.True(_app.Execute(Cmd.Save));
        Assert.Equal(ConstantCategory.Other, ConstantReferences.Classify(DesignDocumentSession.Open(_path).Document, "Greeting").Category);
    }

    [Fact]
    public void ConstantNumbering_SetsTheStart_ForNewConstants()
    {
        var s = Script();
        s.On<PropertyDialog>("numbering", p => p.EditorOf("First command") != null, p =>
        {
            Assert.Equal("100", Data(p, "First command"));
            Assert.Equal("2", Data(p, "First help context"));
            s.Send(Type("50").Append(Enter).ToArray());   // below the reserved values: refused
        });
        s.On<TDialog>("error box", d => d is not PropertyDialog, _ => s.Send(Enter));
        s.On<PropertyDialog>("numbering again", p => p.EditorOf("First command") != null,
            _ => s.Send(new[] { Key(Keys.kbTab), Key(Keys.kbAltC) }.Concat(Type("2000")).Append(Enter).ToArray()));
        s.Start();
        Dispatch(Command(Cmd.ConstantNumbering));
        s.AssertCompleted();
        Assert.Equal(2000, _app.Numbering.StartFor(ConstantCategory.Command));
        Assert.Contains(_messages, m => m.Contains("numbered from 2000") && m.Contains("cannot see constants"));
        Assert.False(_app.Session.IsDirty);   // a preference, not a script change

        s = Script();
        s.On<PropertyDialog>("button sheet", IsControlSheet, _ => s.Send(Key(Keys.kbAltC), Key(Keys.kbDown)));
        CreateCommandInPicker(s, "cmCommand", 2000);
        s.On<PropertyDialog>("chosen", p => IsControlSheet(p) && Data(p, "Command") == "cmCommand", _ => s.Send(Enter));
        s.Start();
        EditGreet();
        s.AssertCompleted();
        Assert.Contains("const cmCommand = 2000;", Text);
    }

    private string Screen()
    {
        _app.Redraw();
        return string.Join("\n", Enumerable.Range(0, 25).Select(y => Row(0, y, 80)));
    }

    // RD15-08 acceptance on the SDL copy: the picker's first line, the "Value" label of the
    // new-constant sheet and the numbering labels were cut off at 80 columns.
    [Fact]
    public void PickerNewSheetAndNumbering_ShowTheirWholeTexts()
    {
        string picker = null, sheet = null, staged = null, helpPicker = null, numbering = null;
        var s = Script();
        s.On<PropertyDialog>("button sheet", IsControlSheet, _ => s.Send(Key(Keys.kbAltC), Key(Keys.kbDown)));
        s.On<ConstantsDialog>("picker", c => c.Stage != null, _ =>
        {
            picker = Screen();
            s.Send(Command(ConstantsDialog.CmNew));
        });
        s.On<PropertyDialog>("new constant", IsNewSheet, _ =>
        {
            sheet = Screen();
            s.Send(Enter);
        });
        s.On<ConstantsDialog>("staged", c => c.FocusedRow?.Name == "cmCommand", _ =>
        {
            staged = Screen();
            s.Send(Esc);
        });
        s.On<PropertyDialog>("button sheet again", IsControlSheet, _ => s.Send(Esc));
        s.Start();
        EditGreet();
        s.AssertCompleted();

        var constants = new ConstantsDialog(_app, _app.Editor, ConstantCategory.HelpContext, stage: new ConstantStage(_app.Editor));
        _app.DeskTop.Insert(constants);
        helpPicker = Screen();
        _app.DeskTop.Remove(constants);
        constants.ShutDown();

        s = Script();
        s.On<PropertyDialog>("numbering", p => p.EditorOf("First command") != null, _ =>
        {
            numbering = Screen();
            s.Send(Esc);
        });
        s.Start();
        Dispatch(Command(Cmd.ConstantNumbering));
        s.AssertCompleted();

        Assert.Contains("Script commands, other constants and built-in commands.", picker);
        Assert.Contains("Script help contexts, other constants and hcNoContext.", helpPicker);
        Assert.Contains("Value (empty: auto)", sheet);
        // The note on a provisional constant is longer than a row: it continues on the next.
        Assert.Contains("cmCommand = 1010: new; added when the property dialog is confirmed and", staged);
        Assert.Contains("uses it.", staged);
        Assert.Null(_app.Editor.FindConstant("cmCommand"));   // the property dialog was cancelled
        Assert.Equal(new[] { "one two", "three", "", "abcdefg", "h" }, InfoLine.Wrap("one two three\n\nabcdefgh", 7));
        Assert.Contains("First command", numbering);
        Assert.Contains("First help context", numbering);
    }

    // RD15-08 acceptance: in the constants manager Alt+N opened Rename (Re~n~ame) instead
    // of New, and renamed a constant. New is Alt+N, Rename is Alt+M.
    [Fact]
    public void ConstantsManager_AltN_IsNew_AltM_IsRename()
    {
        string original = Text;
        bool renameOpened = false;
        var s = Script();
        s.On<ConstantsDialog>("manager", c => c.Stage == null, _ => s.Send(Key(Keys.kbAltN)));
        s.On<PropertyDialog>("new sheet", IsNewSheet, _ => s.Send(Esc));
        s.On<ConstantsDialog>("manager again", c => c.Stage == null, _ => s.Send(Key(Keys.kbAltM)));
        s.On<PropertyDialog>("rename sheet", p => !IsNewSheet(p), _ =>
        {
            renameOpened = true;
            s.Send(Esc);
        });
        s.On<ConstantsDialog>("manager last", c => c.Stage == null, _ => s.Send(Esc));
        s.Start();
        Dispatch(Command(Cmd.Constants));

        s.AssertCompleted();
        Assert.True(renameOpened);
        Assert.Equal(original, Text);
        Assert.Equal(0, UndoCount);
    }

    // RD15-08 acceptance: in the Options editor two descriptions and the Default line were
    // cut off. Every flag row and the whole default must be on an 80x25 screen.
    [Fact]
    public void FlagEditors_ShowEveryDescriptionAndTheWholeDefault()
    {
        foreach (var group in FlagGroup.All)
        {
            // A default of four flags, like a button's ofSelectable | ofFirstClick | ofPreProcess
            // | ofPostProcess: longer than one row.
            var four = group.Flags.Take(4).ToList();
            int all = four.Aggregate(0, (v, f) => v | f.Mask);
            // For Options, a value with an unknown bit adds the keep-unknown row: the tallest editor.
            int unknown = group.Id == FlagGroupId.Options
                ? Enumerable.Range(0, 16).Select(b => 1 << b).First(b => group.UnknownBits(b) != 0) | 1
                : 0;
            var dlg = new FlagsEditorDialog(group, unknown == 0 ? null : unknown, all);
            Assert.True(dlg.size.y <= _app.DeskTop.size.y, group.Title);
            _app.DeskTop.Insert(dlg);
            string screen = Screen();
            _app.DeskTop.Remove(dlg);
            dlg.ShutDown();
            foreach (var f in group.Flags)
                Assert.Contains($"{f.Name,-18}{f.Description}", screen);
            // The default wraps over two rows instead of being cut.
            var rows = InfoLine.Wrap($"Default: {group.Symbolic(all)} ({group.Hex(all)})", 60);
            Assert.True(rows.Count <= 2, group.Title);
            Assert.All(rows, r => Assert.Contains(r, screen));
            // So does the value line with five flags (a button with one more option).
            if (group.Id == FlagGroupId.Options)
            {
                var opts = new FlagsEditorDialog(group, 0x37, 0x35);
                _app.DeskTop.Insert(opts);
                screen = Screen();
                _app.DeskTop.Remove(opts);
                opts.ShutDown();
                var valueRows = InfoLine.Wrap(opts.ValueText, 60);
                Assert.Equal(2, valueRows.Count);
                Assert.All(valueRows, r => Assert.Contains(r, screen));
                Assert.Contains("ofPostProcess", valueRows[1]);
            }
        }
    }
}
