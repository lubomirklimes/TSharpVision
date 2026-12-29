using System.Text;
using TSharpVision.FontDesigner.Mapping;

namespace TSharpVision.FontDesigner.Tests;

/// <summary>
/// The shipped profiles, value by value, and the transform, control, inverse and inheritance rules on the invented
/// profiles of the folder Profiles, whose tables are written out here. A count would not notice two values exchanged.
/// </summary>
public sealed class BuiltInProfileTests
{
    private const string Standard = "screen-standard", Variant = "screen-variant";

    private static readonly int[] Graphics = [.. Enumerable.Range(0, 0x1B), 0x60, 0x7B];

    private static readonly (int Code, int Scalar)[] ControlPictures =
    [
        (0x1B, 0x241B), (0x1C, 0x2191), (0x1D, 0x2193), (0x1E, 0x2190), (0x1F, 0x2192), (0x7D, 0x2327), (0x7E, 0x25C0), (0x7F, 0x25B6),
    ];

    private static readonly (int Code, int Scalar)[] TextAliases =
        [(0x02, 0x25A0), (0x0D, 0x25A1), (0x0E, 0x25B2), (0x14, 0x25CF), (0x16, 0x25CB), (0x7C, 0x2502)];

    private static int StandardGraphic(int code) => code switch { 0x60 => 0x2605, 0x7B => 0x2606, _ => 0x2460 + code };

    private static Dictionary<int, MappingSlot> Slots(string id) => MappingTest.BuiltIn(id).Slots.ToDictionary(slot => slot.Code);

    [Fact]
    public void The_transform_is_the_screen_code_order()
    {
        MappingProfile profile = MappingTest.BuiltIn(Standard);

        for (int code = 0; code < 0x80; code++) Assert.Equal(ScreenLayoutFont.Position(code), profile.Transform!.Apply(code));
        Assert.Equal(128, Enumerable.Range(0, 128).Select(code => profile.Transform!.Apply(code)).Distinct().Count());
        Assert.Equal((0x00, 0x21, 0x10, 0x61), (profile.Transform!.Apply(' '), profile.Transform.Apply('A'),
            profile.Transform.Apply('0'), profile.Transform.Apply('a')));
        Assert.Null(profile.Transform.Apply(0xC1));
    }

    [Theory]
    [InlineData(Standard)]
    [InlineData(Variant)]
    public void Letters_digits_and_punctuation_are_ASCII_at_screen_positions(string id)
    {
        Dictionary<int, MappingSlot> slots = Slots(id);

        for (int code = 0x20; code <= 0x7C; code++)
        {
            if (code is 0x60 or 0x7B) continue; // other characters are there
            Assert.Equal(code, slots[code].Scalar);
            Assert.Equal(SlotRole.Mapped, slots[code].Role);
            Assert.Equal(ScreenLayoutFont.Position(code), slots[code].Position);
            Assert.Equal(code == 0x20, slots[code].Blank);
        }
        Assert.Equal(0x21, slots['A'].Position);
        Assert.NotEqual(slots['A'].Scalar, slots['A'].Position);
    }

    [Fact]
    public void Graphics_and_aliases_are_the_described_characters()
    {
        Dictionary<int, MappingSlot> slots = Slots(Standard);

        foreach (int code in Graphics)
        {
            Assert.Equal((code, StandardGraphic(code), SlotRole.Mapped), (code, slots[code].Scalar!.Value, slots[code].Role));
            Assert.Equal(ScreenLayoutFont.Position(code), slots[code].Position);
        }
        Assert.Equal(TextAliases,
            slots.Values.OrderBy(s => s.Code).SelectMany(s => s.Aliases.Select(a => (s.Code, a.Scalar))));
        Assert.All(slots.Values.SelectMany(slot => slot.Aliases), alias => Assert.NotEmpty(alias.Intent));
    }

    [Theory]
    [InlineData(Standard)]
    [InlineData(Variant)]
    public void Controls_are_controls_and_bit_7_is_no_character(string id)
    {
        Dictionary<int, MappingSlot> slots = Slots(id);

        foreach ((int code, int picture) in ControlPictures)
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
    public void A_variant_replaces_what_it_says_and_drops_the_aliases_there()
    {
        Dictionary<int, MappingSlot> slots = Slots(Variant);

        foreach (int code in Graphics.Except([0x04, 0x60]))
        {
            Assert.Equal((code, code == 0x7B ? 0xDF : 0xE0 + code), (code, slots[code].Scalar!.Value));
            Assert.Equal(Variant, slots[code].Rule.ProfileId);
            Assert.Empty(slots[code].Aliases);
        }
    }

    [Fact]
    public void What_a_profile_leaves_open_stays_unmapped_with_its_reason()
    {
        Dictionary<int, MappingSlot> slots = Slots(Variant);

        Assert.Equal([0x04, 0x60], slots.Values.Where(s => s.Role == SlotRole.Unresolved).Select(s => s.Code).Order());
        Assert.Null(slots[0x04].Scalar);
        Assert.Null(slots[0x60].Scalar);
        Assert.Contains("U+00C4", slots[0x04].Reason);
        Assert.Contains("U+00E4", slots[0x04].Reason);
        Assert.Contains("U+00A1", slots[0x60].Reason);
        Assert.Equal(MappingCompleteness.Partial, MappingTest.BuiltIn(Variant).Completeness);
    }

    [Fact]
    public void A_variant_differs_in_exactly_the_replaced_codes()
    {
        Dictionary<int, MappingSlot> standard = Slots(Standard), variant = Slots(Variant);

        int[] differing = [.. standard.Keys.Where(code => standard[code].Scalar != variant[code].Scalar).Order()];

        Assert.Equal(Graphics, differing);
        Assert.Equal(standard.Keys.Order(), variant.Keys.Order());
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
        string shipped = Synthetic.RepositoryFile("tools/TSharpVision.FontDesigner/MappingProfiles");
        MappingChoice[] found = [.. new MappingCatalog { Folder = shipped }.Discover()];

        Assert.Equal(["cp852", "printable-ascii"], found.Select(c => c.Profile!.Id));
        Assert.All(found, choice =>
        {
            Assert.NotEmpty(choice.Profile!.References);
            Assert.NotEqual(MappingCompleteness.Unspecified, choice.Profile.Completeness);
            Assert.True(new FileInfo(choice.Path).Length < 16 * 1024);
        });
    }
}
