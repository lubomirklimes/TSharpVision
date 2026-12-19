using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.DialogDesigner.Document;
using TSharpVision.DialogDesigner.Metadata;
using TSharpVision.DialogDesigner.Model;
using TSharpVision.DialogDesigner.Properties;
using TSharpVision.DialogDesigner.Workspace;
using TSharpVision.ResourceCompiler;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.DialogDesigner.Tests;

/// <summary>
/// RD15-08.2: the key catalog behind the Key field of menu items and status items. It
/// must hold exactly the key names the resource compiler accepts, with the codes the
/// compiler stores and the runtime compares.
/// </summary>
[Collection("NonParallel")]
public sealed class KeyCatalogTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private static KeyDownEvent Press(ushort code, uint mods = 0, byte ch = 0, string text = null)
    {
        var k = new KeyDownEvent { keyCode = code, controlKeyState = mods };
        k.charScan.charCode = ch;
        if (text != null) k.text = text;
        return k;
    }

    [Fact]
    public void Catalog_IsExactlyTheCompilersKeyTable()
    {
        var names = CommandIds.KeyNames.ToHashSet(StringComparer.Ordinal);
        Assert.Equal(names.Count, KeyCatalog.All.Count);
        foreach (var e in KeyCatalog.All)
        {
            Assert.Contains(e.Name, names);
            Assert.True(CommandIds.TryResolveKey(e.Name, out ushort code));
            Assert.Equal(code, e.Code);
            Assert.NotEqual(Keys.kbNoKey, e.Code);
        }
        // One name per code: a captured key code maps back to one .trc name.
        Assert.Equal(KeyCatalog.All.Count, KeyCatalog.All.Select(e => e.Code).Distinct().Count());
    }

    [Theory]
    [InlineData(KeyFamily.Function, 12, "F1", "F12")]
    [InlineData(KeyFamily.ShiftFunction, 12, "Shift+F1", "Shift+F12")]
    [InlineData(KeyFamily.CtrlFunction, 12, "Ctrl+F1", "Ctrl+F12")]
    [InlineData(KeyFamily.AltFunction, 12, "Alt+F1", "Alt+F12")]
    [InlineData(KeyFamily.AltLetter, 26, "Alt+A", "Alt+Z")]
    [InlineData(KeyFamily.CtrlLetter, 26, "Ctrl+A", "Ctrl+Z")]
    [InlineData(KeyFamily.Navigation, 4, "Tab", "Esc")]
    [InlineData(KeyFamily.Editing, 5, "Ctrl+Ins", "Alt+Back")]
    public void EveryFamily_HasItsKeys_InOrder(KeyFamily family, int count, string first, string last)
    {
        var keys = KeyCatalog.InFamily(family);
        Assert.Equal(count, keys.Count);
        Assert.Equal(first, keys[0].Name);
        Assert.Equal(last, keys[^1].Name);
        if (family is KeyFamily.Function) Assert.Equal("F2", keys[1].Name);   // F2 before F10
        Assert.All(keys, k => Assert.Equal(family, KeyCatalog.Find(k.Name).Family));
    }

    [Fact]
    public void Families_StartWithNoShortcut_AndCoverEveryKey()
    {
        Assert.Equal(KeyFamily.None, KeyCatalog.Families[0]);
        Assert.Empty(KeyCatalog.InFamily(KeyFamily.None));
        Assert.Equal(KeyCatalog.All.Count, KeyCatalog.Families.Sum(f => KeyCatalog.InFamily(f).Count));
        Assert.All(KeyCatalog.Families, f => Assert.False(string.IsNullOrEmpty(KeyCatalog.FamilyName(f))));
    }

    [Theory]
    [InlineData("F5", "F5", Keys.kbF5)]
    [InlineData("Shift+F12", "Shift+F12", Keys.kbShiftF12)]
    [InlineData("Ctrl+F1", "Ctrl+F1", Keys.kbCtrlF1)]
    [InlineData("Alt+F10", "Alt+F10", Keys.kbAltF10)]
    [InlineData("Alt+X", "Alt+X", Keys.kbAltX)]
    [InlineData("Ctrl+Q", "Ctrl+Q", Keys.kbCtrlQ)]
    [InlineData("Ctrl+Ins", "Ctrl+Insert", Keys.kbCtrlIns)]
    [InlineData("Shift+Ins", "Shift+Insert", Keys.kbShiftIns)]
    [InlineData("Ctrl+Del", "Ctrl+Delete", Keys.kbCtrlDel)]
    [InlineData("Shift+Del", "Shift+Delete", Keys.kbShiftDel)]
    [InlineData("Alt+Back", "Alt+Backspace", Keys.kbAltBack)]
    [InlineData("Esc", "Escape", Keys.kbEsc)]
    [InlineData("Enter", "Enter", Keys.kbEnter)]
    [InlineData("Tab", "Tab", Keys.kbTab)]
    [InlineData("Shift+Tab", "Shift+Tab", Keys.kbShiftTab)]
    public void Entries_HaveReadableNames_AndTheRuntimeCodes(string name, string display, ushort code)
    {
        var e = KeyCatalog.Find(name);
        Assert.Equal(name, e.Name);
        Assert.Equal(display, e.Display);
        Assert.Equal(code, e.Code);
        Assert.Same(e, KeyCatalog.FromCode(code));
        Assert.Same(e, KeyCatalog.Find(" " + name.ToLowerInvariant() + " "));   // the compiler ignores case
    }

    [Theory]
    [InlineData("Home")]
    [InlineData("PgUp")]
    [InlineData("Up")]
    [InlineData("Ins")]
    [InlineData("Alt+1")]
    [InlineData("Ctrl+Shift+F1")]
    [InlineData("Ctrl+Alt+X")]
    [InlineData("Alt+Shift+A")]
    [InlineData("Space")]
    [InlineData("A")]
    [InlineData("F13")]
    [InlineData("Ctrl+Enter")]
    public void Unsupported_NamesAndCombinations_AreNotOffered_AndRejected(string name)
    {
        Assert.Null(KeyCatalog.Find(name));
        Assert.False(CommandIds.TryResolveKey(name, out _));
        var (ok, _, error) = PropertyParsers.OptionalKey(name);
        Assert.False(ok);
        Assert.Contains("not a known key name", error);
    }

    [Fact]
    public void OptionalKey_AcceptsEveryCatalogName_AsTyped()
    {
        foreach (var e in KeyCatalog.All)
        {
            Assert.Equal((true, e.Name, (string)null), PropertyParsers.OptionalKey(e.Name));
            string lower = e.Name.ToLowerInvariant();
            Assert.Equal((true, lower, (string)null), PropertyParsers.OptionalKey(lower));   // kept as typed
        }
        Assert.Equal((true, (string)null, (string)null), PropertyParsers.OptionalKey("  "));
    }

    // ── Interpreting key presses ──────────────────────────────────────────

    [Fact]
    public void Interpret_EveryCatalogKey_WithItsOwnModifiers()
    {
        foreach (var e in KeyCatalog.All)
        {
            var c = KeyCatalog.Interpret(Press(e.Code, e.Modifiers));
            Assert.True(c.IsValid, e.Name);
            Assert.Same(e, c.Entry);
            Assert.Equal(e.Display, c.Pressed);
            Assert.Null(c.Problem);
        }
    }

    [Fact]
    public void Interpret_ExtraModifiers_KeepTheKeyCode_AndSaySo()
    {
        var c = KeyCatalog.Interpret(Press(Keys.kbCtrlA, Keys.kbCtrlShift | Keys.kbShift, 1));
        Assert.True(c.IsValid);
        Assert.Equal("Ctrl+A", c.Entry.Name);
        Assert.Equal("Shift+Ctrl+A", c.Pressed);
        Assert.Contains("Shift was also held", c.Note);
        Assert.Contains("compares the key code only", c.Note);
        // Lock keys are not modifiers.
        Assert.Null(KeyCatalog.Interpret(Press(Keys.kbF5, 0x0020 /* num lock */)).Note);
    }

    [Theory]
    [InlineData(Keys.kbHome, 0u, (byte)0, "Home")]
    [InlineData(Keys.kbCtrlLeft, Keys.kbCtrlShift, (byte)0, "Ctrl+Left")]
    [InlineData(Keys.kbAlt1, Keys.kbAltShift, (byte)0, "Alt+1")]
    [InlineData(Keys.kbCtrlEnter, Keys.kbCtrlShift, (byte)10, "Ctrl+Enter")]
    [InlineData(Keys.kbBack, 0u, (byte)8, "Backspace")]
    [InlineData(Keys.kbCtrlShiftIns, Keys.kbCtrlShift | Keys.kbShift, (byte)0, "Ctrl+Shift+Insert")]
    [InlineData(Keys.kbSpace, 0u, (byte)32, "Space")]
    [InlineData(Keys.kbAltSpace, Keys.kbAltShift, (byte)0, "Alt+Space")]
    [InlineData((ushort)0x9900, Keys.kbCtrlShift, (byte)0, "Ctrl+key code 0x9900")]
    public void Interpret_KeysTheCompilerCannotName_AreRefused(ushort code, uint mods, byte ch, string pressed)
    {
        var c = KeyCatalog.Interpret(Press(code, mods, ch));
        Assert.False(c.IsValid);
        Assert.Null(c.Entry);
        Assert.Equal(pressed, c.Pressed);
        Assert.Contains("resource compiler has no name", c.Problem);
    }

    [Fact]
    public void Interpret_PlainCharacters_AreRefused_AndModifiersAloneAreIgnored()
    {
        var a = KeyCatalog.Interpret(Press('a', 0, (byte)'a', "a"));
        Assert.False(a.IsValid);
        Assert.Equal("'a'", a.Pressed);
        Assert.Contains("plain character", a.Problem);
        var shiftA = KeyCatalog.Interpret(Press('A', Keys.kbShift, (byte)'A', "A"));
        Assert.Equal("'A'", shiftA.Pressed);
        var euro = KeyCatalog.Interpret(Press(Keys.kbNoKey, 0, 0, "\u20AC"));
        Assert.False(euro.IsValid);
        Assert.Equal("'\u20AC'", euro.Pressed);

        Assert.Null(KeyCatalog.Interpret(Press(Keys.kbNoKey, Keys.kbShift)));
        Assert.Null(KeyCatalog.Interpret(Press(Keys.kbNoKey, Keys.kbCtrlShift | Keys.kbAltShift)));
    }

    [Fact]
    public void UsageNotes_ForKeysTheRuntimeUsesItself()
    {
        Assert.Contains("focus", KeyCatalog.UsageNote(KeyCatalog.Find("Tab")));
        Assert.Contains("Esc", KeyCatalog.UsageNote(KeyCatalog.Find("Esc")));
        Assert.Contains("menu bar", KeyCatalog.UsageNote(KeyCatalog.Find("F10")));
        Assert.Null(KeyCatalog.UsageNote(KeyCatalog.Find("F5")));
        Assert.Null(KeyCatalog.UsageNote(null));
    }

    // ── Compiler and runtime round trip ───────────────────────────────────

    [Fact]
    public void EveryKey_CompilesAndLoads_WithItsCode_InMenusAndStatusLines()
    {
        var menu = new System.Text.StringBuilder("resource menu \"menu.keys\" {\n  submenu \"~K~eys\" {\n");
        var status = new System.Text.StringBuilder("resource statusbar \"status.keys\" {\n  range 0 65535 {\n");
        foreach (var e in KeyCatalog.All)
        {
            menu.Append($"    item \"{e.Display}\" command=cmOK key=\"{e.Name}\";\n");
            status.Append($"    item \"{e.Display}\" command=cmOK key=\"{e.Name}\";\n");
        }
        menu.Append("  }\n}\n");
        status.Append("  }\n}\n");
        string tvr = Path.Combine(_dir.Path, "keys.tvr");
        var result = Compiler.CompileSource(menu.ToString() + status, tvr);
        Assert.True(result.Success, string.Join("\n", result.Diagnostics.Select(d => d.Message)));
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == DiagnosticCodes.UnknownKeyName);

        Pstream.DeInitTypes();
        StreamableRegistration.RegisterAll();
        var fp = new Fpstream(tvr);
        var rf = new TResourceFile(fp);
        var bar = Assert.IsType<TMenuBar>(rf.Get("menu.keys"));
        var line = Assert.IsType<TStatusLine>(rf.Get("status.keys"));
        fp.Close();

        var menuCodes = new List<ushort>();
        for (var p = bar.Menu.Items.SubMenu.Items; p != null; p = p.Next) menuCodes.Add(p.KeyCode);
        var statusCodes = new List<ushort>();
        for (var s = line.Defs.Items; s != null; s = s.Next) statusCodes.Add(s.KeyCode);
        var expected = KeyCatalog.All.Select(e => e.Code).ToList();
        Assert.Equal(expected, menuCodes);
        Assert.Equal(expected, statusCodes);
        bar.ShutDown();
        line.ShutDown();
    }
}

