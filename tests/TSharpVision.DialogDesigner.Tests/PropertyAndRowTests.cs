using TSharpVision.DialogDesigner.Editing;
using TSharpVision.DialogDesigner.Model;
using TSharpVision.DialogDesigner.Properties;
using Xunit;

namespace TSharpVision.DialogDesigner.Tests;

/// <summary>Property sheets: every field parses and checks its value; bad input changes nothing.</summary>
public sealed class PropertySheetTests
{
    private static DesignDialogData Dialog(params DesignControlData[] controls)
    {
        var d = DesignDialogData.CreateDefault("d");
        d.Bounds = new DesignRect(0, 0, 60, 20);
        foreach (var c in controls) d.Controls.Add(c);
        return d;
    }

    private static List<string> Apply(PropertySheet sheet, params (string Label, object Value)[] values)
        => sheet.TryApply(values.ToDictionary(v => v.Label, v => v.Value));

    public static IEnumerable<object[]> AllControlKinds() => new DesignControlData[]
    {
        new DesignLabelData(), new DesignStaticTextData(), new DesignButtonData(), new DesignInputLineData(),
        new DesignInputLongData(), new DesignMemoData(), new DesignListBoxData(), new DesignCheckBoxesData { Items = { "a" } },
        new DesignRadioButtonsData { Items = { "a" } }, new DesignMultiCheckBoxesData { Items = { "a" } }, new DesignScrollBarData(),
    }.Select(c => new object[] { c.ControlType.ToString(), c });

    [Theory]
    [MemberData(nameof(AllControlKinds))]
    public void EveryKind_HasNamePositionAndViewFields(string kind, DesignControlData control)
    {
        control.Bounds = new DesignRect(1, 1, 10, 3);
        var sheet = PropertySheets.ForControl(control, Dialog(control));
        Assert.Equal("Name", sheet.Fields[0].Label.Replace("~", ""));
        Assert.StartsWith("Position", sheet.Fields[1].Label.Replace("~", ""));
        Assert.NotNull(sheet.Advanced);
        Assert.Equal(new[] { "Help context", "Options", "Event mask", "Grow mode", "Drag mode", "Disabled" },
                     sheet.Advanced.Fields.Select(f => f.Label.Replace("~", "")));
        Assert.NotNull(kind);
    }

    [Theory]
    [MemberData(nameof(AllControlKinds))]
    public void EveryKind_ApplyingCurrentValues_ChangesNothing(string kind, DesignControlData control)
    {
        control.Bounds = new DesignRect(1, 1, 10, 3);
        control.Name = "C1";
        var before = control.Clone();
        var sheet = PropertySheets.ForControl(control, Dialog(control));
        Assert.Empty(sheet.TryApply(sheet.ReadValues()));
        Assert.Empty(sheet.Advanced.TryApply(sheet.Advanced.ReadValues()));
        Assert.Equal(before.Bounds.ToString(), control.Bounds.ToString());
        Assert.Equal(before.Name, control.Name);
        Assert.NotNull(kind);
    }

    [Fact]
    public void Command_MustBeBuiltinOrDeclaredConstant()
    {
        var b = new DesignButtonData { Name = "B", Text = "~O~K", Bounds = new DesignRect(1, 1, 11, 3), Command = "cmOK" };
        var consts = new List<DesignConstItem> { new() { Name = "cmGreet", Value = 1000 } };
        var sheet = PropertySheets.ForControl(b, Dialog(b), consts);
        Assert.NotEmpty(sheet.TryApply(new Dictionary<string, object> { ["Command"] = "cmNope" }));
        Assert.Equal("cmOK", b.Command);
        Assert.Empty(sheet.TryApply(new Dictionary<string, object> { ["Command"] = "cmGreet" }));
        Assert.Equal("cmGreet", b.Command);
        Assert.Empty(sheet.TryApply(new Dictionary<string, object> { ["Command"] = "cmCancel" }));
    }

