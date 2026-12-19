using System.Text;
using System.Text.RegularExpressions;
using TSharpVision.FontDesigner.Mapping;

namespace TSharpVision.FontDesigner.Tests;

/// <summary>TV20e-8d-4d: the format, its validation and where profiles are found.</summary>
public sealed class MappingProfileReaderTests
{
    private const string One = """{ "codes": "41", "unicode": "U+0041" }""";

    private static string Error(string json) => Error(Encoding.UTF8.GetBytes(json));

    private static string Error(byte[] bytes) =>
        Assert.Throws<MappingProfileException>(() => MappingProfileReader.Read(bytes, "bad.tvmap.json")).Message;

    [Fact]
    public void A_range_expands_in_code_order_with_its_exceptions_and_provenance()
    {
        MappingProfile profile = MappingTest.Read(MappingTest.Json("""

            { "codes": "30", "status": "reserved", "reason": "Kept free." },
            { "codes": "10-15", "unicode": "U+0061", "except": ["12", "14-15"] }
            """));

        Assert.Equal([0x10, 0x11, 0x13, 0x30], profile.Slots.Select(slot => slot.Code));
        Assert.Equal([0x61, 0x62, 0x64], profile.Slots.Take(3).Select(slot => slot.Scalar!.Value));
        MappingRule rule = profile.Slots[0].Rule, first = profile.Slots[3].Rule;
        Assert.Equal(("test", "entries[1]"), (rule.ProfileId, rule.Key));
        Assert.Equal("entries[0]", first.Key);
        Assert.True(first.Line > 1);
        Assert.Equal(first.Line + 1, rule.Line);
    }

    [Fact]
    public void Expansion_is_deterministic()
    {
        string json = File.ReadAllText(Path.Combine(MappingTest.Folder, "atari8-standard.tvmap.json"));

        string Described() => string.Join('\n', MappingTest.Read(json).Slots.Select(s =>
            $"{s.Code}:{s.Position}:{s.Scalar}:{s.Rule}:{string.Join(',', s.Aliases.Select(a => a.Scalar))}"));

        Assert.Equal(Described(), Described());
    }

    [Fact]
    public void Aliases_keep_their_intent_and_a_byte_order_mark_is_allowed()
    {
        string json = MappingTest.Json(
            """{ "codes": "0", "unicode": "U+0041", "aliases": [{ "unicode": "U+0391", "intent": "Greek Alpha" }] }""");

        MappingProfile profile = MappingProfileReader.Read([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(json)], "bom.json");

        Assert.Equal(new MappingAlias(0x391, "Greek Alpha"), Assert.Single(profile.Slots[0].Aliases));
    }

    [Fact]
    public void Scalars_above_the_BMP_are_characters()
    {
        Assert.Equal(0x1FB87, MappingTest.Read(MappingTest.Json("""{ "codes": "0", "unicode": "U+1FB87" }""")).Slots[0].Scalar);
        Assert.Equal(0x10FFFF, MappingTest.Read(MappingTest.Json("""{ "codes": "0", "unicode": "U+10FFFF" }""")).Slots[0].Scalar);
    }

