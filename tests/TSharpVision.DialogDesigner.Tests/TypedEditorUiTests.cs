using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.DialogDesigner.Designer;
using TSharpVision.DialogDesigner.Editing;
using TSharpVision.DialogDesigner.Metadata;
using TSharpVision.DialogDesigner.Model;
using TSharpVision.DialogDesigner.Properties;
using TSharpVision.DialogDesigner.Workspace;
using Xunit;

namespace TSharpVision.DialogDesigner.Tests;

/// <summary>
/// RD15-06/07 in the running designer (80×25, headless): the flags editor, the command and
/// help-context pickers, the Constants Manager and Generate C# identifiers, driven with
/// queued keyboard and mouse events through nested modal dialogs (<see cref="ModalScript"/>).
/// </summary>
[Collection("NonParallel")]
public sealed class TypedEditorUiTests : DesignerAppFixture
{
    private readonly TempDir _dir;
    private readonly string _path;
    private ushort _answer = Views.cmYes;

    public TypedEditorUiTests() : this(new TempDir()) { }

    private TypedEditorUiTests(TempDir dir) : this(dir, dir.Write("ui.trc", ConstantsAndFlagsTests.Script)) { }

    private TypedEditorUiTests(TempDir dir, string path) : base(path)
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

    private DesignDocumentSessionView Doc => new(_app);

    /// <summary>Small view of the session the tests check.</summary>
    private readonly struct DesignDocumentSessionView
    {
        private readonly DialogDesignerApp _app;
        public DesignDocumentSessionView(DialogDesignerApp app) => _app = app;
        public string Text => _app.Session.RenderText();
        public int UndoCount => _app.Session.UndoCount;
        public bool Dirty => _app.Session.IsDirty;
    }

    private DesignButtonData Greet => (DesignButtonData)Dialog.Controls.First(c => c is DesignButtonData b && b.Text == "~G~reet");

    private ModalScript Script() => new(_app);

    private void EditGreet() => _app.EditControl(Surface.DialogId, Greet.Id);

    private static bool IsControlSheet(PropertyDialog p) => p.EditorOf("Command") != null;
    private static bool IsViewFields(PropertyDialog p) => p.EditorOf("Event mask") != null;

    private static TEvent Enter => Key(Keys.kbEnter);
    private static TEvent Esc => Key(Keys.kbEsc);
    private static TEvent Space => Char(' ');

    private static TEvent[] Type(string text) => text.Select(Char).ToArray();

    /// <summary>Types over the text of an input line that was just focused (focusing selects all of it).</summary>
    private static TEvent[] Replace(string text) => Type(text);

    private static TEvent[] Click(TPoint global) => new[] { Down(global), Up(global) };

    private void SetGreetOptions(int? options)
    {
        var copy = (DesignButtonData)Greet.Clone();
        copy.Options = options;
        _app.Editor.UpdateControl(Surface.DialogId, copy);
    }

    // ── Flags editor ──────────────────────────────────────────────────────

    [Fact]
    public void FlagsEditor_Keyboard_ClearsAFlagOfTheButtonOptions()
    {
        var s = Script();
        s.On<PropertyDialog>("button sheet", IsControlSheet, _ => s.Send(Command(PropertyDialog.CmAdvanced)));
        s.On<PropertyDialog>("view fields", IsViewFields, p =>
        {
            Assert.Equal("(default)", ((ValueBox)p.EditorOf("Options")).Text);
            s.Send(Key(Keys.kbAltO), Space);
        });
        s.On<FlagsEditorDialog>("flags", f =>
        {
            Assert.Contains("0x0035", f.ValueText);
            Assert.Contains("(not set: default)", f.ValueText);
            s.Send(Space);   // the first item, ofSelectable
        });
        s.On<FlagsEditorDialog>("flag cleared", f => f.CurrentValue == 0x34, f =>
        {
            Assert.DoesNotContain("(not set", f.ValueText);
            Assert.Contains("ofFirstClick | ofPreProcess | ofPostProcess", f.ValueText);
            s.Send(Enter);
        });
        s.On<PropertyDialog>("value shown", IsViewFields, p =>
        {
            var box = (ValueBox)p.EditorOf("Options");
            Assert.Equal("52", box.Value);
            Assert.Equal("ofFirstClick | ofPreProcess | ofPostProcess (0x0034)", box.Text);
            s.Send(Enter);
        });
        s.On<PropertyDialog>("back in the button sheet", IsControlSheet, _ => s.Send(Enter));
        s.Start();
        EditGreet();

        s.AssertCompleted();
        Assert.Equal(0x34, Greet.Options);
        Assert.Equal(1, Doc.UndoCount);
        Assert.Contains("options=52", Doc.Text);
    }

