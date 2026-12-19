using TSharpVision.FontDesigner.Editing;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests;

/// <summary>TV20e-8d-4c: comparison by what fonts declare, and merges with explicit conflicts.</summary>
public sealed class CompareMergeTests
{
    private static readonly TvfGlyph s_blank = TvfGlyph.Blank(8, 8);

    private static TvfGlyph Mark(int number, int width = 8, int height = 8) =>
        TvfGlyph.Create(width, height, (x, y) => y == 2 && x < 8 && (number & (1 << x)) != 0);

    private static TvfFont Font(params int[] marks)
    {
        TvfFont font = FontEdits.New(8, 8, 7, Math.Max(1, marks.Length), "Target");
        for (int id = 0; id < marks.Length; id++)
            font = FontEdits.SetGlyph(font, id, marks[id] == 0 ? s_blank : Mark(marks[id]));
        return font;
    }

    private static TvfFont Donor(params int[] marks) => FontEdits.SetMetadata(Font(marks), new TvfMetadata("Donor"));

    private static TvfFont Mapped(TvfFont font, params (int Scalar, int Id)[] entries)
    {
        foreach ((int scalar, int id) in entries) font = FontEdits.MapScalar(font, scalar, id);
        return font;
    }

    private static TvfFont Coded(TvfFont font, string map, params (int Code, int Id)[] entries)
    {
        if (!font.Maps.ContainsKey(map)) font = FontEdits.AddMap(font, map);
        foreach ((int code, int id) in entries) font = FontEdits.MapCode(font, map, code, id);
        return font;
    }

    private static CompareRow Row(FontComparison compare, int key) =>
        compare.Rows.Single(r => r.Key == key && r.State != CompareState.Unmapped);

    private static FontComparison ByUnicode(TvfFont source, TvfFont target) => new(source, target, CompareScope.ByUnicode);

    private static FontComparison ByCode(TvfFont source, TvfFont target, string from = "raw", string to = "raw") =>
        new(source, target, new CompareScope(CompareMode.LegacyCode, from, to));

    // ── Comparison ───────────────────────────────────────────────────────────

    [Fact]
    public void Unicode_compares_only_explicit_mappings()
    {
        TvfFont source = Mapped(Donor(1, 2, 3, 4), ('A', 0), ('B', 1), ('C', 2));
        TvfFont target = Mapped(Font(9, 1, 8, 7), ('A', 1), ('B', 0), ('D', 2));

        FontComparison compare = ByUnicode(source, target);

        Assert.Equal(CompareState.Same, Row(compare, 'A').State);       // other IDs, same pixels
        Assert.Equal(CompareState.Different, Row(compare, 'B').State);
        Assert.Equal(CompareState.SourceOnly, Row(compare, 'C').State);
        Assert.Equal(CompareState.TargetOnly, Row(compare, 'D').State);
        Assert.Equal([(3, true), (3, false)],
            compare.Rows.Where(r => r.State == CompareState.Unmapped).Select(r => (r.Key, r.Source != null)));
        Assert.Equal((1, 1, 1, 1, 2), (compare.Count(CompareState.Same), compare.Count(CompareState.Different),
            compare.Count(CompareState.SourceOnly), compare.Count(CompareState.TargetOnly), compare.Count(CompareState.Unmapped)));
    }

    [Fact]
    public void Legacy_codes_are_compared_through_named_maps_and_never_as_Unicode()
    {
        TvfFont source = Mapped(Coded(Donor(1, 2), "raw", (0x41, 0)), ('A', 1));
        TvfFont target = Mapped(Coded(Font(1, 2), "raw", (0x41, 1)), ('A', 1));

        Assert.Equal(CompareState.Different, Row(ByCode(source, target), 0x41).State);
        Assert.Equal(CompareState.Same, Row(ByUnicode(source, target), 'A').State);

        FontComparison absent = ByCode(source, Mapped(Font(1, 2), (0x41, 0)));
        Assert.Equal(CompareState.SourceOnly, Row(absent, 0x41).State); // a scalar 0x41 is no code 0x41
        Assert.Contains("not a Unicode", absent.Warning);
    }