    public static TheoryData<string, string> BadEntries => new()
    {
        { """{ "codes": "41", "unicode": "U+D800" }""", "no Unicode scalar" },
        { """{ "codes": "41", "unicode": "U+DFFF" }""", "no Unicode scalar" },
        { """{ "codes": "41", "unicode": "U+110000" }""", "no Unicode scalar" },
        { """{ "codes": "41", "unicode": "U+FFFFFFFF" }""", "no Unicode scalar" },
        { """{ "codes": "0-5", "unicode": "U+D7FE" }""", "no Unicode scalar" },
        { """{ "codes": "0-5", "unicode": "U+10FFFE" }""", "no Unicode scalar" },
        { """{ "codes": "41", "unicode": "A" }""", "no scalar" },
        { """{ "codes": "41", "unicode": "U+41" }""", "no scalar" },
        { """{ "codes": "41", "unicode": 65 }""", "must be a string" },
        { """{ "codes": "41", "unicode": "\uD800" }""", "not valid Unicode" },
        { """{ "codes": "7", "unicode": "U+0007" }""", "control character" },
        { """{ "codes": "0-30", "unicode": "U+0070" }""", "control character" },
        { """{ "codes": "1B", "status": "control", "reason": "Escape.", "unicode": "U+001B" }""", "control character" },
        { """{ "codes": "1", "unicode": "U+0041", "aliases": [{ "unicode": "U+0085", "intent": "x" }] }""", "control character" },
        { """{ "codes": "G1", "unicode": "U+0041" }""", "no code" },
        { """{ "codes": "1000000", "unicode": "U+0041" }""", "no code" },
        { """{ "codes": "-41", "unicode": "U+0041" }""", "no code" },
        { """{ "codes": "42-41", "unicode": "U+0041" }""", "runs backward" },
        { """{ "codes": "41" }""", "needs unicode" },
        { """{ "codes": "41", "status": "unresolved" }""", "reason is missing" },
        { """{ "codes": "41", "status": "guess", "reason": "x" }""", "is not unresolved" },
        { """{ "codes": "41", "status": "inverse", "reason": "x", "unicode": "U+0041" }""", "gets no Unicode" },
        { """{ "codes": "41", "status": "unresolved", "reason": "x", "unicode": "U+0041" }""", "gets no Unicode" },
        { """{ "codes": "41", "unicode": "U+0041", "blank": "yes" }""", "true or false" },
        { """{ "codes": "41", "unicode": "U+0041", "unicde": "U+0042" }""", "unknown property 'unicde'" },
        { """{ "codes": "41-42", "unicode": "U+0041", "aliases": [{ "unicode": "U+0391", "intent": "x" }] }""", "single code" },
        { """{ "codes": "41", "unicode": "U+0041", "aliases": [{ "unicode": "U+0041", "intent": "x" }] }""", "duplicate alias" },
        { """{ "codes": "41", "unicode": "U+0041", "aliases": [{ "unicode": "U+0391" }] }""", "intent is missing" },
        { """{ "codes": "41-42", "unicode": "U+0041", "except": ["43"] }""", "outside" },
        { """{ "codes": "41", "unicode": "U+0041", "except": ["41"] }""", "leave no code" },
        { """{ "codes": "41", "unicode": "U+0041", "replaces": true }""", "replaces nothing" },
    };

    [Theory]
    [MemberData(nameof(BadEntries))]
    public void A_bad_entry_is_named_with_file_profile_key_and_line(string entry, string problem)
    {
        string message = Error(MappingTest.Json("\n" + entry));

        Assert.Contains(problem, message);
        Assert.Matches(new Regex(@"^bad\.tvmap\.json, profile test, entries\[0\], line [0-9]+: "), message);
    }

    [Theory]
    [InlineData("""{ "codes": "41", "unicode": "U+0041" }, { "codes": "41", "unicode": "U+0041" }""")]
    [InlineData("""{ "codes": "40-42", "unicode": "U+0040" }, { "codes": "41", "unicode": "U+0391" }""")]
    [InlineData("""{ "codes": "41", "unicode": "U+0041" }, { "codes": "41", "status": "unresolved", "reason": "x" }""")]
    public void A_duplicate_or_contradictory_source_slot_is_refused(string entries)
    {
        string message = Error(MappingTest.Json(entries));

        Assert.Contains("duplicate or contradictory", message);
        Assert.Contains("entries[1]", message);
    }

    [Theory]
    [InlineData("U+0042")]
    [InlineData("U+0391")]
    public void Aliases_do_not_collide_with_other_positions(string alias)
    {
        string message = Error(MappingTest.Json($$"""
            { "codes": "1", "unicode": "U+0042", "aliases": [{ "unicode": "U+0391", "intent": "x" }] },
            { "codes": "2", "unicode": "U+0043", "aliases": [{ "unicode": "{{alias}}", "intent": "y" }] }
            """));

        Assert.Contains("alias collision", message);
        Assert.Contains("entries[1]", message);
    }

    [Theory]
    [InlineData("2")]
    [InlineData("0")]
    [InlineData("1.5")]
    [InlineData("\"1\"")]
    [InlineData("99999999999999999999")]
    public void An_unknown_version_is_refused_before_anything_else(string version)
    {
        string json = MappingTest.Json("""{ "codes": "41", "future": true }""", "\n\"somethingNew\": 1,")
            .Replace("\"schemaVersion\": 1", $"\"schemaVersion\": {version}");

        Assert.Contains("is not supported", Error(json));
    }

    [Theory]
    [InlineData("{ \"schemaVersion\": 1, ", "not valid JSON")]
    [InlineData("{ \"schemaVersion\": 1, \"schemaVersion\": 1 }", "not valid JSON")]
    [InlineData("[]", "JSON object")]
    [InlineData("", "not valid JSON")]
    [InlineData("{ // a comment\n}", "not valid JSON")]
    [InlineData("{}", "schemaVersion is missing")]
    [InlineData("{ \"schemaVersion\": 1 }", "id is missing")]
    [InlineData("{ \"schemaVersion\": 1, \"id\": \"../../x\" }", "an ID has")]
    public void Malformed_files_are_refused(string json, string problem) => Assert.Contains(problem, Error(json));

