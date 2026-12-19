using TSharpVision.Constants;
using TSharpVision.FontDesigner.Dialogs;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.HelpSystem;
using TSharpVision.FontDesigner.Views;
using TSharpVision.FontDesigner.Wizard;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests;

/// <summary>TV20e-8d-4c: the workflows as a user runs them, by keyboard, through the real event loops.</summary>
public sealed class WorkflowTests
{
    private static string Text(THelpTopic topic)
    {
        string text = "";
        for (TParagraph? p = topic.paragraphs; p != null; p = p.next) text += p.Text;
        return text.TrimStart();
    }

    // ── Start ────────────────────────────────────────────────────────────────

    [Fact]
    public void It_starts_on_Welcome_with_the_three_actions()
    {
        using var h = new FontDesignerHarness();

        h.Do(() =>
            {
                Assert.Null(h.App.Editor);
                Assert.Same(h.App.Welcome, h.App.DeskTop!.current);
                string screen = h.Screen();
                foreach (string shown in new[] { "New Font", "Import Font", "Open TVF", "Getting Started", "F9 Import" })
                    Assert.Contains(shown, screen);
                Assert.Same(h.App.Welcome!.NewFont, h.App.Welcome.current);
            })
            .Key(Keys.kbTab)
            .Do(() => Assert.Same(h.App.Welcome!.ImportFont, h.App.Welcome.current))
            .Key(Keys.kbTab)
            .Do(() => Assert.Same(h.App.Welcome!.OpenTvf, h.App.Welcome.current))
            .Key(Keys.kbAltX).Run();
    }

