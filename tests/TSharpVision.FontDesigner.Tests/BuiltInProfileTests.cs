using System.IO.Compression;
using System.Text;
using TSharpVision.FontDesigner.Mapping;

namespace TSharpVision.FontDesigner.Tests;

/// <summary>
/// TV20e-8d-4d: the shipped data, value by value, against tables written out here from the sources that
/// docs/font-mapping-profiles.md cites. A count would not notice two values exchanged.
/// </summary>
public sealed class BuiltInProfileTests
{
    // Bettencourt's ATASCII to Unicode mapping, and the table of ATARI8IG.TXT: codes 00-1A, 60 and 7B.
    private static readonly (int Code, int Scalar, string Name)[] StandardGraphics =
    [
        (0x00, 0x2665, "BLACK HEART SUIT"),
        (0x01, 0x251C, "BOX DRAWINGS LIGHT VERTICAL AND RIGHT"),
        (0x02, 0x1FB87, "RIGHT ONE QUARTER BLOCK"),
        (0x03, 0x2518, "BOX DRAWINGS LIGHT UP AND LEFT"),
        (0x04, 0x2524, "BOX DRAWINGS LIGHT VERTICAL AND LEFT"),
        (0x05, 0x2510, "BOX DRAWINGS LIGHT DOWN AND LEFT"),
        (0x06, 0x2571, "BOX DRAWINGS LIGHT DIAGONAL UPPER RIGHT TO LOWER LEFT"),
        (0x07, 0x2572, "BOX DRAWINGS LIGHT DIAGONAL UPPER LEFT TO LOWER RIGHT"),
        (0x08, 0x25E2, "BLACK LOWER RIGHT TRIANGLE"),
        (0x09, 0x2597, "QUADRANT LOWER RIGHT"),
        (0x0A, 0x25E3, "BLACK LOWER LEFT TRIANGLE"),
        (0x0B, 0x259D, "QUADRANT UPPER RIGHT"),
        (0x0C, 0x2598, "QUADRANT UPPER LEFT"),
        (0x0D, 0x1FB82, "UPPER ONE QUARTER BLOCK"),
        (0x0E, 0x2582, "LOWER ONE QUARTER BLOCK"),
        (0x0F, 0x2596, "QUADRANT LOWER LEFT"),
        (0x10, 0x2663, "BLACK CLUB SUIT"),
        (0x11, 0x250C, "BOX DRAWINGS LIGHT DOWN AND RIGHT"),
        (0x12, 0x2500, "BOX DRAWINGS LIGHT HORIZONTAL"),
        (0x13, 0x253C, "BOX DRAWINGS LIGHT VERTICAL AND HORIZONTAL"),
        (0x14, 0x2022, "BULLET"),
        (0x15, 0x2584, "LOWER HALF BLOCK"),
        (0x16, 0x258E, "LEFT ONE QUARTER BLOCK"),
        (0x17, 0x252C, "BOX DRAWINGS LIGHT DOWN AND HORIZONTAL"),
        (0x18, 0x2534, "BOX DRAWINGS LIGHT UP AND HORIZONTAL"),
        (0x19, 0x258C, "LEFT HALF BLOCK"),
        (0x1A, 0x2514, "BOX DRAWINGS LIGHT UP AND RIGHT"),
        (0x60, 0x2666, "BLACK DIAMOND SUIT"),
        (0x7B, 0x2660, "BLACK SPADE SUIT"),
    ];

    private static readonly (int Code, int Scalar, string Name)[] ControlPictures =
    [
        (0x1B, 0x241B, "SYMBOL FOR ESCAPE"),
        (0x1C, 0x2191, "UPWARDS ARROW"),
        (0x1D, 0x2193, "DOWNWARDS ARROW"),
        (0x1E, 0x2190, "LEFTWARDS ARROW"),
        (0x1F, 0x2192, "RIGHTWARDS ARROW"),
        (0x7D, 0x1F8B0, "ARROW POINTING UPWARDS THEN NORTH WEST"),
        (0x7E, 0x25C0, "BLACK LEFT-POINTING TRIANGLE"),
        (0x7F, 0x25B6, "BLACK RIGHT-POINTING TRIANGLE"),
    ];

    private static readonly (int Code, int Scalar, string Name)[] TextAliases =
    [
        (0x02, 0x23B9, "RIGHT VERTICAL BOX LINE"),
        (0x0D, 0x23BA, "HORIZONTAL SCAN LINE-1"),
        (0x0E, 0x23BD, "HORIZONTAL SCAN LINE-9"),
        (0x14, 0x25CF, "BLACK CIRCLE"),
        (0x16, 0x23B8, "LEFT VERTICAL BOX LINE"),
        (0x7C, 0x2502, "BOX DRAWINGS LIGHT VERTICAL"),
    ];