/// <summary>
/// RD15-08.2 through the running designer: the Key field of the Menu Item and Status Item
/// property dialogs, its picker and the key capture, driven with real events.
/// </summary>
[Collection("NonParallel")]
public sealed class KeyPickerUiTests : DesignerAppFixture
{
    private readonly TempDir _dir;
    private readonly string _path;
    private readonly List<string> _fileNameRequests = new();

    public KeyPickerUiTests() : this(new TempDir()) { }

    private KeyPickerUiTests(TempDir dir) : this(dir, dir.Write("keys.trc", ConstantsAndFlagsTests.Script)) { }

    private KeyPickerUiTests(TempDir dir, string path) : base(path)
    {
        _dir = dir;
        _path = path;
        _app.FileNameHandler = (wildCard, title, open) =>
        {
            _fileNameRequests.Add(title);
            return null;
        };
    }

    public override void Dispose()
    {
        base.Dispose();
        _dir.Dispose();
    }

    private string Text => _app.Session.RenderText();
    private int UndoCount => _app.Session.UndoCount;
    private ModalScript Script() => new(_app);

    private static TEvent Enter => Key(Keys.kbEnter);
    private static TEvent Esc => Key(Keys.kbEsc);
    private static TEvent[] Type(string text) => text.Select(Char).ToArray();