    [Fact]
    public void An_inverse_map_compares_the_bitmaps_as_shown()
    {
        TvfFont source = FontEdits.ToggleInverse(Coded(Donor(5), "raw", (1, 0)), "raw");
        TvfFont target = Coded(FontEdits.SetGlyph(Font(5, 0), 1, Mark(5).Inverted()), "raw", (1, 0), (0x81, 1));

        FontComparison compare = ByCode(source, target);

        Assert.Equal(CompareState.Same, Row(compare, 1).State);
        Assert.Equal(CompareState.Same, Row(compare, 0x81).State);
        Assert.Contains("differently", compare.Warning);
    }

    [Fact]
    public void Equal_IDs_carry_a_warning_when_their_characters_differ()
    {
        TvfFont source = Mapped(Donor(1, 2), ('A', 0), ('B', 1));
        TvfFont target = Mapped(Font(1, 2, 3), ('Z', 0), ('B', 1));

        var compare = new FontComparison(source, target, CompareScope.ById);

        Assert.Contains("do not imply equal characters", compare.Warning);
        Assert.Equal(CompareState.Same, Row(compare, 0).State);
        Assert.Contains("different characters", Row(compare, 0).Note);
        Assert.Contains("U+0041", Row(compare, 0).Note);
        Assert.Contains("U+005A", Row(compare, 0).Note);
        Assert.Equal("", Row(compare, 1).Note);
        Assert.Equal(CompareState.TargetOnly, Row(compare, 2).State);
    }

    [Fact]
    public void The_ID_warning_names_a_character_that_really_differs()
    {
        var compare = new FontComparison(Mapped(Donor(1), ('A', 0), ('B', 0)), Mapped(Font(1), ('A', 0), ('Z', 0)), CompareScope.ById);

        Assert.Contains("source U+0042", Row(compare, 0).Note);
        Assert.Contains("target U+005A", Row(compare, 0).Note);
    }

    [Fact]
    public void Aliases_are_followed_only_to_one_identical_glyph()
    {
        TvfFont source = Mapped(Donor(6), ('A', 0), ('Α', 0), ('А', 0));

        CompareRow identical = Row(ByUnicode(source, Mapped(Font(1, 6), ('A', 1))), 'Α');
        Assert.Equal((CompareState.SourceOnly, 1), (identical.State, identical.Alias));

        Assert.Equal(CompareState.Ambiguous, Row(ByUnicode(source, Mapped(Font(1), ('A', 0))), 'Α').State);
        Assert.Equal(CompareState.Ambiguous, Row(ByUnicode(source, Mapped(Font(6, 6), ('A', 0), ('А', 1))), 'Α').State);
    }

    [Fact]
    public void Different_cells_are_aligned_without_scaling_or_cropping()
    {
        TvfFont small = FontEdits.New(6, 6, 5, 2, "Small");
        TvfGlyph dot = TvfGlyph.Create(6, 6, (x, y) => (x, y) == (2, 3));
        small = Mapped(FontEdits.SetGlyph(small, 0, dot), ('.', 0));
        TvfFont large = FontEdits.New(8, 16, 13, 1, "Large");
        large = Mapped(FontEdits.SetGlyph(large, 0, FontEdits.Fit(dot, 5, 8, 16, 13)), ('.', 0));

        CompareRow up = Row(ByUnicode(small, large), '.');
        Assert.Equal(CompareState.Same, up.State);
        Assert.Contains("lossless", up.Note);
        Assert.Equal(dot, up.Source!.Glyph); // its native grid is untouched

        TvfFont tall = FontEdits.New(8, 16, 13, 1, "Tall");
        tall = Mapped(FontEdits.SetGlyph(tall, 0, TvfGlyph.Create(8, 16, (_, y) => y == 0)), ('.', 0));
        CompareRow down = Row(ByUnicode(tall, small), '.');
        Assert.Equal(CompareState.Different, down.State);
        Assert.Contains("cropped", down.Note);
    }

