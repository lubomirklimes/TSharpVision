using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.Views;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests;

/// <summary>TV20e-8d-4a: edits, history, files, previews and the Czech authoring command.</summary>
public sealed class EditingTests
{
    [Fact]
    public void Undo_and_redo_cover_every_kind_of_edit()
    {
        TvfFont start = Synthetic.Font();
        Func<TvfFont, TvfFont>[] edits =
        [
            f => FontEdits.SetPixel(f, 0, 1, 2, !f.Glyphs[0][1, 2]),
            f => FontEdits.Clear(f, 1),
            f => FontEdits.Invert(f, 2),
            f => FontEdits.Duplicate(f, 2).Font,
            f => FontEdits.MapScalar(f, 'č', 3),
            f => FontEdits.AddMap(f, "raw"),
            f => FontEdits.MapCode(f, "raw", 0x21, 3),
            f => FontEdits.ToggleInverse(f, "raw"),
            f => FontEdits.SetMetadata(f, f.Metadata with { Family = "Changed" }),
            f => FontEdits.Resize(f, 10, 12, 9),
            f => FontEdits.UnmapScalar(f, 'č'),
            f => FontEdits.UnmapCode(f, "raw", 0x21),
            f => FontEdits.RemoveMap(f, "raw"),
            f => FontEdits.Delete(f, 4),
        ];
        var session = new FontSession(start);
        var states = new List<TvfFont> { start };
        foreach (Func<TvfFont, TvfFont> edit in edits)
        {
            session.Apply(edit(session.Current));
            Assert.NotSame(states[^1], session.Current);
            states.Add(session.Current);
        }

        for (int i = states.Count - 2; i >= 0; i--)
        {
            Assert.True(session.Undo());
            Assert.Same(states[i], session.Current);
        }
        Assert.False(session.IsDirty);
        Assert.False(session.Undo());
        for (int i = 1; i < states.Count; i++)
        {
            Assert.True(session.Redo());
            Assert.Same(states[i], session.Current);
        }
        Assert.False(session.CanRedo);
    }

    [Fact]
    public void No_change_is_no_step_and_a_stroke_is_one()
    {
        var session = new FontSession(Synthetic.Font());
        session.Apply(FontEdits.SetPixel(session.Current, 0, 0, 0, session.Current.Glyphs[0][0, 0]));
        Assert.False(session.CanUndo);

        TvfFont before = session.Current;
        session.BeginStroke();
        for (int x = 0; x < 8; x++) session.Apply(FontEdits.SetPixel(session.Current, 0, x, 3, !session.Current.Glyphs[0][x, 3]));
        session.EndStroke();
        Assert.True(session.Undo());
        Assert.Same(before, session.Current);
        Assert.False(session.CanUndo);
    }

    [Fact]
    public void Save_reopen_and_a_change_on_disk()
    {
        using var work = new Workspace();
        var session = new FontSession(FontEdits.MapScalar(Synthetic.Font(), 'Č', 2), unsaved: true);
        Assert.True(session.IsDirty);
        Assert.Throws<TvfException>(session.Save);
        Assert.Throws<TvfException>(() => session.SaveAs(work.At("font.fnt")));

        string path = work.At("font.tvf");
        session.SaveAs(path);
        Assert.False(session.IsDirty);
        FontSession reopened = FontSession.Open(path);
        Assert.Equal(session.Current.Glyphs, reopened.Current.Glyphs);
        Assert.Equal(session.Current.Unicode, reopened.Current.Unicode);

        reopened.Apply(FontEdits.Clear(reopened.Current, 0));
        reopened.Save();
        Assert.True(TvfFont.Load(path).Glyphs[0].IsBlank);

        session.Apply(FontEdits.Invert(session.Current, 1));
        Assert.Contains("changed on disk", Assert.Throws<TvfException>(session.Save).Message);
        Assert.True(session.IsDirty);
        Assert.Empty(Directory.GetFiles(work.Root, "*.tmp"));
    }

    [Fact]
    public void A_corrupt_file_does_not_open_and_is_not_written()
    {
        using var work = new Workspace();
        byte[] bad = Synthetic.Noise(400);
        string path = work.File("bad.tvf", bad);
        Assert.Throws<TvfException>(() => FontSession.Open(path));
        Assert.Throws<TvfException>(() => FontSession.Open(work.At("absent.tvf")));
        Assert.Equal(bad, File.ReadAllBytes(path));
    }