    private static bool IsItemSheet(PropertyDialog p) => p.EditorOf("Key") is TInputLine && p.EditorOf("Command") != null;
    private static string KeyData(PropertyDialog p) => ((TInputLine)p.EditorOf("Key")).Data;

    /// <summary>Opens the rows window of a resource and focuses the row whose text contains <paramref name="rowText"/>.</summary>
    private ResourceListWindow RowsOf<T>(string rowText) where T : DesignResource
    {
        string id = _app.Session.Document.Resources.First(r => r is T).Id;
        _app.Explorer.SelectResource(id);
        Assert.True(_app.Execute(Cmd.OpenResource));
        var list = _app.ListWindows[id];
        int row = list.Rows.ToList().FindIndex(r => r.Text.Contains(rowText));
        Assert.True(row >= 0, rowText);
        list.FocusRow(row);
        return list;
    }

    private void EditMenuItem(string title = "~G~reet") => RowsOf<DesignMenuData>(title).Execute(ResourceListWindow.CmEditRow);
    private void EditStatusItem(string text = "~F5~ Greet") => RowsOf<DesignStatusBarData>(text).Execute(ResourceListWindow.CmEditRow);

    private DesignMenuEntry Greet(DesignDocument doc)
        => doc.Resources.OfType<DesignMenuData>().Single().Items[0].Children.Single(e => e.Title == "~G~reet");