    // ── Copy missing ─────────────────────────────────────────────────────────

    [Fact]
    public void Copy_missing_shares_a_copy_between_aliases_and_round_trips()
    {
        TvfFont source = Mapped(Donor(1, 2, 3), ('A', 0), ('č', 1), ('Č', 1), ('x', 2));
        TvfFont target = Mapped(Font(1), ('A', 0));
        byte[] sourceBytes = TvfWriter.Write(source), targetBytes = TvfWriter.Write(target);

        MergePlan plan = MergePlan.CopyMissing(ByUnicode(source, target));
        Assert.Equal(0, plan.Unresolved);
        Assert.Equal(3, plan.Items.Count);
        Assert.StartsWith("2 new glyphs, 0 replaced, 3 mappings", plan.Summary());
        MergeResult result = plan.Apply();

        Assert.Equal((2, 0, 3), (result.Added, result.Replaced, result.Mapped));
        TvfFont merged = result.Font;
        Assert.Equal(merged.Unicode['č'], merged.Unicode['Č']);
        Assert.Equal(Mark(2), merged.GlyphForScalar('č'));
        Assert.Equal(Mark(3), merged.GlyphForScalar('x'));
        Assert.Contains("Donor", merged.Metadata.Source);

        byte[] saved = TvfWriter.Write(merged);
        TvfFont reopened = TvfReader.Read(saved);
        Assert.Equal(saved, TvfWriter.Write(reopened));
        Assert.Equal(merged.Unicode, reopened.Unicode);
        Assert.Equal(sourceBytes, TvfWriter.Write(source));
        Assert.Equal(targetBytes, TvfWriter.Write(target));
    }

    [Fact]
    public void Copy_missing_can_take_only_the_marked_rows()
    {
        FontComparison compare = ByUnicode(Mapped(Donor(1, 2, 3), ('a', 0), ('b', 1), ('c', 2)), Font(0));

        MergeResult result = MergePlan.CopyMissing(compare, [Row(compare, 'b')]).Apply();

        Assert.Equal(['b'], result.Font.Unicode.Keys.Select(c => (char)c));
        Assert.Equal(Mark(2), result.Font.GlyphForScalar('b'));
    }

    [Fact]
    public void An_identical_alias_is_mapped_without_a_duplicate()
    {
        TvfFont source = Mapped(Donor(6), ('A', 0), ('Α', 0));
        TvfFont target = Mapped(Font(6), ('A', 0));

        MergeResult result = MergePlan.CopyMissing(ByUnicode(source, target)).Apply();

        Assert.Equal((0, 0, 1), (result.Added, result.Replaced, result.Mapped));
        Assert.Equal(0, result.Font.Unicode['Α']);
        Assert.Equal(target.Glyphs, result.Font.Glyphs);
    }

    [Fact]
    public void An_ambiguous_alias_waits_for_a_decision()
    {
        TvfFont source = Mapped(Donor(6), ('A', 0), ('Α', 0));
        TvfFont target = Mapped(Font(1), ('A', 0));

        MergePlan plan = MergePlan.CopyMissing(ByUnicode(source, target));

        MergeItem item = Assert.Single(plan.Items);
        Assert.Equal(MergeConflict.AmbiguousAlias, item.Conflict);
        Assert.Null(item.Choice);
        Assert.Contains("decision", Assert.Throws<FontEditException>(plan.Apply).Message);

        Choose(item, MergeAct.NewGlyph);
        TvfFont merged = plan.Apply().Font;
        Assert.Equal(Mark(6), merged.GlyphForScalar('Α'));
        Assert.Equal(Mark(1), merged.GlyphForScalar('A')); // never replaced
    }

