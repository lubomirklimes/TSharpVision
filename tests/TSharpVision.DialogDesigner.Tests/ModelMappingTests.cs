using TSharpVision;
using TSharpVision.DialogDesigner.Document;
using TSharpVision.DialogDesigner.Editing;
using TSharpVision.DialogDesigner.Io;
using TSharpVision.DialogDesigner.Model;
using TSharpVision.DialogDesigner.Workspace;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.DialogDesigner.Tests;

/// <summary>Every control kind survives model → script → model and compiles to the runtime class.</summary>
[Collection("NonParallel")]
public sealed class ModelMappingTests : IDisposable
{
    private readonly DriverScope _driver = new();

    public void Dispose() => _driver.Dispose();

    /// <summary>A dialog holding one of every control kind, linked together.</summary>
    internal static DesignDocument FullDocument()
    {
        var doc = new DesignDocument();
        doc.Constants.Add(new DesignConstItem { Name = "cmApply", Value = 1000 });
        doc.Constants.Add(new DesignConstItem { Name = "hcName", Value = 200 });
        var d = DesignDialogData.CreateDefault("dialog.all");
        d.Bounds = new DesignRect(0, 0, 70, 22);
        d.Title = "All controls";
        d.Help = "hcName";
        d.Controls.AddRange(new DesignControlData[]
        {
            new DesignLabelData { Name = "NameLabel", Text = "~N~ame", LinkedControl = "Name", Bounds = new DesignRect(2, 1, 8, 2) },
            new DesignInputLineData { Name = "Name", MaxLength = 30, Bounds = new DesignRect(9, 1, 30, 2), Help = "hcName",
                                      Validator = new DesignValidator { Kind = DesignValidatorKind.Filter, Text = "abc" } },
            new DesignInputLongData { Name = "Age", Min = 0, Max = 150, Bounds = new DesignRect(34, 1, 42, 2) },
            new DesignStaticTextData { Name = "Info", Text = "Static text", Bounds = new DesignRect(2, 3, 20, 4) },
            new DesignCheckBoxesData { Name = "Checks", Items = { "~O~ne", "~T~wo" }, Value = 2, Bounds = new DesignRect(2, 5, 20, 7) },
            new DesignRadioButtonsData { Name = "Radios", Items = { "~A~", "~B~" }, Value = 1, Bounds = new DesignRect(22, 5, 40, 7) },
            new DesignMultiCheckBoxesData { Name = "Multi", Items = { "~X~", "~Y~" }, States = " +-", SelRange = 3, Flags = 0x0203,
                                            Bounds = new DesignRect(42, 5, 60, 7) },
            new DesignScrollBarData { Name = "ListBar", MinValue = 0, MaxValue = 10, Bounds = new DesignRect(20, 8, 21, 13) },
            new DesignListBoxData { Name = "List", Items = { "a", "b", "c" }, Columns = 1, VerticalScrollBar = "ListBar",
                                    Bounds = new DesignRect(2, 8, 20, 13) },
            new DesignScrollBarData { Name = "MemoH", Bounds = new DesignRect(23, 13, 45, 14) },
            new DesignScrollBarData { Name = "MemoV", Bounds = new DesignRect(45, 8, 46, 13) },
            new DesignMemoData { Name = "Notes", Text = "first\nsecond", BufferSize = 2048, HorizontalScrollBar = "MemoH",
                                 VerticalScrollBar = "MemoV", Bounds = new DesignRect(23, 8, 45, 13) },
            new DesignButtonData { Name = "Ok", Text = "O~K~", Command = "cmOK", IsDefault = true, Bounds = new DesignRect(10, 17, 20, 19) },
            new DesignButtonData { Name = "Apply", Text = "~A~pply", Command = "cmApply", Disabled = true, Options = 0x0001,
                                   Bounds = new DesignRect(22, 17, 34, 19) },
        });
        d.RenumberTabOrder();
        doc.Resources.Add(d);
        doc.Resources.Add(DesignMenuData.CreateDefault("menu.main"));
        doc.Resources.Add(DesignStatusBarData.CreateDefault("status.main"));
        doc.Resources.Add(new DesignStringTableData { Key = "strings", Entries = { new DesignStringEntry { Key = "Hello", Value = "Hi \"you\"" } } });
        return doc;
    }

