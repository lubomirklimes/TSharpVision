using System.Text;
using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.DialogDesigner.Document;
using TSharpVision.DialogDesigner.Editing;
using TSharpVision.DialogDesigner.Metadata;
using TSharpVision.DialogDesigner.Model;
using TSharpVision.DialogDesigner.Workspace;
using TSharpVision.ResourceCompiler;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.DialogDesigner.Tests;

/// <summary>
/// RD15-06/07: the flag and identifier catalogs, constant rules, the editor's constant
/// operations (add, edit, rename, delete) and their source-preserving writes.
/// </summary>
[Collection("NonParallel")]
public sealed class ConstantsAndFlagsTests : IDisposable
{
    private readonly DriverScope _driver = new();
    private readonly TempDir _dir = new();

    public void Dispose()
    {
        _dir.Dispose();
        _driver.Dispose();
    }

    /// <summary>A script that uses its constants as dialog help, control command/help, menu and status commands.</summary>
    internal const string Script = """
        // Identifier test script

        const cmGreet = 1000;   // greets the user
        const cmFarewell=1001;
        const hcAbout = 10; // about topic
        const Limit = 5;

        resource dialog "dialog.about" {
          bounds (0, 0, 40, 12);
          title "About";
          help hcAbout;
          button "~G~reet" bounds=(2, 8, 12, 10) command=cmGreet help=hcAbout; // greet button
          button "O~K~" bounds=(14, 8, 24, 10) command=cmOK default;
        }

        resource menu "menu.main" {
          submenu "~F~ile" {
            item "~G~reet" command=cmGreet key="F5";
            item "~B~ye" command=cmFarewell;
            item "E~x~it" command=cmQuit key="Alt+X";
          }
        }

        resource statusbar "status.main" {
          range 0 65535 {
            item "~F5~ Greet" command=cmGreet key="F5";
          }
        }
        """;

    private (DesignDocumentSession Session, DocumentEditor Editor) Open(string text = Script, string newLine = "\n", bool bom = false)
        => Scripts.Open(_dir, text.ReplaceLineEndings(newLine), "ids.trc", bom);

    // ── Flag catalog ──────────────────────────────────────────────────────

    [Fact]
    public void FlagGroups_UseTheRuntimeConstantsAndWidths()
    {
        Assert.Equal(16, FlagGroup.Options.Bits);
        Assert.Equal(16, FlagGroup.EventMask.Bits);
        Assert.Equal(8, FlagGroup.GrowMode.Bits);
        Assert.Equal(8, FlagGroup.DragMode.Bits);
        Assert.Equal(Views.ofSelectable, FlagGroup.Options.Flags.Single(f => f.Name == "ofSelectable").Mask);
        Assert.Equal(Views.ofCentered, FlagGroup.Options.Composites.Single().Mask);
        Assert.Equal(Events.evBroadcast, FlagGroup.EventMask.Flags.Single(f => f.Name == "evBroadcast").Mask);
        Assert.Equal(Views.gfGrowAll, FlagGroup.GrowMode.Composites.Single().Mask);
        Assert.Equal(Views.dmLimitAll, FlagGroup.DragMode.Composites.Single().Mask);
        foreach (var g in FlagGroup.All)
        {
            Assert.All(g.Flags, f => Assert.False(f.IsComposite, f.Name));
            Assert.All(g.Composites, c => Assert.True(c.IsComposite, c.Name));
            Assert.Equal(g.Flags.Count, g.Flags.Select(f => f.Mask).Distinct().Count());
            Assert.Equal(g.Flags.Aggregate(0, (m, f) => m | f.Mask), g.KnownMask);
            Assert.True(g.KnownMask <= g.MaxValue);
        }
    }

    [Theory]
    [InlineData(FlagGroupId.Options, 0x0305, "ofCentered | ofSelectable | ofFirstClick")]
    [InlineData(FlagGroupId.Options, 0x4001, "ofSelectable | 0x4000")]
    [InlineData(FlagGroupId.EventMask, 0x0111, "evMouseDown | evKeyDown | evCommand")]
    [InlineData(FlagGroupId.EventMask, 0x000F, "evMouse")]
    [InlineData(FlagGroupId.GrowMode, 0x0F, "gfGrowAll")]
    [InlineData(FlagGroupId.DragMode, 0x00, "0")]
    public void Symbolic_NamesCompositesFlagsAndUnknownBits(FlagGroupId id, int value, string expected)
        => Assert.Equal(expected, FlagGroup.Get(id).Symbolic(value));