    private DesignStatusItem StatusGreet(DesignDocument doc)
        => doc.Resources.OfType<DesignStatusBarData>().Single().Ranges[0].Items[0];

    /// <summary>Focuses the Key field with its label's hot key (Alt+Y) and opens the picker with Down.</summary>
    private void OpenPickerFromKeyField(ModalScript s, string current)
    {
        s.On<PropertyDialog>("item sheet", IsItemSheet, p =>
        {
            Assert.Equal(current, KeyData(p));
            Assert.Equal(PickerKind.Key, Assert.IsType<TextField>(PropertySheets.ForStatusItem(new DesignStatusItem()).Field("Key")).Picker.Kind);
            s.Send(Key(Keys.kbAltY, Keys.kbAltShift), Key(Keys.kbDown));
        });
    }

    private static TButton ButtonOf(TGroup group, ushort command)
    {
        TButton found = null;
        group.ForEachView(v => { if (v is TButton b && b.Command == command) found = b; });
        return found;
    }

    private TPoint Center(TView v) => v.MakeGlobal(new TPoint(v.size.x / 2, 0));

    // ── Picker ────────────────────────────────────────────────────────────

    [Fact]
    public void MenuItem_KeyPicker_ChooseByGroupAndKey_IsOneUndoStep_AndPersists()
    {
        string original = Text;
        var s = Script();
        OpenPickerFromKeyField(s, "F5");
        s.On<KeyPickerDialog>("picker", k =>
        {
            Assert.Equal(KeyFamily.Function, k.Family);
            Assert.Equal("F5", k.FocusedKey.Name);
            // Groups: Down twice (Function → Shift+function → Ctrl+function), then the keys: F1 + 6 = F7.
            s.Send(new[] { Key(Keys.kbAltG), Key(Keys.kbDown), Key(Keys.kbDown), Key(Keys.kbAltK) }
                .Concat(Enumerable.Repeat(Key(Keys.kbDown), 6)).ToArray());
        });
        s.On<KeyPickerDialog>("Ctrl+F7 focused", k => k.FocusedKey?.Name == "Ctrl+F7", k =>
        {
            Assert.Equal(KeyFamily.CtrlFunction, k.Family);
            Assert.Equal(12, k.Rows.Count);
            s.Send(Enter);
        });
        s.On<PropertyDialog>("chosen", p => IsItemSheet(p) && KeyData(p) == "Ctrl+F7", _ => s.Send(Enter));
        s.Start();
        EditMenuItem();
        s.AssertCompleted();

        Assert.Equal(original.Replace("item \"~G~reet\" command=cmGreet key=\"F5\";", "item \"~G~reet\" command=cmGreet key=\"Ctrl+F7\";"), Text);
        Assert.Equal(1, UndoCount);
        Assert.Equal("Ctrl+F7", Greet(_app.Session.Document).KeyText);

        Assert.True(_app.Execute(Cmd.Undo));
        Assert.Equal(original, Text);
        Assert.True(_app.Execute(Cmd.Redo));
        Assert.Contains("key=\"Ctrl+F7\"", Text);

        Assert.True(_app.Execute(Cmd.Save));
        Assert.Empty(_fileNameRequests);
        string saved = File.ReadAllText(_path);
        Assert.Contains("const cmGreet = 1000;   // greets the user", saved);   // comments and spacing kept
        Assert.Equal("Ctrl+F7", Greet(DesignDocumentSession.Open(_path).Document).KeyText);
    }