    [Fact]
    public void FlagsEditor_Mouse_SetsAGrowModeFlag()
    {
        var s = Script();
        s.On<PropertyDialog>("button sheet", IsControlSheet, _ => s.Send(Command(PropertyDialog.CmAdvanced)));
        s.On<PropertyDialog>("view fields", IsViewFields, p =>
        {
            var box = p.EditorOf("Grow mode");
            s.Send(Click(box.MakeGlobal(new TPoint(box.size.x + 1, 0))));   // the ↓ button right of the field
        });
        s.On<FlagsEditorDialog>("grow mode flags", f => f.ValueText.Contains("0x00"), f =>
        {
            int k = FlagGroup.GrowMode.Flags.ToList().FindIndex(x => x.Name == "gfGrowHiX");
            s.Send(Click(f.Boxes.MakeGlobal(new TPoint(2, k))));
        });
        s.On<FlagsEditorDialog>("flag set", f => f.CurrentValue == Views.gfGrowHiX, f =>
        {
            TButton ok = null;
            f.ForEachView(v => { if (v is TButton b && b.Command == Views.cmOK) ok = b; });
            s.Send(Click(ok.MakeGlobal(new TPoint(3, 0))));
        });
        s.On<PropertyDialog>("value shown", p => IsViewFields(p) && ((ValueBox)p.EditorOf("Grow mode")).Value == "4", _ => s.Send(Enter));
        s.On<PropertyDialog>("button sheet again", IsControlSheet, _ => s.Send(Enter));
        s.Start();
        EditGreet();

        s.AssertCompleted();
        Assert.Equal(Views.gfGrowHiX, Greet.GrowMode);
        Assert.Contains("growmode=4", Doc.Text);
    }

    [Fact]
    public void FlagsEditor_Cancel_KeepsTheValue_AndTheDocumentClean()
    {
        var s = Script();
        s.On<PropertyDialog>("button sheet", IsControlSheet, _ => s.Send(Command(PropertyDialog.CmAdvanced)));
        s.On<PropertyDialog>("view fields", IsViewFields, _ => s.Send(Key(Keys.kbAltE), Space));
        s.On<FlagsEditorDialog>("event mask", f => f.ValueText.Contains("evMouseDown"), _ => s.Send(Space, Key(Keys.kbDown), Space));
        s.On<FlagsEditorDialog>("changed", f => !f.ValueText.Contains("not set"), _ => s.Send(Esc));
        s.On<PropertyDialog>("unchanged", IsViewFields, p =>
        {
            Assert.Equal(string.Empty, ((ValueBox)p.EditorOf("Event mask")).Value);
            s.Send(Esc);
        });
        s.On<PropertyDialog>("button sheet again", IsControlSheet, _ => s.Send(Esc));
        s.Start();
        EditGreet();

        s.AssertCompleted();
        Assert.Null(Greet.EventMask);
        Assert.False(Doc.Dirty);
        Assert.Equal(0, Doc.UndoCount);
    }

    [Fact]
    public void FlagsEditor_OkWithoutAChange_LeavesAnUnsetValueUnset()
    {
        var s = Script();
        s.On<PropertyDialog>("button sheet", IsControlSheet, _ => s.Send(Command(PropertyDialog.CmAdvanced)));
        s.On<PropertyDialog>("view fields", IsViewFields, _ => s.Send(Key(Keys.kbAltR), Space));
        s.On<FlagsEditorDialog>("drag mode", _ => s.Send(Enter));
        s.On<PropertyDialog>("still unset", IsViewFields, p =>
        {
            Assert.Equal(string.Empty, ((ValueBox)p.EditorOf("Drag mode")).Value);
            s.Send(Enter);
        });
        s.On<PropertyDialog>("button sheet again", IsControlSheet, _ => s.Send(Enter));
        s.Start();
        EditGreet();

        s.AssertCompleted();
        Assert.Null(Greet.DragMode);
        Assert.Equal(0, Doc.UndoCount);
    }