    [Fact]
    public void HelpContext_MustBeNumberOrDeclaredConstant()
    {
        var b = new DesignButtonData { Name = "B", Text = "~O~K", Bounds = new DesignRect(1, 1, 11, 3), Command = "cmOK" };
        var consts = new List<DesignConstItem> { new() { Name = "hcOk", Value = 7 } };
        var advanced = PropertySheets.ForControl(b, Dialog(b), consts).Advanced;
        Assert.NotEmpty(advanced.TryApply(new Dictionary<string, object> { ["Help context"] = "hcMissing" }));
        Assert.Empty(advanced.TryApply(new Dictionary<string, object> { ["Help context"] = "hcOk" }));
        Assert.Empty(advanced.TryApply(new Dictionary<string, object> { ["Help context"] = "12" }));
        Assert.Equal("12", b.Help);
    }

    [Fact]
    public void Position_IsParsed()
    {
        var c = new DesignStaticTextData { Bounds = new DesignRect(1, 1, 5, 2) };
        var sheet = PropertySheets.ForControl(c, Dialog(c));
        Assert.Empty(Apply(sheet, ("Position X, Y, W, H", "3, 4, 10, 2")));
        Assert.Equal(new DesignRect(3, 4, 13, 6).ToString(), c.Bounds.ToString());
    }

    [Theory]
    [InlineData("1, 2, 3")]
    [InlineData("a, b, c, d")]
    [InlineData("1, 1, 0, 1")]
    [InlineData("-1, 1, 3, 1")]
    public void Position_Invalid_ReportsAndChangesNothing(string text)
    {
        var c = new DesignStaticTextData { Bounds = new DesignRect(1, 1, 5, 2), Text = "x" };
        var sheet = PropertySheets.ForControl(c, Dialog(c));
        var errors = Apply(sheet, ("Position X, Y, W, H", text), ("Text", "changed"));
        Assert.NotEmpty(errors);
        Assert.Equal(new DesignRect(1, 1, 5, 2).ToString(), c.Bounds.ToString());
        Assert.Equal("x", c.Text);   // nothing applied when any field is wrong
    }

    [Theory]
    [InlineData("good_name", true)]
    [InlineData("", true)]
    [InlineData("9lives", false)]
    [InlineData("a-b", false)]
    public void Name_MustBeIdentifierOrEmpty(string name, bool ok)
    {
        var c = new DesignStaticTextData { Name = "Old", Bounds = new DesignRect(1, 1, 5, 2) };
        var sheet = PropertySheets.ForControl(c, Dialog(c));
        var errors = Apply(sheet, ("Name", name));
        Assert.Equal(ok, errors.Count == 0);
        Assert.Equal(ok ? (name.Length == 0 ? null : name) : "Old", c.Name);
    }

    [Fact]
    public void Button_CommandDefaultAndFlags()
    {
        var b = new DesignButtonData { Bounds = new DesignRect(1, 1, 10, 3) };
        var sheet = PropertySheets.ForControl(b, Dialog(b), new[] { new DesignConstItem { Name = "cmGo", Value = 1001 } });
        Assert.Empty(Apply(sheet, ("Title", "~G~o"), ("Command", "cmGo"), ("Default button", true), ("Other flags", "0x02")));
        Assert.Equal("~G~o", b.Text);
        Assert.Equal("cmGo", b.Command);
        Assert.True(b.IsDefault);
        Assert.Equal(2, b.Flags);
        Assert.NotEmpty(Apply(sheet, ("Command", "12 bad")));
        Assert.NotEmpty(Apply(sheet, ("Other flags", "300")));
    }