    [Fact]
    public void Welcome_New_draw_A_map_save_and_reopen()
    {
        using var work = new Workspace();
        string path = work.At("mine.tvf");
        using var h = new FontDesignerHarness();

        h.Key(Keys.kbEnter)   // the default button, New Font
            .Do(() => Assert.IsType<FormDialog>(h.Modal()))
            .Key(Keys.kbEnter)
            .Do(() => Assert.Null(h.App.Welcome))
            .Key(Keys.kbEnter)   // the pixels
            .Key(Keys.kbDown).Type(" ")
            .Key(Keys.kbCtrlU).Type("U+0041").Key(Keys.kbEnter)
            .Key(Keys.kbF2).Type(path).Key(Keys.kbEnter)
            .Do(() => Assert.False(h.Editor.Session.IsDirty))
            .Command(Cmd.CloseFont)
            .Do(() => Assert.NotNull(h.App.Welcome))
            .Key(Keys.kbAltO)
            .Type(path).Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.True(h.Editor.Session.Current.GlyphForScalar('A')![0, 1]);
                Assert.Null(h.App.Welcome);
            })
            .Key(Keys.kbAltX).Run();
    }

    [Theory]
    [InlineData(1, 95, 0)]
    [InlineData(2, 0, 1)]
    public void New_offers_an_initial_mapping_setup(int setup, int mapped, int maps)
    {
        using var h = new FontDesignerHarness();

        h.Key(Keys.kbCtrlN)
            .Key(setup == 1 ? Keys.kbAltT : Keys.kbAltE)
            .Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.Equal(mapped, h.Editor.Session.Current.Unicode.Count);
                Assert.Equal(maps, h.Editor.Session.Current.Maps.Count);
            })
            .Key(Keys.kbAltX).ClickButton("No").Run();
    }

    [Fact]
    public void A_command_that_needs_a_font_says_how_to_get_one()
    {
        using var h = new FontDesignerHarness();

        h.Command(Cmd.Compare)
            .Do(() => Assert.Contains("There is no font yet", h.Screen()))
            .Key(Keys.kbEsc)
            .Key(Keys.kbAltX).Run();
    }

    [Fact]
    public void Canceling_New_or_Open_keeps_Welcome()
    {
        using var h = new FontDesignerHarness();

        h.Key(Keys.kbCtrlN).Key(Keys.kbEsc)
            .Key(Keys.kbF3).Key(Keys.kbEsc)
            .Do(() =>
            {
                Assert.Null(h.App.Editor);
                Assert.NotNull(h.App.Welcome);
            })
            .Key(Keys.kbAltX).Run();
    }

    [Fact]
    public void A_bad_file_on_the_command_line_leaves_Welcome()
    {
        using var work = new Workspace();
        using var h = new FontDesignerHarness(work.File("bad.tvf", Synthetic.Noise(100)));

        h.Do(() => Assert.Contains("signature", h.Screen()))
            .Key(Keys.kbEnter)
            .Do(() => Assert.NotNull(h.App.Welcome))
            .Key(Keys.kbAltX).Run();
    }

    [Fact]
    public void Closing_a_changed_font_asks_and_Cancel_keeps_it()
    {
        using var h = new FontDesignerHarness();

        h.Key(Keys.kbCtrlN).Key(Keys.kbEnter)
            .Command(Cmd.CloseFont).ClickButton("Cancel")
            .Do(() => Assert.NotNull(h.App.Editor))
            .Command(Cmd.CloseFont).ClickButton("No")
            .Do(() => Assert.NotNull(h.App.Welcome))
            .Key(Keys.kbAltX).Run();
    }

    // ── Help ─────────────────────────────────────────────────────────────────

    [Fact]
    public void F1_and_the_button_open_Getting_Started_without_a_document()
    {
        using var h = new FontDesignerHarness();

        h.Key(Keys.kbF1)
            .Do(() => Assert.StartsWith("Getting Started", Text(h.App.Manual.Window!.Viewer!.topic)))
            .Key(Keys.kbEsc)
            .Key(Keys.kbAltG)
            .Do(() => Assert.StartsWith("Getting Started", Text(h.App.Manual.Window!.Viewer!.topic)))
            .Key(Keys.kbEsc)
            .Key(Keys.kbAltX).Run();
    }

    [Fact]
    public void The_Help_menu_reopens_Getting_Started_from_the_editor()
    {
        using var h = new FontDesignerHarness();

        h.Blank().Key(Keys.kbAltH).Key(Keys.kbEnter) // the menu's first item
            .Do(() => Assert.StartsWith("Getting Started", Text(h.App.Manual.Window!.Viewer!.topic)))
            .Key(Keys.kbEsc)
            .Key(Keys.kbAltX).Run();
    }

    [Fact]
    public void F1_explains_each_step_Compare_and_the_review()
    {
        using var work = new Workspace();
        string raw = work.File("rows.bin", Synthetic.Rows(8, 8, 128));
        string donor = work.File("donor.tvf", TvfWriter.Write(FontEdits.MapScalar(Synthetic.Font(), 'A', 1)));
        using var h = new FontDesignerHarness();

        void Explains(string heading) =>
            h.Key(Keys.kbF1)
                .Do(() => Assert.StartsWith(heading, Text(h.App.Manual.Window!.Viewer!.topic)), heading)
                .Key(Keys.kbEsc);

        h.Blank().Key(Keys.kbF9);
        Explains("Import, step 1");
        h.Type(raw).Key(Keys.kbEnter);
        Explains("Import, step 2");
        h.Key(Keys.kbEnter).WaitForPreview();
        Explains("Import, step 3");
        h.Key(Keys.kbEnter);
        Explains("Import, step 4");
        h.Key(Keys.kbEsc).Key(Keys.kbF7).Type(donor).Key(Keys.kbEnter).Key(Keys.kbShiftF7);
        Explains("Compare / Merge");
        h.Key(Keys.kbAltM);
        Explains("Review changes");
        h.Key(Keys.kbEsc).Key(Keys.kbEsc).Key(Keys.kbAltX).Run();
    }

    [Fact]
    public void The_main_help_path_names_no_platform()
    {
        string source = File.ReadAllText(Synthetic.RepositoryFile("tools/TSharpVision.FontDesigner/Help/font-designer.txt"));
        foreach (string topic in source.Split(".topic ", StringSplitOptions.RemoveEmptyEntries))
        {
            if (topic.StartsWith("Compatibility=", StringComparison.Ordinal)) continue;
            foreach (string word in new[] { "atari", "capek", "čapek", "gemform", "tos6x6", "ANTIC" })
                Assert.DoesNotContain(word, topic, StringComparison.OrdinalIgnoreCase);
        }
        Assert.DoesNotContain("behaviour", source, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Guidance_follows_the_state()
    {
        using var h = new FontDesignerHarness();

        h.Blank()
            .Do(() => Assert.Contains("blank glyph", h.Editor.StatusText, StringComparison.OrdinalIgnoreCase))
            .Key(Keys.kbEnter)
            .Do(() => Assert.Contains("Space paints", h.Editor.StatusText))
            .Type(" ")
            .Key(Keys.kbAltG)
            .Do(() => Assert.Contains("Ctrl+U maps", h.Editor.StatusText))
            .Key(Keys.kbCtrlU).Type("A").Key(Keys.kbEnter)
            .Key(Keys.kbRight).Key(Keys.kbLeft)
            .Do(() => Assert.Contains("Save As", h.Editor.StatusText))
            .Key(Keys.kbAltX).ClickButton("No").Run();
    }

    // ── The wizard ───────────────────────────────────────────────────────────

    [Fact]
    public void An_outline_is_imported_at_a_chosen_size_and_suggests_the_next_step()
    {
        string ttf = Synthetic.RepositoryFile("themes/atari-8/atarcc__.ttf");
        using var h = new FontDesignerHarness();

        h.Key(Keys.kbAltI).Type(ttf).Key(Keys.kbEnter)
            .Do(() => Assert.Contains("Certain", h.Screen()))
            .Key(Keys.kbEnter)
            .Key(Keys.kbAltS).Type("12")
            .FinishImport()
            .Do(() =>
            {
                TvfFont font = h.Editor.Session.Current;
                Assert.Equal((8, 16, 13), (font.Width, font.Height, font.Baseline));
                Assert.True(font.Unicode.ContainsKey('A'));
                Assert.Contains("12 px", font.Metadata.Source);
                Assert.Contains("review mappings and preview", h.Editor.StatusText);
                Assert.Contains("Save As", h.Editor.StatusText);
            })
            .Key(Keys.kbAltX).ClickButton("No").Run();
    }

    [Fact]
    public void Editing_the_options_previews_again_and_says_why_Next_cannot_go_on()
    {
        using var work = new Workspace();
        byte[] bytes = Synthetic.Rows(8, 16, 64);
        string path = work.File("rows.bin", bytes);
        using var h = new FontDesignerHarness();

        h.Key(Keys.kbF9).Type(path).Key(Keys.kbEnter).Key(Keys.kbEnter)
            .WaitForPreview()
            .Do(() => Assert.Equal(128, ((ConfigureStep)h.Modal()!).Preview!.Result!.Font.Glyphs.Count))
            .Key(Keys.kbAltH).Type("x")
            .Do(() =>
            {
                var step = (ConfigureStep)h.Modal()!;
                Assert.Contains("Height", step.Blocker);
                Assert.Contains("Cannot continue", step.StateText);
            })
            .Key(Keys.kbEnter)
            .Do(() => Assert.Contains("Height must", h.Screen()))
            .Key(Keys.kbEsc)
            .Key(Keys.kbAltB).Key(Keys.kbAltH).Type("16")
            .Key(Keys.kbAltG).Type("0")
            .WaitForPreview()
            .Do(() =>
            {
                var step = (ConfigureStep)h.Modal()!;
                Assert.Equal(64, step.Preview!.Result!.Font.Glyphs.Count);
                Assert.Equal(bytes, step.Preview.Result.Font.Glyphs.Values.SelectMany(g => g.Rows.ToArray()));
                Assert.Null(h.App.Editor); // nothing before Finish
            })
            .Key(Keys.kbEnter).Key(Keys.kbEnter)
            .Do(() => Assert.Equal((16, 64), (h.Editor.Session.Current.Height, h.Editor.Session.Current.Glyphs.Count)))
            .Key(Keys.kbAltX).ClickButton("No").Run();
    }

    [Fact]
    public void Every_candidate_previews_and_Back_keeps_path_choice_and_settings()
    {
        using var work = new Workspace();
        string path = work.File("rows.bin", Synthetic.Rows(8, 8, 256));
        using var h = new FontDesignerHarness();

        h.Key(Keys.kbF9).Type(path).Key(Keys.kbEnter)
            .WaitFor(() => ((InterpretStep)h.Modal()!).Preview?.Result != null)
            .Do(() => Assert.Equal(256, ((InterpretStep)h.Modal()!).Preview!.Result!.Font.Glyphs.Count))
            .Key(Keys.kbDown)
            .WaitFor(() => ((InterpretStep)h.Modal()!).Preview?.Result != null)
            .Do(() => Assert.Equal(16, ((InterpretStep)h.Modal()!).Preview!.Result!.Font.Height))
            .Key(Keys.kbEnter)
            .Key(Keys.kbAltB).Type("12")
            .WaitForPreview()
            .Key(Keys.kbAltK)
            .Do(() => Assert.Equal(1, Assert.IsType<InterpretStep>(h.Modal()).List.focused))
            .Key(Keys.kbAltK)
            .Do(() => Assert.Equal(path, Assert.IsType<SourceStep>(h.Modal()).PathInput.Data))
            .Key(Keys.kbEnter).Key(Keys.kbEnter)
            .WaitForPreview()
            .Do(() => Assert.Equal((16, 12), (((ConfigureStep)h.Modal()!).Preview!.Result!.Font.Height,
                ((ConfigureStep)h.Modal()!).Preview!.Result!.Font.Baseline)))
            .Key(Keys.kbEsc)
            .Key(Keys.kbAltX).Run();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Esc_and_Cancel_in_any_step_change_nothing(int step)
    {
        using var work = new Workspace();
        string path = work.File("rows.bin", Synthetic.Rows(8, 8, 128));
        using var h = new FontDesignerHarness();
        TvfFont? before = null;
        int changes = 0;

        void To()
        {
            h.Key(Keys.kbF9);
            if (step >= 2) h.Type(path).Key(Keys.kbEnter);
            if (step >= 3) h.Key(Keys.kbEnter).WaitForPreview();
            if (step >= 4) h.Key(Keys.kbEnter);
            h.Do(() => Assert.Contains($"{step} of 4", h.Screen()));
        }

        h.Blank().Do(() =>
        {
            before = h.Editor.Session.Current;
            h.Editor.Session.Changed += () => changes++;
        });
        To();
        h.Key(Keys.kbEsc);
        To();
        h.ClickButton("Cancel")
            .Do(() =>
            {
                Assert.Null(h.Modal());
                Assert.Same(before, h.Editor.Session.Current);
                Assert.False(h.Editor.Session.IsDirty);
                Assert.Empty(h.App.References);
                Assert.Equal(0, changes);
            })
            .Key(Keys.kbAltX).Run();
    }

    [Fact]
    public void Quit_from_inside_the_wizard_ends_the_application()
    {
        using var work = new Workspace();
        string path = work.File("rows.bin", Synthetic.Rows(8, 8, 128));
        using var h = new FontDesignerHarness();

        h.Key(Keys.kbF9).Type(path).Key(Keys.kbEnter).Key(Keys.kbAltX).Run();

        Assert.Null(h.App.Editor);
    }

    [Fact]
    public void An_unreadable_or_empty_source_explains_itself()
    {
        using var work = new Workspace();
        string empty = work.File("empty.bin", []);
        using var h = new FontDesignerHarness();

        h.Key(Keys.kbF9).Key(Keys.kbEnter)
            .Do(() => Assert.Contains("Choose a file", h.Screen()))
            .Key(Keys.kbEsc)
            .Type(work.At("none.bin")).Key(Keys.kbEnter)
            .Do(() => Assert.Contains("cannot be read", h.Screen()))
            .Key(Keys.kbEsc)
            .Type(empty).Key(Keys.kbEnter)
            .Do(() =>
            {
                var step = Assert.IsType<InterpretStep>(h.Modal());
                Assert.Contains("empty", step.Blocker);
            })
            .Key(Keys.kbEsc)
            .Key(Keys.kbAltX).Run();
    }

    [Fact]
    public void Browse_fills_the_path()
    {
        using var work = new Workspace();
        string path = work.File("rows.bin", Synthetic.Rows(8, 8, 128));
        using var h = new FontDesignerHarness();

        h.Key(Keys.kbF9).Key(Keys.kbAltW).Type(path).Key(Keys.kbEnter)
            .Do(() => Assert.Equal(path, Assert.IsType<SourceStep>(h.Modal()).PathInput.Data))
            .Key(Keys.kbEsc).Key(Keys.kbAltX).Run();
    }

    [Fact]
    public void An_import_can_become_a_reference_and_leaves_the_document()
    {
        using var work = new Workspace();
        string path = work.File("rows.bin", Synthetic.Rows(8, 8, 128));
        using var h = new FontDesignerHarness();
        TvfFont? before = null;

        h.Blank().Do(() => before = h.Editor.Session.Current)
            .Key(Keys.kbF9).Type(path).Key(Keys.kbEnter).Key(Keys.kbEnter).WaitForPreview().Key(Keys.kbEnter)
            .Key(Keys.kbDown).Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.Equal(128, Assert.Single(h.App.References).Font.Glyphs.Count);
                Assert.Same(before, h.Editor.Session.Current);
                Assert.False(h.Editor.Session.IsDirty);
            })
            .Key(Keys.kbAltX).Run();
    }

    [Fact]
    public void A_reference_needs_a_working_font_and_says_so()
    {
        using var work = new Workspace();
        string path = work.File("rows.bin", Synthetic.Rows(8, 8, 128));
        using var h = new FontDesignerHarness();

        h.Key(Keys.kbF9).Type(path).Key(Keys.kbEnter).Key(Keys.kbEnter).WaitForPreview().Key(Keys.kbEnter)
            .Key(Keys.kbDown).Key(Keys.kbEnter)
            .Do(() => Assert.Contains("working font", h.Screen()))
            .Key(Keys.kbEsc)
            .Key(Keys.kbEsc)
            .Do(() => Assert.Empty(h.App.References))
            .Key(Keys.kbAltX).Run();
    }

    [Fact]
    public void Finishing_over_unsaved_work_asks_and_Cancel_stays_in_the_last_step()
    {
        using var work = new Workspace();
        string path = work.File("rows.bin", Synthetic.Rows(8, 8, 128));
        using var h = new FontDesignerHarness();
        TvfFont? edited = null;

        h.Blank().Key(Keys.kbEnter).Key(Keys.kbIns)
            .Do(() => edited = h.Editor.Session.Current)
            .Key(Keys.kbF9).Type(path).Key(Keys.kbEnter).Key(Keys.kbEnter).FinishImport()
            .ClickButton("Cancel")
            .Do(() =>
            {
                Assert.IsType<DestinationStep>(h.Modal());
                Assert.Same(edited, h.Editor.Session.Current);
            })
            .Key(Keys.kbEsc)
            .Key(Keys.kbAltX).ClickButton("No").Run();
    }

    [Fact]
    public void Background_previews_never_touch_the_session()
    {
        using var work = new Workspace();
        string path = work.File("rows.bin", Synthetic.Rows(8, 8, 256));
        using var h = new FontDesignerHarness();
        TvfFont? before = null;
        int changes = 0;

        h.Blank()
            .Do(() =>
            {
                before = h.Editor.Session.Current;
                h.Editor.Session.Changed += () => Interlocked.Increment(ref changes);
            })
            .Key(Keys.kbF9).Type(path).Key(Keys.kbEnter)
            .WaitFor(() => ((InterpretStep)h.Modal()!).Preview != null)
            .Key(Keys.kbEnter).WaitForPreview()
            .Key(Keys.kbAltG).Type("100").WaitForPreview()
            .Key(Keys.kbEsc)
            .Do(() =>
            {
                Assert.Equal(0, changes);
                Assert.Same(before, h.Editor.Session.Current);
            })
            .Key(Keys.kbAltX).Run();
    }

    // ── Compare and merge ────────────────────────────────────────────────────

    private static (string Working, string Donor, TvfFont Target, byte[] DonorBytes) Pair(Workspace work)
    {
        TvfFont donor = FontEdits.SetMetadata(Synthetic.Font(count: 4), new TvfMetadata("Donor"));
        donor = FontEdits.MapScalar(FontEdits.MapScalar(donor, 'A', 0), 'B', 1);
        donor = FontEdits.MapScalar(FontEdits.MapScalar(donor, 'C', 2), 'D', 3);
        TvfFont target = FontEdits.SetMetadata(donor, new TvfMetadata("Working"));
        target = FontEdits.SetGlyph(target, 0, target.Glyphs[0].Inverted());
        target = FontEdits.MapScalar(FontEdits.UnmapScalar(FontEdits.UnmapScalar(target, 'C'), 'D'), 'Z', 0);
        byte[] donorBytes = TvfWriter.Write(donor);
        string working = work.File("working.tvf", TvfWriter.Write(target));
        return (working, work.File("donor.tvf", donorBytes), target, donorBytes);
    }

    [Fact]
    public void Copy_only_a_marked_missing_glyph_then_Undo_Redo_save_and_reopen()
    {
        using var work = new Workspace();
        (string working, string donor, _, byte[] donorBytes) = Pair(work);
        using var h = new FontDesignerHarness(working);
        TvfFont? before = null, merged = null;

        h.Do(() => before = h.Editor.Session.Current)
            .Key(Keys.kbF7).Type(donor).Key(Keys.kbEnter)
            .Key(Keys.kbShiftF7)
            .Key(Keys.kbDown, 2) // A, B, C
            .Type(" ")
            .Key(Keys.kbAltM)
            .Do(() =>
            {
                var review = Assert.IsType<MergeReviewDialog>(h.Modal());
                Assert.Equal('C', Assert.Single(review.Plan.Items).Entry!.Value);
                Assert.Same(before, h.Editor.Session.Current); // a preview only
            })
            .Key(Keys.kbAltA)
            .Do(() =>
            {
                merged = h.Editor.Session.Current;
                Assert.True(merged.Unicode.ContainsKey('C'));
                Assert.False(merged.Unicode.ContainsKey('D'));
            })
            .Key(Keys.kbCtrlZ)
            .Do(() => Assert.Same(before, h.Editor.Session.Current))
            .Key(Keys.kbCtrlY)
            .Do(() => Assert.Same(merged, h.Editor.Session.Current))
            .Key(Keys.kbEsc)
            .Do(() => Assert.Same(h.Editor, h.App.DeskTop!.current))
            .Key(Keys.kbF2)
            .Key(Keys.kbAltX).Run();

        Assert.Equal(TvfWriter.Write(merged!), File.ReadAllBytes(working));
        Assert.Equal(TvfWriter.Write(merged!), TvfWriter.Write(TvfReader.ReadFile(working)));
        Assert.Equal(donorBytes, File.ReadAllBytes(donor));
    }

    [Fact]
    public void Undo_inside_Compare_stops_at_the_edits_made_before_it_opened()
    {
        // TV20e-8e: Undo inside Compare used to step back past the moment Compare opened.
        using var work = new Workspace();
        (string working, string donor, _, _) = Pair(work);
        using var h = new FontDesignerHarness(working);
        TvfFont? opened = null, edited = null, merged = null;

        h.Do(() =>
            {
                opened = h.Editor.Session.Current;
                h.Editor.Session.Apply(FontEdits.SetMetadata(opened, new TvfMetadata("Edited first")));
                edited = h.Editor.Session.Current;
            })
            .Key(Keys.kbF7).Type(donor).Key(Keys.kbEnter)
            .Key(Keys.kbShiftF7)
            .Key(Keys.kbCtrlZ)
            .Do(() =>
            {
                Assert.Same(edited, h.Editor.Session.Current);
                Assert.Contains("No merge here to undo", Assert.IsType<CompareDialog>(h.Modal()).ReportText);
            })
            .Key(Keys.kbDown, 2) // A, B, C
            .Type(" ")
            .Key(Keys.kbAltM).Key(Keys.kbAltA)
            .Do(() => merged = h.Editor.Session.Current)
            .Key(Keys.kbCtrlZ)
            .Do(() => Assert.Same(edited, h.Editor.Session.Current))
            .Key(Keys.kbCtrlZ)
            .Do(() => Assert.Same(edited, h.Editor.Session.Current))
            .Key(Keys.kbCtrlY)
            .Do(() => Assert.Same(merged, h.Editor.Session.Current))
            .Key(Keys.kbCtrlY)
            .Do(() =>
            {
                Assert.Same(merged, h.Editor.Session.Current);
                Assert.Contains("Nothing to redo", Assert.IsType<CompareDialog>(h.Modal()).ReportText);
            })
            .Key(Keys.kbEsc)
            .Key(Keys.kbCtrlZ).Key(Keys.kbCtrlZ)
            .Do(() => Assert.Same(opened, h.Editor.Session.Current)) // the editor still reaches the earlier edit
            .Key(Keys.kbAltX).Run();
    }

    [Theory]
    [InlineData(40, "by ID: . blank, amber = no Unicode")]
    [InlineData(20, "amber = no Unicode")]
    [InlineData(27, ". blank, amber = no Unicode")]
    public void The_editor_legend_drops_its_prefix_before_it_is_cut(int width, string expected)
    {
        // TV20e-8e: at 80 columns the legend has 20 cells and used to lose "no Unicode".
        Assert.Equal(expected, FontWindow.Legend("by ID: ", ". blank, amber = no Unicode", width));
        Assert.True(FontWindow.Legend("codes of standard: ", "- empty, ~ inverse", 20).Length <= 20);
    }

    [Fact]
    public void A_conflict_blocks_Apply_until_resolved_and_an_overwrite_asks()
    {
        using var work = new Workspace();
        (string working, string donor, TvfFont target, _) = Pair(work);
        TvfGlyph wanted = TvfReader.ReadFile(donor).Glyphs[0];
        using var h = new FontDesignerHarness(working);

        h.Key(Keys.kbF7).Type(donor).Key(Keys.kbEnter).Key(Keys.kbShiftF7)
            .Key(Keys.kbAltR) // A differs, and Z shows the same glyph
            .Do(() => Assert.Equal(1, Assert.IsType<MergeReviewDialog>(h.Modal()).Plan.Unresolved))
            .Key(Keys.kbAltA)
            .Do(() => Assert.Contains("need a decision", h.Screen()))
            .Key(Keys.kbEsc)
            .Key(Keys.kbAltR).Key(Keys.kbDown).Key(Keys.kbEnter) // replace for all
            .Key(Keys.kbAltA)
            .Do(() => Assert.Contains("Overwrite", h.Screen()))
            .ClickButton("Cancel")
            .Do(() =>
            {
                Assert.IsType<MergeReviewDialog>(h.Modal());
                Assert.Equal(target.Glyphs[0], h.Editor.Session.Current.Glyphs[0]);
            })
            .Key(Keys.kbAltA).ClickButton("OK")
            .Do(() => Assert.Equal(wanted, h.Editor.Session.Current.Glyphs[0]))
            .Key(Keys.kbEsc)
            .Key(Keys.kbCtrlZ)
            .Do(() => Assert.False(h.Editor.Session.IsDirty))
            .Key(Keys.kbAltX).Run();
    }

    [Fact]
    public void Canceling_a_review_changes_nothing()
    {
        using var work = new Workspace();
        (string working, string donor, _, _) = Pair(work);
        using var h = new FontDesignerHarness(working);

        h.Key(Keys.kbF7).Type(donor).Key(Keys.kbEnter).Key(Keys.kbShiftF7)
            .Key(Keys.kbAltM).Key(Keys.kbEsc)
            .Do(() =>
            {
                Assert.Contains("Nothing changed", Assert.IsType<CompareDialog>(h.Modal()).ReportText);
                Assert.False(h.Editor.Session.IsDirty);
            })
            .Key(Keys.kbEsc).Key(Keys.kbAltX).Run();
    }

    [Fact]
    public void The_modes_switch_by_keyboard_and_warn()
    {
        using var work = new Workspace();
        (string working, string donor, _, _) = Pair(work);
        using var h = new FontDesignerHarness(working);

        h.Key(Keys.kbF7).Type(donor).Key(Keys.kbEnter).Key(Keys.kbShiftF7)
            .Key(Keys.kbAltB).Key(Keys.kbRight)
            .Do(() => Assert.Equal(CompareMode.LegacyCode, Assert.IsType<CompareDialog>(h.Modal()).Comparison.Scope.Mode))
            .Key(Keys.kbRight)
            .Do(() =>
            {
                var compare = Assert.IsType<CompareDialog>(h.Modal());
                Assert.Equal(CompareMode.GlyphId, compare.Comparison.Scope.Mode);
                Assert.Contains("do not imply equal characters", h.Screen());
            })
            .Key(Keys.kbEsc).Key(Keys.kbAltX).Run();
    }

    [Fact]
    public void Several_references_cycle_and_Compare_takes_the_one_in_front()
    {
        using var work = new Workspace();
        string first = work.File("first.tvf", TvfWriter.Write(Synthetic.Font(count: 2)));
        string second = work.File("second.tvf", TvfWriter.Write(Synthetic.Font(count: 3)));
        using var h = new FontDesignerHarness();

        h.Blank()
            .Key(Keys.kbF7).Type(first).Key(Keys.kbEnter)
            .Key(Keys.kbF7).Type(second).Key(Keys.kbEnter)
            .Do(() => Assert.Equal(2, h.App.References.Count))
            .Key(Keys.kbF6)
            .Do(() => Assert.Same(h.Editor, h.App.DeskTop!.current))
            .Key(Keys.kbF6)
            .Do(() => Assert.Same(h.App.References[0], h.App.DeskTop!.current))
            .Key(Keys.kbShiftF7)
            .Do(() => Assert.Equal(2, Assert.IsType<CompareDialog>(h.Modal()).Comparison.Source.Glyphs.Count))
            .Key(Keys.kbEsc)
            .Key(Keys.kbF6)
            .Do(() => Assert.Same(h.App.References[1], h.App.DeskTop!.current))
            .Key(Keys.kbAltX).Run();
    }
}