    [Fact]
    public void FlagsEditor_DefaultButton_RemovesTheExplicitValue()
    {
        SetGreetOptions(0x34);
        var s = Script();
        s.On<PropertyDialog>("button sheet", IsControlSheet, _ => s.Send(Command(PropertyDialog.CmAdvanced)));
        s.On<PropertyDialog>("view fields", IsViewFields, _ => s.Send(Key(Keys.kbAltO), Space));
        s.On<FlagsEditorDialog>("options", f => f.ValueText.Contains("0x0034"), _ => s.Send(Key(Keys.kbAltD)));
        s.On<PropertyDialog>("default", IsViewFields, p =>
        {
            Assert.Equal("(default)", ((ValueBox)p.EditorOf("Options")).Text);
            s.Send(Enter);
        });
        s.On<PropertyDialog>("button sheet again", IsControlSheet, _ => s.Send(Enter));
        s.Start();
        EditGreet();

        s.AssertCompleted();
        Assert.Null(Greet.Options);
        Assert.DoesNotContain("options=", Doc.Text);
        Assert.Equal(2, Doc.UndoCount);
    }

    [Fact]
    public void FlagsEditor_KeepsUnknownBits()
    {
        SetGreetOptions(0x4035);
        var s = Script();
        s.On<PropertyDialog>("button sheet", IsControlSheet, _ => s.Send(Command(PropertyDialog.CmAdvanced)));
        s.On<PropertyDialog>("view fields", IsViewFields, p =>
        {
            Assert.Equal("ofSelectable | ofFirstClick | ofPreProcess | ofPostProcess | 0x4000 (0x4035)", ((ValueBox)p.EditorOf("Options")).Text);
            s.Send(Key(Keys.kbAltO), Space);
        });
        s.On<FlagsEditorDialog>("options", f =>
        {
            Assert.NotNull(f.KeepUnknown);
            Assert.Equal(0x4035, f.CurrentValue);
            s.Send(Space);
        });
        s.On<FlagsEditorDialog>("cleared", f => f.CurrentValue == 0x4034, _ => s.Send(Enter));
        s.On<PropertyDialog>("view fields again", IsViewFields, _ => s.Send(Enter));
        s.On<PropertyDialog>("button sheet again", IsControlSheet, _ => s.Send(Enter));
        s.Start();
        EditGreet();

        s.AssertCompleted();
        Assert.Equal(0x4034, Greet.Options);
    }

    [Fact]
    public void FlagsEditor_UnknownBits_CanBeDropped()
    {
        var dlg = new FlagsEditorDialog(FlagGroup.Options, 0x4035, 0x35);
        Assert.Equal(0x4035, dlg.CurrentValue);
        dlg.KeepUnknown.value = 0;
        Assert.Equal(0x35, dlg.CurrentValue);
        dlg.SetFlag("ofCenterX", true);
        Assert.Equal(0x135, dlg.CurrentValue);
        Assert.Throws<ArgumentException>(() => dlg.SetFlag("ofNothing", true));
        dlg.ShutDown();

        var known = new FlagsEditorDialog(FlagGroup.DragMode, Views.dmLimitAll, Views.dmLimitLoY);
        Assert.Null(known.KeepUnknown);
        Assert.Contains("dmLimitAll", known.ValueText);
        known.ShutDown();
    }

    [Fact]
    public void FlagsEditor_OutOfRangeValue_OffersTheDefault()
    {
        SetGreetOptions(70000);
        var s = Script();
        s.On<PropertyDialog>("button sheet", IsControlSheet, _ => s.Send(Command(PropertyDialog.CmAdvanced)));
        s.On<PropertyDialog>("view fields", IsViewFields, p =>
        {
            Assert.Contains("out of range", ((ValueBox)p.EditorOf("Options")).Text);
            s.Send(Key(Keys.kbAltO), Space);
        });
        s.On<TDialog>("warning", d => d is not PropertyDialog && d is not FlagsEditorDialog, _ => s.Send(Char('y')));
        s.On<PropertyDialog>("reset", p => IsViewFields(p) && ((ValueBox)p.EditorOf("Options")).Value == string.Empty, _ => s.Send(Enter));
        s.On<PropertyDialog>("button sheet again", IsControlSheet, _ => s.Send(Enter));
        s.Start();
        EditGreet();

        s.AssertCompleted();
        Assert.Null(Greet.Options);
    }