    [Fact]
    public void Picker_Cancel_AndPropertyCancel_LeaveTheDocumentUnchanged()
    {
        string original = Text;
        var s = Script();
        OpenPickerFromKeyField(s, "F5");
        s.On<KeyPickerDialog>("picker", k => { k.Focus("Alt+Q"); s.Send(Esc); });
        s.On<PropertyDialog>("unchanged", p => IsItemSheet(p) && KeyData(p) == "F5", _ => s.Send(Key(Keys.kbDown)));
        s.On<KeyPickerDialog>("picker again", k => { k.Focus("Alt+Q"); s.Send(Enter); });
        s.On<PropertyDialog>("chosen", p => IsItemSheet(p) && KeyData(p) == "Alt+Q", _ => s.Send(Esc));
        s.Start();
        EditMenuItem();
        s.AssertCompleted();

        Assert.Equal(original, Text);
        Assert.Equal(0, UndoCount);
        Assert.False(_app.Session.IsDirty);
    }

    [Fact]
    public void Picker_NoShortcut_RemovesTheKeyAttribute()
    {
        string original = Text;
        var s = Script();
        OpenPickerFromKeyField(s, "F5");
        s.On<KeyPickerDialog>("picker", _ => s.Send(Key(Keys.kbAltG), Key(Keys.kbHome), Key(Keys.kbAltK)));
        s.On<KeyPickerDialog>("no shortcut", k => k.Family == KeyFamily.None && k.FocusedKey == null, k =>
        {
            Assert.Single(k.Rows);
            Assert.Equal("(no shortcut)", KeyPickerDialog.Format(k.Rows[0]));
            s.Send(Enter);
        });
        s.On<PropertyDialog>("cleared", p => IsItemSheet(p) && KeyData(p) == "", _ => s.Send(Enter));
        s.Start();
        EditMenuItem();
        s.AssertCompleted();

        Assert.Contains("item \"~G~reet\" command=cmGreet;", Text);
        Assert.Null(Greet(_app.Session.Document).KeyText);
        Assert.Equal(1, UndoCount);
        Assert.True(_app.Execute(Cmd.Undo));
        Assert.Equal(original, Text);
    }

    [Fact]
    public void TypedKeyName_IsKeptAsTyped_AndThePickerFindsIt()
    {
        var s = Script();
        s.On<PropertyDialog>("item sheet", IsItemSheet, _ =>
            s.Send(new[] { Key(Keys.kbAltC), Key(Keys.kbTab), Key(Keys.kbEnd) }
                .Concat(Enumerable.Repeat(Key(Keys.kbBack), 4)).Concat(Type("alt+g")).Append(Key(Keys.kbDown)).ToArray()));
        s.On<KeyPickerDialog>("picker on the typed key", k =>
        {
            Assert.Equal("Alt+G", k.FocusedKey.Name);
            Assert.Equal(KeyFamily.AltLetter, k.Family);
            s.Send(Esc);
        });
        s.On<PropertyDialog>("typed", p => IsItemSheet(p) && KeyData(p) == "alt+g", _ => s.Send(Enter));
        s.Start();
        EditMenuItem();
        s.AssertCompleted();
        Assert.Contains("key=\"alt+g\"", Text);

        // An unknown name is refused and nothing changes.
        string before = Text;
        s = Script();
        s.On<PropertyDialog>("item sheet", IsItemSheet, p =>
        {
            ((TInputLine)p.EditorOf("Key")).SetData("Home");
            s.Send(Enter);
        });
        s.On<TDialog>("error box", d => d is not PropertyDialog, _ => s.Send(Enter));
        s.On<PropertyDialog>("still open", IsItemSheet, _ => s.Send(Esc));
        s.Start();
        EditMenuItem();
        s.AssertCompleted();
        Assert.Equal(before, Text);
    }

    [Fact]
    public void KeyLabel_HotKeyIsY_BecauseAltKIsTheOkButton()
    {
        Assert.Equal("Ke~y~", PropertySheets.ForMenuEntry(new DesignMenuEntry()).Field("Key").Label);
        Assert.Equal("Ke~y~", PropertySheets.ForStatusItem(new DesignStatusItem()).Field("Key").Label);
        string original = Text;
        var s = Script();
        s.On<PropertyDialog>("item sheet", IsItemSheet, p =>
        {
            Assert.False(p.EditorOf("Key").GetState(Views.sfFocused));
            s.Send(Key(Keys.kbAltY, Keys.kbAltShift));
        });
        s.On<PropertyDialog>("Key focused", p => IsItemSheet(p) && p.EditorOf("Key").GetState(Views.sfFocused),
            _ => s.Send(Key(Keys.kbAltK, Keys.kbAltShift)));   // O~K~: accepts the unchanged sheet
        s.Start();
        EditMenuItem();
        s.AssertCompleted();
        Assert.Equal(original, Text);
    }