    [Fact]
    public void Another_cell_needs_a_decision_and_cropped_ink_can_only_be_skipped()
    {
        TvfFont source = FontEdits.New(8, 8, 7, 2, "Donor");
        source = FontEdits.SetGlyph(source, 0, TvfGlyph.Create(8, 8, (x, y) => (x, y) == (3, 4)));
        source = FontEdits.SetGlyph(source, 1, TvfGlyph.Create(8, 8, (_, y) => y == 4));
        source = Mapped(source, ('a', 0), ('b', 1));
        TvfFont target = FontEdits.New(6, 6, 5, 1, "Target");

        MergePlan plan = MergePlan.CopyMissing(ByUnicode(source, target));

        Assert.Equal([MergeConflict.CellSize, MergeConflict.Crop], plan.Items.Select(i => i.Conflict));
        Assert.Equal([MergeAct.Skip], plan.Items[1].Choices.Select(c => c.Act));
        Choose(plan.Items[0], MergeAct.NewGlyph);
        Assert.Throws<FontEditException>(plan.Apply); // the crop still waits
        Choose(plan.Items[1], MergeAct.Skip);

        TvfFont merged = plan.Apply().Font;
        Assert.Equal((6, 6, 5), (merged.Width, merged.Height, merged.Baseline));
        Assert.Equal(FontEdits.Fit(source.Glyphs[0], 7, 6, 6, 5), merged.GlyphForScalar('a'));
        Assert.Null(merged.GlyphForScalar('b'));
    }

    [Fact]
    public void Missing_codes_create_the_map_with_the_same_inverse_rule()
    {
        TvfFont source = FontEdits.ToggleInverse(Coded(Donor(1, 2), "raw", (3, 0), (4, 1)), "raw");

        MergePlan plan = MergePlan.CopyMissing(ByCode(source, Font(0)));

        Assert.Equal(["raw 03", "raw 04"], plan.Items.Select(i => i.Label)); // 83 and 84 follow them
        TvfFont merged = plan.Apply().Font;
        Assert.Equal(TvfInversePolicy.HighBitInverse, merged.Maps["raw"].Policy);
        Assert.Equal(Mark(1).Inverted(), merged.GlyphForCode(merged.Maps["raw"], 0x83));
        Assert.Empty(merged.Unicode); // codes give no characters
        Assert.Equal(TvfWriter.Write(merged), TvfWriter.Write(TvfReader.Read(TvfWriter.Write(merged))));
    }

    [Fact]
    public void A_differently_defined_map_is_a_conflict()
    {
        TvfFont source = FontEdits.ToggleInverse(Coded(Donor(1), "raw", (3, 0)), "raw");
        MergePlan policy = MergePlan.CopyMissing(ByCode(source, Coded(Font(0), "raw")));
        Assert.Equal(2, policy.Items.Count); // 03, and 83 that the target would have to store
        Assert.All(policy.Items, i => Assert.True(i.Conflict.HasFlag(MergeConflict.MapDefinition)));

        MergePlan name = MergePlan.CopyMissing(ByCode(Coded(Donor(1), "raw", (3, 0)), Coded(Font(0), "other"), to: "other"));
        Assert.Equal(MergeConflict.MapDefinition, Assert.Single(name.Items).Conflict);

        MergePlan derived = MergePlan.CopyMissing(
            ByCode(Coded(Donor(1), "raw", (0x90, 0)), FontEdits.ToggleInverse(Coded(Font(0), "raw"), "raw")));
        MergeItem item = Assert.Single(derived.Items);
        Assert.Equal(MergeConflict.DerivedCode, item.Conflict);
        Assert.Equal([MergeAct.Skip], item.Choices.Select(c => c.Act));
    }

    [Fact]
    public void Missing_IDs_keep_their_number_and_get_no_character()
    {
        TvfFont source = Mapped(Donor(1, 2, 3, 4), ('D', 3));
        TvfFont target = FontEdits.Delete(Font(1, 9, 8), 1);

        MergeResult result = MergePlan.CopyMissing(new FontComparison(source, target, CompareScope.ById)).Apply();

        Assert.Equal([0, 1, 2, 3], result.Font.Glyphs.Keys);
        Assert.Equal(Mark(2), result.Font.Glyphs[1]);
        Assert.Equal(Mark(8), result.Font.Glyphs[2]);
        Assert.Empty(result.Font.Unicode);
    }