    [Theory]
    [InlineData("filter ABC", DesignValidatorKind.Filter, "ABC")]
    [InlineData("picture ###-##", DesignValidatorKind.Picture, "###-##")]
    [InlineData("range 1, 99", DesignValidatorKind.Range, null)]
    [InlineData("", DesignValidatorKind.None, null)]
    public void InputLine_Validator(string text, DesignValidatorKind kind, string arg)
    {
        var i = new DesignInputLineData { Bounds = new DesignRect(1, 1, 10, 2) };
        var sheet = PropertySheets.ForControl(i, Dialog(i));
        Assert.Empty(Apply(sheet, ("Validator", text)));
        Assert.Equal(kind, i.Validator?.Kind ?? DesignValidatorKind.None);
        if (arg != null) Assert.Equal(arg, i.Validator.Text);
        if (kind == DesignValidatorKind.Range) Assert.Equal((1L, 99L), (i.Validator.Min, i.Validator.Max));
    }

    [Theory]
    [InlineData("regex x")]
    [InlineData("filter")]
    [InlineData("range 5")]
    [InlineData("range 9, 1")]
    public void InputLine_BadValidator_IsReported(string text)
    {
        var i = new DesignInputLineData { Bounds = new DesignRect(1, 1, 10, 2) };
        var sheet = PropertySheets.ForControl(i, Dialog(i));
        Assert.NotEmpty(Apply(sheet, ("Validator", text)));
        Assert.Equal(DesignValidatorKind.None, i.Validator?.Kind ?? DesignValidatorKind.None);
    }

    [Fact]
    public void InputLongint_Range()
    {
        var i = new DesignInputLongData { Bounds = new DesignRect(1, 1, 10, 2) };
        var sheet = PropertySheets.ForControl(i, Dialog(i));
        Assert.Empty(Apply(sheet, ("Range min, max", "-5, 0x10")));
        Assert.Equal((-5L, 16L), (i.Min.Value, i.Max.Value));
        Assert.Empty(Apply(sheet, ("Range min, max", "")));
        Assert.Null(i.Min);
    }

    [Fact]
    public void Label_LinkMustNameAnotherControl()
    {
        var target = new DesignInputLineData { Name = "Name", Bounds = new DesignRect(10, 1, 20, 2) };
        var label = new DesignLabelData { Name = "L", Bounds = new DesignRect(1, 1, 8, 2) };
        var dialog = Dialog(target, label);
        var sheet = PropertySheets.ForControl(label, dialog);
        Assert.NotEmpty(Apply(sheet, ("Link to control", "Missing")));
        Assert.NotEmpty(Apply(sheet, ("Link to control", "L")));
        Assert.Empty(Apply(sheet, ("Link to control", "Name")));
        Assert.Equal("Name", label.LinkedControl);
    }

    [Fact]
    public void ListBox_ScrollBarLinkMustBeScrollBar()
    {
        var bar = new DesignScrollBarData { Name = "Bar", Bounds = new DesignRect(20, 1, 21, 6) };
        var other = new DesignStaticTextData { Name = "Text", Bounds = new DesignRect(1, 8, 5, 9) };
        var list = new DesignListBoxData { Name = "List", Bounds = new DesignRect(1, 1, 20, 6) };
        var sheet = PropertySheets.ForControl(list, Dialog(bar, other, list));
        Assert.NotEmpty(Apply(sheet, ("Vertical scroll bar", "Text")));
        Assert.Empty(Apply(sheet, ("Vertical scroll bar", "Bar"), ("Items", new List<string> { "one", "two" }), ("Columns", "2")));
        Assert.Equal("Bar", list.VerticalScrollBar);
        Assert.Equal(new[] { "one", "two" }, list.Items);
        Assert.Equal(2, list.Columns);
    }

    [Fact]
    public void Cluster_NeedsAtLeastOneItem_AtMost32()
    {
        var c = new DesignCheckBoxesData { Items = { "a" }, Bounds = new DesignRect(1, 1, 10, 2) };
        var sheet = PropertySheets.ForControl(c, Dialog(c));
        Assert.NotEmpty(Apply(sheet, ("Items", new List<string>())));
        Assert.NotEmpty(Apply(sheet, ("Items", Enumerable.Range(0, 33).Select(i => "x" + i).ToList())));
        Assert.Empty(Apply(sheet, ("Items", new List<string> { "x", "y" }), ("Initial value", "2")));
        Assert.Equal(2L, c.Value);
    }