    // Atari 65XE Owner's Manual, p. 19: the key that Control is pressed with, and what is printed on it.
    // Only where the table of ATARI8II.TXT says the same.
    private static readonly (char Key, int Scalar)[] ManualKeys =
    [
        (',', 0xE1), ('A', 0xF9), ('B', 0xD1), ('C', 0xC9), ('E', 0xF4), ('F', 0xF2), ('G', 0xEC), ('H', 0xA3),
        ('I', 0xEF), ('J', 0xFC), ('K', 0xE4), ('L', 0xD6), ('M', 0xFA), ('N', 0xF3), ('O', 0xF6), ('P', 0xDC),
        ('Q', 0xE2), ('R', 0xFB), ('S', 0xEE), ('T', 0xE9), ('U', 0xE8), ('V', 0xF1), ('W', 0xEA), ('X', 0xE5),
        ('Y', 0xE0), ('Z', 0xC5), (';', 0xC4),
    ];

    private static int CodeOfKey(char key) => key switch { ',' => 0x00, '.' => 0x60, ';' => 0x7B, _ => key - 0x40 };

    private static Dictionary<int, MappingSlot> Slots(string id) => MappingTest.BuiltIn(id).Slots.ToDictionary(slot => slot.Code);

    [Fact]
    public void The_transform_is_the_screen_code_order()
    {
        MappingProfile profile = MappingTest.BuiltIn("atari8-standard");

        for (int code = 0; code < 0x80; code++) Assert.Equal(ScreenLayoutFont.Position(code), profile.Transform!.Apply(code));
        Assert.Equal(128, Enumerable.Range(0, 128).Select(code => profile.Transform!.Apply(code)).Distinct().Count());
        Assert.Equal((0x00, 0x21, 0x10, 0x61), (profile.Transform!.Apply(' '), profile.Transform.Apply('A'),
            profile.Transform.Apply('0'), profile.Transform.Apply('a')));
        Assert.Null(profile.Transform.Apply(0xC1));
    }

    [Theory]
    [InlineData("atari8-standard")]
    [InlineData("atari8-international")]
    public void Letters_digits_and_punctuation_are_ASCII_at_screen_positions(string id)
    {
        Dictionary<int, MappingSlot> slots = Slots(id);

        for (int code = 0x20; code <= 0x7C; code++)
        {
            if (code is 0x60 or 0x7B) continue; // ATASCII has other characters there
            Assert.Equal(code, slots[code].Scalar);
            Assert.Equal(SlotRole.Mapped, slots[code].Role);
            Assert.Equal(ScreenLayoutFont.Position(code), slots[code].Position);
            Assert.Equal(code == 0x20, slots[code].Blank);
        }
        Assert.Equal(0x21, slots['A'].Position);
        Assert.NotEqual(slots['A'].Scalar, slots['A'].Position);
    }

    [Fact]
    public void The_standard_graphics_are_the_documented_characters()
    {
        Dictionary<int, MappingSlot> slots = Slots("atari8-standard");

        Assert.Equal(29, StandardGraphics.Length);
        foreach ((int code, int scalar, _) in StandardGraphics)
        {
            Assert.Equal((code, scalar, SlotRole.Mapped), (code, slots[code].Scalar!.Value, slots[code].Role));
            Assert.Equal(ScreenLayoutFont.Position(code), slots[code].Position);
        }
        Assert.Equal(TextAliases.Select(a => (a.Code, a.Scalar)),
            slots.Values.OrderBy(s => s.Code).SelectMany(s => s.Aliases.Select(a => (s.Code, a.Scalar))));
        Assert.All(slots.Values.SelectMany(slot => slot.Aliases), alias => Assert.NotEmpty(alias.Intent));
    }

    [Fact]
    public void The_code_points_have_the_names_that_the_source_gives()
    {
        using FileStream file = File.OpenRead(
            Synthetic.RepositoryFile("samples/TSharpVision.Samples.TVDemo/Unicode/CharacterNames.txt.gz"));
        using var text = new StreamReader(new GZipStream(file, CompressionMode.Decompress));
        var names = new Dictionary<string, string>();
        while (text.ReadLine() is { } line)
        {
            string[] parts = line.Split(';');
            if (parts is ["C", var code, var name, ..]) names[code] = name;
        }

        foreach ((_, int scalar, string name) in StandardGraphics.Concat(ControlPictures).Concat(TextAliases))
            Assert.Equal(name, names[$"{scalar:X4}"]);
    }

    [Theory]
    [InlineData("atari8-standard")]
    [InlineData("atari8-international")]
    public void Controls_are_controls_and_bit_7_is_no_character(string id)
    {
        Dictionary<int, MappingSlot> slots = Slots(id);

        foreach ((int code, int picture, _) in ControlPictures)
        {
            Assert.Equal((SlotRole.Control, picture), (slots[code].Role, slots[code].Scalar!.Value));
            Assert.NotEmpty(slots[code].Reason);
        }
        Assert.Equal(ControlPictures.Select(c => c.Code),
            slots.Values.Where(s => s.Role == SlotRole.Control).Select(s => s.Code).Order());
        for (int code = 0x80; code <= 0xFF; code++)
            Assert.Equal((SlotRole.Inverse, (int?)null, (int?)null), (slots[code].Role, slots[code].Scalar, slots[code].Position));
    }