    // ── Capture ───────────────────────────────────────────────────────────

    /// <summary>Opens the picker and presses Alt+P (Press key...).</summary>
    private void StartCapture(ModalScript s, string current = "F5")
    {
        OpenPickerFromKeyField(s, current);
        s.On<KeyPickerDialog>("picker", _ => s.Send(Key(Keys.kbAltP, Keys.kbAltShift)));
    }

    [Fact]
    public void Capture_TakesTheKeyThroughTheEventLoop_ShowsIt_AndUseConfirms()
    {
        string original = Text;
        var s = Script();
        StartCapture(s);
        s.On<KeyCaptureDialog>("waiting", d => d.Waiting, _ => s.Send(Key(Keys.kbCtrlF5, Keys.kbCtrlShift)));
        s.On<KeyCaptureDialog>("captured", d => !d.Waiting, d =>
        {
            Assert.True(d.Captured.IsValid);
            Assert.Equal("Ctrl+F5", d.Captured.Entry.Name);
            _app.Redraw();
            Assert.Contains(Enumerable.Range(0, 25), y => Row(0, y, 80).Contains("Stored as key=\"Ctrl+F5\""));
            s.Send(Enter);   // Use
        });
        s.On<PropertyDialog>("captured into the field", p => IsItemSheet(p) && KeyData(p) == "Ctrl+F5", _ => s.Send(Enter));
        s.Start();
        EditMenuItem();
        s.AssertCompleted();

        Assert.Contains("item \"~G~reet\" command=cmGreet key=\"Ctrl+F5\";", Text);
        Assert.Equal(1, UndoCount);
        Assert.True(_app.Execute(Cmd.Undo));
        Assert.Equal(original, Text);
    }

    [Fact]
    public void Capture_Esc_IsCapturedDeliberately_AndEscAfterwardsCancels()
    {
        string original = Text;
        var s = Script();
        StartCapture(s);
        s.On<KeyCaptureDialog>("waiting", d => d.Waiting, _ => s.Send(Esc));
        s.On<KeyCaptureDialog>("Esc captured", d => !d.Waiting, d =>
        {
            Assert.Equal("Esc", d.Captured.Entry.Name);
            Assert.Contains("Dialogs and menus close with Esc", d.Captured.Note);
            s.Send(Enter);
        });
        s.On<PropertyDialog>("Esc in the field", p => IsItemSheet(p) && KeyData(p) == "Esc", _ => s.Send(Enter));
        s.Start();
        EditMenuItem();
        s.AssertCompleted();
        Assert.Contains("key=\"Esc\"", Text);

        // Esc after a capture cancels the capture; the picker stays open.
        _app.Session.Undo();
        Assert.Equal(original, Text);
        s = Script();
        StartCapture(s);
        s.On<KeyCaptureDialog>("waiting", d => d.Waiting, _ => s.Send(Key(Keys.kbF7)));
        s.On<KeyCaptureDialog>("captured F7", d => !d.Waiting && d.Captured.Entry?.Name == "F7", _ => s.Send(Esc));
        s.On<KeyPickerDialog>("back in the picker", k => k.FocusedKey?.Name == "F5", _ => s.Send(Esc));
        s.On<PropertyDialog>("unchanged", p => IsItemSheet(p) && KeyData(p) == "F5", _ => s.Send(Esc));
        s.Start();
        EditMenuItem();
        s.AssertCompleted();
        Assert.Equal(original, Text);
    }

    [Fact]
    public void Capture_CancelButton_StopsWaiting_WithTheMouse()
    {
        string original = Text;
        var s = Script();
        StartCapture(s);
        s.On<KeyCaptureDialog>("waiting", d => d.Waiting, d =>
        {
            var cancel = ButtonOf(d, Views.cmCancel);
            s.Send(Down(Center(cancel)), Up(Center(cancel)));
        });
        s.On<KeyPickerDialog>("back in the picker", _ => true, _ => s.Send(Esc));
        s.On<PropertyDialog>("unchanged", p => IsItemSheet(p) && KeyData(p) == "F5", _ => s.Send(Esc));
        s.Start();
        EditMenuItem();
        s.AssertCompleted();
        Assert.Equal(original, Text);
        Assert.Equal(0, UndoCount);
    }