    // ── Replace and copy ─────────────────────────────────────────────────────

    [Fact]
    public void Replace_changes_only_what_is_selected_and_counts_as_an_overwrite()
    {
        FontComparison compare = ByUnicode(Mapped(Donor(1, 2), ('a', 0), ('b', 1)), Mapped(Font(8, 9), ('a', 0), ('b', 1)));

        MergePlan plan = MergePlan.ReplaceSelected(compare, [Row(compare, 'a')]);
        Assert.Equal(1, plan.Overwrites);
        MergeResult result = plan.Apply();

        Assert.Equal((0, 1, 0), (result.Added, result.Replaced, result.Mapped));
        Assert.Equal(Mark(1), result.Font.GlyphForScalar('a'));
        Assert.Equal(Mark(9), result.Font.GlyphForScalar('b'));
    }

    [Fact]
    public void A_shared_glyph_is_replaced_for_all_or_split_by_choice()
    {
        TvfFont source = Mapped(Donor(1), ('a', 0));
        TvfFont target = Coded(Mapped(Font(8), ('a', 0), ('b', 0)), "raw", (7, 0));
        FontComparison compare = ByUnicode(source, target);

        MergePlan split = MergePlan.ReplaceSelected(compare, [Row(compare, 'a')]);
        MergeItem item = Assert.Single(split.Items);
        Assert.Equal(MergeConflict.SharedGlyph, item.Conflict);
        Assert.Contains("U+0062", item.Problem);
        Choose(item, MergeAct.NewGlyph);
        Assert.Equal(1, split.Overwrites); // the entry moves
        TvfFont kept = split.Apply().Font;
        Assert.Equal(Mark(1), kept.GlyphForScalar('a'));
        Assert.Equal(Mark(8), kept.GlyphForScalar('b'));

        MergePlan everywhere = MergePlan.ReplaceSelected(compare, [Row(compare, 'a')]);
        Choose(everywhere.Items[0], MergeAct.Replace);
        Assert.Equal(Mark(1), everywhere.Apply().Font.GlyphForScalar('b'));
    }

    [Fact]
    public void Two_different_bitmaps_for_one_glyph_are_refused()
    {
        FontComparison compare = ByUnicode(Mapped(Donor(1, 2), ('a', 0), ('b', 1)), Mapped(Font(8), ('a', 0), ('b', 0)));
        MergePlan plan = MergePlan.ReplaceSelected(compare, compare.Rows.Where(r => r.State == CompareState.Different));
        foreach (MergeItem item in plan.Items) Choose(item, MergeAct.Replace);

        Assert.Contains("different pixels", Assert.Throws<FontEditException>(plan.Apply).Message);
    }

    [Fact]
    public void An_occupied_ID_is_always_a_conflict()
    {
        var compare = new FontComparison(Mapped(Donor(1), ('A', 0)), Mapped(Font(8), ('Z', 0)), CompareScope.ById);

        MergePlan plan = MergePlan.ReplaceSelected(compare, [Row(compare, 0)]);

        MergeItem item = Assert.Single(plan.Items);
        Assert.True(item.Conflict.HasFlag(MergeConflict.OccupiedId));
        Assert.Contains("different characters", item.Problem);
        Choose(item, MergeAct.NewGlyph);
        TvfFont merged = plan.Apply().Font;
        Assert.Equal((Mark(8), Mark(1)), (merged.Glyphs[0], merged.Glyphs[1]));
        Assert.Equal(['Z'], merged.Unicode.Keys.Select(c => (char)c));
    }

    [Fact]
    public void A_derived_code_is_not_replaced_behind_its_base()
    {
        TvfFont source = Coded(Donor(1), "raw", (0x81, 0));
        TvfFont target = FontEdits.ToggleInverse(Coded(Font(5), "raw", (1, 0)), "raw");
        FontComparison compare = ByCode(source, target);

        MergeItem item = Assert.Single(MergePlan.ReplaceSelected(compare, [Row(compare, 0x81)]).Items);

        Assert.Equal(MergeConflict.DerivedCode, item.Conflict);
        Assert.Contains("code 01", item.Problem);
    }