    [Fact]
    public void FullDocument_RoundTripsThroughScript()
    {
        using var dir = new TempDir();
        var session = DesignDocumentSession.CreateFrom(FullDocument());
        string path = dir.File("all.trc");
        session.SaveAs(path, overwrite: false);
        var reopened = DesignDocumentSession.Open(path);

        Assert.Equal(TrcModelMapperText(session.Document), TrcModelMapperText(reopened.Document));
        var d = reopened.Document.Dialogs.Single();
        Assert.Equal(14, d.Controls.Count);
        Assert.Equal("Name", ((DesignLabelData)d.FindControlByName("NameLabel")).LinkedControl);
        Assert.Equal("ListBar", ((DesignListBoxData)d.FindControlByName("List")).VerticalScrollBar);
        Assert.Equal(("MemoH", "MemoV"), (((DesignMemoData)d.FindControlByName("Notes")).HorizontalScrollBar,
                                          ((DesignMemoData)d.FindControlByName("Notes")).VerticalScrollBar));
        Assert.Equal("first\nsecond", ((DesignMemoData)d.FindControlByName("Notes")).Text);
        Assert.True(d.FindControlByName("Apply").Disabled);
        Assert.Equal(" +-", ((DesignMultiCheckBoxesData)d.FindControlByName("Multi")).States);
    }

    [Fact]
    public void FullDocument_ValidatesWithoutDiagnostics()
    {
        var session = DesignDocumentSession.CreateFrom(FullDocument());
        Assert.Empty(session.Validate());
    }

    [Fact]
    public void FullDocument_CompilesToRuntimeClasses()
    {
        var session = DesignDocumentSession.CreateFrom(FullDocument());
        var loaded = RuntimePreview.Load(session.RenderText(), "dialog.all");
        Assert.True(loaded.Success, loaded.Error);
        var dialog = Assert.IsType<TDialog>(loaded.View);
        try
        {
            var views = new List<TView>();
            dialog.ForEachView(v => views.Add(v));
            var types = views.Select(v => v.GetType().Name).ToList();
            foreach (var expected in new[] { "TLabel", "TInputLine", "TStaticText", "TCheckBoxes", "TRadioButtons",
                                             "TMultiCheckBoxes", "TScrollBar", "TListBox", "TMemo", "TButton" })
                Assert.Contains(expected, types);

            var list = views.OfType<TListBox>().Single();
            Assert.NotNull(list.vScrollBar);
            var memo = views.OfType<TMemo>().Single();
            Assert.NotNull(memo.hScrollBar);
            Assert.NotNull(memo.vScrollBar);
            var label = views.OfType<TLabel>().Single();
            Assert.Same(views.OfType<TInputLine>().First(v => v.MaxLen == 29), label.Link);
            var longInput = views.OfType<TInputLine>().Single(v => v.MaxLen != 29);
            Assert.IsType<TRangeValidator>(longInput.Validator);
            var apply = views.OfType<TButton>().Single(b => b.Title.Contains("pply"));
            Assert.True(apply.GetState(TSharpVision.Constants.Views.sfDisabled));
        }
        finally
        {
            dialog.ShutDown();
        }
    }

    [Fact]
    public void MenuAndStatusLine_CompileToRuntimeClasses()
    {
        var session = DesignDocumentSession.CreateFrom(FullDocument());
        var menu = RuntimePreview.Load(session.RenderText(), "menu.main");
        Assert.IsType<TMenuBar>(menu.View);
        var status = RuntimePreview.Load(session.RenderText(), "status.main");
        Assert.IsType<TStatusLine>(status.View);
    }

