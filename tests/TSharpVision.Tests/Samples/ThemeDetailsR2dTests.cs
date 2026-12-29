using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Samples.TVDemo;
using TSharpVision.Tests.Dialogs;
using Xunit;

namespace TSharpVision.Tests.Samples;

/// <summary>TV20-R2d: TVDemo's theme dialog shows a description and diagnostics of any length.</summary>
[Collection("NonParallel")]
public sealed class ThemeDetailsR2dTests
{
    private static readonly string s_description =
        string.Join(' ', Enumerable.Range(1, 80).Select(i => $"word{i}")) + " the-last-word";

    private static readonly string s_path = @"C:\a\path\without\a\single\blank\that\is\wider\than\the\pane\theme.json";

    private sealed class Themes : IDemoThemeController
    {
        public string Message = "Rescanned.";
        public readonly List<string> Calls = [];

        IReadOnlyList<DemoThemeInfo> IDemoThemeController.Themes { get; } =
        [
            new("classic", "Classic", "built-in", true, "Classic Turbo Vision cells."),
            new("long", "A theme with a name that is longer than the list", "external: long", true, s_description),
            new("invalid:broken", "broken", "external: broken", false,
                string.Join('\n', Enumerable.Range(1, 9).Select(i => $"{s_path}: error number {i} says what is wrong and where"))),
        ];

        public string ActiveId => "classic";
        public bool CanReload => false;
        public string Status => "";
        public string? Directory => "themes";
        public (bool Ok, string Message) Apply(string id) { Calls.Add("apply " + id); return (true, "Applied."); }
        public (bool Ok, string Message) Reload() => (true, Message);
        public (bool Ok, string Message) Rescan() => (true, Message);
    }

    private static DemoTestScope Scope(Themes themes)
    {
        TVDemoApp.ThemeControllerFactory = () => themes;
        try { return new DemoTestScope(100, 32); }
        finally { TVDemoApp.ThemeControllerFactory = null; }
    }

    private static string Joined(ThemeDialog dialog) => string.Join(' ', dialog.Details.Rows);

    [Fact]
    public void The_keyboard_reaches_the_last_word_and_the_list_keeps_its_keys()
    {
        var themes = new Themes();
        using var scope = Scope(themes);
        ScriptedDemoApp app = scope.App;
        ThemeDialog Dialog() => ScriptedDemoApp.Descendants(app.DeskTop!).OfType<ThemeDialog>().Single();

        ComboInput.Send(ScriptedDemoApp.CommandEvent(ThemeCmd.Dialog));
        app.Step(() => ComboInput.Send(ComboInput.Key(Keys.kbDown)));
        app.Step(() =>
        {
            Assert.Equal(1, Dialog().List.focused);
            Assert.StartsWith("A theme with a name", Joined(Dialog()));
            Assert.Contains("the-last-word", Joined(Dialog()));
            Assert.All(Dialog().Details.Rows, row => Assert.True(row.Length < Dialog().Details.size.x, row));
            ComboInput.Send(ComboInput.Key(Keys.kbTab));
        });
        app.Step(() =>
        {
            Assert.True(Dialog().Details.GetState(Views.sfFocused));
            ComboInput.Send(ComboInput.Key(Keys.kbCtrlPgDn));
        });
        app.Step(() =>
        {
            ThemeDialog.DetailsList details = Dialog().Details;
            Assert.Equal(details.Rows.Count - 1, details.focused);
            Assert.InRange(details.focused, details.topItem, details.topItem + details.size.y - 1);
            Assert.Equal(1, Dialog().List.focused); // the theme did not change
            Assert.Empty(themes.Calls);
            Dialog().List.Select();
            ComboInput.Send(ComboInput.Key(Keys.kbDown));
        });
        app.Step(() =>
        {
            Assert.Equal(0, Dialog().Details.topItem); // another theme starts at its top
            string all = string.Concat(Dialog().Details.Rows);
            Assert.Contains(s_path, all);              // broken where the pane ends, nothing left out
            Assert.Contains("number 9", Joined(Dialog()));
            ComboInput.Send(ScriptedDemoApp.CommandEvent(Views.cmQuit));
        });
        app.Execute();
    }

    [Fact]
    public void A_message_longer_than_its_rows_is_whole_in_the_details()
    {
        var themes = new Themes { Message = $"Reload failed: {s_description}" };
        using var scope = Scope(themes);
        scope.App.RunCommand(ThemeCmd.Dialog);
        ThemeDialog dialog = ScriptedDemoApp.Descendants(scope.App.DeskTop!).OfType<ThemeDialog>().Single();
        var rescan = ScriptedDemoApp.CommandEvent(ThemeCmd.Rescan);
        dialog.HandleEvent(ref rescan);
        Assert.StartsWith("Reload failed:", Joined(dialog));
        Assert.Contains("the-last-word", Joined(dialog));
        Assert.Contains("Classic Turbo Vision", Joined(dialog));

        themes.Message = "Short.";
        rescan = ScriptedDemoApp.CommandEvent(ThemeCmd.Rescan);
        dialog.HandleEvent(ref rescan);
        Assert.DoesNotContain("Reload failed", Joined(dialog));
    }

    [Fact]
    public void The_controller_leaves_no_diagnostic_out_and_keeps_the_description_beside_warnings()
    {
        string[] many = [.. Enumerable.Range(1, 7).Select(i => $"finding {i}")];
        PresentationThemeInfo Info(bool valid, string[] errors, string[] warnings) => new("x", "X", PresentationMode.Styled,
            PresentationThemeSource.External, valid, s_description, folderName: "x", errors: errors, warnings: warnings);
        Assert.Equal(string.Join('\n', many), PresentationThemeController.Describe(Info(false, many, [])).Detail);
        Assert.Equal(string.Join('\n', many) + "\n\n" + s_description,
            PresentationThemeController.Describe(Info(true, [], many)).Detail);
    }
}
