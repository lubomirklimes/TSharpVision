using System.Text;
using TSharpVision.Constants;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.Views;
using TSharpVision.FontDesigner.Wizard;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests;

/// <summary>TV20e-8d-4d: the mapping wizard through the real event loops, after the real Import Wizard.</summary>
public sealed class MappingWizardTests
{
    private static string TopicText(FontDesignerHarness h)
    {
        string text = "";
        for (TParagraph? p = h.App.Manual.Window!.Viewer!.topic.paragraphs; p != null; p = p.next) text += p.Text;
        return text.TrimStart();
    }

    private static string RawFile(Workspace work) => work.File("screen.bin", ScreenLayoutFont.Bytes(MappingTest.Sample));

    private static FontDesignerHarness Imported(Workspace work, ushort columns = 120, ushort rows = 37)
    {
        var h = new FontDesignerHarness(columns: columns, rows: rows);
        return h.Key(Keys.kbF9).Type(RawFile(work)).Key(Keys.kbEnter).Key(Keys.kbEnter).FinishImport();
    }

    private static T Step<T>(FontDesignerHarness h) where T : WizardStep => Assert.IsType<T>(h.Modal());

    private static void Choose(FontDesignerHarness h, string id) => h.Do(() =>
    {
        var step = Step<ProfileStep>(h);
        for (int i = 0; i < step.List.range; i++)
        {
            step.List.Show(step.List.range, i);
            if (step.Highlighted?.Profile?.Id == id) return;
        }
        Assert.Fail($"{id} is not listed");
    }, $"choose {id}");