    [Fact]
    public void Validate_RespectsTheUnsignedWidth()
    {
        Assert.Null(FlagGroup.Options.Validate(65535));
        Assert.NotNull(FlagGroup.Options.Validate(65536));
        Assert.NotNull(FlagGroup.Options.Validate(-1));
        Assert.Null(FlagGroup.GrowMode.Validate(255));
        Assert.NotNull(FlagGroup.GrowMode.Validate(256));
        Assert.Equal("0x00F0", FlagGroup.Options.Hex(0xF0));
        Assert.Equal("0xF0", FlagGroup.DragMode.Hex(0xF0));
        Assert.Equal(0x80, FlagGroup.GrowMode.UnknownBits(0x80 | Views.gfGrowLoX));
        Assert.Equal("70000 (out of range)", FlagGroup.Options.Display(70000));
        Assert.Equal(string.Empty, FlagGroup.Options.Display(null));
    }

    [Fact]
    public void RuntimeDefaults_MatchTheViewsTheRuntimeBuilds()
    {
        var button = new TButton(new TRect(0, 0, 10, 2), "x", 100, ButtonConstants.bfNormal);
        var data = new DesignButtonData { Name = "b", Text = "x", Command = "cmOK", Bounds = new DesignRect(1, 1, 11, 3) };
        Assert.Equal(button.options, RuntimeDefaults.ForControl(data, FlagGroupId.Options));
        Assert.Equal(button.eventMask, RuntimeDefaults.ForControl(data, FlagGroupId.EventMask));
        Assert.Equal(button.growMode, RuntimeDefaults.ForControl(data, FlagGroupId.GrowMode));
        Assert.Equal(button.dragMode, RuntimeDefaults.ForControl(data, FlagGroupId.DragMode));
        button.ShutDown();

        var dialog = new TDialog(new TRect(0, 0, 40, 10), "x");
        Assert.Equal(dialog.options, RuntimeDefaults.ForDialog(FlagGroupId.Options));
        dialog.ShutDown();
    }

    [Fact]
    public void RuntimeDefaults_IgnoreTheControlsOwnExplicitValues()
    {
        var data = new DesignButtonData { Name = "b", Text = "x", Command = "cmOK", Bounds = new DesignRect(1, 1, 11, 3), Options = 0 };
        Assert.NotEqual(0, RuntimeDefaults.ForControl(data, FlagGroupId.Options));
    }

    // ── Identifier catalog ────────────────────────────────────────────────

    [Fact]
    public void BuiltinCommands_AreTheCompilersBuiltinNames()
    {
        Assert.Equal(CommandIds.BuiltinNames.OrderBy(n => n, StringComparer.Ordinal),
                     IdentifierCatalog.BuiltinCommands.Select(b => b.Name).OrderBy(n => n, StringComparer.Ordinal));
        foreach (var b in IdentifierCatalog.BuiltinCommands)
        {
            Assert.True(CommandIds.TryResolve(b.Name, null, out ushort v));
            Assert.Equal(v, b.Value);
            Assert.False(string.IsNullOrWhiteSpace(b.Description), b.Name);
            Assert.Equal(ConstantCategory.Command, b.Category);
        }
        Assert.Equal(Views.cmOK, IdentifierCatalog.BuiltinCommands.Single(b => b.Name == "cmOK").Value);
        var hc = Assert.Single(IdentifierCatalog.BuiltinHelpContexts);
        Assert.Equal(("hcNoContext", 0), (hc.Name, hc.Value));
    }

    [Theory]
    [InlineData("cmSave2", ConstantCategory.Command)]
    [InlineData("cm_x", ConstantCategory.Command)]
    [InlineData("hcHelp", ConstantCategory.HelpContext)]
    [InlineData("hc1", ConstantCategory.HelpContext)]
    [InlineData("cmd", null)]
    [InlineData("hcx", null)]
    [InlineData("Limit", null)]
    public void CategoryFromName_IsCautious(string name, ConstantCategory? expected)
        => Assert.Equal(expected, IdentifierCatalog.CategoryFromName(name));

    [Fact]
    public void FrameworkCommands_AreFoundByValue()
    {
        Assert.Equal(IdentifierCatalog.FirstUserCommand, Commands.cmFirstUserCommand);
        Assert.NotNull(IdentifierCatalog.FrameworkCommandAt(1001));
        Assert.Null(IdentifierCatalog.FrameworkCommandAt(1500));
        Assert.All(IdentifierCatalog.FrameworkCommands, c => Assert.True(c.Value >= 100));
    }