    [Fact]
    public void Memo_TextLinesAndBuffer()
    {
        var m = new DesignMemoData { Bounds = new DesignRect(1, 1, 20, 5) };
        var sheet = PropertySheets.ForControl(m, Dialog(m));
        Assert.Empty(Apply(sheet, ("Text", new List<string> { "first", "second" }), ("Buffer size", "4096")));
        Assert.Equal("first\nsecond", m.Text);
        Assert.Equal(4096, m.BufferSize);
        Assert.NotEmpty(Apply(sheet, ("Buffer size", "0")));
    }

    [Fact]
    public void MultiCheck_StatesAndRange()
    {
        var m = new DesignMultiCheckBoxesData { Items = { "a" }, Bounds = new DesignRect(1, 1, 20, 2) };
        var sheet = PropertySheets.ForControl(m, Dialog(m));
        Assert.Empty(Apply(sheet, ("States", " xX"), ("States per item", "3"), ("Flags", "0x0203")));
        Assert.Equal(" xX", m.States);
        Assert.Equal(3, m.SelRange);
        Assert.Equal(0x0203, m.Flags);
    }

    [Fact]
    public void ScrollBar_Range()
    {
        var s = new DesignScrollBarData { Bounds = new DesignRect(1, 1, 2, 6) };
        var sheet = PropertySheets.ForControl(s, Dialog(s));
        Assert.Empty(Apply(sheet, ("Range min, max", "0, 50"), ("Initial value", "10")));
        Assert.Equal((0L, 50L, 10L), (s.MinValue.Value, s.MaxValue.Value, s.Value.Value));
    }

    [Fact]
    public void ViewFields_ParseNumbersAndHelp()
    {
        var c = new DesignStaticTextData { Bounds = new DesignRect(1, 1, 5, 2) };
        var sheet = PropertySheets.ForControl(c, Dialog(c), new[] { new DesignConstItem { Name = "hcAbout", Value = 9 } }).Advanced;
        Assert.Empty(Apply(sheet, ("Help context", "hcAbout"), ("Options", "0x0300"), ("Event mask", "1"),
                                  ("Grow mode", "15"), ("Drag mode", ""), ("Disabled", true)));
        Assert.Equal("hcAbout", c.Help);
        Assert.Equal(0x300, c.Options);
        Assert.Equal(1, c.EventMask);
        Assert.Equal(15, c.GrowMode);
        Assert.Null(c.DragMode);
        Assert.True(c.Disabled);
        Assert.NotEmpty(Apply(sheet, ("Grow mode", "256")));
        Assert.NotEmpty(Apply(sheet, ("Help context", "-3")));
    }

    [Fact]
    public void Dialog_KeyRequired_SizeAtLeastMinimum_PaletteKnown()
    {
        var d = DesignDialogData.CreateDefault("d");
        var sheet = PropertySheets.ForDialog(d);
        Assert.NotEmpty(Apply(sheet, ("Resource name", "")));
        Assert.NotEmpty(Apply(sheet, ("Bounds X, Y, W, H", "0, 0, 5, 3")));
        Assert.NotEmpty(Apply(sheet, ("Palette", "wpPink")));
        Assert.Empty(Apply(sheet, ("Resource name", "dialog.x"), ("Title", "T"), ("Bounds X, Y, W, H", "2, 3, 40, 12"),
                                  ("Palette", "wpBlueDialog"), ("Help context", "100")));
        Assert.Equal("dialog.x", d.Key);
        Assert.Equal(new DesignRect(2, 3, 42, 15).ToString(), d.Bounds.ToString());
        Assert.Equal("wpBlueDialog", d.Palette);
        Assert.Equal("100", d.Help);
    }

