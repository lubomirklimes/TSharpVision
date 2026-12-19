using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.Mapping;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests;

/// <summary>TV20e-8d-4d: profiles against fonts. Nothing but the Unicode map may ever differ.</summary>
public sealed class MappingProposalTests
{
    private static MappingItem Row(MappingProposal proposal, int scalar) => proposal.Items.Single(item => item.Scalar == scalar);

    private static MappingProposal ByIds(TvfFont font, string entries) =>
        new(font, MappingTest.Read(MappingTest.Json(entries)), MappingAddress.GlyphIds);

    [Fact]
    public void A_raw_screen_layout_gets_its_letters_in_one_action_and_not_by_identity()
    {
        TvfFont font = MappingTest.ScreenImport(), sample = MappingTest.Sample;

        MappingProposal proposal = MappingTest.Propose(font, MappingTest.BuiltIn("atari8-standard"));
        TvfFont mapped = proposal.Result();

        Assert.Equal("raw", proposal.Address.Map);
        Assert.Equal((0x21, 0x10, 0x61, 0x00), (mapped.Unicode['A'], mapped.Unicode['0'], mapped.Unicode['a'], mapped.Unicode[' ']));
        Assert.NotEqual((int)'A', mapped.Unicode['A']);
        for (int code = 0x20; code <= 0x7A; code++)
        {
            if (code == 0x60) continue;
            Assert.Equal(ScreenLayoutFont.Position(code), mapped.Unicode[code]);
            Assert.Equal(ScreenLayoutFont.Expected(sample, code), mapped.GlyphForScalar(code));
        }
        Assert.Equal(120, mapped.Unicode.Count);
        Assert.Equal((120, 0, 0, 0), (proposal.Additions, proposal.Repoints, proposal.Count(MappingState.Conflict),
            proposal.Count(MappingState.Suspect)));
        Assert.Equal((8 + 6, 0, 128), (proposal.Count(MappingState.Optional), proposal.Count(MappingState.NotDescribed),
            proposal.Count(MappingState.Excluded)));
        Assert.Empty(MappingProposal.Mismatches(font, proposal.Profile, proposal.Address));
    }

    [Fact]
    public void The_result_shares_bitmaps_IDs_maps_and_metadata_with_the_font()
    {
        TvfFont font = MappingTest.ScreenImport();

        TvfFont mapped = MappingTest.Propose(font, MappingTest.BuiltIn("atari8-international")).Result();

        Assert.Same(font.Glyphs, mapped.Glyphs);
        Assert.Same(font.Maps, mapped.Maps);
        Assert.Same(font.Metadata, mapped.Metadata);
        Assert.Empty(font.Unicode);
    }

    [Fact]
    public void Controls_and_inverse_codes_get_nothing_by_themselves()
    {
        MappingProposal proposal = MappingTest.Propose(MappingTest.ScreenImport(), MappingTest.BuiltIn("atari8-standard"));

        TvfFont mapped = proposal.Result();

        Assert.DoesNotContain(mapped.Unicode.Keys, scalar => System.Text.Rune.IsControl(new System.Text.Rune(scalar)));
        foreach (int code in new[] { 0x1B, 0x1C, 0x1D, 0x1E, 0x1F, 0x7D, 0x7E, 0x7F })
            Assert.DoesNotContain(ScreenLayoutFont.Position(code), mapped.Unicode.Values);
        MappingItem inverse = proposal.Items.Single(item => item.State == MappingState.Excluded);
        Assert.False(inverse.CanSelect);
        Assert.False(proposal.Toggle(inverse));
        MappingItem arrow = Row(proposal, 0x2191);
        Assert.Equal((MappingState.Optional, false), (arrow.State, arrow.Selected));
        Assert.Contains("Cursor up", arrow.Detail);
        Assert.True(proposal.Toggle(arrow));
        Assert.Equal(0x5C, proposal.Result().Unicode[0x2191]);
    }

    [Fact]
    public void Standard_and_international_give_one_glyph_different_characters()
    {
        TvfFont font = MappingTest.ScreenImport();

        TvfFont standard = MappingTest.Propose(font, MappingTest.BuiltIn("atari8-standard")).Result();
        MappingProposal proposal = MappingTest.Propose(font, MappingTest.BuiltIn("atari8-international"));
        TvfFont international = proposal.Result();

        Assert.Equal((0x40, 0x40), (standard.Unicode[0x2665], international.Unicode[0xE1]));
        Assert.False(international.Unicode.ContainsKey(0x2665));
        Assert.Equal(118, international.Unicode.Count);
        Assert.Equal([0x04, 0x60], proposal.Items.Where(i => i.State == MappingState.Unresolved).Select(i => i.Slot!.Code));
        Assert.All([0xC7, 0xE7, 0xA1], scalar => Assert.False(international.Unicode.ContainsKey(scalar)));
        Assert.DoesNotContain(0x44, international.Unicode.Values);
        Assert.DoesNotContain(0x60, international.Unicode.Values);
    }