    [Fact]
    public void Malformed_JSON_names_its_line()
    {
        Assert.Contains("line 3", Error("{\n  \"schemaVersion\": 1,\n  oops\n}"));
    }

    [Theory]
    [InlineData("schemaVersion")]
    [InlineData("name")]
    [InlineData("codes")]
    [InlineData("space")]
    public void A_key_that_is_no_Unicode_is_refused(string key)
    {
        string json = MappingTest.Json(One).Replace($"\"{key}\"", "\"\\uD800\"");

        Assert.NotEmpty(Error(json));
    }

    [Fact]
    public void Damaged_files_give_only_profile_errors()
    {
        byte[] good = File.ReadAllBytes(Path.Combine(MappingTest.Folder, "atari8-standard.tvmap.json"));
        var random = new Random(8);
        const string pieces = "{}[]\",:-\\0FUu+\n ";
        for (int round = 0; round < 4000; round++)
        {
            var bytes = good.ToList();
            for (int edit = random.Next(1, 4); edit > 0; edit--)
            {
                int at = random.Next(bytes.Count);
                byte put = random.Next(4) == 0 ? (byte)random.Next(256) : (byte)pieces[random.Next(pieces.Length)];
                switch (random.Next(4))
                {
                    case 0: bytes.RemoveAt(at); break;
                    case 1: bytes.Insert(at, put); break;
                    case 2: bytes[at] = put; break;
                    default: bytes.InsertRange(at, "\\uD800"u8.ToArray()); break;
                }
            }
            try { MappingProfileReader.Read([.. bytes], "damaged"); }
            catch (MappingProfileException) { } // any other exception fails the test
        }
    }

    [Fact]
    public void Invalid_UTF8_is_refused_with_its_line()
    {
        byte[] json = Encoding.UTF8.GetBytes(MappingTest.Json(One).Replace("Test", "T#st"));
        int at = Array.IndexOf(json, (byte)'#');
        json[at] = 0xFF;

        string message = Error(json);

        Assert.Contains("not valid UTF-8", message);
        Assert.Contains($"line {json.Take(at).Count(b => b == '\n') + 1}", message);
    }

    [Theory]
    [InlineData("""{ "space": "unicode" }""", "neither glyphId nor legacyCode")]
    [InlineData("""{ "space": "legacyCode" }""", "needs maps")]
    [InlineData("""{ "space": "legacyCode", "maps": [] }""", "maps is empty")]
    [InlineData("""{ "space": "legacyCode", "maps": ["Raw!"] }""", "map name")]
    [InlineData("""{ "space": "legacyCode", "maps": ["raw", "raw"] }""", "listed twice")]
    [InlineData("""{ "space": "glyphId", "maps": ["raw"] }""", "belong to the space")]
    public void The_address_space_is_explicit(string source, string problem) =>
        Assert.Contains(problem, Error(MappingTest.Json(One, source: source)));

    [Fact]
    public void No_source_is_no_profile() =>
        Assert.Contains("source is missing",
            Error(MappingTest.Json(One).Replace("\"source\": { \"space\": \"glyphId\" },", "")));

    [Theory]
    [InlineData("""{ "codes": "0-FF", "to": "0" }, { "codes": "80-90", "to": "200" }""", "two segments convert")]
    [InlineData("""{ "codes": "0-1F", "to": "0" }, { "codes": "20-3F", "to": "10" }""", "two segments give")]
    [InlineData("""{ "codes": "0-FFFF", "to": "FFFFFF" }""", "past the largest glyph ID")]
    [InlineData("""{ "codes": "0-1F", "to": "40" }""", "no segment for code 41")]
    public void A_transform_is_one_to_one_and_covers_what_is_mapped(string segments, string problem)
    {
        string extra = $$"""
            "transform": { "name": "t", "segments": [{{segments}}] },
            """;

        Assert.Contains(problem, Error(MappingTest.Json(One, extra)));
    }

    [Fact]
    public void A_code_outside_a_legacy_map_is_out_of_range()
    {
        string json = MappingTest.Json("""{ "codes": "100", "unicode": "U+0100" }""",
            source: """{ "space": "legacyCode", "maps": ["raw"] }""");

        Assert.Contains("outside a legacy map", Error(json));
    }