    [Fact]
    public void MenuItem_KeyMustBeKnown()
    {
        var e = new DesignMenuEntry { Title = "~O~pen" };
        var sheet = PropertySheets.ForMenuEntry(e);
        Assert.NotEmpty(Apply(sheet, ("Key", "Hyper+Q")));
        Assert.Empty(Apply(sheet, ("Key", "F3"), ("Command", "cmOpen")));
        Assert.Equal("F3", e.KeyText);
        Assert.NotEmpty(Apply(sheet, ("Title", "")));
    }

    [Fact]
    public void Submenu_HasOnlyTitle()
    {
        var sheet = PropertySheets.ForMenuEntry(new DesignMenuEntry { Kind = DesignMenuEntryKind.Submenu, Title = "~F~ile" });
        Assert.Single(sheet.Fields);
    }

    [Fact]
    public void StatusRange_BoundsChecked()
    {
        var r = new DesignStatusRange { Min = 0, Max = 10 };
        var sheet = PropertySheets.ForStatusRange(r);
        Assert.NotEmpty(Apply(sheet, ("From help context", "70000")));
        Assert.Empty(Apply(sheet, ("From help context", "5"), ("To help context", "65535")));
        Assert.Equal((5, 65535), (r.Min, r.Max));
    }

    [Fact]
    public void StringEntry_KeyRequired()
    {
        var e = new DesignStringEntry { Key = "A", Value = "x" };
        var sheet = PropertySheets.ForStringEntry(e);
        Assert.NotEmpty(Apply(sheet, ("Key", "")));
        Assert.Empty(Apply(sheet, ("Value", "line\nbreak")));
        Assert.Equal("line\nbreak", e.Value);
    }

    [Fact]
    public void TryApply_WrongValueCount_Throws()
    {
        var sheet = PropertySheets.ForStringEntry(new DesignStringEntry { Key = "A" });
        Assert.Throws<ArgumentException>(() => sheet.TryApply(new List<object>()));
    }
}

/// <summary>Row model of the menu, status line and string table editors.</summary>
public sealed class ResourceRowsTests
{
    private static DesignMenuData Menu()
    {
        var m = new DesignMenuData { Key = "menu" };
        m.Items.Add(new DesignMenuEntry
        {
            Kind = DesignMenuEntryKind.Submenu, Title = "~F~ile",
            Children =
            {
                new DesignMenuEntry { Title = "~O~pen", Command = "cmOpen", KeyText = "F3" },
                new DesignMenuEntry { Kind = DesignMenuEntryKind.Separator },
                new DesignMenuEntry { Title = "E~x~it", Command = "cmQuit" },
            },
        });
        m.Items.Add(new DesignMenuEntry { Kind = DesignMenuEntryKind.Submenu, Title = "~H~elp" });
        return m;
    }

    [Fact]
    public void MenuRows_AreFlattenedWithPaths()
    {
        var rows = ResourceRows.Rows(Menu());
        Assert.Equal(5, rows.Count);
        Assert.Equal(RowKind.Submenu, rows[0].Kind);
        Assert.Equal(new[] { 0, 0 }, rows[1].Path);
        Assert.Contains("cmOpen, F3", rows[1].Text);
        Assert.Equal(RowKind.MenuSeparator, rows[2].Kind);
        Assert.Equal(new[] { 1 }, rows[4].Path);
    }

    [Fact]
    public void InsertIntoSubmenu_PutsEntryFirst()
    {
        var (menu, path) = ResourceRows.InsertMenuEntry(Menu(), new[] { 1 }, new DesignMenuEntry { Title = "~A~bout" });
        Assert.Equal(new[] { 1, 0 }, path);
        Assert.Equal("~A~bout", menu.Items[1].Children[0].Title);
    }