    [Fact]
    public void Glyph_IDs_and_map_codes_are_different_sources()
    {
        TvfFont font = FontEdits.AddMap(Synthetic.Font(count: 4), "shuffled");
        font = FontEdits.MapCode(FontEdits.MapCode(font, "shuffled", 1, 3), "shuffled", 2, 0);
        MappingProfile profile = MappingTest.Read(MappingTest.Json("""{ "codes": "1-2", "unicode": "U+0041" }"""));

        TvfFont byId = new MappingProposal(font, profile, MappingAddress.GlyphIds).Result();
        TvfFont byCode = new MappingProposal(font, profile, new MappingAddress("shuffled")).Result();

        Assert.Equal((1, 2), (byId.Unicode['A'], byId.Unicode['B']));
        Assert.Equal((3, 0), (byCode.Unicode['A'], byCode.Unicode['B']));
        Assert.Contains("glyph IDs", Assert.Single(MappingProposal.Mismatches(font, profile, new MappingAddress("shuffled"))));
    }

    [Fact]
    public void The_declared_map_is_chosen_by_name_and_not_by_order()
    {
        TvfFont font = FontEdits.AddMap(MappingTest.ScreenImport(), "a-first");
        MappingProfile profile = MappingTest.BuiltIn("atari8-standard");

        Assert.Equal("raw", MappingAddress.For(font, profile).Map);
        Assert.Equal("a-first", MappingAddress.For(FontEdits.RemoveMap(font, "raw"), profile).Map);
        Assert.NotEmpty(MappingProposal.Mismatches(font, profile, new MappingAddress("a-first")));
        Assert.Throws<FontEditException>(() => new MappingProposal(font, profile, new MappingAddress("none")));
    }

    [Fact]
    public void The_compatibility_map_works_and_its_derived_slots_never_get_a_character()
    {
        var import = Import.ImportProfile.Find("atari8")!;
        TvfFont font = Import.BitmapImport.Import(import, ScreenLayoutFont.Bytes(MappingTest.Sample), import.Shape, "screen.fnt");

        MappingProposal standard = MappingTest.Propose(font, MappingTest.BuiltIn("atari8-standard"));
        MappingProfile high = MappingTest.Read(MappingTest.Json("""{ "codes": "A1", "unicode": "U+0041" }""",
            source: """{ "space": "legacyCode", "maps": ["atari-screen"] }"""));
        MappingItem derived = Assert.Single(MappingTest.Propose(font, high).Items, item => item.Scalar == 'A');

        Assert.Equal(("atari-screen", 120), (standard.Address.Map, standard.Additions));
        Assert.Equal(MappingState.Missing, derived.State);
        Assert.Contains("inverse video", derived.Detail);
        Assert.False(derived.CanSelect);
    }

    [Fact]
    public void An_existing_key_is_kept_until_that_row_is_chosen()
    {
        TvfFont font = FontEdits.MapScalar(MappingTest.ScreenImport(), 'A', 5);
        MappingProposal proposal = MappingTest.Propose(font, MappingTest.BuiltIn("atari8-standard"));

        MappingItem conflict = Row(proposal, 'A');
        Assert.Equal((MappingState.Conflict, false, 5, 0x21), (conflict.State, conflict.Selected, conflict.CurrentId!.Value, conflict.GlyphId!.Value));
        Assert.Same(proposal.Items[0], conflict); // what needs a decision is first
        Assert.Equal(5, proposal.Result().Unicode['A']);

        proposal.Toggle(conflict);
        Assert.Equal((1, 0x21), (proposal.Repoints, proposal.Result().Unicode['A']));
        proposal.Toggle(conflict);
        Assert.Equal((0, 5), (proposal.Repoints, proposal.Result().Unicode['A']));
    }

    [Fact]
    public void What_is_already_so_is_unchanged_and_other_aliases_stay()
    {
        TvfFont font = FontEdits.MapScalar(FontEdits.MapScalar(MappingTest.ScreenImport(), 'A', 0x21), 0x391, 0x21);
        MappingProposal proposal = MappingTest.Propose(font, MappingTest.BuiltIn("atari8-standard"));

        TvfFont mapped = proposal.Result();

        Assert.Equal((MappingState.Unchanged, false), (Row(proposal, 'A').State, Row(proposal, 'A').CanSelect));
        Assert.Equal((0x21, 0x21), (mapped.Unicode['A'], mapped.Unicode[0x391]));
        Assert.Equal(119, proposal.Additions);
    }