    [Fact]
    public void RuntimePreview_UnknownKey_ReportsError()
    {
        var session = DesignDocumentSession.CreateFrom(FullDocument());
        var r = RuntimePreview.Load(session.RenderText(), "nope");
        Assert.False(r.Success);
        Assert.Contains("nope", r.Error);
    }

    [Fact]
    public void RuntimePreview_InvalidScript_ReturnsDiagnostics()
    {
        var doc = FullDocument();
        ((DesignButtonData)doc.Dialogs.Single().FindControlByName("Ok")).Command = "cmNotDefined";
        var r = RuntimePreview.Load(DesignDocumentSession.CreateFrom(doc).RenderText(), "dialog.all");
        Assert.False(r.Success);
        Assert.NotEmpty(r.Diagnostics);
    }

    [Fact]
    public void LenientAttributes_OnOtherKinds_AreCarried()
    {
        using var dir = new TempDir();
        string text = "resource dialog \"d\" {\n  bounds (0, 0, 40, 12);\n  static \"x\" bounds=(1, 1, 5, 2) command=cmOK default;\n}\n";
        var (session, editor) = Scripts.Open(dir, text);
        var c = session.Document.Dialogs.Single().Controls.Single();
        Assert.Equal("cmOK", c.Carried.Command);
        Assert.True(c.Carried.IsDefault);

        editor.MoveControls(session.Document.Dialogs.Single().Id, new[] { c.Id }, 1, 0);
        Assert.Contains("static \"x\" bounds=(2, 1, 6, 2) command=cmOK default;", session.RenderText());
    }

    [Fact]
    public void ScrollBarOrientation_FollowsBounds()
    {
        Assert.Equal(DesignScrollBarOrientation.Vertical, new DesignScrollBarData { Bounds = new DesignRect(0, 0, 1, 5) }.Orientation);
        Assert.Equal(DesignScrollBarOrientation.Horizontal, new DesignScrollBarData { Bounds = new DesignRect(0, 0, 9, 1) }.Orientation);
    }

    [Fact]
    public void Clone_IsDeep()
    {
        var doc = FullDocument();
        var copy = doc.Clone();
        ((DesignListBoxData)copy.Dialogs.Single().FindControlByName("List")).Items.Add("d");
        copy.Dialogs.Single().Controls[0].Bounds.Left = 30;
        Assert.Equal(3, ((DesignListBoxData)doc.Dialogs.Single().FindControlByName("List")).Items.Count);
        Assert.Equal(2, doc.Dialogs.Single().Controls[0].Bounds.Left);
    }

    private static string TrcModelMapperText(DesignDocument doc)
        => new TSharpVision.ResourceCompiler.AstFormatter().Format(TrcModelMapper.ToAst(doc));
}

/// <summary>Import of dialogs saved by the earlier JSON format.</summary>
public sealed class LegacySvdImportTests
{
    private const string Sample = """
        {
          "signature": "TSharpVision Dialog Document",
          "version": 1,
          "document": {
            "commands": [ { "name": "cmGreet", "value": 1000 } ],
            "helpContexts": [ { "name": "hcGreet", "value": 300 } ],
            "dialog": {
              "name": "GreetDialog",
              "title": "Greeting",
              "helpContext": 300,
              "bounds": { "left": 0, "top": 0, "right": 40, "bottom": 12 },
              "controls": [
                { "$type": "button", "id": "b1", "text": "~G~reet", "command": 1000, "flags": 1, "tabOrder": 2,
                  "bounds": { "left": 2, "top": 8, "right": 14, "bottom": 10 } },
                { "$type": "label", "id": "l1", "text": "~N~ame", "linkedControlId": "i1", "tabOrder": 0,
                  "bounds": { "left": 2, "top": 2, "right": 8, "bottom": 3 } },
                { "$type": "inputLine", "id": "i1", "maxLength": 20, "validatorKind": 1, "validatorExpression": "1,99",
                  "tabOrder": 1, "state": 256, "bounds": { "left": 9, "top": 2, "right": 30, "bottom": 3 } },
                { "$type": "button", "id": "b2", "text": "O~K~", "command": 10, "tabOrder": 3,
                  "bounds": { "left": 16, "top": 8, "right": 26, "bottom": 10 } },
                { "$type": "button", "id": "b3", "text": "~X~", "command": 4321, "tabOrder": 4,
                  "bounds": { "left": 28, "top": 8, "right": 34, "bottom": 10 } }
              ]
            }
          }
        }
        """;