    [Fact]
    public void FlagsEditors_FitThe80x25Screen()
    {
        var desk = _app.DeskTop.GetExtent();
        foreach (var group in FlagGroup.All)
        {
            var dlg = new FlagsEditorDialog(group, group.MaxValue, 0);   // unknown bits: the tallest layout
            Assert.True(dlg.size.x <= desk.b.x - desk.a.x && dlg.size.y <= desk.b.y - desk.a.y, $"{group.Title}: {dlg.size.x}x{dlg.size.y}");
            dlg.ShutDown();
        }
        var sheet = PropertySheets.ForControl(Greet.Clone(), Dialog, _app.Session.Document.Constants, _app.IdentifiersFor(new ConstantStage(_app.Editor))).Advanced;
        var fields = PropertyDialog.Build(sheet, desk);
        Assert.True(fields.size.y <= desk.b.y - desk.a.y);
        fields.ShutDown();
        var constants = new ConstantsDialog(_app, _app.Editor);
        Assert.True(constants.size.x <= 80 && constants.size.y <= desk.b.y - desk.a.y);
        constants.ShutDown();
    }

    // ── Property sheets ───────────────────────────────────────────────────

    [Fact]
    public void Sheets_UsePickersForCommandsHelpAndFlags_DisabledStaysACheckBox()
    {
        var services = _app.IdentifiersFor(new ConstantStage(_app.Editor));
        var button = PropertySheets.ForControl(Greet.Clone(), Dialog, _app.Session.Document.Constants, services);
        Assert.Equal(PickerKind.Command, Field(button, "Command").Picker.Kind);
        var view = button.Advanced;
        Assert.Equal(PickerKind.HelpContext, Field(view, "Help context").Picker.Kind);
        foreach (var label in new[] { "Options", "Event mask", "Grow mode", "Drag mode" })
        {
            var picker = Field(view, label).Picker;
            Assert.Equal(PickerKind.Flags, picker.Kind);
            Assert.True(picker.ReadOnly);
        }
        Assert.Contains(view.Fields, f => f is FlagField && f.Label.Replace("~", "") == "Disabled");

        var dialog = PropertySheets.ForDialog((DesignDialogData)Dialog.Clone(), _app.Session.Document.Constants, services);
        Assert.Equal(PickerKind.HelpContext, Field(dialog, "Help context").Picker.Kind);
        Assert.Equal(PickerKind.Flags, Field(dialog, "Options").Picker.Kind);

        var item = new DesignMenuEntry { Kind = DesignMenuEntryKind.Item, Title = "x", Command = "cmGreet" };
        Assert.Equal(PickerKind.Command, Field(PropertySheets.ForMenuEntry(item, null, services), "Command").Picker.Kind);
        var status = new DesignStatusItem { Text = "x", Command = "cmGreet" };
        Assert.Equal(PickerKind.Command, Field(PropertySheets.ForStatusItem(status, null, services), "Command").Picker.Kind);

        // Without services (scripts, older callers) the fields stay typed text.
        Assert.Null(Field(PropertySheets.ForControl(Greet.Clone(), Dialog), "Command").Picker);
    }

    private static TextField Field(PropertySheet sheet, string label)
        => (TextField)sheet.Fields.Single(f => f.Label.Replace("~", string.Empty) == label);

    // ── Command and help-context pickers ──────────────────────────────────