    // ── References and categories ─────────────────────────────────────────

    [Fact]
    public void References_CoverDialogControlMenuAndStatusFields()
    {
        var (session, _) = Open();
        var doc = session.Document;
        var greet = ConstantReferences.Find(doc, "cmGreet");
        Assert.Equal(new[] { ReferenceKind.ControlCommand, ReferenceKind.MenuCommand, ReferenceKind.StatusCommand },
                     greet.Select(r => r.Kind).OrderBy(k => k));
        var about = ConstantReferences.Find(doc, "hcAbout");
        Assert.Equal(new[] { ReferenceKind.DialogHelp, ReferenceKind.ControlHelp }, about.Select(r => r.Kind).OrderBy(k => k));
        Assert.Empty(ConstantReferences.Find(doc, "Limit"));
        Assert.All(greet.Concat(about), r => Assert.False(string.IsNullOrEmpty(r.Location)));
    }

    [Fact]
    public void Classify_UsesUsageThenPrefix()
    {
        var (session, editor) = Open(Script.Replace("const Limit = 5;", "const Limit = 5;\nconst OKAY = 2000;\nconst cmSpare = 3000;")
                                           .Replace("command=cmFarewell", "command=OKAY"));
        Assert.Equal(ConstantCategory.Command, editor.CategoryOf(editor.FindConstant("cmGreet")));
        Assert.Equal(ConstantCategory.Command, editor.CategoryOf(editor.FindConstant("OKAY")));          // legacy name, used as a command
        Assert.Equal(ConstantCategory.Command, editor.CategoryOf(editor.FindConstant("cmSpare")));       // unused, by prefix
        Assert.Equal(ConstantCategory.HelpContext, editor.CategoryOf(editor.FindConstant("hcAbout")));
        Assert.Equal(ConstantCategory.Other, editor.CategoryOf(editor.FindConstant("Limit")));
        Assert.Equal(ConstantCategory.Command, editor.CategoryOf(editor.FindConstant("cmFarewell")));
        Assert.False(session.IsDirty);
    }

    // ── Rules ─────────────────────────────────────────────────────────────

    [Fact]
    public void CheckName_RefusesInvalidDuplicateAndBuiltinNames()
    {
        var (session, _) = Open();
        var doc = session.Document;
        Assert.NotEmpty(ConstantRules.CheckName(doc, "1abc", null));
        Assert.NotEmpty(ConstantRules.CheckName(doc, "cm Greet", null));
        Assert.NotEmpty(ConstantRules.CheckName(doc, "cmGreet", null));
        Assert.NotEmpty(ConstantRules.CheckName(doc, "cmOK", null));
        Assert.NotEmpty(ConstantRules.CheckName(doc, "hcNoContext", null));
        Assert.Empty(ConstantRules.CheckName(doc, "cmBrandNew", null));
        // Keeping its own name is fine.
        Assert.Empty(ConstantRules.CheckName(doc, "cmGreet", doc.Constants.First(c => c.Name == "cmGreet")));
    }

    [Fact]
    public void CheckValue_UsesTheRuntimeRanges()
    {
        var (session, _) = Open();
        var doc = session.Document;
        Assert.Empty(ConstantRules.CheckValue(doc, 1500, ConstantCategory.Command, null));
        Assert.Contains(ConstantRules.CheckValue(doc, 99, ConstantCategory.Command, null), p => p.Contains("100"));
        Assert.NotEmpty(ConstantRules.CheckValue(doc, 65536, ConstantCategory.Command, null));
        Assert.NotEmpty(ConstantRules.CheckValue(doc, -1, ConstantCategory.Command, null));
        Assert.NotEmpty(ConstantRules.CheckValue(doc, 1000, ConstantCategory.Command, null));          // cmGreet
        Assert.NotEmpty(ConstantRules.CheckValue(doc, 1003, ConstantCategory.Command, null));          // a framework command
        Assert.NotEmpty(ConstantRules.CheckValue(doc, 0, ConstantCategory.HelpContext, null));
        Assert.NotEmpty(ConstantRules.CheckValue(doc, 1, ConstantCategory.HelpContext, null));
        Assert.NotEmpty(ConstantRules.CheckValue(doc, 10, ConstantCategory.HelpContext, null));        // hcAbout
        Assert.Empty(ConstantRules.CheckValue(doc, 1000, ConstantCategory.HelpContext, null));         // other category
        Assert.Empty(ConstantRules.CheckValue(doc, -5, ConstantCategory.Other, null));
        Assert.NotEmpty(ConstantRules.CheckValue(doc, 1L + int.MaxValue, ConstantCategory.Other, null));
        // Its own value is not a collision.
        Assert.Empty(ConstantRules.CheckValue(doc, 1000, ConstantCategory.Command, doc.Constants.First(c => c.Name == "cmGreet")));
    }