    [Fact]
    public void Import_ConvertsDialogControlsAndOrder()
    {
        var doc = LegacySvdImporter.ImportJson(Sample);
        var d = doc.Dialogs.Single();
        Assert.Equal("GreetDialog", d.Key);
        Assert.Equal("hcGreet", d.Help);
        Assert.Equal(new[] { DesignControlType.Label, DesignControlType.InputLine, DesignControlType.Button,
                             DesignControlType.Button, DesignControlType.Button }, d.Controls.Select(c => c.ControlType));
    }

    [Fact]
    public void Import_MapsCommandsToNames_AndAddsConstants()
    {
        var doc = LegacySvdImporter.ImportJson(Sample);
        var buttons = doc.Dialogs.Single().Controls.OfType<DesignButtonData>().ToList();
        Assert.Equal("cmGreet", buttons[0].Command);
        Assert.True(buttons[0].IsDefault);
        Assert.Equal("cmOK", buttons[1].Command);
        Assert.Equal("cmCommand4321", buttons[2].Command);
        Assert.Contains(doc.Constants, c => c.Name == "cmGreet" && c.Value == 1000);
        Assert.Contains(doc.Constants, c => c.Name == "cmCommand4321" && c.Value == 4321);
        Assert.Contains(doc.Constants, c => c.Name == "hcGreet" && c.Value == 300);
    }

    [Fact]
    public void Import_LinksByName_AndKeepsValidatorAndState()
    {
        var d = LegacySvdImporter.ImportJson(Sample).Dialogs.Single();
        var input = (DesignInputLineData)d.Controls[1];
        var label = (DesignLabelData)d.Controls[0];
        Assert.False(string.IsNullOrEmpty(input.Name));
        Assert.Equal(input.Name, label.LinkedControl);
        Assert.Equal(DesignValidatorKind.Range, input.Validator.Kind);
        Assert.Equal((1L, 99L), (input.Validator.Min, input.Validator.Max));
        Assert.True(input.Disabled);
        Assert.Equal(20, input.MaxLength);
    }

    [Fact]
    public void Imported_SavesAndCompiles()
    {
        using var dir = new TempDir();
        var session = DesignDocumentSession.CreateFrom(LegacySvdImporter.ImportJson(Sample));
        Assert.Empty(session.Validate());
        session.SaveAs(dir.File("imported.trc"), overwrite: false);
        Assert.True(session.CompileTo(dir.File("imported.tvr")).Success);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"signature\":\"Other\",\"version\":1}")]
    [InlineData("{\"signature\":\"TSharpVision Dialog Document\",\"version\":9,\"document\":{}}")]
    [InlineData("{\"signature\":\"TSharpVision Dialog Document\",\"version\":1}")]
    [InlineData("{\"signature\":\"TSharpVision Dialog Document\",\"version\":1,\"document\":{}}")]
    public void Import_InvalidInput_IsRefused(string json)
        => Assert.Throws<DesignDocumentFormatException>(() => LegacySvdImporter.ImportJson(json));

    [Fact]
    public void Import_MissingFile_IsRefused()
        => Assert.Throws<DesignDocumentFormatException>(() => LegacySvdImporter.Import(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".svd")));
}