    [Fact]
    public void Copy_glyph_adds_a_bitmap_without_mappings()
    {
        FontComparison compare = ByUnicode(Donor(7), Font(1));

        MergeResult result = MergePlan.CopyGlyph(compare, compare.Rows.First(r => r.Source != null)).Apply();

        Assert.Equal(Mark(7), result.Font.Glyphs[1]);
        Assert.Equal(1, result.Focus);
        Assert.Empty(result.Font.Unicode);
        Assert.Empty(result.Font.Maps);
    }

    // ── Mappings ─────────────────────────────────────────────────────────────

    [Fact]
    public void Merge_mappings_takes_only_what_has_no_conflict_by_itself()
    {
        TvfFont source = Mapped(Donor(1, 2, 3, 4, 5), ('a', 0), ('A', 0), ('b', 1), ('c', 2), ('d', 3), ('e', 4));
        TvfFont target = Mapped(Font(1, 2, 9, 4), ('b', 1), ('d', 0));

        MergePlan plan = MergePlan.MergeMappings(new FontComparison(source, target, CompareScope.ById), null);

        Assert.Equal(1, plan.AlreadyPresent); // b
        Dictionary<int, MergeItem> by = plan.Items.ToDictionary(i => i.Entry!.Value);
        Assert.Equal((MergeConflict.None, MergeAct.Link), (by['a'].Conflict, by['a'].Choice!.Act));
        Assert.Equal((MergeConflict.None, MergeAct.Link), (by['A'].Conflict, by['A'].Choice!.Act)); // an alias
        Assert.Equal(MergeConflict.DifferentBitmap, by['c'].Conflict);
        Assert.Equal(MergeConflict.Collision, by['d'].Conflict);
        Assert.Equal(MergeConflict.NoCounterpart, by['e'].Conflict);
        Assert.Throws<FontEditException>(plan.Apply);

        foreach (int key in new[] { 'c', 'd', 'e' }) Choose(by[key], MergeAct.Skip);
        MergeResult result = plan.Apply();

        Assert.Equal((0, 0, 2), (result.Added, result.Replaced, result.Mapped));
        Assert.Equal((0, 0, 0), (result.Font.Unicode['a'], result.Font.Unicode['A'], result.Font.Unicode['d']));
        Assert.Equal(target.Glyphs, result.Font.Glyphs);
    }

    [Fact]
    public void A_collision_is_repointed_only_by_choice()
    {
        TvfFont source = Mapped(Donor(1, 2), ('d', 1));
        TvfFont target = Mapped(Font(1, 2), ('d', 0));
        MergePlan plan = MergePlan.MergeMappings(new FontComparison(source, target, CompareScope.ById), null);

        Choose(plan.Items[0], MergeAct.Link);

        Assert.Equal(1, plan.Overwrites);
        Assert.Equal(1, plan.Apply().Font.Unicode['d']);
    }

    [Fact]
    public void A_legacy_map_merges_through_shared_characters()
    {
        TvfFont source = Coded(Mapped(Donor(1, 2), ('a', 0), ('b', 1)), "raw", (0x20, 0), (0x21, 1));
        TvfFont target = Mapped(Font(0, 2, 1), ('a', 2), ('b', 1));

        MergePlan plan = MergePlan.MergeMappings(ByUnicode(source, target), "raw");

        Assert.Equal(0, plan.Unresolved);
        TvfFont merged = TvfReader.Read(TvfWriter.Write(plan.Apply().Font));
        Assert.Equal((2, 1), (merged.Maps["raw"].Entries[0x20], merged.Maps["raw"].Entries[0x21]));
        Assert.Equal(target.Unicode, merged.Unicode);
    }