    [Fact]
    public void Applying_again_changes_nothing()
    {
        MappingProfile profile = MappingTest.BuiltIn("atari8-standard");
        TvfFont once = MappingTest.Propose(MappingTest.ScreenImport(), profile).Result();

        MappingProposal again = MappingTest.Propose(once, profile);

        Assert.Same(once, again.Result());
        Assert.Equal(120, again.Count(MappingState.Unchanged));
    }

    [Fact]
    public void Two_glyphs_that_claim_one_key_wait_for_a_choice()
    {
        MappingProposal proposal = ByIds(Synthetic.Font(count: 4),
            """{ "codes": "1", "unicode": "U+0041" }, { "codes": "2", "unicode": "U+0041" }""");
        MappingItem first = proposal.Items.Single(i => i.GlyphId == 1 && i.Scalar == 'A');
        MappingItem second = proposal.Items.Single(i => i.GlyphId == 2 && i.Scalar == 'A');

        Assert.Equal((MappingState.Collision, MappingState.Collision), (first.State, second.State));
        Assert.Empty(proposal.Result().Unicode);

        proposal.Toggle(first);
        proposal.Toggle(second);
        Assert.Equal((false, true, 2), (first.Selected, second.Selected, proposal.Result().Unicode['A']));
    }

    [Fact]
    public void Two_codes_of_one_glyph_are_no_collision()
    {
        TvfFont font = FontEdits.AddMap(Synthetic.Font(count: 2), "raw");
        font = FontEdits.MapCode(FontEdits.MapCode(font, "raw", 1, 0), "raw", 2, 0);
        MappingProfile profile = MappingTest.Read(MappingTest.Json(
            """{ "codes": "1", "unicode": "U+0041" }, { "codes": "2", "unicode": "U+0041" }""",
            source: """{ "space": "legacyCode", "maps": ["raw"] }"""));

        MappingProposal proposal = MappingTest.Propose(font, profile);

        Assert.Equal((1, 0), (proposal.Additions, proposal.Count(MappingState.Collision)));
    }

    [Fact]
    public void An_incomplete_profile_reads_differently_from_an_incomplete_font()
    {
        MappingProposal proposal = ByIds(Synthetic.Font(count: 3), """
            { "codes": "0", "unicode": "U+0041" },
            { "codes": "1", "status": "unresolved", "reason": "Nobody knows." },
            { "codes": "9", "unicode": "U+005A" }
            """);

        MappingState[] states = [.. proposal.Items.Select(item => item.State)];
        Assert.Equal([MappingState.Unresolved, MappingState.Missing, MappingState.NotDescribed, MappingState.Add], states);
        Assert.Equal("Nobody knows.", proposal.Items[0].Detail);
        Assert.Contains("no glyph 9", proposal.Items[1].Detail);
        Assert.Equal(2, proposal.Items[2].Position);
    }

    [Fact]
    public void A_missing_map_entry_is_named()
    {
        TvfFont font = FontEdits.UnmapCode(MappingTest.ScreenImport(), "raw", 0x21);

        MappingItem row = Row(MappingTest.Propose(font, MappingTest.BuiltIn("atari8-standard")), 'A');

        Assert.Equal(MappingState.Missing, row.State);
        Assert.Contains("no entry for code 21", row.Detail);
    }

    [Fact]
    public void A_blank_glyph_hides_no_fallback_unless_chosen()
    {
        TvfFont font = FontEdits.Clear(MappingTest.ScreenImport(), 0x21);
        MappingProposal proposal = MappingTest.Propose(font, MappingTest.BuiltIn("atari8-standard"));

        MappingItem blank = Row(proposal, 'A');
        Assert.Equal((MappingState.Suspect, false), (blank.State, blank.Selected));
        Assert.False(proposal.Result().Unicode.ContainsKey('A'));
        Assert.Equal(MappingState.Add, Row(proposal, ' ').State); // a space is expected blank

        proposal.Toggle(blank);
        Assert.True(proposal.Result().Unicode.ContainsKey('A'));
    }