    [Fact]
    public void Capture_UnsupportedKey_IsRefused_RetryTakesAnother()
    {
        var s = Script();
        StartCapture(s);
        s.On<KeyCaptureDialog>("waiting", d => d.Waiting, _ => s.Send(Key(Keys.kbNoKey, Keys.kbShift), Key(Keys.kbHome)));
        s.On<KeyCaptureDialog>("Home refused", d => !d.Waiting, d =>
        {
            Assert.False(d.Captured.IsValid);
            Assert.Equal("Home", d.Captured.Pressed);
            s.Send(Enter);   // Use: refused, stays open
        });
        s.On<KeyCaptureDialog>("still open", d => !d.Waiting, d =>
        {
            Assert.False(d.Captured.IsValid);
            s.Send(Key(Keys.kbAltR, Keys.kbAltShift));   // Retry
        });
        s.On<KeyCaptureDialog>("waiting again", d => d.Waiting, _ => s.Send(Char('q')));
        s.On<KeyCaptureDialog>("plain q refused", d => !d.Waiting, d =>
        {
            Assert.Contains("plain character", d.Captured.Problem);
            s.Send(Key(Keys.kbAltR, Keys.kbAltShift));
        });
        s.On<KeyCaptureDialog>("waiting once more", d => d.Waiting, _ => s.Send(Key(Keys.kbAltF12, Keys.kbAltShift)));
        s.On<KeyCaptureDialog>("Alt+F12", d => !d.Waiting && d.Captured.IsValid, _ => s.Send(Enter));
        s.On<PropertyDialog>("field", p => IsItemSheet(p) && KeyData(p) == "Alt+F12", _ => s.Send(Esc));
        s.Start();
        EditMenuItem();
        s.AssertCompleted();
        Assert.Equal(0, UndoCount);
    }

    [Fact]
    public void Capture_DesignerShortcuts_DoNotReachTheDesigner()
    {
        string original = Text;
        int quits = 0;
        var s = Script();
        StartCapture(s);
        // F2 is the designer's Save and Alt+X its Exit, both status-line accelerators;
        // F10 opens its menu bar.
        foreach (var (code, mods, name) in new[] { (Keys.kbF2, 0u, "F2"), (Keys.kbAltX, Keys.kbAltShift, "Alt+X"), (Keys.kbF10, 0u, "F10") })
        {
            s.On<KeyCaptureDialog>("waiting for " + name, d => d.Waiting, _ => s.Send(Key(code, mods)));
            s.On<KeyCaptureDialog>("captured " + name, d => !d.Waiting, d =>
            {
                Assert.Equal(name, d.Captured.Entry.Name);
                if (_app.endState != 0) quits++;
                s.Send(Key(Keys.kbAltR, Keys.kbAltShift));
            });
        }
        s.On<KeyCaptureDialog>("last", d => d.Waiting, d =>
        {
            var cancel = ButtonOf(d, Views.cmCancel);
            s.Send(Down(Center(cancel)), Up(Center(cancel)));
        });
        s.On<KeyPickerDialog>("picker", _ => true, _ => s.Send(Esc));
        s.On<PropertyDialog>("sheet", IsItemSheet, _ => s.Send(Esc));
        s.Start();
        EditMenuItem();
        s.AssertCompleted();

        Assert.Equal(0, quits);
        Assert.Equal(0, _app.endState);
        Assert.Empty(_fileNameRequests);
        Assert.Empty(_messages);
        Assert.False(_app.Session.IsDirty);
        Assert.Equal(original, Text);
        Assert.NotNull(_app.StatusLine);   // put back after every capture
    }

    // ── Status items, Try, geometry ───────────────────────────────────────

    [Fact]
    public void StatusItem_KeyPicker_UndoRedo_SaveReopen()
    {
        string original = Text;
        var s = Script();
        OpenPickerFromKeyField(s, "F5");
        s.On<KeyPickerDialog>("picker", k => { k.Focus("Shift+F3"); s.Send(Enter); });
        s.On<PropertyDialog>("chosen", p => IsItemSheet(p) && KeyData(p) == "Shift+F3", _ => s.Send(Enter));
        s.Start();
        EditStatusItem();
        s.AssertCompleted();

        Assert.Equal(original.Replace("item \"~F5~ Greet\" command=cmGreet key=\"F5\";", "item \"~F5~ Greet\" command=cmGreet key=\"Shift+F3\";"), Text);
        Assert.Equal(1, UndoCount);
        Assert.True(_app.Execute(Cmd.Undo));
        Assert.Equal(original, Text);
        Assert.True(_app.Execute(Cmd.Redo));
        Assert.True(_app.Execute(Cmd.Save));
        Assert.Equal("Shift+F3", StatusGreet(DesignDocumentSession.Open(_path).Document).KeyText);
    }

