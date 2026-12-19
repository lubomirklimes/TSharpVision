using System.Reflection;
using System.Text.RegularExpressions;
using TSharpVision.Constants;
using TSharpVision.FontDesigner.Dialogs;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.HelpSystem;
using TSharpVision.FontDesigner.Import;
using TSharpVision.FontDesigner.Wizard;
using TSharpVision.Tvf;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.FontDesigner.Tests;

/// <summary>TV20e-8d-4a: the real application, through keys, mouse, dialogs and its event loops, on the null driver.</summary>
public sealed class FontDesignerAppTests
{
    [Fact]
    public void Import_map_edit_undo_redo_save_and_reopen()
    {
        using var work = new Workspace();
        byte[] source = Synthetic.Rows(8, 8, 128);
        string input = work.File("set.fnt", source), saved = work.At("set.tvf");
        using var h = new FontDesignerHarness();
        TvfFont? imported = null;

        h.Command(Cmd.Import).Type(input).Key(Keys.kbEnter)
            .Do(() => Assert.IsType<InterpretStep>(h.Modal()), "the interpretations are offered")
            .Key(Keys.kbEnter)
            .FinishImport()
            .Do(() =>
            {
                imported = h.Editor.Session.Current;
                Assert.Equal(128, imported.Glyphs.Count);
                Assert.Equal(source, imported.Glyphs.Values.SelectMany(g => g.Rows.ToArray()));
                Assert.Empty(imported.Unicode);
                Assert.True(h.Editor.Session.IsDirty);
            })
            .Key(Keys.kbRight, 5)
            .Key(Keys.kbCtrlU).Type("U+010D").Key(Keys.kbEnter)
            .Do(() => Assert.Equal(5, h.Editor.Session.Current.Unicode['č']))
            .Key(Keys.kbEnter)   // from the grid to the pixels
            .Key(Keys.kbRight, 2).Key(Keys.kbDown, 3).Type(" ")
            .Do(() => Assert.NotEqual(imported!.Glyphs[5][2, 3], h.Editor.Session.Current.Glyphs[5][2, 3]))
            .Key(Keys.kbCtrlZ)
            .Do(() => Assert.Equal(imported!.Glyphs[5], h.Editor.Session.Current.Glyphs[5]))
            .Key(Keys.kbCtrlY)
            .Do(() => Assert.NotEqual(imported!.Glyphs[5], h.Editor.Session.Current.Glyphs[5]))
            .Key(Keys.kbF2).Type(saved).Key(Keys.kbEnter)
            .Do(() => Assert.False(h.Editor.Session.IsDirty))
            .Key(Keys.kbAltX).Run();

        TvfFont read = TvfReader.ReadFile(saved);
        Assert.Equal(5, read.Unicode['č']);
        Assert.NotEqual(imported!.Glyphs[5], read.Glyphs[5]);
        for (int id = 0; id < 128; id++)
            if (id != 5) Assert.Equal(imported.Glyphs[id], read.Glyphs[id]);
        Assert.Equal(source, File.ReadAllBytes(input));
    }

    [Fact]
    public void An_8x16_set_is_imported_with_its_profile_from_the_list()
    {
        using var work = new Workspace();
        byte[] source = Synthetic.Rows(8, 16, 256);
        string input = work.File("rows.bin", source);
        using var h = new FontDesignerHarness(columns: 100, rows: 30);

        h.Command(Cmd.Import).Type(input).Key(Keys.kbAltM).Key(Keys.kbEnter) // Alt+M: compatibility profiles
            .Do(() =>
            {
                var step = Assert.IsType<InterpretStep>(h.Modal());
                int at = Enumerable.Range(0, step.List.range).Single(i => step.List.GetText(i, 99).Contains("8x16") && step.List.GetText(i, 99).Contains("TOS"));
                step.List.Show(step.List.range, at);
            })
            .Key(Keys.kbEnter).FinishImport()
            .Do(() =>
            {
                TvfFont font = h.Editor.Session.Current;
                Assert.Equal((8, 16, 256), (font.Width, font.Height, font.Glyphs.Count));
                Assert.Equal(source, font.Glyphs.Values.SelectMany(g => g.Rows.ToArray()));
                Assert.Equal("atari-st", h.Editor.CurrentMap);
            })
            .Key(Keys.kbAltX).ClickButton("No").Run();
    }