    [Fact]
    public void Ink_at_the_space_warns_of_a_wrong_profile()
    {
        TvfFont font = FontEdits.Invert(MappingTest.ScreenImport(), 0);

        MappingItem space = Row(MappingTest.Propose(font, MappingTest.BuiltIn("atari8-standard")), ' ');

        Assert.Equal((MappingState.Suspect, false), (space.State, space.Selected));
        Assert.Contains("wrong profile", space.Detail);
    }

    [Theory]
    [InlineData(8, 16, 128, "8x16")]
    [InlineData(8, 8, 256, "256 glyphs")]
    [InlineData(6, 8, 128, "6x8")]
    public void A_wrong_size_is_a_warning_and_no_refusal(int width, int height, int count, string named)
    {
        TvfFont font = Import.BitmapImport.ImportRaw(Synthetic.Rows(width, height, count),
            new Import.ImportShape(width, height, count, height - 1), Import.ImportLayout.Rows, 0,
            Import.BitOrder.MostSignificantFirst, "other.bin").Font;
        MappingProfile profile = MappingTest.BuiltIn("atari8-standard");

        IReadOnlyList<string> found = MappingProposal.Mismatches(font, profile, new MappingAddress("raw"));

        Assert.Contains(found, text => text.Contains(named));
        Assert.True(MappingTest.Propose(font, profile).Result().Unicode.ContainsKey('A')); // what an override gives
    }

    [Fact]
    public void A_font_without_a_map_is_a_mismatch_for_a_legacy_profile()
    {
        TvfFont font = FontEdits.RemoveMap(MappingTest.ScreenImport(), "raw");
        MappingProfile profile = MappingTest.BuiltIn("atari8-standard");

        MappingAddress address = MappingAddress.For(font, profile);

        Assert.Null(address.Map);
        Assert.Contains("not glyph IDs", Assert.Single(MappingProposal.Mismatches(font, profile, address)));
    }

    [Fact]
    public void A_second_profile_over_the_first_says_that_it_only_adds_names()
    {
        TvfFont standard = MappingTest.Propose(MappingTest.ScreenImport(), MappingTest.BuiltIn("atari8-standard")).Result();

        MappingProposal second = MappingTest.Propose(standard, MappingTest.BuiltIn("atari8-international"));

        Assert.Equal((27, 27), (second.Additions, second.NewAliases));
        Assert.Contains("already U+2665", Row(second, 0xE1).Detail);
    }

    [Fact]
    public void The_largest_profile_and_font_stay_usable()
    {
        TvfGlyph dot = TvfGlyph.Create(8, 8, (x, y) => x == y);
        TvfFont font = Synthetic.Font(count: 1);
        font = font with
        {
            Glyphs = font.Glyphs.SetItems(Enumerable.Range(0, TvfFormat.MaxGlyphs).Select(id => KeyValuePair.Create(id, dot))),
        };
        MappingProfile all = MappingTest.Read(MappingTest.Json("""{ "codes": "0-FFFF", "unicode": "U+20000" }"""));

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var proposal = new MappingProposal(font, all, MappingAddress.GlyphIds);
        TvfFont mapped = proposal.Result();

        Assert.Equal(TvfFormat.MaxGlyphs, mapped.Unicode.Count);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15), $"{watch.Elapsed}");
    }

    [Fact]
    public void Apply_is_one_Undo_step_and_Redo_restores_the_same_font()
    {
        TvfFont font = MappingTest.ScreenImport();
        var session = new FontSession(font, unsaved: true);
        int changes = 0;
        session.Changed += () => changes++;
        TvfFont mapped = MappingTest.Propose(font, MappingTest.BuiltIn("atari8-standard")).Result();

        session.Apply(mapped);
        Assert.Equal(1, changes);
        Assert.True(session.Undo());
        Assert.Same(font, session.Current);
        Assert.False(session.CanUndo);
        Assert.True(session.Redo());
        Assert.Same(mapped, session.Current);
    }

    [Fact]
    public void Save_load_save_is_bitwise_the_same()
    {
        TvfFont font = MappingTest.ScreenImport();
        TvfFont mapped = MappingTest.Propose(font, MappingTest.BuiltIn("atari8-international")).Result();

        byte[] first = TvfWriter.Write(mapped);
        TvfFont loaded = TvfReader.Read(first);

        Assert.Equal(first, TvfWriter.Write(loaded));
        Assert.Equal(mapped.Unicode, loaded.Unicode);
        Assert.Equal(font.Maps["raw"].Entries, loaded.Maps["raw"].Entries);
        foreach ((int id, TvfGlyph glyph) in font.Glyphs) Assert.Equal(glyph.Rows.ToArray(), loaded.Glyphs[id].Rows.ToArray());
    }
}