    [Fact]
    public void CommandPicker_ListsCommandsOnly_AndCreatesANewConstant()
    {
        var s = Script();
        s.On<PropertyDialog>("button sheet", IsControlSheet, _ => s.Send(Key(Keys.kbAltC), Key(Keys.kbDown)));
        s.On<ConstantsDialog>("picker", c =>
        {
            Assert.True(c.Rows[0].IsNone);
            Assert.Equal("cmGreet", c.FocusedRow.Name);
            var names = c.Rows.Select(r => r.Name).ToList();
            Assert.Contains("cmFarewell", names);
            Assert.Contains("cmOK", names);
            Assert.Contains("Limit", names);
            Assert.DoesNotContain("hcAbout", names);
            Assert.DoesNotContain("hcNoContext", names);
            s.Send(Command(ConstantsDialog.CmNew));
        });
        s.On<PropertyDialog>("new constant", p => p.EditorOf("Kind") != null, p =>
        {
            Assert.Equal("cmCommand", ((TInputLine)p.EditorOf("Name")).Data);
            s.Send(Enter);
        });
        s.On<ConstantsDialog>("created", c => c.FocusedRow?.Name == "cmCommand", c =>
        {
            Assert.Equal(1010, c.FocusedRow.Value);
            s.Send(Enter);
        });
        s.On<PropertyDialog>("chosen", p => IsControlSheet(p) && ((TInputLine)p.EditorOf("Command")).Data == "cmCommand", _ => s.Send(Enter));
        s.Start();
        EditGreet();

        s.AssertCompleted();
        Assert.Equal("cmCommand", Greet.Command);
        Assert.Equal(1010, _app.Editor.FindConstant("cmCommand").Value);
        Assert.Equal(1, Doc.UndoCount);   // RD15-08: the new constant and the command are one step
        Assert.Contains("command=cmCommand", Doc.Text);
        Assert.Empty(ConstantRules.CheckReferences(_app.Session.Document));
    }

    [Fact]
    public void CommandPicker_Cancel_LeavesTheField()
    {
        var s = Script();
        s.On<PropertyDialog>("button sheet", IsControlSheet, _ => s.Send(Key(Keys.kbAltC), Key(Keys.kbDown)));
        s.On<ConstantsDialog>("picker", c => { c.Focus("cmOK"); s.Send(Esc); });
        s.On<PropertyDialog>("unchanged", p => IsControlSheet(p) && ((TInputLine)p.EditorOf("Command")).Data == "cmGreet", _ => s.Send(Esc));
        s.Start();
        EditGreet();

        s.AssertCompleted();
        Assert.Equal("cmGreet", Greet.Command);
        Assert.False(Doc.Dirty);
    }

    [Fact]
    public void CommandPicker_BuiltinCommand_IsChosenByName()
    {
        var s = Script();
        s.On<PropertyDialog>("button sheet", IsControlSheet, _ => s.Send(Key(Keys.kbAltC), Key(Keys.kbDown)));
        s.On<ConstantsDialog>("picker", c => { c.Focus("cmCancel"); s.Send(Enter); });
        s.On<PropertyDialog>("chosen", p => IsControlSheet(p) && ((TInputLine)p.EditorOf("Command")).Data == "cmCancel", _ => s.Send(Enter));
        s.Start();
        EditGreet();

        s.AssertCompleted();
        Assert.Equal("cmCancel", Greet.Command);
        Assert.Null(_app.Editor.FindConstant("cmCancel"));
    }

    [Fact]
    public void HelpPicker_ListsHelpContexts_AndChoosesOne()
    {
        var s = Script();
        s.On<PropertyDialog>("button sheet", IsControlSheet, _ => s.Send(Command(PropertyDialog.CmAdvanced)));
        s.On<PropertyDialog>("view fields", IsViewFields, _ => s.Send(Key(Keys.kbAltH), Key(Keys.kbDown)));
        s.On<ConstantsDialog>("picker", c =>
        {
            var names = c.Rows.Select(r => r.Name).ToList();
            Assert.Equal("hcAbout", c.FocusedRow.Name);
            Assert.Contains("hcNoContext", names);
            Assert.Contains("Limit", names);
            Assert.DoesNotContain("cmGreet", names);
            Assert.DoesNotContain("cmOK", names);
            c.Focus("hcNoContext");
            s.Send(Enter);
        });
        s.On<PropertyDialog>("chosen", p => IsViewFields(p) && ((TInputLine)p.EditorOf("Help context")).Data == "hcNoContext", _ => s.Send(Enter));
        s.On<PropertyDialog>("button sheet again", IsControlSheet, _ => s.Send(Enter));
        s.Start();
        EditGreet();

        s.AssertCompleted();
        Assert.Equal("hcNoContext", Greet.Help);
    }