    [Fact]
    public void The_international_replacements_are_those_the_manual_prints()
    {
        Dictionary<int, MappingSlot> slots = Slots("atari8-international");

        Assert.Equal(27, ManualKeys.Length);
        foreach ((char key, int scalar) in ManualKeys)
        {
            MappingSlot slot = slots[CodeOfKey(key)];
            Assert.Equal((key, scalar), (key, slot.Scalar!.Value));
            Assert.Equal("atari8-international", slot.Rule.ProfileId);
            Assert.Empty(slot.Aliases);
        }
    }

    [Fact]
    public void What_the_sources_dispute_stays_unmapped_with_both_readings()
    {
        Dictionary<int, MappingSlot> slots = Slots("atari8-international");

        MappingSlot cedilla = slots[CodeOfKey('D')], mark = slots[CodeOfKey('.')];
        Assert.Equal([0x04, 0x60], slots.Values.Where(s => s.Role == SlotRole.Unresolved).Select(s => s.Code).Order());
        Assert.Null(cedilla.Scalar);
        Assert.Null(mark.Scalar);
        Assert.Contains("U+00C7", cedilla.Reason);
        Assert.Contains("U+00E7", cedilla.Reason);
        Assert.Contains("U+00A1", mark.Reason);
        Assert.Equal(MappingCompleteness.Partial, MappingTest.BuiltIn("atari8-international").Completeness);
    }

    [Fact]
    public void Standard_and_international_differ_in_exactly_the_29_replaced_codes()
    {
        Dictionary<int, MappingSlot> standard = Slots("atari8-standard"), international = Slots("atari8-international");

        int[] differing = [.. standard.Keys.Where(code => standard[code].Scalar != international[code].Scalar).Order()];

        Assert.Equal(StandardGraphics.Select(g => g.Code), differing);
        Assert.Equal(standard.Keys.Order(), international.Keys.Order());
    }

    [Fact]
    public void CP852_is_the_platforms_own_table()
    {
        Encoding page = CodePagesEncodingProvider.Instance.GetEncoding(852)!;
        Dictionary<int, MappingSlot> slots = Slots("cp852");

        Assert.Equal(256, slots.Count);
        for (int code = 0; code < 256; code++)
        {
            if (code < 0x20 || code == 0x7F)
            {
                Assert.Equal((SlotRole.Control, (int?)null), (slots[code].Role, slots[code].Scalar));
                continue;
            }
            Assert.Equal((code, (int)page.GetString([(byte)code])[0]), (code, slots[code].Scalar!.Value));
            Assert.Equal(code, slots[code].Position);
            Assert.Equal(code is 0x20 or 0xFF, slots[code].Blank);
        }
    }

    [Fact]
    public void Printable_ASCII_is_95_characters_and_no_control()
    {
        MappingProfile profile = MappingTest.BuiltIn("printable-ascii");

        Assert.Equal(Enumerable.Range(0x20, 95), profile.Slots.Where(s => s.Scalar != null).Select(s => s.Scalar!.Value));
        Assert.All(profile.Slots.Where(s => s.Scalar != null), slot => Assert.Equal(slot.Code, slot.Scalar));
        Assert.Equal(33, profile.Slots.Count(slot => slot.Role == SlotRole.Control));
    }

    [Theory]
    [InlineData("printable-ascii", "ascii")]
    [InlineData("cp852", "cp852")]
    public void A_code_page_is_not_made_for_raw_positions(string id, string map)
    {
        MappingProfile profile = MappingTest.BuiltIn(id);

        Assert.Equal([map], profile.Source.Maps);
        Assert.NotEmpty(MappingProposal.Mismatches(MappingTest.ScreenImport(), profile, new MappingAddress("raw")));
    }

    [Fact]
    public void The_engine_and_the_wizard_name_no_platform()
    {
        string tool = Synthetic.RepositoryFile("tools/TSharpVision.FontDesigner");
        string[] sources =
        [
            .. Directory.EnumerateFiles(Path.Combine(tool, "Mapping"), "*.cs"),
            .. Directory.EnumerateFiles(Path.Combine(tool, "Wizard"), "*.cs"),
        ];

        Assert.True(sources.Length > 9);
        foreach (string file in sources)
            foreach (string word in new[] { "atari", "atascii", "antic", "cp852", "screen code" })
                Assert.DoesNotContain(word, File.ReadAllText(file).Replace("semantic", ""), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Every_shipped_profile_names_its_references_and_holds_no_bitmap()
    {
        MappingChoice[] found = [.. new MappingCatalog().Discover()];

        Assert.Equal(["atari8-international", "atari8-standard", "cp852", "printable-ascii"], found.Select(c => c.Profile!.Id));
        Assert.All(found, choice =>
        {
            Assert.NotEmpty(choice.Profile!.References);
            Assert.NotEqual(MappingCompleteness.Unspecified, choice.Profile.Completeness);
            Assert.True(new FileInfo(choice.Path).Length < 16 * 1024);
        });
    }
}