    [Fact]
    public void InsertAfterItem_AndAtEnd()
    {
        var original = Menu();
        var (menu, path) = ResourceRows.InsertMenuEntry(original, new[] { 0, 0 }, new DesignMenuEntry { Title = "~S~ave" });
        Assert.Equal(new[] { 0, 1 }, path);
        Assert.Equal("~S~ave", menu.Items[0].Children[1].Title);
        Assert.Equal(3, original.Items[0].Children.Count);   // the original is not changed

        var (end, endPath) = ResourceRows.InsertMenuEntry(original, null, new DesignMenuEntry { Kind = DesignMenuEntryKind.Submenu, Title = "~W~indow" });
        Assert.Equal(new[] { 2 }, endPath);
        Assert.Equal(3, end.Items.Count);
    }

    [Fact]
    public void MoveAndDeleteMenuEntries()
    {
        var moved = ResourceRows.MoveMenuEntry(Menu(), new[] { 0, 2 }, -1);
        Assert.NotNull(moved);
        Assert.Equal("E~x~it", moved.Value.Menu.Items[0].Children[1].Title);
        Assert.Null(ResourceRows.MoveMenuEntry(Menu(), new[] { 0, 0 }, -1));
        var deleted = ResourceRows.DeleteMenuEntry(Menu(), new[] { 0 });
        Assert.Equal("~H~elp", Assert.Single(deleted.Items).Title);
    }

    [Fact]
    public void StatusRows_AndItemInsertion()
    {
        var bar = DesignStatusBarData.CreateDefault("s");
        var rows = ResourceRows.Rows(bar);
        Assert.Equal(RowKind.StatusRange, rows[0].Kind);
        Assert.Equal(RowKind.StatusItem, rows[1].Kind);

        var inserted = ResourceRows.InsertStatusItem(bar, new[] { 0 }, new DesignStatusItem { Text = "~F1~ Help" });
        Assert.Equal(new[] { 0, 1 }, inserted.Value.Path);
        var (withRange, rangePath) = ResourceRows.InsertStatusRange(bar, null, new DesignStatusRange { Min = 100, Max = 200 });
        Assert.Equal(new[] { 1 }, rangePath);
        Assert.Equal(2, withRange.Ranges.Count);
        Assert.Null(ResourceRows.InsertStatusItem(new DesignStatusBarData(), null, new DesignStatusItem()));
    }

    [Fact]
    public void StatusMoveAndDelete()
    {
        var bar = DesignStatusBarData.CreateDefault("s");
        bar.Ranges[0].Items.Add(new DesignStatusItem { Text = "second" });
        var moved = ResourceRows.MoveStatusRow(bar, new[] { 0, 1 }, -1);
        Assert.Equal("second", moved.Value.Bar.Ranges[0].Items[0].Text);
        Assert.Empty(ResourceRows.DeleteStatusRow(bar, new[] { 0 }).Ranges);
    }

    [Fact]
    public void Strings_UniqueKeyAndDuplicateRefused()
    {
        var t = new DesignStringTableData { Key = "t", Entries = { new DesignStringEntry { Key = "NewString" }, new DesignStringEntry { Key = "B" } } };
        Assert.Equal("NewString2", ResourceRows.UniqueStringKey(t));
        Assert.Throws<DesignEditException>(() => ResourceRows.ReplaceString(t, new[] { 1 }, new DesignStringEntry { Key = "NewString" }));
        var (added, path) = ResourceRows.InsertString(t, new[] { 0 }, new DesignStringEntry { Key = "C" });
        Assert.Equal(new[] { 1 }, path);
        Assert.Equal("C", added.Entries[1].Key);
        Assert.Equal("B", ResourceRows.MoveString(t, new[] { 1 }, -1).Value.Table.Entries[0].Key);
        Assert.Single(ResourceRows.DeleteString(t, new[] { 0 }).Entries);
    }
}