    [Fact]
    public void Allocate_TakesTheNextFreeValueOfTheCategory()
    {
        var (session, _) = Open();
        var doc = session.Document;
        // 1002-1009 are framework (file dialog) commands, so the next free one is 1010.
        Assert.Equal(1010, ConstantRules.Allocate(doc, ConstantCategory.Command));
        Assert.Equal(11, ConstantRules.Allocate(doc, ConstantCategory.HelpContext));
        int other = ConstantRules.Allocate(doc, ConstantCategory.Other);
        Assert.DoesNotContain(doc.Constants, c => c.Value == other);

        var empty = DesignDocumentSession.CreateNew().Document;
        Assert.Equal(IdentifierCatalog.FirstUserCommand, ConstantRules.Allocate(empty, ConstantCategory.Command));
        Assert.Equal(IdentifierCatalog.FirstUserHelpContext, ConstantRules.Allocate(empty, ConstantCategory.HelpContext));
        Assert.Equal("cmCommand", ConstantRules.UniqueName(empty, "cmCommand"));
        Assert.Equal("cmGreet2", ConstantRules.UniqueName(doc, "cmGreet"));
    }

    [Fact]
    public void CheckReferences_FindsUndefinedAndIncompatibleUses()
    {
        var (session, editor) = Open();
        Assert.Empty(ConstantRules.CheckReferences(session.Document));

        var dialog = session.Document.Dialogs.First();
        var copy = dialog.Controls.First().Clone();
        ((DesignButtonData)copy).Command = "cmMissing";
        copy.Help = "cmFarewell";
        editor.UpdateControl(dialog.Id, copy);

        var problems = ConstantRules.CheckReferences(session.Document);
        Assert.Contains(problems, p => p.Identifier == "cmMissing");
        Assert.Contains(problems, p => p.Identifier == "cmFarewell");
    }

    // ── Editor: add, edit, rename, delete ────────────────────────────────

    [Fact]
    public void AddConstant_IsOneUndoStepAndAppendsADeclaration()
    {
        var (session, editor) = Open();
        string before = session.RenderText();
        var item = editor.AddConstant("cmNewOne", 1500, ConstantCategory.Command);
        Assert.Equal(1500, item.Value);
        Assert.True(session.IsDirty);
        Assert.Equal(1, session.UndoCount);
        string after = session.RenderText();
        Assert.Contains("cmNewOne", after);
        Assert.StartsWith(before[..before.IndexOf("resource", StringComparison.Ordinal)].TrimEnd(), after);

        Assert.True(session.Undo());
        Assert.Equal(before, session.RenderText());
        Assert.False(session.IsDirty);
        Assert.True(session.Redo());
        Assert.Equal(after, session.RenderText());
    }

    [Theory]
    [InlineData("cmGreet", 1500L)]     // duplicate name
    [InlineData("cmOK", 1500L)]        // hides a built-in
    [InlineData("cmBrandNew", 50L)]         // reserved command range
    [InlineData("cmBrandNew", 1000L)]       // value of cmGreet
    [InlineData("cmBrandNew", 70000L)]
    [InlineData("cmBrandNew", 1003L)]  // a framework command      // overflow
    public void AddConstant_InvalidInput_ChangesNothing(string name, long value)
    {
        var (session, editor) = Open();
        string before = session.RenderText();
        Assert.Throws<DesignEditException>(() => editor.AddConstant(name, value, ConstantCategory.Command));
        Assert.Equal(before, session.RenderText());
        Assert.False(session.IsDirty);
    }