    [Fact]
    public void HelpContext_CanStillBeTypedAsANumber()
    {
        var s = Script();
        s.On<PropertyDialog>("button sheet", IsControlSheet, _ => s.Send(Command(PropertyDialog.CmAdvanced)));
        s.On<PropertyDialog>("view fields", IsViewFields, _ => s.Send(new[] { Key(Keys.kbAltH) }.Concat(Replace("42")).ToArray()));
        s.On<PropertyDialog>("typed", p => IsViewFields(p) && ((TInputLine)p.EditorOf("Help context")).Data == "42", _ => s.Send(Enter));
        s.On<PropertyDialog>("button sheet again", IsControlSheet, _ => s.Send(Enter));
        s.Start();
        EditGreet();

        s.AssertCompleted();
        Assert.Equal("42", Greet.Help);
        Assert.Contains("help=42", Doc.Text);
    }

    // ── Constants Manager ─────────────────────────────────────────────────

    [Fact]
    public void ConstantsManager_RenamesAConstantAndItsReferences_FromTheMenuCommand()
    {
        string original = Doc.Text;
        var s = Script();
        s.On<ConstantsDialog>("manager", c =>
        {
            Assert.Equal(new[] { "cmGreet", "cmFarewell", "hcAbout", "Limit" }, c.Rows.Select(r => r.Name));
            Assert.Equal(3, c.Rows[0].Uses);
            c.Focus("cmGreet");
            s.Send(Command(ConstantsDialog.CmRename));
        });
        s.On<PropertyDialog>("rename sheet", p => p.EditorOf("Name") != null && p.EditorOf("Value") == null,
            _ => s.Send(Replace("cmHello").Append(Enter).ToArray()));
        s.On<ConstantsDialog>("renamed", c => c.FocusedRow?.Name == "cmHello", c =>
        {
            Assert.Equal(3, c.FocusedRow.Uses);
            s.Send(Esc);
        });
        s.Start();
        Dispatch(Command(Cmd.Constants));

        s.AssertCompleted();
        Assert.Equal(original.Replace("cmGreet", "cmHello"), Doc.Text);
        Assert.Equal(1, Doc.UndoCount);
        Assert.True(_app.Execute(Cmd.Undo));
        Assert.Equal(original, Doc.Text);
        Assert.False(Doc.Dirty);
    }

    [Fact]
    public void ConstantsManager_EditsAValue_AndRefusesAReservedOne()
    {
        var s = Script();
        s.On<ConstantsDialog>("manager", c => { c.Focus("cmFarewell"); s.Send(Command(ConstantsDialog.CmEdit)); });
        s.On<PropertyDialog>("edit sheet", p => p.EditorOf("Value") != null,
            _ => s.Send(new[] { Key(Keys.kbAltV) }.Concat(Replace("50")).Append(Enter).ToArray()));
        s.On<TDialog>("error box", d => d is not PropertyDialog && d is not ConstantsDialog, _ => s.Send(Enter));
        // The value line still has the focus: leave it and come back, which selects its text.
        s.On<PropertyDialog>("still editing", p => p.EditorOf("Value") != null,
            _ => s.Send(new[] { Key(Keys.kbTab), Key(Keys.kbAltV) }.Concat(Replace("2000")).Append(Enter).ToArray()));
        s.On<ConstantsDialog>("changed", c => c.FocusedRow?.Value == 2000, _ => s.Send(Esc));
        s.Start();
        Dispatch(Command(Cmd.Constants));

        s.AssertCompleted();
        Assert.Equal(2000, _app.Editor.FindConstant("cmFarewell").Value);
        Assert.Contains("const cmFarewell=2000;", Doc.Text);
        Assert.Equal(1, Doc.UndoCount);
    }