    [Fact]
    public void The_grid_shows_256_codes_with_inverse_and_empty_slots()
    {
        using var work = new Workspace();
        TvfFont font = BitmapImport.Import(ImportProfile.Find("atari8")!, Synthetic.Rows(8, 8, 128),
            ImportProfile.Find("atari8")!.Shape, "set.fnt");
        font = FontEdits.UnmapCode(font, "atari-screen", 3);
        string path = work.File("set.tvf", TvfWriter.Write(font));
        using var h = new FontDesignerHarness(path);

        h.Key(Keys.kbF4)
            .Do(() =>
            {
                Assert.Equal(256, h.Editor.Grid.Count);
                h.Editor.Grid.Select(0x85);
                Assert.Equal(5, h.Editor.GlyphId);
                Assert.True(h.Editor.Grid.IsInverse);
                h.Editor.Grid.Select(3);
                Assert.Null(h.Editor.GlyphId);
                h.Editor.Grid.Select(0);
            })
            .Do(() => Assert.Contains("03-", h.Screen()))
            .Key(Keys.kbF4)
            .Do(() => Assert.Equal(128, h.Editor.Grid.Count))
            .Key(Keys.kbAltX).Run();
    }

    [Fact]
    public void More_than_256_glyphs_can_be_reached()
    {
        using var work = new Workspace();
        string path = work.File("many.tvf", TvfWriter.Write(Synthetic.Font(6, 6, 700)));
        using var h = new FontDesignerHarness(path);

        h.Key(Keys.kbEnd)
            .Do(() =>
            {
                Assert.Equal(699, h.Editor.GlyphId);
                Assert.NotNull(h.Editor.Grid.CellOf(699));
            })
            .Key(Keys.kbHome).Key(Keys.kbDown).Key(Keys.kbPgDn)
            .Do(() => Assert.InRange(h.Editor.GlyphId!.Value, 17, 698))
            .Key(Keys.kbAltX).Run();
    }

    [Fact]
    public void The_mouse_selects_paints_and_erases_with_one_step_for_each_drag()
    {
        using var h = new FontDesignerHarness();
        TvfFont? blank = null, painted = null;

        h.Blank().Do(() => blank = h.Editor.Session.Current)
            .Click(() => h.Editor.Grid.MakeGlobal(h.Editor.Grid.CellOf(18)!.Value))
            .Do(() => Assert.Equal(18, h.Editor.GlyphId))
            .Drag(() => [.. Enumerable.Range(1, 4).Select(x => h.Editor.Pixels.MakeGlobal(h.Editor.Pixels.CellOf(x, 2)!.Value))])
            .Do(() =>
            {
                painted = h.Editor.Session.Current;
                Assert.Equal("........ ........ .####... ........",
                    string.Join(' ', Synthetic.Art(painted.Glyphs[18])[..4]));
            })
            .Drag(() => [.. Enumerable.Range(1, 2).Select(x => h.Editor.Pixels.MakeGlobal(h.Editor.Pixels.CellOf(x, 2)!.Value))],
                (byte)Events.mbRightButton)
            .Do(() => Assert.Equal("...##...", Synthetic.Art(h.Editor.Session.Current.Glyphs[18])[2]))
            .Key(Keys.kbCtrlZ)
            .Do(() => Assert.Same(painted, h.Editor.Session.Current))
            .Key(Keys.kbCtrlZ)
            .Do(() => Assert.Same(blank, h.Editor.Session.Current))
            .Key(Keys.kbAltX).Run();
    }

    [Fact]
    public void Copy_paste_duplicate_clear_invert_add_and_delete()
    {
        using var work = new Workspace();
        TvfFont font = Synthetic.Font(count: 4);
        string path = work.File("f.tvf", TvfWriter.Write(font));
        using var h = new FontDesignerHarness(path);

        h.Key(Keys.kbCtrlC).Key(Keys.kbRight).Key(Keys.kbCtrlV)
            .Do(() => Assert.Equal(font.Glyphs[0], h.Editor.Session.Current.Glyphs[1]))
            .Key(Keys.kbCtrlD)
            .Do(() => Assert.Equal((4, font.Glyphs[0]), (h.Editor.GlyphId!.Value, h.Editor.Session.Current.Glyphs[4])))
            .Command(Cmd.InvertGlyph)
            .Do(() => Assert.Equal(font.Glyphs[0].Inverted(), h.Editor.Session.Current.Glyphs[4]))
            .Command(Cmd.ClearGlyph)
            .Do(() => Assert.True(h.Editor.Session.Current.Glyphs[4].IsBlank))
            .Command(Cmd.AddGlyph)
            .Do(() => Assert.Equal(5, h.Editor.GlyphId))
            .Command(Cmd.DeleteGlyph) // without mappings there is no question
            .Do(() => Assert.DoesNotContain(5, h.Editor.Session.Current.Glyphs.Keys))
            .Key(Keys.kbCtrlZ, 6)
            .Do(() => Assert.False(h.Editor.Session.IsDirty))
            .Key(Keys.kbAltX).Run();
    }