    [Fact]
    public void Import_choose_review_finish_undo_save_reopen()
    {
        using var work = new Workspace();
        string saved = work.At("screen.tvf");
        TvfFont sample = MappingTest.Sample;
        using FontDesignerHarness h = Imported(work);
        TvfFont? imported = null, mapped = null;
        TvfGlyph?[] bytesBefore = [];

        h.Do(() =>
            {
                imported = h.Editor.Session.Current;
                Assert.Equal(128, imported.Glyphs.Count);
                Assert.Empty(imported.Unicode);
                Assert.Contains("No mappings present", h.Editor.StatusText);
                Assert.Equal(FontWindow.NoMappingsNotice, h.Editor.TextPreview.Notice);
                bytesBefore = [.. h.Editor.CodesPreview.Glyphs.Select(shown => shown.Glyph)];
            })
            .Key(Keys.kbShiftF8);
        Choose(h, "atari8-standard");
        h.Key(Keys.kbEnter)
            .Do(() =>
            {
                var match = Step<MatchStep>(h);
                Assert.Empty(match.MismatchList);
                Assert.Contains("41 > 21 > glyph 33 (0x21) > U+0041 A", match.SampleText);
            })
            .Key(Keys.kbEnter)
            .Do(() =>
            {
                var review = Step<MappingReviewStep>(h);
                Assert.Contains("Add 120", review.SummaryText);
                Assert.Contains("Hello 0123: 9/9", h.Screen());
                Assert.Same(imported, h.Editor.Session.Current);
            })
            .Key(Keys.kbEnter)
            .Do(() =>
            {
                Step<MappingApplyStep>(h);
                Assert.Same(imported, h.Editor.Session.Current); // nothing before Finish
            })
            .Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.Null(h.Modal());
                mapped = h.Editor.Session.Current;
                Assert.Equal(0x21, mapped.Unicode['A']);
                Assert.Same(imported!.Glyphs, mapped.Glyphs);
                Assert.Same(imported.Maps, mapped.Maps);
                Assert.Contains("120 mapped", h.Editor.StatusText);
                Assert.Equal("", h.Editor.TextPreview.Notice);
            })
            .Key(Keys.kbAltU).Type("Hello 0123")
            .Do(() =>
            {
                // the two previews of the editor: text through Unicode, bytes through the map as before
                Assert.Equal("Hello 0123".Select(c => ScreenLayoutFont.Expected(sample, c)),
                    h.Editor.TextPreview.Glyphs.Select(shown => shown.Glyph!));
                Assert.Equal(bytesBefore, h.Editor.CodesPreview.Glyphs.Select(shown => shown.Glyph));
            })
            .Key(Keys.kbCtrlZ)
            .Do(() =>
            {
                Assert.Same(imported, h.Editor.Session.Current);
                Assert.False(h.Editor.Session.CanUndo);
            })
            .Key(Keys.kbCtrlY)
            .Do(() => Assert.Same(mapped, h.Editor.Session.Current))
            .Key(Keys.kbF2).Type(saved).Key(Keys.kbEnter)
            .Key(Keys.kbF3).Type(saved).Key(Keys.kbEnter)
            .Do(() =>
            {
                TvfFont read = h.Editor.Session.Current;
                Assert.Equal(mapped!.Unicode, read.Unicode);
                Assert.Equal(mapped.Glyphs, read.Glyphs);
                Assert.Equal(mapped.Maps["raw"].Entries, read.Maps["raw"].Entries);
            })
            .Key(Keys.kbAltX).Run();
    }

    /// <summary>The report's checklist, key for key. It is no acceptance by a person.</summary>
    [Fact]
    public void The_manual_checklist_can_be_followed()
    {
        using var work = new Workspace();
        string saved = work.At("mapped.tvf");
        using var h = new FontDesignerHarness();

        h.Key(Keys.kbF9).Type(RawFile(work)).Key(Keys.kbEnter).Key(Keys.kbEnter).FinishImport()
            .Do(() => Assert.Contains("Shift+F8", h.Screen()))
            // a wrong profile, then Back
            .Key(Keys.kbShiftF8).Key(Keys.kbDown, 2).Key(Keys.kbEnter)
            .Do(() => Assert.Contains("Mismatch", h.Screen()))
            .Key(Keys.kbAltK).Key(Keys.kbUp, 2).Key(Keys.kbEnter)
            .Do(() => Assert.Contains("41 > 21", h.Screen()))
            .Key(Keys.kbEnter)
            .Do(() => Assert.Contains("Hello 0123: 9/9", h.Screen()))
            .Key(Keys.kbEnter).Key(Keys.kbEnter)
            .Do(() => Assert.Equal(120, h.Editor.Session.Current.Unicode.Count))
            .Key(Keys.kbCtrlZ)
            .Do(() => Assert.Empty(h.Editor.Session.Current.Unicode))
            .Key(Keys.kbCtrlY).Key(Keys.kbCtrlZ)
            // the variant, with what it leaves open
            .Key(Keys.kbShiftF8).Key(Keys.kbDown).Key(Keys.kbEnter).Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.Contains("unresolved", h.Screen());
                Assert.Contains("U+00C7", Step<MappingReviewStep>(h).Item!.Detail);
            })
            .Key(Keys.kbEnter).Key(Keys.kbEnter)
            .Key(Keys.kbF2).Type(saved).Key(Keys.kbEnter)
            .Key(Keys.kbAltX).Run();

        TvfFont font = TvfReader.ReadFile(saved);
        Assert.Equal((0x21, 0x40, 118), (font.Unicode['A'], font.Unicode[0xE1], font.Unicode.Count));
    }

    [Theory]
    [InlineData("TaskProfile")]
    [InlineData("Profiles")]
    [InlineData("ProfileFiles")]
    [InlineData("MapProfile")]
    [InlineData("MapSource")]
    [InlineData("MapReview")]
    [InlineData("MapApply")]
    public void The_new_help_keeps_its_empty_rows(string name)
    {
        string source = File.ReadAllText(Synthetic.RepositoryFile("tools/TSharpVision.FontDesigner/Help/font-designer.txt"))
            .ReplaceLineEndings("\n");
        string topic = Assert.Single(source.Split(".topic "), part => part.StartsWith($"{name}=", StringComparison.Ordinal));
        string[] lines = topic.TrimEnd((char)10).Split((char)10);

        // In svhc a line with one blank is an empty row; an empty line only ends the paragraph.
        Assert.DoesNotContain(lines, line => line.Length == 0);
        Assert.Equal(" ", lines[2]);
    }

    [Fact]
    public void The_menu_opens_it_too()
    {
        using var work = new Workspace();
        using FontDesignerHarness h = Imported(work);

        h.Key(Keys.kbAltA).Type("p")
            .Do(() => Step<ProfileStep>(h))
            .Key(Keys.kbEsc).Key(Keys.kbAltX).ClickButton("No").Run();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Esc_Cancel_and_the_editors_keys_change_nothing_in_any_step(int step)
    {
        using var work = new Workspace();
        using FontDesignerHarness h = Imported(work);
        TvfFont? before = null;
        int changes = 0;

        h.Do(() =>
        {
            before = h.Editor.Session.Current;
            h.Editor.Session.Changed += () => changes++;
        });
        void To()
        {
            h.Key(Keys.kbShiftF8);
            for (int i = 1; i < step; i++) h.Key(Keys.kbEnter);
            h.Do(() => Assert.Contains($"{step} of 4", h.Screen()));
        }
        To();
        h.Key(Keys.kbCtrlZ).Key(Keys.kbEsc);
        To();
        h.ClickButton("Cancel")
            .Do(() =>
            {
                Assert.Null(h.Modal());
                Assert.Same(before, h.Editor.Session.Current);
                Assert.Equal(0, changes);
            })
            .Key(Keys.kbAltX).ClickButton("No").Run();
    }

    [Fact]
    public void Back_goes_through_every_step_and_keeps_the_choices()
    {
        using var work = new Workspace();
        using FontDesignerHarness h = Imported(work);
        int chosen = 0;

        h.Key(Keys.kbShiftF8);
        Choose(h, "atari8-standard");
        h.Key(Keys.kbEnter).Key(Keys.kbEnter)
            .Do(() =>
            {
                var review = Step<MappingReviewStep>(h);
                int at = review.Proposal.Items.ToList().FindIndex(item => item.Scalar == 0x2191);
                review.List.Show(review.List.range, at);
            })
            .Type(" ")
            .Do(() => chosen = Step<MappingReviewStep>(h).Proposal.Items.Count(item => item.Selected))
            .Key(Keys.kbAltK)
            .Do(() => Step<MatchStep>(h))
            .Key(Keys.kbAltK)
            .Do(() => Assert.Equal("atari8-standard", Step<ProfileStep>(h).Highlighted!.Profile!.Id))
            .Key(Keys.kbEnter).Key(Keys.kbEnter)
            .Do(() =>
            {
                var review = Step<MappingReviewStep>(h);
                Assert.Equal(121, chosen);
                Assert.Equal(chosen, review.Proposal.Items.Count(item => item.Selected));
            })
            .Key(Keys.kbEnter)
            .Key(Keys.kbAltK)
            .Do(() => Step<MappingReviewStep>(h))
            .Key(Keys.kbEnter).Key(Keys.kbEnter)
            .Do(() => Assert.Equal(0x5C, h.Editor.Session.Current.Unicode[0x2191]))
            .Key(Keys.kbAltX).ClickButton("No").Run();
    }

    [Fact]
    public void Another_profile_after_Back_starts_a_new_review()
    {
        using var work = new Workspace();
        using FontDesignerHarness h = Imported(work);

        h.Key(Keys.kbShiftF8);
        Choose(h, "atari8-standard");
        h.Key(Keys.kbEnter).Key(Keys.kbEnter).Key(Keys.kbAltK).Key(Keys.kbAltK);
        Choose(h, "atari8-international");
        h.Key(Keys.kbEnter).Key(Keys.kbEnter)
            .Do(() => Assert.Contains("Unresolved 2", Step<MappingReviewStep>(h).SummaryText))
            .Key(Keys.kbEnter).Key(Keys.kbEnter)
            .Do(() =>
            {
                TvfFont font = h.Editor.Session.Current;
                Assert.Equal(0x40, font.Unicode[0xE1]);
                Assert.False(font.Unicode.ContainsKey(0x2665));
                Assert.Contains("2 unresolved", h.Editor.StatusText);
            })
            .Key(Keys.kbAltX).ClickButton("No").Run();
    }

    [Fact]
    public void A_wrong_profile_is_stopped_until_the_user_confirms_it()
    {
        using var work = new Workspace();
        using FontDesignerHarness h = Imported(work);

        h.Key(Keys.kbShiftF8);
        Choose(h, "cp852");
        h.Key(Keys.kbEnter)
            .Do(() => Assert.Contains("cp852", Assert.Single(Step<MatchStep>(h).MismatchList)))
            .Key(Keys.kbEnter)
            .Do(() => Assert.Contains("may be wrong", h.Screen()))
            .Key(Keys.kbEsc) // the message
            .Do(() => Step<MatchStep>(h))
            .Key(Keys.kbAltU)
            .Do(() => Assert.Null(Step<MatchStep>(h).Blocker))
            .Key(Keys.kbEnter)
            .Do(() => Step<MappingReviewStep>(h))
            .Key(Keys.kbEsc)
            .Do(() => Assert.Empty(h.Editor.Session.Current.Unicode))
            .Key(Keys.kbAltX).ClickButton("No").Run();
    }

    [Fact]
    public void The_override_key_confirms_and_another_source_clears_it()
    {
        using var work = new Workspace();
        using FontDesignerHarness h = Imported(work);

        h.Key(Keys.kbShiftF8);
        Choose(h, "printable-ascii");
        h.Key(Keys.kbEnter)
            .Key(Keys.kbAltU)
            .Do(() => Assert.True(Step<MatchStep>(h).Override.On))
            .Key(Keys.kbAltR).Key(Keys.kbDown)
            .Do(() => Assert.False(Step<MatchStep>(h).Override.On))
            .Key(Keys.kbEsc).Key(Keys.kbAltX).ClickButton("No").Run();
    }

    [Fact]
    public void The_profiles_that_fit_come_first_and_none_is_a_code_page()
    {
        using var work = new Workspace();
        using FontDesignerHarness h = Imported(work);

        h.Key(Keys.kbShiftF8)
            .Do(() =>
            {
                var step = Step<ProfileStep>(h);
                Assert.Equal("atari8-standard", step.Highlighted!.Profile!.Id); // complete before partial
                step.List.Show(step.List.range, 1);
                Assert.Equal("atari8-international", step.Highlighted!.Profile!.Id);
                step.List.Show(step.List.range, 2);
                Assert.Contains("differs", step.AboutText);
            })
            .Key(Keys.kbEsc).Key(Keys.kbAltX).ClickButton("No").Run();
    }

    [Fact]
    public void F1_explains_each_step()
    {
        using var work = new Workspace();
        using FontDesignerHarness h = Imported(work);

        h.Key(Keys.kbShiftF8);
        for (int step = 1; step <= 4; step++)
        {
            int number = step;
            h.Key(Keys.kbF1)
                .Do(() => Assert.StartsWith($"Mapping, step {number}", TopicText(h)))
                .Key(Keys.kbEsc);
            if (step < 4) h.Key(Keys.kbEnter);
        }
        h.Key(Keys.kbEsc).Key(Keys.kbAltX).ClickButton("No").Run();
    }

    [Fact]
    public void Browse_opens_a_custom_file_and_explains_a_bad_one()
    {
        using var work = new Workspace();
        string bad = work.File("bad.tvmap.json", Encoding.UTF8.GetBytes(MappingTest.Json("""{ "codes": "41" }""")));
        string mine = work.File("mine.json", Encoding.UTF8.GetBytes(MappingTest.Json("""{ "codes": "21", "unicode": "U+0394" }""")));
        using FontDesignerHarness h = Imported(work);

        h.Key(Keys.kbShiftF8)
            .Key(Keys.kbAltW).Type(bad).Key(Keys.kbEnter)
            .Do(() =>
            {
                string screen = h.Screen();
                Assert.Contains("bad.tvmap.json", screen);
                Assert.Contains("needs unicode", screen);
            })
            .Key(Keys.kbEsc)
            .Key(Keys.kbAltW).Type(mine).Key(Keys.kbEnter)
            .Do(() => Assert.Equal("test", Step<ProfileStep>(h).Highlighted!.Profile!.Id))
            .Key(Keys.kbEnter).Key(Keys.kbEnter).Key(Keys.kbEnter).Key(Keys.kbEnter)
            .Do(() => Assert.Equal(0x21, Assert.Single(h.Editor.Session.Current.Unicode).Value))
            .Key(Keys.kbShiftF8)
            .Do(() =>
            {
                var step = Step<ProfileStep>(h);
                Assert.Equal(5, step.List.range); // it stays listed
            })
            .Key(Keys.kbEsc).Key(Keys.kbAltX).ClickButton("No").Run();
    }

    [Fact]
    public void A_repoint_needs_the_row_and_one_more_confirmation()
    {
        using var work = new Workspace();
        TvfFont font = FontEdits.MapScalar(MappingTest.ScreenImport(), 'A', 5);
        string path = work.File("conflict.tvf", TvfWriter.Write(font));
        using var h = new FontDesignerHarness(path);

        h.Key(Keys.kbShiftF8).Key(Keys.kbEnter).Key(Keys.kbEnter)
            .Do(() => Assert.Equal((int)'A', Step<MappingReviewStep>(h).Item!.Scalar))
            .Type(" ").Key(Keys.kbEnter).Key(Keys.kbEnter)
            .Do(() => Assert.Contains("Repoint 1", h.Screen()))
            .ClickButton("Cancel")
            .Do(() =>
            {
                Step<MappingApplyStep>(h);
                Assert.Equal(5, h.Editor.Session.Current.Unicode['A']);
            })
            .Key(Keys.kbEnter).ClickButton("OK")
            .Do(() =>
            {
                Assert.Equal(0x21, h.Editor.Session.Current.Unicode['A']);
                Assert.Contains("1 repointed", h.Editor.StatusText);
            })
            .Key(Keys.kbCtrlZ)
            .Do(() => Assert.Equal(5, h.Editor.Session.Current.Unicode['A']))
            .Key(Keys.kbAltX).Run();
    }

    [Fact]
    public void Nothing_to_apply_cannot_continue()
    {
        using var work = new Workspace();
        TvfFont done = MappingTest.Propose(MappingTest.ScreenImport(), MappingTest.BuiltIn("atari8-standard")).Result();
        string path = work.File("done.tvf", TvfWriter.Write(done));
        using var h = new FontDesignerHarness(path);

        h.Key(Keys.kbShiftF8);
        Choose(h, "atari8-standard");
        h.Key(Keys.kbEnter).Key(Keys.kbEnter).Key(Keys.kbEnter)
            .Do(() => Assert.Contains("No mapping is selected", h.Screen()))
            .Key(Keys.kbEsc).Key(Keys.kbEsc)
            .Key(Keys.kbAltX).Run();
    }

    [Fact]
    public void A_blank_new_font_gets_no_prompt()
    {
        using var h = new FontDesignerHarness();

        h.Blank().Do(() => Assert.Equal("", h.Editor.TextPreview.Notice)).Key(Keys.kbAltX).Run();
    }

    [Fact]
    public void Without_a_font_it_says_what_to_do_first()
    {
        using var h = new FontDesignerHarness();

        h.Key(Keys.kbAltA).Type("p")
            .Do(() => Assert.Contains("There is no font yet", h.Screen()))
            .Key(Keys.kbEsc).Key(Keys.kbAltX).Run();
    }

    [Fact]
    public void Quit_from_inside_the_wizard_still_asks_about_the_import()
    {
        using var work = new Workspace();
        using FontDesignerHarness h = Imported(work);

        h.Key(Keys.kbShiftF8).Key(Keys.kbEnter).Key(Keys.kbAltX).ClickButton("No").Run();
    }
}