    [Theory]
    [InlineData("\n", false)]
    [InlineData("\r\n", true)]
    public void Rename_UpdatesEveryReferenceAndNothingElse(string newLine, bool bom)
    {
        var (session, editor) = Open(Script, newLine, bom);
        string original = Script.ReplaceLineEndings(newLine);
        Assert.Equal(original, session.RenderText());

        int renamed = editor.RenameConstant("cmGreet", "cmHello");
        Assert.Equal(3, renamed);
        Assert.Equal(1, session.UndoCount);
        Assert.Equal("Rename Constant", session.UndoLabel);
        Assert.Equal(original.Replace("cmGreet", "cmHello"), session.RenderText());

        session.Save();
        byte[] bytes = File.ReadAllBytes(session.FilePath);
        byte[] expected = new UTF8Encoding(bom).GetPreamble()
            .Concat(Encoding.UTF8.GetBytes(original.Replace("cmGreet", "cmHello"))).ToArray();
        Assert.Equal(expected, bytes);

        var reopened = DesignDocumentSession.Open(session.FilePath);
        Assert.NotNull(reopened.Document.Constants.FirstOrDefault(c => c.Name == "cmHello"));
        Assert.Equal(3, ConstantReferences.Find(reopened.Document, "cmHello").Count);
        Assert.Empty(ConstantRules.CheckReferences(reopened.Document));
    }

    [Fact]
    public void Rename_UndoRestoresTheTextAndTheCleanState()
    {
        var (session, editor) = Open();
        string original = session.RenderText();
        editor.RenameConstant("hcAbout", "hcAboutBox");
        Assert.Equal(original.Replace("hcAbout", "hcAboutBox"), session.RenderText());
        Assert.True(session.Undo());
        Assert.Equal(original, session.RenderText());
        Assert.False(session.IsDirty);
        Assert.True(session.Redo());
        Assert.Equal(original.Replace("hcAbout", "hcAboutBox"), session.RenderText());
        Assert.True(session.IsDirty);
    }

    [Fact]
    public void EditValue_KeepsTheDeclarationsOwnSpacing()
    {
        var (session, editor) = Open();
        string original = session.RenderText();
        editor.UpdateConstant("cmFarewell", "cmFarewell", 1505);
        editor.UpdateConstant("cmGreet", "cmGreet", 1506);
        Assert.Equal(original.Replace("const cmFarewell=1001;", "const cmFarewell=1505;")
                             .Replace("const cmGreet = 1000;   // greets the user", "const cmGreet = 1506;   // greets the user"),
                     session.RenderText());
    }

    [Fact]
    public void EditValue_RulesApplyOnlyWhenTheValueChanges()
    {
        // A legacy script: a command below the user range and a help context of 0.
        var legacy = Script.Replace("const cmFarewell=1001;", "const cmFarewell=42;").Replace("const hcAbout = 10;", "const hcAbout = 0;");
        var (session, editor) = Open(legacy);
        Assert.Equal(1, editor.RenameConstant("cmFarewell", "cmBye"));          // allowed: value unchanged
        Assert.Throws<DesignEditException>(() => editor.UpdateConstant("cmBye", "cmBye", 43));
        Assert.Equal(2, editor.RenameConstant("hcAbout", "hcInfo"));
        Assert.Equal(2, session.UndoCount);
    }

    [Fact]
    public void Rename_ToAnExistingOrBuiltinName_IsRefused()
    {
        var (session, editor) = Open();
        Assert.Throws<DesignEditException>(() => editor.RenameConstant("cmGreet", "cmFarewell"));
        Assert.Throws<DesignEditException>(() => editor.RenameConstant("cmGreet", "cmCancel"));
        Assert.Throws<DesignEditException>(() => editor.RenameConstant("cmGreet", "9x"));
        Assert.False(session.IsDirty);
    }

    [Fact]
    public void Delete_ReferencedConstant_IsRefusedWithTheLocations()
    {
        var (session, editor) = Open();
        string before = session.RenderText();
        var ex = Assert.Throws<DesignEditException>(() => editor.DeleteConstant("cmGreet"));
        Assert.Contains("3 time(s)", ex.Message);
        Assert.Contains("dialog.about", ex.Message);
        Assert.Contains("menu.main", ex.Message);
        Assert.Equal(before, session.RenderText());
        Assert.False(session.IsDirty);
    }