    [Fact]
    public void ConstantsManager_NewConstant_WithAReservedValue_IsRefused()
    {
        var s = Script();
        s.On<ConstantsDialog>("manager", _ => s.Send(Command(ConstantsDialog.CmNew)));
        s.On<PropertyDialog>("new sheet", p => p.EditorOf("Kind") != null,
            _ => s.Send(new[] { Key(Keys.kbAltV) }.Concat(Type("50")).Append(Enter).ToArray()));
        s.On<PropertyDialog>("asked again", p => p.EditorOf("Kind") != null && _messages.Count > 0, _ => s.Send(Esc));
        s.On<ConstantsDialog>("manager again", _ => s.Send(Esc));
        s.Start();
        Dispatch(Command(Cmd.Constants));

        s.AssertCompleted();
        Assert.Contains(_messages, m => m.Contains("100"));
        Assert.Null(_app.Editor.FindConstant("cmCommand"));
        Assert.False(Doc.Dirty);
    }

    [Fact]
    public void ConstantsManager_DeleteOfAUsedConstant_IsRefusedWhenNotReplaced()
    {
        _answer = Views.cmNo;
        string original = Doc.Text;
        var s = Script();
        s.On<ConstantsDialog>("manager", c => { c.Focus("cmGreet"); s.Send(Command(ConstantsDialog.CmDelete)); });
        s.On<ConstantsDialog>("refused", _ => _messages.Count > 0, _ => s.Send(Esc));
        s.Start();
        Dispatch(Command(Cmd.Constants));

        s.AssertCompleted();
        var message = Assert.Single(_messages);
        Assert.Contains("cannot simply be deleted", message);
        Assert.Contains("dialog.about", message);
        Assert.Equal(original, Doc.Text);
        Assert.False(Doc.Dirty);
    }

    [Fact]
    public void ConstantsManager_DeleteOfAUsedConstant_WithAReplacement()
    {
        var s = Script();
        s.On<ConstantsDialog>("manager", c => c.Rows.Count > 0 && !c.Rows[0].IsNone, c =>
        {
            c.Focus("cmGreet");
            s.Send(Command(ConstantsDialog.CmDelete));
        });
        s.On<ConstantsDialog>("replacement picker", c => c.Rows.Count > 0 && c.Rows[0].IsNone, c =>
        {
            Assert.DoesNotContain(c.Rows, r => r.Name == "cmGreet");
            c.Focus("cmFarewell");
            s.Send(Enter);
        });
        s.On<ConstantsDialog>("manager again", c => !c.Rows[0].IsNone && c.Rows.All(r => r.Name != "cmGreet"), _ => s.Send(Esc));
        s.Start();
        Dispatch(Command(Cmd.Constants));

        s.AssertCompleted();
        Assert.Null(_app.Editor.FindConstant("cmGreet"));
        Assert.DoesNotContain("cmGreet", Doc.Text);
        Assert.Equal(4, ConstantReferences.Find(_app.Session.Document, "cmFarewell").Count);
        Assert.Equal(1, Doc.UndoCount);
    }

    [Fact]
    public void ConstantsManager_ShowsTheReferencesOfAConstant()
    {
        var s = Script();
        s.On<ConstantsDialog>("manager", c => { c.Focus("hcAbout"); s.Send(Command(ConstantsDialog.CmUses)); });
        s.On<UsesDialog>("uses", u =>
        {
            Assert.Equal(2, u.Lines.Count);
            Assert.All(u.Lines, l => Assert.Contains("dialog.about", l));
            s.Send(Enter);
        });
        s.On<ConstantsDialog>("manager again", _ => s.Send(Esc));
        s.Start();
        Dispatch(Command(Cmd.Constants));
        s.AssertCompleted();
        Assert.False(Doc.Dirty);
    }

    [Fact]
    public void ConstantsManager_FilterShowsOneCategory()
    {
        var s = Script();
        s.On<ConstantsDialog>("manager", c =>
        {
            c.ShowCategory(ConstantCategory.HelpContext);
            Assert.Equal(new[] { "hcAbout" }, c.Rows.Select(r => r.Name));
            c.ShowCategory(ConstantCategory.Other);
            Assert.Equal(new[] { "Limit" }, c.Rows.Select(r => r.Name));
            c.ShowCategory(ConstantCategory.Command);
            Assert.Equal(new[] { "cmGreet", "cmFarewell" }, c.Rows.Select(r => r.Name));
            c.ShowCategory(null);
            s.Send(Key(Keys.kbAltS), Key(Keys.kbLeft));   // the radio buttons: All → Other
        });
        s.On<ConstantsDialog>("filtered with the keyboard", c => c.Rows.Count == 1, c =>
        {
            Assert.Equal("Limit", c.Rows[0].Name);
            s.Send(Esc);
        });
        s.Start();
        Dispatch(Command(Cmd.Constants));
        s.AssertCompleted();
    }