    [Fact]
    public void Mappings_are_checked_and_deleting_a_glyph_takes_its_own_along()
    {
        TvfFont font = FontEdits.AddMap(Synthetic.Font(), "atari-screen");
        font = FontEdits.ToggleInverse(font, "atari-screen");
        font = FontEdits.MapCode(FontEdits.MapScalar(FontEdits.MapScalar(font, 'A', 1), 0x391, 1), "atari-screen", 0x21, 1);

        Assert.Throws<FontEditException>(() => FontEdits.MapCode(font, "atari-screen", 0xA1, 1));
        Assert.Throws<FontEditException>(() => FontEdits.MapScalar(font, 0xDC00, 1));
        Assert.Throws<FontEditException>(() => FontEdits.MapScalar(font, 'x', 99));
        Assert.Throws<FontEditException>(() => FontEdits.AddMap(font, "Atari Screen"));

        TvfFont deleted = FontEdits.Delete(font, 1);
        Assert.Equal([0, 2, 3], deleted.Glyphs.Keys);
        Assert.Empty(deleted.Unicode);
        Assert.Empty(deleted.LegacyMaps["atari-screen"].Entries);
        Assert.Equal(deleted.ToArray(), TvfFont.Load(deleted.ToArray()).ToArray());
    }

    [Fact]
    public void A_map_with_high_codes_does_not_lose_them_to_inversion()
    {
        TvfFont font = FontEdits.MapCode(FontEdits.AddMap(Synthetic.Font(), "cp437"), "cp437", 0xB0, 0);
        Assert.Throws<FontEditException>(() => FontEdits.ToggleInverse(font, "cp437"));
    }

    [Theory]
    [InlineData("A", 0x41)]
    [InlineData("č", 0x10D)]
    [InlineData(" ", 0x20)]
    [InlineData("U+010D", 0x10D)]
    [InlineData("u+1f600", 0x1F600)]
    [InlineData("0x10FFFF", 0x10FFFF)]
    [InlineData("\U0001F600", 0x1F600)]
    public void A_scalar_is_parsed(string text, int expected) => Assert.Equal(expected, FontEdits.ParseScalar(text));

    [Theory]
    [InlineData("")]
    [InlineData("AB")]
    [InlineData("U+D800")]
    [InlineData("U+110000")]
    [InlineData("U+")]
    public void What_is_no_scalar_is_refused(string text) => Assert.Throws<FontEditException>(() => FontEdits.ParseScalar(text));

    [Fact]
    public void Bytes_are_hexadecimal()
    {
        Assert.Equal([0x00, 0x21, 0xA1, 0xFF], FontEdits.ParseCodes("0 $21,0xA1 ff"));
        Assert.Throws<FontEditException>(() => FontEdits.ParseCodes("21 100"));
    }

    [Fact]
    public void Cell_size_pads_without_loss_and_refuses_to_crop()
    {
        TvfFont font = Synthetic.Font();
        TvfFont padded = FontEdits.Resize(font, 12, 16, 12);
        for (int id = 0; id < 4; id++)
            for (int y = 0; y < 8; y++)
                for (int x = 0; x < 8; x++)
                    Assert.Equal(font.Glyphs[id][x, y], padded.Glyphs[id][x + 2, y + 5]);
        Assert.Equal(font.Glyphs, FontEdits.Resize(padded, 8, 8, 7).Glyphs);
        Assert.Throws<FontEditException>(() => FontEdits.Resize(font, 6, 6, 5));

        TvfFont moved = FontEdits.Resize(font, 8, 8, 6);
        Assert.Equal(font.Glyphs, moved.Glyphs); // the line moves, the pixels stay
        Assert.Equal(6, moved.Baseline);
    }

    [Fact]
    public void A_copy_from_another_font_is_new_and_leaves_both_originals()
    {
        TvfFont source = FontEdits.SetMetadata(Synthetic.Font(), new TvfMetadata("Donor"));
        source = FontEdits.MapScalar(FontEdits.MapScalar(source, 'č', 2), 'ç', 2);
        byte[] sourceBytes = source.ToArray();
        TvfFont target = FontEdits.MapScalar(FontEdits.New(8, 16, 14, 2, "Hybrid"), 'ç', 0);

        (TvfFont next, int id, int mapped, int skipped) = FontEdits.CopyFrom(target, source, 2, withUnicode: true);

        Assert.Equal((2, 1, 1), (id, mapped, skipped));
        Assert.Equal(2, next.Unicode['č']);
        Assert.Equal(0, next.Unicode['ç']);
        Assert.Equal(target.Glyphs[0], next.Glyphs[0]);
        Assert.Equal(source.Glyphs[2][3, 4], next.Glyphs[2][3, 11]); // on the baseline
        Assert.Contains("Donor", next.Metadata.Source);
        Assert.Equal(sourceBytes, source.ToArray());

        Assert.Equal(0, FontEdits.CopyFrom(target, source, 2, withUnicode: false).Mapped);
        Assert.Throws<FontEditException>(() => FontEdits.CopyFrom(FontEdits.New(6, 6, 5, 1, "Small"), source, 1, false));
    }