    [Fact]
    public void A_legacy_code_and_a_character_are_added_and_removed_separately()
    {
        using var h = new FontDesignerHarness();

        h.Blank().Command(Cmd.NewMap).Type("atari-screen").Key(Keys.kbEnter)
            .Do(() => Assert.Equal("atari-screen", h.Editor.CurrentMap))
            .Key(Keys.kbRight, 2)
            .Key(Keys.kbCtrlL).Type("21").Key(Keys.kbEnter)
            .Key(Keys.kbCtrlU).Type("A").Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.Equal(2, h.Editor.Session.Current.Maps["atari-screen"].Entries[0x21]);
                Assert.Equal(2, h.Editor.Session.Current.Unicode['A']);
                Assert.Equal(["U+0041 A", "atari-screen 21"], h.Editor.Rows.Select(r => r.ToString()));
            })
            .Command(Cmd.RemoveMapping)
            .Do(() =>
            {
                Assert.Empty(h.Editor.Session.Current.Unicode);
                Assert.Single(h.Editor.Session.Current.Maps["atari-screen"].Entries);
            })
            .Key(Keys.kbAltX).ClickButton("No").Run();
    }

    [Fact]
    public void A_reference_font_gives_glyphs_and_is_not_changed()
    {
        using var work = new Workspace();
        TvfFont donor = FontEdits.MapScalar(FontEdits.SetMetadata(Synthetic.Font(), new TvfMetadata("Donor")), 'č', 2);
        byte[] donorBytes = TvfWriter.Write(donor);
        string path = work.File("donor.tvf", donorBytes);
        using var h = new FontDesignerHarness();

        h.Blank().Key(Keys.kbF7).Type(path).Key(Keys.kbEnter)
            .Do(() => Assert.NotNull(h.App.ReferenceFont))
            .Key(Keys.kbRight, 2)
            .ClickButton("Copy + Unicode")
            .Do(() =>
            {
                TvfFont font = h.Editor.Session.Current;
                Assert.Equal(128, font.Unicode['č']);
                Assert.Equal(donor.Glyphs[2], font.Glyphs[128]);
                Assert.Contains("Donor", font.Metadata.Source);
            })
            .Key(Keys.kbF6)
            .Do(() => Assert.Same(h.Editor, h.App.DeskTop!.current))
            .Key(Keys.kbAltX).ClickButton("No").Run();

        Assert.Equal(donorBytes, File.ReadAllBytes(path));
    }

    [Fact]
    public void Czech_candidates_are_shown_rejected_accepted_edited_and_undone()
    {
        using var work = new Workspace();
        TvfFont sample = TvfReader.ReadFile(Synthetic.Sample);
        TvfFont bare = sample;
        foreach (char letter in CzechDiacritics.Letters) bare = FontEdits.Delete(bare, sample.Unicode[letter]);
        string path = work.File("ascii.tvf", TvfWriter.Write(bare));
        using var h = new FontDesignerHarness(path);
        TvfFont? generated = null;

        h.Key(Keys.kbF8)
            .Do(() =>
            {
                var dialog = Assert.IsType<CandidatesDialog>(h.Modal());
                Assert.Equal(30, dialog.List.range);
                Assert.Equal(bare.Glyphs, h.Editor.Session.Current.Glyphs); // not before OK
            })
            .ClickButton("All")
            .Do(() => ((CandidatesDialog)h.Modal()!).List.Select())
            .Type(" ")   // rejects the first, Á
            .Key(Keys.kbEnter)
            .Do(() =>
            {
                generated = h.Editor.Session.Current;
                Assert.DoesNotContain('Á', generated.Unicode.Keys.Select(c => (char)c));
                Assert.Equal(29, generated.Glyphs.Count - bare.Glyphs.Count);
                Assert.All(bare.Glyphs, g => Assert.Equal(g.Value, generated.Glyphs[g.Key]));
            })
            .Key(Keys.kbEnter).Key(Keys.kbIns)
            .Do(() => Assert.NotEqual(generated!.Glyphs, h.Editor.Session.Current.Glyphs))
            .Key(Keys.kbCtrlZ, 2)
            .Do(() => Assert.False(h.Editor.Session.IsDirty))
            .Key(Keys.kbAltX).Run();
    }

    [Fact]
    public void A_corrupt_file_is_reported_and_the_current_font_stays()
    {
        using var work = new Workspace();
        string bad = work.File("bad.tvf", Synthetic.Noise(333));
        using var h = new FontDesignerHarness();
        TvfFont? before = null;

        h.Blank().Do(() => before = h.Editor.Session.Current)
            .Key(Keys.kbF3).Type(bad).Key(Keys.kbEnter)
            .Do(() => Assert.Contains("signature", h.Screen()))
            .Key(Keys.kbEnter)
            .Do(() => Assert.Same(before, h.Editor.Session.Current))
            .Key(Keys.kbAltX).Run();
    }

    [Fact]
    public void Unsaved_work_is_asked_about_and_Cancel_keeps_it()
    {
        using var h = new FontDesignerHarness();

        h.Blank().Key(Keys.kbEnter).Key(Keys.kbIns)
            .Key(Keys.kbAltX)
            .Do(() => Assert.Contains("Save the changes", h.Screen()))
            .ClickButton("Cancel")
            .Do(() => Assert.True(h.Editor.Session.IsDirty))
            .Key(Keys.kbAltX).ClickButton("No").Run();
    }

    [Fact]
    public void F1_opens_the_topic_of_what_has_the_focus()
    {
        using var h = new FontDesignerHarness();

        h.Blank().Key(Keys.kbF1)
            .Do(() => Assert.StartsWith("Glyph grid", TopicText(h)))
            .Key(Keys.kbEsc)
            .Key(Keys.kbEnter).Key(Keys.kbF1)
            .Do(() => Assert.StartsWith("Pixels", TopicText(h)))
            .Key(Keys.kbEsc)
            .Key(Keys.kbAltX).Run();
    }

    private static string TopicText(FontDesignerHarness h)
    {
        string text = "";
        for (TParagraph? p = h.App.Manual.Window!.Viewer!.topic.paragraphs; p != null; p = p.next) text += p.Text;
        return text.TrimStart();
    }

    [Theory]
    [InlineData(80, 25)]
    [InlineData(100, 30)]
    [InlineData(120, 37)]
    [InlineData(160, 48)]
    public void The_workspace_fits_the_screen(int columns, int rows)
    {
        using var h = new FontDesignerHarness(Synthetic.Sample, (ushort)columns, (ushort)rows);

        h.Do(() =>
            {
                var window = h.Editor;
                foreach (TView view in new TView[] { window.Grid, window.Pixels, window.Mappings, window.Text, window.Codes, window.TextPreview, window.CodesPreview })
                {
                    Assert.True(view.size.x > 0 && view.size.y > 0, $"{view.GetType().Name} has no room");
                    Assert.True(view.origin.x + view.size.x < window.size.x && view.origin.y + view.size.y < window.size.y,
                        $"{view.GetType().Name} leaves the window");
                }
            })
            .Key(Keys.kbAltX).Run();
    }

    [Fact]
    public void A_wider_cell_gets_a_wider_pixel_pane()
    {
        using var h = new FontDesignerHarness();

        h.Blank().Do(() =>
            {
                Assert.Equal(16, h.Editor.Pixels.size.x);
                h.Editor.Session.Apply(FontEdits.Resize(h.Editor.Session.Current, 11, 8, 7));
                Assert.Equal(22, h.Editor.Pixels.size.x);
            })
            .Key(Keys.kbAltX).ClickButton("No").Run();
    }

    [Fact]
    public void Commands_are_distinct()
    {
        ushort[] commands = [.. typeof(Cmd).GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (ushort)f.GetRawConstantValue()!)];
        Assert.Equal(commands.Length, commands.Distinct().Count());
    }

    [Fact]
    public void Every_help_topic_is_in_the_source_and_in_the_compiled_manual()
    {
        string source = File.ReadAllText(Synthetic.RepositoryFile("tools/TSharpVision.FontDesigner/Help/font-designer.txt"));
        Dictionary<string, int> topics = Regex.Matches(source, @"^\.topic (\w+)=(\d+)", RegexOptions.Multiline)
            .ToDictionary(m => m.Groups[1].Value, m => int.Parse(m.Groups[2].Value));
        FieldInfo[] fields = [.. typeof(HelpTopics).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.Name != nameof(HelpTopics.HelpWindow))];
        Assert.Equal(topics.Keys.Order(), fields.Select(f => f.Name).Order());

        using var manual = new THelpCollection();
        THelpFile.RegisterStreamableTypes();
        manual.Open(Path.Combine(AppContext.BaseDirectory, "Help", FontDesignerHelp.FileName), "Font Designer");
        foreach (FieldInfo field in fields)
        {
            var context = (ushort)field.GetRawConstantValue()!;
            Assert.Equal(topics[field.Name], context);
            Assert.NotNull(manual.FindContext(context));
        }
        Assert.DoesNotContain("colour", source, StringComparison.OrdinalIgnoreCase);
    }
}