    // ── Generate C# identifiers ───────────────────────────────────────────

    private ModalScript AcceptGenerateSheet()
    {
        var s = Script();
        s.On<PropertyDialog>("generate sheet", p => p.EditorOf("Namespace") != null, p =>
        {
            Assert.Equal("Ui.Resources", ((TInputLine)p.EditorOf("Namespace")).Data);
            s.Send(Enter);
        });
        return s;
    }

    [Fact]
    public void GenerateCSharp_WritesThenReportsUpToDate_ThenAsksBeforeReplacing()
    {
        string trcBefore = File.ReadAllText(_path);
        string output = Path.Combine(_dir.Path, "ui.ResourceIds.g.cs");

        var s = AcceptGenerateSheet();
        s.Start();
        Dispatch(Command(Cmd.GenerateCSharp));
        s.AssertCompleted();
        Assert.True(File.Exists(output));
        Assert.Contains(_messages, m => m.StartsWith("Wrote the identifiers"));
        byte[] first = File.ReadAllBytes(output);
        CSharpGeneratorTests.Compile(File.ReadAllText(output), out var ctx);
        ctx.Unload();

        _messages.Clear();
        s = AcceptGenerateSheet();
        s.Start();
        Dispatch(Command(Cmd.GenerateCSharp));
        s.AssertCompleted();
        Assert.Contains(_messages, m => m.Contains("is up to date"));
        Assert.Equal(first, File.ReadAllBytes(output));

        _app.Editor.AddConstant("cmLater", 3000, ConstantCategory.Command);
        _messages.Clear();
        _answer = Views.cmNo;
        s = AcceptGenerateSheet();
        s.Start();
        Dispatch(Command(Cmd.GenerateCSharp));
        s.AssertCompleted();
        Assert.Contains(_messages, m => m.Contains("already exists"));
        Assert.Contains(_messages, m => m.Contains("Nothing was written"));
        Assert.Equal(first, File.ReadAllBytes(output));

        _messages.Clear();
        _answer = Views.cmYes;
        s = AcceptGenerateSheet();
        s.Start();
        Dispatch(Command(Cmd.GenerateCSharp));
        s.AssertCompleted();
        Assert.Contains("cmLater = 3000", File.ReadAllText(output));

        // The script on disk is untouched and generation added no undo step.
        Assert.Equal(trcBefore, File.ReadAllText(_path));
        Assert.Equal(1, Doc.UndoCount);
    }

    [Fact]
    public void GenerateCSharp_InvalidNamespace_WritesNothing()
    {
        var s = Script();
        s.On<PropertyDialog>("generate sheet", p => p.EditorOf("Namespace") != null,
            _ => s.Send(Replace("1bad").Append(Enter).ToArray()));
        s.On<TDialog>("error box", d => d is not PropertyDialog, _ => s.Send(Enter));
        s.On<PropertyDialog>("sheet again", p => p.EditorOf("Namespace") != null, _ => s.Send(Esc));
        s.Start();
        Dispatch(Command(Cmd.GenerateCSharp));

        s.AssertCompleted();
        Assert.Empty(Directory.GetFiles(_dir.Path, "*.cs"));
    }

    [Fact]
    public void GenerateCSharp_IsOnTheOperationsMenu()
    {
        TMenuItem operations = null;
        for (var item = _app.MenuBar.Menu.Items; item != null; item = item.Next)
            if (item.Name == "~O~perations") operations = item;
        var names = new List<string>();
        for (var item = operations.SubMenu.Items; item != null; item = item.Next)
            if (item.Command == Cmd.GenerateCSharp) names.Add(item.Name);
        Assert.Equal(new[] { "~G~enerate C# identifiers..." }, names);
    }
}