    [Fact]
    public void A_code_collision_and_several_counterparts_are_conflicts()
    {
        TvfFont source = Coded(Mapped(Donor(1), ('a', 0), ('b', 0)), "raw", (5, 0), (6, 0));
        TvfFont target = Coded(Mapped(Font(1, 1, 9), ('a', 0), ('b', 1)), "raw", (5, 2));

        MergePlan plan = MergePlan.MergeMappings(ByUnicode(source, target), "raw");

        Assert.Equal(MergeConflict.Collision, plan.Items[0].Conflict);
        Assert.Equal(MergeConflict.AmbiguousAlias, plan.Items[1].Conflict);
        Assert.Equal(2, plan.Items[1].Choices.Count(c => c.Act == MergeAct.Link));
    }

    [Fact]
    public void One_decision_resolves_conflicts_of_the_same_kind_only()
    {
        TvfFont source = Mapped(Donor(1, 2, 3, 4), ('a', 0), ('b', 1), ('c', 2), ('d', 3));
        TvfFont target = Mapped(Font(9, 9), ('a', 0));
        MergePlan plan = MergePlan.MergeMappings(new FontComparison(source, target, CompareScope.ById), null);
        MergeItem c = plan.Items.Single(i => i.Entry!.Value == 'c');
        Choose(c, MergeAct.NewGlyph);

        Assert.Equal(1, plan.ResolveAlike(c));

        Assert.Equal(MergeAct.NewGlyph, plan.Items.Single(i => i.Entry!.Value == 'd').Choice!.Act);
        Assert.Null(plan.Items.Single(i => i.Entry!.Value == 'a').Choice);
        Assert.Null(plan.Items.Single(i => i.Entry!.Value == 'b').Choice);
    }

    // ── As edits of a document ───────────────────────────────────────────────

    [Fact]
    public void A_merge_is_one_step_and_Redo_restores_exactly_it()
    {
        TvfFont source = Coded(Mapped(Donor(1, 2, 3), ('a', 0), ('b', 1), ('c', 2)), "raw", (1, 0));
        var session = new FontSession(Font(0));
        TvfFont before = session.Current;
        int changes = 0;
        session.Changed += () => changes++;

        TvfFont after = MergePlan.CopyMissing(ByUnicode(source, before)).Apply().Font;
        session.Apply(after);
        byte[] bytes = TvfWriter.Write(after);

        Assert.Equal(1, changes);
        Assert.True(session.Undo());
        Assert.Same(before, session.Current);
        Assert.False(session.CanUndo);
        Assert.True(session.Redo());
        Assert.Same(after, session.Current);
        Assert.Equal(bytes, TvfWriter.Write(session.Current));
    }

    [Fact]
    public void Skipping_everything_returns_the_target_itself()
    {
        TvfFont target = Font(0);
        MergePlan plan = MergePlan.CopyMissing(ByUnicode(Mapped(Donor(1), ('a', 0)), target));
        Choose(plan.Items[0], MergeAct.Skip);

        Assert.Same(target, plan.Apply().Font);
    }

    [Fact]
    public void A_merge_past_the_formats_limit_changes_nothing()
    {
        TvfFont target = Font(1);
        for (int i = 0; i < TvfFormat.MaxMaps; i++) target = FontEdits.AddMap(target, $"map{i}");

        MergePlan plan = MergePlan.CopyMissing(ByCode(Coded(Donor(2), "raw", (1, 0)), target));

        Assert.Contains("maps", Assert.Throws<FontEditException>(plan.Apply).Message);
        Assert.Equal(TvfFormat.MaxMaps, target.Maps.Count);
    }

    [Fact]
    public void Printable_ASCII_setup_maps_95_glyphs_or_refuses()
    {
        TvfFont font = FontEdits.MapPrintableAscii(FontEdits.New(8, 8, 7, 95, "New"));
        Assert.Equal(Enumerable.Range(0x20, 95), font.Unicode.Keys);
        Assert.Equal(33, font.Unicode['A']);
        Assert.Throws<FontEditException>(() => FontEdits.MapPrintableAscii(FontEdits.New(8, 8, 7, 94, "Small")));
    }

    private static void Choose(MergeItem item, MergeAct act) =>
        item.Choose(Enumerable.Range(0, item.Choices.Count).First(i => item.Choices[i].Act == act));
}