    [Fact]
    public void The_two_previews_are_independent_and_change_nothing()
    {
        TvfFont font = FontEdits.AddMap(Synthetic.Font(), "raw");
        font = FontEdits.MapCode(font, "raw", 0x41, 1);
        font = FontEdits.MapScalar(FontEdits.MapScalar(font, 'B', 2), 0x1F600, 3);

        PreviewGlyph[] text = PreviewGlyph.OfText(font, "AB\U0001F600");
        Assert.Equal(3, text.Length); // a surrogate pair is one
        Assert.Null(text[0].Glyph);   // code 41 is no letter A
        Assert.Equal(font.Glyphs[2], text[1].Glyph);
        Assert.Equal(font.Glyphs[3], text[2].Glyph);

        PreviewGlyph[] codes = PreviewGlyph.OfCodes(font, font.LegacyMaps["raw"], [0x41, 0x42]);
        Assert.Equal(font.Glyphs[1], codes[0].Glyph);
        Assert.Null(codes[1].Glyph); // B is no code 42
    }

    // ── Czech ───────────────────────────────────────────────────────────────

    private static TvfFont WithLetters(TvfFont font, string letters, params TvfGlyph[] glyphs)
    {
        for (int i = 0; i < letters.Length; i++)
        {
            (font, int id) = FontEdits.Add(font, glyphs[i]);
            font = FontEdits.MapScalar(font, letters[i], id);
        }
        return font;
    }

    private static TvfGlyph SmallC => Synthetic.Art(
        "........", "........", "........", "..####..", ".##.....", ".##.....", "..####..", "........");

    [Fact]
    public void A_candidate_takes_free_rows_and_never_touches_the_original()
    {
        TvfFont font = WithLetters(FontEdits.New(8, 8, 7, 1, "Test"), "c", SmallC);
        byte[] before = font.ToArray();

        DiacriticCandidate candidate = Assert.Single(CzechDiacritics.Propose(font));

        Assert.Equal('č', candidate.Scalar);
        Assert.True(candidate.IsSafe);
        string[] art = Synthetic.Art(candidate.Glyph);
        Assert.Contains('#', art[0]);
        Assert.Contains('#', art[1]);
        Assert.Equal("........", art[2]);
        Assert.Equal(Synthetic.Art(SmallC)[3..], art[3..]);
        Assert.Equal(before, font.ToArray()); // proposing is no edit

        TvfFont accepted = CzechDiacritics.Accept(font, [candidate]);
        Assert.Equal(font.Glyphs[1], accepted.Glyphs[1]);
        Assert.Equal(2, accepted.Unicode['č']);
        Assert.Equal(font.Unicode['c'], accepted.Unicode['c']);
        Assert.Empty(CzechDiacritics.Propose(accepted)); // what is mapped is left alone
    }

    [Fact]
    public void A_mapped_historic_letter_is_never_proposed_again()
    {
        TvfFont font = WithLetters(FontEdits.New(8, 8, 7, 1, "Test"), "cč", SmallC, SmallC.Inverted());
        Assert.Empty(CzechDiacritics.Propose(font));
    }

    [Fact]
    public void A_full_cell_gives_an_unsafe_candidate_to_edit()
    {
        TvfGlyph full = Synthetic.Art("#####.", "#.....", "#.....", "#.....", "#.....", "#####.");
        TvfFont font = WithLetters(FontEdits.New(6, 6, 6, 1, "Test"), "C", full);

        DiacriticCandidate candidate = Assert.Single(CzechDiacritics.Propose(font));

        Assert.False(candidate.IsSafe);
        Assert.NotEqual(full, candidate.Glyph);
        Assert.NotEmpty(candidate.Note);
    }

    [Fact]
    public void The_i_loses_its_dot_and_the_d_gets_a_stroke_beside_it()
    {
        TvfGlyph i = Synthetic.Art("........", "...##...", "........", "..###...", "...##...", "...##...", "..####..", "........");
        TvfGlyph d = Synthetic.Art("........", "....##..", "....##..", ".#####..", "##..##..", "##..##..", ".#####..", "........");
        TvfFont font = WithLetters(FontEdits.New(8, 8, 7, 1, "Test"), "id", i, d);

        Dictionary<int, DiacriticCandidate> made = CzechDiacritics.Propose(font).ToDictionary(c => c.Scalar);

        Assert.Equal(['í', 'ď'], made.Keys.Order().Select(c => (char)c).OrderBy(c => c == 'ď'));
        Assert.Equal(Synthetic.Art(i)[3..], Synthetic.Art(made['í'].Glyph)[3..]);
        Assert.Equal("........", Synthetic.Art(made['í'].Glyph)[2]);
        string[] caron = Synthetic.Art(made['ď'].Glyph);
        Assert.Equal('#', caron[1][7]);
        Assert.Equal(Synthetic.Art(d)[4..], caron[4..]);
    }

    [Fact]
    public void All_thirty_Czech_letters_come_from_their_base_letters()
    {
        Assert.Equal(30, CzechDiacritics.Letters.Distinct().Count());
        TvfFont sample = TvfFont.Load(Synthetic.Sample);
        TvfFont bare = CzechDiacritics.Letters.Aggregate(sample, (font, letter) => FontEdits.UnmapScalar(font, letter));
        Assert.Equal(CzechDiacritics.Letters.Order(), CzechDiacritics.Propose(bare).Select(c => (char)c.Scalar).Order());
    }
}