    [Fact]
    public void Delete_WithReplacement_RewritesTheReferencesInOneStep()
    {
        var (session, editor) = Open();
        string before = session.RenderText();
        editor.DeleteConstant("cmGreet", "cmFarewell");
        string after = session.RenderText();
        Assert.DoesNotContain("cmGreet", after);
        Assert.DoesNotContain("command=0", after);
        Assert.Equal(4, ConstantReferences.Find(session.Document, "cmFarewell").Count);
        Assert.Contains("// Identifier test script", after);
        Assert.Contains("// greet button", after);
        Assert.Equal(1, session.UndoCount);
        Assert.True(session.Undo());
        Assert.Equal(before, session.RenderText());
        Assert.False(session.IsDirty);
    }

    [Fact]
    public void Delete_WithABuiltinReplacement_Works()
    {
        var (session, editor) = Open();
        editor.DeleteConstant("hcAbout", "hcNoContext");
        Assert.Equal(2, ConstantReferences.Find(session.Document, "hcNoContext").Count);
        Assert.Null(editor.FindConstant("hcAbout"));
        Assert.True(Compiler.CompileSource(session.RenderText(), _dir.File("x.tvr")).Success);
    }

    [Theory]
    [InlineData("cmGreet", "hcAbout")]      // a help context cannot stand for a command
    [InlineData("hcAbout", "cmGreet")]
    [InlineData("cmGreet", "cmMissing")]
    [InlineData("cmGreet", "cmGreet")]
    public void Delete_WithAnIncompatibleReplacement_IsRefused(string name, string replacement)
    {
        var (session, editor) = Open();
        Assert.Throws<DesignEditException>(() => editor.DeleteConstant(name, replacement));
        Assert.False(session.IsDirty);
    }

    [Fact]
    public void Delete_UnusedConstant_RemovesOnlyItsDeclaration()
    {
        var (session, editor) = Open();
        string before = session.RenderText();
        editor.DeleteConstant("Limit");
        string after = session.RenderText();
        Assert.DoesNotContain("Limit", after);
        Assert.Equal(before.Replace("const Limit = 5;\n", string.Empty), after);
    }

    [Fact]
    public void NoOpSave_IsByteIdentical()
    {
        var (session, _) = Open(Script, "\r\n", bom: true);
        byte[] before = File.ReadAllBytes(session.FilePath);
        session.Save();
        Assert.Equal(before, File.ReadAllBytes(session.FilePath));
    }

    [Fact]
    public void CompiledOutput_FollowsTheRenamedAndChangedConstants()
    {
        var (session, editor) = Open();
        editor.UpdateConstant("cmGreet", "cmHello", 1200);
        var loaded = RuntimePreview.Load(session.RenderText(), "dialog.about");
        Assert.True(loaded.Success, loaded.Error);
        var dialog = (TDialog)loaded.View;
        var buttons = new List<TButton>();
        dialog.ForEachView(v => { if (v is TButton b) buttons.Add(b); });
        Assert.Contains(buttons, b => b.Command == 1200);
        Assert.Equal(10, dialog.helpCtx);
        dialog.ShutDown();
    }

    [Fact]
    public void FlagValues_WrittenByTheEditor_ReachTheRuntimeView()
    {
        var (session, editor) = Open();
        var dialog = session.Document.Dialogs.First();
        var copy = dialog.Controls.First().Clone();
        copy.Options = Views.ofSelectable | Views.ofFirstClick | 0x4000;
        copy.GrowMode = Views.gfGrowHiX;
        copy.DragMode = Views.dmDragMove;
        copy.EventMask = Events.evMouseDown | Events.evCommand;
        editor.UpdateControl(dialog.Id, copy);
        Assert.Equal(1, session.UndoCount);
        Assert.Contains("options=16389", session.RenderText());

        var loaded = RuntimePreview.Load(session.RenderText(), "dialog.about");
        Assert.True(loaded.Success, loaded.Error);
        TButton button = null;
        ((TDialog)loaded.View).ForEachView(v => { if (v is TButton b && b.Command == 1000) button = b; });
        Assert.Equal(Views.ofSelectable | Views.ofFirstClick | 0x4000, button.options);
        Assert.Equal(Views.gfGrowHiX, button.growMode);
        Assert.Equal(Views.dmDragMove, button.dragMode);
        Assert.Equal(Events.evMouseDown | Events.evCommand, button.eventMask);
        ((TView)loaded.View).ShutDown();

        // Only that control's line changed.
        var before = Script.ReplaceLineEndings("\n").Split('\n');
        var after = session.RenderText().Split('\n');
        Assert.Equal(before.Length, after.Length);
        Assert.Single(Enumerable.Range(0, before.Length), i => before[i] != after[i]);
    }
}