    [Fact]
    public void Try_UsesTheAssignedShortcuts()
    {
        var s = Script();
        OpenPickerFromKeyField(s, "F5");
        s.On<KeyPickerDialog>("picker", k => { k.Focus("Ctrl+F7"); s.Send(Enter); });
        s.On<PropertyDialog>("chosen", p => IsItemSheet(p) && KeyData(p) == "Ctrl+F7", _ => s.Send(Enter));
        s.Start();
        EditMenuItem();
        s.AssertCompleted();

        s = Script();
        OpenPickerFromKeyField(s, "F5");
        s.On<KeyPickerDialog>("picker", k => { k.Focus("Alt+Back"); s.Send(Enter); });
        s.On<PropertyDialog>("chosen", p => IsItemSheet(p) && KeyData(p) == "Alt+Back", _ => s.Send(Enter));
        s.Start();
        EditStatusItem();
        s.AssertCompleted();

        string menuId = _app.Session.Document.Resources.First(r => r is DesignMenuData).Id;
        _app.OpenResource(menuId);
        Dispatch(Command(Cmd.Try), Key(Keys.kbF5), Key(Keys.kbCtrlF7, Keys.kbCtrlShift), Key(Keys.kbEsc));
        Assert.Equal(new ushort[] { 1000 }, _app.TryMode.PreviewCommands);   // F5 no longer, Ctrl+F7 now

        string statusId = _app.Session.Document.Resources.First(r => r is DesignStatusBarData).Id;
        _app.OpenResource(statusId);
        Dispatch(Command(Cmd.Try), Key(Keys.kbF5), Key(Keys.kbAltBack, Keys.kbAltShift), Key(Keys.kbEsc));
        Assert.Equal(new ushort[] { 1000 }, _app.TryMode.PreviewCommands);
        Assert.False(_app.TryMode.IsActive);
    }

    [Fact]
    public void PickerAndCapture_FitOn80x25_WithTheirTextsWhole()
    {
        var desk = _app.DeskTop.GetBounds();
        var s = Script();
        OpenPickerFromKeyField(s, "F5");
        s.On<KeyPickerDialog>("picker", k =>
        {
            var b = k.GetBounds();
            Assert.True(b.a.x >= 0 && b.a.y >= 0 && b.b.x <= desk.b.x - desk.a.x && b.b.y <= desk.b.y - desk.a.y, "picker inside the desktop");
            k.ShowFamily(KeyFamily.Editing);
            _app.Redraw();
            var rows = Enumerable.Range(0, 25).Select(y => Row(0, y, 80)).ToList();
            Assert.Contains(rows, r => r.Contains("Shift+function keys"));
            Assert.Contains(rows, r => r.Contains("Ctrl+function keys"));
            Assert.Contains(rows, r => r.Contains("Alt+Backspace  Alt+Back"));
            Assert.Contains(rows, r => r.Contains("Shift+Delete   Shift+Del"));
            Assert.Contains(rows, r => r.Contains(".trc name"));
            Assert.Contains(rows, r => r.Contains("Press key..."));
            Assert.Contains(rows, r => r.Contains("Ctrl+Insert: written as key=\"Ctrl+Ins\"."));
            k.ShowFamily(KeyFamily.Navigation, KeyCatalog.Find("Shift+Tab"));
            _app.Redraw();
            rows = Enumerable.Range(0, 25).Select(y => Row(0, y, 80)).ToList();
            Assert.Contains(rows, r => r.Contains("Dialogs move the focus with this key; it reaches the menu or"));
            Assert.Contains(rows, r => r.Contains("status line only where no dialog is active."));
            s.Send(Key(Keys.kbAltP, Keys.kbAltShift));
        });
        s.On<KeyCaptureDialog>("capture", d => d.Waiting, d =>
        {
            var b = d.GetBounds();
            Assert.True(b.a.x >= 0 && b.a.y >= 0 && b.b.x <= 80 && b.b.y <= desk.b.y - desk.a.y, "capture inside the desktop");
            _app.Redraw();
            var rows = Enumerable.Range(0, 25).Select(y => Row(0, y, 80)).ToList();
            Assert.Contains(rows, r => r.Contains("Press the shortcut now. Every key is captured, Esc included;"));
            Assert.Contains(rows, r => r.Contains("click Cancel to stop without a key."));
            Assert.Contains(rows, r => r.Contains("(waiting)"));
            s.Send(Key(Keys.kbCtrlShiftDel, Keys.kbCtrlShift | Keys.kbShift));
        });
        s.On<KeyCaptureDialog>("refused", d => !d.Waiting, _ =>
        {
            _app.Redraw();
            var rows = Enumerable.Range(0, 25).Select(y => Row(0, y, 80)).ToList();
            Assert.Contains(rows, r => r.Contains("Ctrl+Shift+Delete"));
            Assert.Contains(rows, r => r.Contains("The resource compiler has no name for this key"));
            s.Send(Esc);
        });
        s.On<KeyPickerDialog>("picker", _ => true, _ => s.Send(Esc));
        s.On<PropertyDialog>("sheet", IsItemSheet, _ => s.Send(Esc));
        s.Start();
        EditMenuItem();
        s.AssertCompleted();
    }
}