    [Theory]
    [InlineData("\"width\": 0", "width must be")]
    [InlineData("\"glyphs\": 70000", "glyphs must be")]
    [InlineData("\"depth\": 1", "unknown property")]
    public void Expectations_are_bounded(string expected, string problem) =>
        Assert.Contains(problem, Error(MappingTest.Json(One, $"\"expected\": {{ {expected} }},")));

    [Theory]
    [InlineData("""{ "codes": "0-FFFFFF", "status": "reserved", "reason": "huge" }""")]
    [InlineData("""{ "codes": "0-10000", "unicode": "U+10000" }""")]
    [InlineData("""{ "codes": "0-FFFF", "status": "reserved", "reason": "a" }, { "codes": "10000", "status": "reserved", "reason": "b" }""")]
    [InlineData("""{ "codes": "0-FFFFFF", "except": ["1-FFFFFF"], "unicode": "U+0041" }""")]
    public void A_huge_range_is_refused_before_it_is_expanded(string entries)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();

        Assert.Contains("expands to more than", Error(MappingTest.Json(entries)));

        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 64 * 1024 * 1024);
    }

    [Fact]
    public void Oversized_and_deep_files_are_refused()
    {
        using var work = new Workspace();
        string big = work.File("big.tvmap.json", new byte[MappingProfileReader.MaxFileBytes + 1]);

        Assert.Contains("larger than 1 MiB", Assert.Throws<MappingProfileException>(() => MappingProfileReader.ReadFile(big)).Message);
        Assert.Contains("larger than 1 MiB", Error(new byte[MappingProfileReader.MaxFileBytes + 1]));
        Assert.Contains("not valid JSON", Error(new string('[', 64) + new string(']', 64)));
    }

    [Theory]
    [InlineData("name", MappingProfileReader.MaxName)]
    [InlineData("description", MappingProfileReader.MaxDescription)]
    public void Text_is_bounded_so_that_the_screens_show_it_whole(string key, int most)
    {
        string was = key == "name" ? "\"Test\"" : "\"A profile of a test.\"";

        Assert.NotNull(MappingTest.Read(MappingTest.Json(One).Replace(was, $"\"{new string('x', most)}\"")));
        Assert.Contains("longer than", Error(MappingTest.Json(One).Replace(was, $"\"{new string('x', most + 1)}\"")));
    }

    [Fact]
    public void A_missing_file_is_an_error_of_the_profile() => Assert.Contains("cannot be read",
        Assert.Throws<MappingProfileException>(() => MappingProfileReader.ReadFile("no-such.tvmap.json")).Message);

    // ── Inheritance ──────────────────────────────────────────────────────────

    private static string Child(string id, string parent, string entries, string extra = "") => $$"""
        { "schemaVersion": 1, "id": "{{id}}", "name": "Child", "description": "Derived.", "extends": "{{parent}}",{{extra}}
          "entries": [{{entries}}] }
        """;

    [Fact]
    public void A_user_profile_extends_a_built_in_one_and_changes_only_what_it_says()
    {
        using var work = new Workspace();
        string path = work.File("mine.tvmap.json", Encoding.UTF8.GetBytes(Child("mine", "atari8-international",
            """{ "codes": "04", "unicode": "U+00E7", "replaces": true }""")));

        MappingProfile mine = MappingProfileReader.ReadFile(path, MappingTest.Folder);

        Dictionary<int, MappingSlot> slots = mine.Slots.ToDictionary(slot => slot.Code);
        Assert.Equal((0xE7, "mine"), (slots[4].Scalar!.Value, slots[4].Rule.ProfileId));
        Assert.Equal(("atari8-standard", (int?)0x21), (slots['A'].Rule.ProfileId, slots['A'].Position));
        Assert.Equal(128, mine.Expected.Glyphs);
    }

    [Theory]
    [InlineData("""{ "codes": "41", "unicode": "U+0391" }""", "", "write \"replaces\": true")]
    [InlineData("""{ "codes": "1FF", "status": "reserved", "reason": "x", "replaces": true }""", "", "replaces nothing")]
    [InlineData("""{ "codes": "41", "unicode": "U+2502", "replaces": true }""", "", "alias collision")]
    [InlineData("""{ "codes": "41", "unicode": "U+0041", "replaces": true }""",
        """ "transform": { "name": "t", "segments": [{ "codes": "0-7F", "to": "0" }] },""", "cannot be changed")]
    public void An_override_is_explicit(string entry, string extra, string problem)
    {
        using var work = new Workspace();
        string path = work.File("mine.tvmap.json", Encoding.UTF8.GetBytes(Child("mine", "atari8-standard", entry, extra)));

        var error = Assert.Throws<MappingProfileException>(() => MappingProfileReader.ReadFile(path, MappingTest.Folder));

        Assert.Contains(problem, error.Message);
    }

    [Fact]
    public void Inheritance_loops_depth_paths_and_missing_parents_are_refused()
    {
        using var work = new Workspace();
        string entries = """{ "codes": "41", "unicode": "U+0041" }""";
        void Put(string id, string parent) =>
            work.File($"{id}.tvmap.json", Encoding.UTF8.GetBytes(Child(id, parent, entries)));
        Put("a", "b");
        Put("b", "a");
        Put("lost", "nobody");
        Put("escape", "../other");
        Put("self", "self");
        for (int i = 0; i < 7; i++) Put($"deep{i}", $"deep{i + 1}");

        string Of(string id) => Assert.Throws<MappingProfileException>(
            () => MappingProfileReader.ReadFile(work.At($"{id}.tvmap.json"), MappingTest.Folder)).Message;

        Assert.Contains("extends itself", Of("a"));
        Assert.Contains("extends itself", Of("self"));
        Assert.Contains("neither beside", Of("lost"));
        Assert.Contains("not a path", Of("escape"));
        Assert.Contains("levels of inheritance", Of("deep0"));
    }

    // ── Discovery ────────────────────────────────────────────────────────────

    [Fact]
    public void Discovery_does_not_depend_on_the_working_directory()
    {
        using var work = new Workspace();
        string was = Directory.GetCurrentDirectory();
        try
        {
            Directory.SetCurrentDirectory(work.Root);
            List<MappingChoice> found = new MappingCatalog().Discover();
            Assert.Equal(4, found.Count(choice => choice.Profile != null));
        }
        finally { Directory.SetCurrentDirectory(was); }
    }

    [Fact]
    public void One_bad_file_costs_no_other_profile()
    {
        using var work = new Workspace();
        work.File("good.tvmap.json", Encoding.UTF8.GetBytes(MappingTest.Json(One)));
        work.File("bad.tvmap.json", "{"u8.ToArray());
        work.File("not-a-profile.json", "{"u8.ToArray());

        List<MappingChoice> found = new MappingCatalog { Folder = work.Root }.Discover();

        Assert.Equal(2, found.Count);
        Assert.Null(found[0].Profile);
        Assert.Contains("bad.tvmap.json", found[0].Error);
        Assert.Equal("test", found[1].Profile!.Id);
    }

    [Fact]
    public void An_opened_file_stays_listed_and_is_read_again()
    {
        using var work = new Workspace();
        string path = work.File("any-name.json", Encoding.UTF8.GetBytes(MappingTest.Json(One)));
        var catalog = new MappingCatalog();

        catalog.Open(path);
        catalog.Open(path);
        Assert.Equal("Test", Assert.Single(catalog.Discover(), choice => !choice.BuiltIn).Profile!.Name);

        File.WriteAllText(path, MappingTest.Json(One).Replace("\"Test\"", "\"Edited\""));
        Assert.Equal("Edited", Assert.Single(catalog.Discover(), choice => !choice.BuiltIn).Profile!.Name);
    }

    [Fact]
    public void A_missing_folder_is_reported_and_leaves_Browse()
    {
        MappingChoice only = Assert.Single(new MappingCatalog { Folder = Path.Combine(Path.GetTempPath(), $"none-{Guid.NewGuid():N}") }.Discover());

        Assert.Null(only.Profile);
        Assert.Contains("Browse", only.Error);
    }

    [Fact]
    public void The_illustrative_profile_is_valid()
    {
        MappingProfile profile = MappingProfileReader.ReadFile(
            Synthetic.RepositoryFile("tools/TSharpVision.FontDesigner/Samples/illustrative.tvmap.json"));

        Assert.Equal(40, profile.Slots.Count);
        Assert.Equal("ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789 ",
            string.Concat(profile.Slots.Where(s => s.Scalar != null).Select(s => (char)s.Scalar!.Value)));
    }

    [Fact]
    public void Every_complete_example_of_the_documentation_is_valid()
    {
        string document = File.ReadAllText(Synthetic.RepositoryFile("docs/font-mapping-profiles.md")).ReplaceLineEndings("\n");
        string[] examples = [.. Regex.Matches(document, "```json\n(\\{\n.*?)```", RegexOptions.Singleline).Select(m => m.Groups[1].Value)];

        Assert.NotEmpty(examples);
        foreach (string example in examples)
        {
            MappingProfile read = MappingProfileReader.Read(Encoding.UTF8.GetBytes(example), "documentation",
                (id, _) => MappingTest.BuiltIn(id));
            Assert.NotEmpty(read.Slots);
        }
    }
}
