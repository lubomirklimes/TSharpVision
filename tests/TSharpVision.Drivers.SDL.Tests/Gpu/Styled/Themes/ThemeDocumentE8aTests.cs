using System.Text;
using System.Text.Json;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Themes;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-8a Checkpoint B: the theme document over the real loader and catalog. Every test works in its own temporary
/// themes directory; the repository's themes are only read (and a test proves they are never written).
/// </summary>
public sealed class ThemeDocumentE8aTests
{
    public static IEnumerable<object[]> DataThemes() => PackagedThemes.Ids.Select(id => new object[] { id });

    public static IEnumerable<object[]> EveryRepositoryTheme() =>
        Directory.GetDirectories(PackagedThemes.Directory).Select(d => new object[] { Path.GetFileName(d) });

    private static string FileOf(string folder) => Path.Combine(folder, StyledThemeLoader.FileName);

    private static string Json(string file) => File.ReadAllText(file);

    private static JsonElement Root(string file) => JsonDocument.Parse(File.ReadAllBytes(file)).RootElement.Clone();

    private static StyledTheme Resolved(string directory, string id)
    {
        StyledThemeEntry? entry = StyledThemeCatalog.Discover(directory).Find(id);
        Assert.True(entry is { IsValid: true }, string.Join("; ", entry?.Errors ?? ["not found"]));
        return entry!.Theme!;
    }

    private static StyledThemeDocument OpenCopy(ThemeTestFiles files, string id) =>
        StyledThemeDocument.Open(FileOf(files.Install(id)));

    private static StyledThemeDocumentException Refused(Action action) => Assert.Throws<StyledThemeDocumentException>(action);

    private static string OtherColour(string? current) => current == "#123456" ? "#654321" : "#123456";

    // ── Keys ─────────────────────────────────────────────────────────────────

    [Fact]
    public void The_keys_are_exactly_the_runtime_tables_and_the_schema()
    {
        JsonElement properties = Root(PackagedThemes.SchemaPath).GetProperty("properties");
        string[] schema = properties.GetProperty("colors").GetProperty("properties").EnumerateObject().Select(p => "colors." + p.Name)
            .Concat(properties.GetProperty("cellPalette").GetProperty("properties").EnumerateObject().Select(p => "cellPalette." + p.Name))
            .Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(schema, StyledThemeDocument.ColorKeys.Order(StringComparer.Ordinal));
        Assert.Equal(70, StyledThemeTokens.Colors.Length);
        Assert.Equal(70 + 16, StyledThemeDocument.ColorKeys.Count);
    }

    [Fact]
    public void Every_key_can_be_set_saved_reopened_and_resolved()
    {
        using var files = new ThemeTestFiles();
        var document = StyledThemeDocument.Create("every-key", "Every key", "", "modern-dark", null);
        var expected = new Dictionary<string, string>();
        int n = 0;
        foreach (string key in StyledThemeDocument.ColorKeys)
        {
            expected[key] = $"#{0x102030 + n++:X6}";
            Assert.True(document.SetColor(key, expected[key]), key);
        }
        document.SaveAs(files.Root, "every-key", "Every key");

        var reopened = StyledThemeDocument.Open(document.FilePath!);
        StyledTheme theme = Resolved(files.Root, "every-key");
        foreach ((string key, string value) in expected)
        {
            Assert.Equal(value, reopened.GetColor(key));
            Assert.True(reopened.IsOverridden(key), key);
            ThemeColorKey k = ThemeColorKeys.Require(key);
            Assert.Equal(value, k.Format(k.Get(theme)));
        }
    }

    [Fact]
    public void An_unknown_key_is_a_programming_error()
    {
        var document = StyledThemeDocument.Create("x", "X", "", "modern-light", null);
        Assert.Throws<ArgumentException>(() => document.GetColor("colors.noSuchToken"));
        Assert.Throws<ArgumentException>(() => document.SetColor("accent", "#000000"));
        Assert.Throws<ArgumentException>(() => document.ResetColor("cellPalette.orange"));
    }

    // ── New ──────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("modern-light")]
    [InlineData("modern-dark")]
    public void A_new_theme_is_a_clean_child_that_inherits_everything(string parent)
    {
        var document = StyledThemeDocument.Create("child", "Child", "", parent, null);
        Assert.True(document.IsDirty);
        Assert.Null(document.FilePath);
        Assert.Empty(document.Errors);
        StyledTheme theme = StyledTheme.FromId(parent)!;
        foreach (ThemeColorKey key in ThemeColorKeys.All)
        {
            Assert.False(document.IsOverridden(key.Key));
            Assert.Equal(key.Format(key.Get(theme)), document.GetColor(key.Key));
        }
    }

    [Theory]
    [InlineData("modern-light", "reserved")]
    [InlineData("classic", "reserved")]
    [InlineData("dark", "reserved")]
    [InlineData("Upper", "must be 1-48")]
    [InlineData("-lead", "must be 1-48")]
    [InlineData("../up", "must be 1-48")]
    [InlineData("a b", "must be 1-48")]
    [InlineData("", "id must be")]
    public void New_refuses_an_illegal_or_reserved_id(string id, string message) =>
        Assert.Contains(message, Refused(() => StyledThemeDocument.Create(id, "Name", "", "modern-light", null)).Message);

    [Fact]
    public void New_refuses_bad_names_and_bad_parents()
    {
        Assert.Contains("name", Refused(() => StyledThemeDocument.Create("x", "", "", "modern-light", null)).Message);
        Assert.Contains("name", Refused(() => StyledThemeDocument.Create("x", new string('n', 65), "", "modern-light", null)).Message);
        Assert.Contains("description", Refused(() => StyledThemeDocument.Create("x", "X", new string('d', 513), "modern-light", null)).Message);
        Assert.Contains("classic", Refused(() => StyledThemeDocument.Create("x", "X", "", "classic", null)).Message);
        Assert.Contains("not found", Refused(() => StyledThemeDocument.Create("x", "X", "", "fixture-bevel", null)).Message);
    }

    [Fact]
    public void New_takes_any_resolvable_external_parent_and_refuses_an_id_in_use()
    {
        using var files = new ThemeTestFiles();
        files.Install("fixture-bevel");
        files.Install("fixture-bevel-child");
        var document = StyledThemeDocument.Create("grandchild", "Grandchild", "", "fixture-bevel-child", files.Root);
        StyledTheme teal = Resolved(files.Root, "fixture-bevel-child");
        Assert.Equal($"#{teal.Accent >> 8:X6}", document.GetColor("colors.accent"));
        Assert.Contains("duplicate id",
            Refused(() => StyledThemeDocument.Create("fixture-bevel", "Again", "", "modern-light", files.Root)).Message);
    }

    [Fact]
    public void The_parent_list_always_has_both_built_ins_and_reports_invalid_folders()
    {
        Assert.Equal(["modern-light", "modern-dark"], StyledThemeDocument.ListBaseThemes(null).Select(t => t.Id));

        using var files = new ThemeTestFiles();
        files.Install("fixture-lights-dark");
        files.Theme("broken", "{");
        var list = StyledThemeDocument.ListBaseThemes(files.Root);
        Assert.Equal(["modern-light", "modern-dark", "fixture-lights-dark", "invalid:broken"], list.Select(t => t.Id));
        Assert.Contains("not valid JSON", Assert.Single(list[3].Errors));
    }

    // ── Override semantics ───────────────────────────────────────────────────

    [Fact]
    public void A_new_child_omits_values_that_return_to_the_parent()
    {
        var document = StyledThemeDocument.Create("child", "Child", "", "modern-dark", null);
        string inherited = document.GetInheritedColor("colors.accent")!;
        Assert.True(document.SetColor("colors.accent", inherited));
        Assert.False(document.IsOverridden("colors.accent"));
        Assert.True(document.SetColor("colors.accent", "#123456"));
        Assert.True(document.IsOverridden("colors.accent"));
        Assert.True(document.IsEdited("colors.accent"));
        Assert.True(document.SetColor("colors.accent", inherited.ToLowerInvariant()));
        Assert.False(document.IsOverridden("colors.accent"));
        Assert.False(document.IsEdited("colors.accent"));
    }

    [Fact]
    public void An_explicit_override_equal_to_the_parent_stays_until_it_is_reset()
    {
        using var files = new ThemeTestFiles();
        string accent = $"#{StyledTheme.Light.Accent >> 8:X6}";
        string folder = files.Theme("kept", ThemeTestFiles.Json("kept",
            extra: $$""" "colors": { "accent": "{{accent}}", "panel": "#010203" } """));
        var document = StyledThemeDocument.Open(FileOf(folder));
        Assert.True(document.IsOverridden("colors.accent"));

        Assert.True(document.SetColor("colors.panel", "#040506"));
        document.Save();
        Assert.Equal(accent, Root(FileOf(folder)).GetProperty("colors").GetProperty("accent").GetString());

        document.ResetColor("colors.accent");
        Assert.False(document.IsOverridden("colors.accent"));
        Assert.Equal(accent, document.GetColor("colors.accent"));
        document.Save();
        Assert.False(Root(FileOf(folder)).GetProperty("colors").TryGetProperty("accent", out _));
    }

    [Fact]
    public void Returning_to_the_saved_value_is_clean_and_keeps_the_files_spelling()
    {
        using var files = new ThemeTestFiles();
        string folder = files.Theme("spelling", ThemeTestFiles.Json("spelling", extra: """ "colors": { "accent": "#a1b2c3" } """));
        var document = StyledThemeDocument.Open(FileOf(folder));
        Assert.True(document.SetColor("colors.accent", "#000000"));
        Assert.True(document.IsDirty);
        Assert.True(document.SetColor("colors.accent", "#A1B2C3"));
        Assert.False(document.IsDirty);
        Assert.True(document.SetColor("colors.panel", "#000001"));
        document.Save();
        Assert.Contains("#a1b2c3", Json(FileOf(folder)));
    }

    [Fact]
    public void Removing_the_last_override_removes_the_section()
    {
        using var files = new ThemeTestFiles();
        string folder = files.Theme("last", ThemeTestFiles.Json("last", extra: """ "cellPalette": { "blue": "#000080" } """));
        var document = StyledThemeDocument.Open(FileOf(folder));
        document.ResetColor("cellPalette.blue");
        document.Save();
        Assert.False(Root(FileOf(folder)).TryGetProperty("cellPalette", out _));
    }

    [Fact]
    public void Revert_restores_the_file_as_read()
    {
        using var files = new ThemeTestFiles();
        var document = OpenCopy(files, "fixture-lights");
        string accent = document.GetColor("colors.accent")!, name = document.Name;
        Assert.True(document.SetColor("colors.accent", "#010101"));
        document.Name = "Other";
        document.Revert();
        Assert.False(document.IsDirty);
        Assert.Equal((accent, name), (document.GetColor("colors.accent"), document.Name));
    }

    [Theory]
    [InlineData("colors.accent", "123456")]
    [InlineData("colors.accent", "#12345")]
    [InlineData("colors.accent", "#1234567")]
    [InlineData("colors.accent", "#12345G")]
    [InlineData("colors.accent", " #123456")]
    [InlineData("colors.accent", "#123456 ")]
    [InlineData("colors.accent", "red")]
    [InlineData("colors.accent", "")]
    [InlineData("cellPalette.blue", "#123456FF")]
    [InlineData("cellPalette.blue", "#12345")]
    public void An_invalid_colour_is_refused_and_not_repaired(string key, string value)
    {
        var document = StyledThemeDocument.Create("x", "X", "", "modern-light", null);
        string? before = document.GetColor(key);
        Assert.False(document.SetColor(key, value));
        Assert.Equal(before, document.GetColor(key));
        Assert.False(document.IsOverridden(key));
    }

    [Fact]
    public void Token_colours_may_have_alpha_and_opaque_ones_are_written_as_rgb()
    {
        using var files = new ThemeTestFiles();
        var document = StyledThemeDocument.Create("alpha", "Alpha", "", "modern-light", null);
        Assert.True(document.SetColor("colors.focusRing", "#11223344"));
        Assert.True(document.SetColor("colors.accent", "#445566FF"));
        document.SaveAs(files.Root, "alpha", "Alpha");
        JsonElement colours = Root(document.FilePath!).GetProperty("colors");
        Assert.Equal("#11223344", colours.GetProperty("focusRing").GetString());
        Assert.Equal("#445566", colours.GetProperty("accent").GetString());
    }

    // ── Writer ───────────────────────────────────────────────────────────────

    [Fact]
    public void A_child_is_written_as_a_minimal_delta_in_canonical_order_whatever_the_edit_order()
    {
        using var files = new ThemeTestFiles();
        var first = StyledThemeDocument.Create("delta", "Delta", "About it", "modern-dark", null);
        first.SetColor("cellPalette.white", "#FEFEFE");
        first.SetColor("colors.link", "#99CCFF");
        first.SetColor("cellPalette.blue", "#102040");
        first.SetColor("colors.accent", "#336699");
        first.SaveAs(Path.Combine(files.Root, "one"), "delta", "Delta");

        var second = StyledThemeDocument.Create("delta", "Delta", "About it", "modern-dark", null);
        second.SetColor("colors.accent", "#336699");
        second.SetColor("cellPalette.blue", "#102040");
        second.SetColor("colors.link", "#99CCFF");
        second.SetColor("cellPalette.white", "#FEFEFE");
        second.SaveAs(Path.Combine(files.Root, "two"), "delta", "Delta");

        const string expected = """
            {
              "schemaVersion": 1,
              "id": "delta",
              "name": "Delta",
              "description": "About it",
              "baseTheme": "modern-dark",
              "colors": {
                "accent": "#336699",
                "link": "#99CCFF"
              },
              "cellPalette": {
                "blue": "#102040",
                "white": "#FEFEFE"
              }
            }
            """;
        Assert.Equal(expected.ReplaceLineEndings("\n") + "\n", Json(first.FilePath!));
        Assert.Equal(Json(first.FilePath!), Json(second.FilePath!));
    }

    [Theory]
    [MemberData(nameof(DataThemes))]
    public void One_edit_of_a_data_theme_changes_exactly_one_line(string id)
    {
        using var files = new ThemeTestFiles();
        var document = OpenCopy(files, id);
        string[] before = File.ReadAllLines(document.FilePath!);
        Assert.True(document.SetColor("colors.accent", OtherColour(document.GetColor("colors.accent"))));
        document.Save();
        string[] after = File.ReadAllLines(document.FilePath!);
        Assert.Equal(before.Length, after.Length);
        Assert.Contains("\"accent\"", Assert.Single(after.Where((line, i) => line != before[i])));
    }

    [Theory]
    [MemberData(nameof(EveryRepositoryTheme))]
    public void An_edit_drops_nothing_outside_the_editor_and_changes_no_other_value(string id)
    {
        using var files = new ThemeTestFiles();
        foreach (string folder in Directory.GetDirectories(PackagedThemes.Directory)) files.Install(Path.GetFileName(folder));
        string file = FileOf(Path.Combine(files.Root, id));
        JsonElement before = Root(file);
        StyledTheme original = Resolved(files.Root, id);

        var document = StyledThemeDocument.Open(file);
        string colour = OtherColour(document.GetColor("colors.accent"));
        Assert.True(document.SetColor("colors.accent", colour));
        document.Save();

        JsonElement after = Root(file);
        foreach (string section in new[] { "$schema", "schemaVersion", "id", "name", "description", "baseTheme", "appearance", "cellPalette", "metrics", "decoration", "typography", "assets" })
        {
            Assert.Equal(before.TryGetProperty(section, out JsonElement b), after.TryGetProperty(section, out JsonElement a));
            if (b.ValueKind != JsonValueKind.Undefined) Assert.True(JsonElement.DeepEquals(b, a), section);
        }
        Assert.True(ThemeColorKeys.Require("colors.accent").TryParse(colour, out uint rgba));
        Assert.Equal(original with { Accent = rgba }, Resolved(files.Root, id));
    }

    [Theory]
    [MemberData(nameof(DataThemes))]
    public void Open_reports_each_data_theme_exactly_as_the_runtime_resolves_it(string id)
    {
        using var files = new ThemeTestFiles();
        var document = OpenCopy(files, id);
        Assert.False(document.IsDirty);
        Assert.Empty(document.Errors);
        StyledTheme theme = Resolved(files.Root, id);
        foreach (ThemeColorKey key in ThemeColorKeys.All)
        {
            Assert.Equal(key.Format(key.Get(theme)), document.GetColor(key.Key));
            Assert.True(document.IsOverridden(key.Key), key.Key);
        }
    }

    [Theory]
    [MemberData(nameof(DataThemes))]
    public void Save_without_edits_writes_nothing(string id)
    {
        using var files = new ThemeTestFiles();
        var document = OpenCopy(files, id);
        byte[] before = File.ReadAllBytes(document.FilePath!);
        var stamp = new DateTime(2020, 1, 2, 3, 4, 6, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(document.FilePath!, stamp);
        document.Save();
        Assert.Equal(before, File.ReadAllBytes(document.FilePath!));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(document.FilePath!));
    }

    [Theory]
    [MemberData(nameof(DataThemes))]
    public void An_edit_undone_by_hand_saves_byte_identical(string id)
    {
        using var files = new ThemeTestFiles();
        var document = OpenCopy(files, id);
        byte[] original = File.ReadAllBytes(document.FilePath!);
        string accent = document.GetColor("colors.accent")!;
        document.SetColor("colors.accent", OtherColour(accent));
        document.Save();
        document.SetColor("colors.accent", accent);
        document.Save();
        Assert.Equal(original, File.ReadAllBytes(document.FilePath!));
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void Line_endings_and_number_spelling_are_kept(string newLine)
    {
        using var files = new ThemeTestFiles();
        string json = """
            {
              "schemaVersion": 1,
              "id": "format",
              "name": "Format",
              "baseTheme": "modern-light",
              "metrics": {
                "controlRadius": 3.50
              }
            }
            """.ReplaceLineEndings(newLine) + newLine;
        var document = StyledThemeDocument.Open(FileOf(files.Theme("format", json)));
        document.SetColor("colors.accent", "#101010");
        document.Save();
        string saved = Json(document.FilePath!);
        Assert.Contains("\"controlRadius\": 3.50", saved);
        Assert.Equal(saved.ReplaceLineEndings(newLine), saved);
        Assert.True(saved.IndexOf("\"colors\"", StringComparison.Ordinal) < saved.IndexOf("\"metrics\"", StringComparison.Ordinal));
    }

    [Fact]
    public void Comments_open_with_a_warning_and_survive_until_a_change_is_saved()
    {
        using var files = new ThemeTestFiles();
        string folder = files.Theme("notes", """
            {
              // a note
              "schemaVersion": 1, "id": "notes", "name": "Notes", "baseTheme": "modern-light",
            }
            """);
        var document = StyledThemeDocument.Open(FileOf(folder));
        Assert.Contains(document.Warnings, w => w.Contains("comments"));
        document.Save();
        Assert.Contains("a note", Json(FileOf(folder)));
        document.SetColor("colors.accent", "#000000");
        document.Save();
        Assert.DoesNotContain("a note", Json(FileOf(folder)));
        Assert.DoesNotContain(document.Warnings, w => w.Contains("comments"));
    }

    [Fact]
    public void Text_outside_ascii_round_trips()
    {
        using var files = new ThemeTestFiles();
        var document = StyledThemeDocument.Create("unicode", "Příliš žluťoučký", "Kůň \"úpěl\" \\ ódy", "modern-light", null);
        document.SaveAs(files.Root, "unicode", document.Name);
        var reopened = StyledThemeDocument.Open(document.FilePath!);
        Assert.Equal(("Příliš žluťoučký", "Kůň \"úpěl\" \\ ódy"), (reopened.Name, reopened.Description));
        Assert.Contains("Příliš", Json(document.FilePath!));
    }

    // ── Metadata and parent ──────────────────────────────────────────────────

    [Fact]
    public void Invalid_metadata_is_shown_and_blocks_saving_without_being_repaired()
    {
        using var files = new ThemeTestFiles();
        var document = OpenCopy(files, "fixture-lights-dark");
        byte[] before = File.ReadAllBytes(document.FilePath!);
        document.Name = "";
        Assert.Contains(document.Errors, e => e.Contains("name"));
        Assert.Equal("", document.Name);
        Refused(document.Save);
        Assert.True(document.IsDirty);
        Assert.Equal(before, File.ReadAllBytes(document.FilePath!));
    }

    [Fact]
    public void Name_and_description_are_written_and_an_empty_description_is_removed()
    {
        using var files = new ThemeTestFiles();
        var document = OpenCopy(files, "fixture-lights-dark");
        document.Name = "My Mac";
        document.Description = "";
        document.Save();
        JsonElement root = Root(document.FilePath!);
        Assert.Equal("My Mac", root.GetProperty("name").GetString());
        Assert.False(root.TryGetProperty("description", out _));
    }

    [Fact]
    public void The_id_is_editable_only_before_the_first_save()
    {
        using var files = new ThemeTestFiles();
        var document = StyledThemeDocument.Create("first", "First", "", "modern-light", null);
        document.SetId("second");
        Assert.Equal("second", document.Id);
        document.SetId("modern-dark");
        Assert.Contains(document.Errors, e => e.Contains("reserved"));
        document.SetId("second");
        document.SaveAs(files.Root, "second", "Second");
        Assert.Contains("Save As", Refused(() => document.SetId("third")).Message);
        Assert.Equal("second", document.Id);
    }

    [Fact]
    public void Changing_the_parent_keeps_overrides_and_changes_what_is_inherited()
    {
        using var files = new ThemeTestFiles();
        var document = StyledThemeDocument.Create("child", "Child", "", "modern-light", null);
        document.SetColor("colors.accent", "#123456");
        document.SetBaseTheme("modern-dark");
        Assert.Equal("#123456", document.GetColor("colors.accent"));
        Assert.Equal($"#{StyledTheme.Dark.Panel >> 8:X6}", document.GetColor("colors.panel"));
        document.SaveAs(files.Root, "child", "Child");
        Assert.Equal("modern-dark", Root(document.FilePath!).GetProperty("baseTheme").GetString());
    }

    [Fact]
    public void A_missing_self_or_cyclic_parent_is_refused_and_changes_nothing()
    {
        using var files = new ThemeTestFiles();
        string top = files.Theme("top", ThemeTestFiles.Json("top"));
        files.Theme("middle", ThemeTestFiles.Json("middle", baseTheme: "top"));
        files.Theme("bottom", ThemeTestFiles.Json("bottom", baseTheme: "middle"));
        var document = StyledThemeDocument.Open(FileOf(top));
        foreach (string parent in new[] { "nowhere", "top", "middle", "bottom", "classic" })
        {
            Refused(() => document.SetBaseTheme(parent));
            Assert.Equal("modern-light", document.BaseThemeId);
            Assert.False(document.IsDirty);
        }
    }

    [Fact]
    public void A_save_that_would_make_a_dependent_theme_too_deep_is_refused()
    {
        using var files = new ThemeTestFiles();
        string parent = "modern-light";
        for (int i = 1; i < StyledThemeCatalog.MaxInheritanceDepth; i++)
        {
            files.Theme($"level-{i}", ThemeTestFiles.Json($"level-{i}", baseTheme: parent));
            parent = $"level-{i}";
        }
        string middle = files.Theme("middle", ThemeTestFiles.Json("middle"));
        files.Theme("leaf", ThemeTestFiles.Json("leaf", baseTheme: "middle"));
        var document = StyledThemeDocument.Open(FileOf(middle));
        document.SetBaseTheme(parent); // valid for itself, one level too deep for its child
        Assert.Contains("invalidate theme 'leaf'", Refused(document.Save).Message);
        Assert.True(document.IsDirty);
    }

    // ── Open ─────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("""{ "schemaVersion": 1, """, "not valid JSON")]
    [InlineData("""{ "schemaVersion": 1, "id": "bad", "name": "Bad", "baseTheme": "nowhere" }""", "not found")]
    [InlineData("""{ "schemaVersion": 1, "id": "bad", "name": "Bad", "baseTheme": "modern-light", "colours": {} }""", "unknown key")]
    [InlineData("""{ "schemaVersion": 2, "id": "bad", "name": "Bad", "baseTheme": "modern-light" }""", "unsupported schemaVersion")]
    [InlineData("""{ "schemaVersion": 1, "id": "bad", "name": "Bad", "baseTheme": "modern-light", "colors": { "acent": "#000000" } }""", "unknown color token")]
    [InlineData("""{ "schemaVersion": 1, "id": "bad", "name": "Bad", "baseTheme": "modern-light", "colors": { "accent": "blue" } }""", "expected")]
    [InlineData("""{ "schemaVersion": 1, "id": "bad", "name": "Bad", "baseTheme": "modern-light", "cellPalette": { "orange": "#000000" } }""", "unknown cell color")]
    [InlineData("""{ "schemaVersion": 1, "id": "bad", "name": "Bad", "baseTheme": "modern-light", "decoration": { "corners": "wavy" } }""", "expected one of")]
    [InlineData("""{ "schemaVersion": 1, "id": "bad", "name": "Bad", "baseTheme": "modern-light", "metrics": { "controlRadius": 9999 } }""", "expected a number")]
    [InlineData("""{ "schemaVersion": 1, "id": "bad", "name": "Bad", "baseTheme": "bad" }""", "cycle")]
    [InlineData("""{ "schemaVersion": 1, "id": "bad", "name": "Bad", "baseTheme": "modern-light", "assets": { "logo": { "path": "missing.png" } } }""", "not found")]
    [InlineData("""{ "schemaVersion": 1, "id": "bad", "name": "Bad", "baseTheme": "modern-light", "assets": { "logo": { "path": "../out.png" } } }""", "..")]
    [InlineData("""{ "schemaVersion": 1, "id": "bad", "name": "Bad", "baseTheme": "modern-light", "colors": { "accent": "#000000", "accent": "#FFFFFF" } }""", "repeats the key 'colors.accent'")]
    [InlineData("""{ "schemaVersion": 1, "id": "bad", "name": "One", "name": "Two", "baseTheme": "modern-light" }""", "repeats the key 'name'")]
    public void Open_explains_what_is_wrong(string json, string message)
    {
        using var files = new ThemeTestFiles();
        string file = FileOf(files.Theme("bad", json));
        StyledThemeDocumentException error = Refused(() => StyledThemeDocument.Open(file));
        Assert.Contains(message, error.Message);
        Assert.NotEmpty(error.Errors);
        Assert.Equal(json, Json(file));
    }

    [Fact]
    public void Open_refuses_duplicates_wrong_names_missing_files_and_oversized_files()
    {
        using var files = new ThemeTestFiles();
        string one = files.Theme("one", ThemeTestFiles.Json("twin"));
        string two = files.Theme("two", ThemeTestFiles.Json("twin"));
        Assert.Contains("duplicate id", Refused(() => StyledThemeDocument.Open(FileOf(one))).Message);
        Assert.Contains("duplicate id", Refused(() => StyledThemeDocument.Open(FileOf(two))).Message);

        files.WriteFile("one", "other.json", "{}"u8.ToArray());
        Assert.Contains("theme.json", Refused(() => StyledThemeDocument.Open(Path.Combine(one, "other.json"))).Message);
        Assert.Contains("cannot read", Refused(() => StyledThemeDocument.Open(FileOf(Path.Combine(files.Root, "gone")))).Message);

        string big = files.Theme("big", ThemeTestFiles.Json("big") + new string(' ', StyledThemeLoader.MaxThemeFileBytes));
        Assert.Contains("larger than", Refused(() => StyledThemeDocument.Open(FileOf(big))).Message);

        string hidden = files.Theme(".hidden", ThemeTestFiles.Json("hidden"));
        Assert.Contains("would not find", Refused(() => StyledThemeDocument.Open(FileOf(hidden))).Message);
    }

    [Fact]
    public void Open_refuses_a_locked_file()
    {
        if (!OperatingSystem.IsWindows()) return; // mandatory locks are a Windows behaviour
        using var files = new ThemeTestFiles();
        string file = FileOf(files.Theme("locked", ThemeTestFiles.Json("locked")));
        using var hold = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Contains("cannot read", Refused(() => StyledThemeDocument.Open(file)).Message);
    }

    [Fact]
    public void Text_that_is_not_utf8_is_an_error_not_a_crash()
    {
        using var files = new ThemeTestFiles();
        // An editor that saved ANSI: 0x9A is 's with caron' in Windows-1250 and not UTF-8.
        string folder = files.Folder("ansi");
        File.WriteAllBytes(FileOf(folder), Encoding.Latin1.GetBytes(ThemeTestFiles.Json("ansi", name: "Kr\u009Asn\u00FD")));
        string escaped = files.Theme("surrogate", ThemeTestFiles.Json("surrogate", name: "\\uD800"));

        Assert.All(StyledThemeCatalog.Discover(files.Root).Entries.Where(e => e.Source == StyledThemeSource.External),
            e => Assert.False(e.IsValid));
        Assert.Contains("text", Refused(() => StyledThemeDocument.Open(FileOf(folder))).Message);
        Assert.Contains("text", Refused(() => StyledThemeDocument.Open(FileOf(escaped))).Message);
    }

    [Fact]
    public void An_ansi_comment_does_not_stop_editing()
    {
        using var files = new ThemeTestFiles();
        string folder = files.Folder("note");
        string json = "/* pozn\u00E1mka */ " + ThemeTestFiles.Json("note");
        File.WriteAllBytes(FileOf(folder), Encoding.Latin1.GetBytes(json));
        if (!StyledThemeLoader.Load(folder).IsValid) return; // refused by the runtime: refused here, see above
        var document = StyledThemeDocument.Open(FileOf(folder));
        document.SetColor("colors.accent", "#010203");
        document.Save();
        Assert.Equal("#010203", StyledThemeDocument.Open(FileOf(folder)).GetColor("colors.accent"));
    }

    [Fact]
    public void A_byte_order_mark_is_treated_exactly_as_the_runtime_treats_it()
    {
        using var files = new ThemeTestFiles();
        string folder = files.Folder("marked");
        File.WriteAllText(FileOf(folder), ThemeTestFiles.Json("marked"), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        if (StyledThemeLoader.Load(folder).IsValid) Assert.Empty(StyledThemeDocument.Open(FileOf(folder)).Errors);
        else Assert.Contains("not valid JSON", Refused(() => StyledThemeDocument.Open(FileOf(folder))).Message);
    }

    [Fact]
    public void Validation_is_the_runtimes_including_the_contrast_warnings()
    {
        var document = StyledThemeDocument.Create("faint", "Faint", "", "modern-light", null);
        Assert.Empty(document.Warnings);
        document.SetColor("colors.text", document.GetColor("colors.panel")!);
        Assert.Contains(document.Warnings, w => w.StartsWith("low contrast: text on panel", StringComparison.Ordinal));
        Assert.Empty(document.Errors); // a warning does not block
    }

    // ── Save: atomic, never over someone else's change ───────────────────────

    [Theory]
    [InlineData("fixture-lined")]
    [AtariInlineData("atari-st-gem")]
    public void A_failed_write_leaves_the_file_whole_the_document_dirty_and_the_path_valid(string lined)
    {
        using var files = new ThemeTestFiles();
        var document = OpenCopy(files, lined);
        string file = document.FilePath!;
        byte[] before = File.ReadAllBytes(file);
        document.SetColor("colors.accent", OtherColour(document.GetColor("colors.accent")));
        File.SetAttributes(file, FileAttributes.ReadOnly);
        try
        {
            Assert.Contains("read-only", Refused(document.Save).Message);
            Assert.True(document.IsDirty);
            Assert.Equal(file, document.FilePath);
            Assert.Equal(before, File.ReadAllBytes(file));
        }
        finally { File.SetAttributes(file, FileAttributes.Normal); }
        document.Save();
        Assert.False(document.IsDirty);
    }

    [Theory]
    [InlineData("fixture-lined")]
    [AtariInlineData("atari-st-gem")]
    public void A_failed_replace_leaves_no_temporary_file(string lined)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var files = new ThemeTestFiles();
        var document = OpenCopy(files, lined);
        string file = document.FilePath!;
        byte[] before = File.ReadAllBytes(file);
        string folder = Path.GetDirectoryName(file)!;
        // TV20e-8b-2: the folder also holds the theme's font (or other assets); no file may appear.
        string[] entries = Directory.GetFileSystemEntries(folder).Order(StringComparer.Ordinal).ToArray();
        byte[][] contents = entries.Select(File.ReadAllBytes).ToArray();
        document.SetColor("colors.accent", OtherColour(document.GetColor("colors.accent")));
        // Readable, but not replaceable (no delete sharing): the move fails after the temporary file was written.
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Contains("cannot save", Refused(document.Save).Message);
        Assert.True(document.IsDirty);
        Assert.Equal(before, File.ReadAllBytes(file));
        Assert.Equal(entries, Directory.GetFileSystemEntries(folder).Order(StringComparer.Ordinal));
        Assert.Equal(contents, entries.Select(File.ReadAllBytes));
    }

    [Fact]
    public void Save_never_overwrites_a_change_made_on_disk()
    {
        using var files = new ThemeTestFiles();
        string folder = files.Theme("shared", ThemeTestFiles.Json("shared"));
        var document = StyledThemeDocument.Open(FileOf(folder));
        document.SetColor("colors.accent", "#101010");
        string other = ThemeTestFiles.Json("shared", name: "Changed elsewhere");
        files.Theme("shared", other);
        Assert.Contains("changed on disk", Refused(document.Save).Message);
        Assert.Contains("changed on disk", Refused(() => document.ReadSavedFiles()).Message);
        Assert.Equal(other, Json(FileOf(folder)));
        Assert.True(document.IsDirty);
    }

    [Fact]
    public void Save_revalidates_against_the_folders_as_they_are_now()
    {
        using var files = new ThemeTestFiles();
        files.Install("fixture-bevel");
        string child = files.Theme("child", ThemeTestFiles.Json("child", baseTheme: "fixture-bevel"));
        var document = StyledThemeDocument.Open(FileOf(child));
        document.SetColor("colors.accent", "#101010");
        files.Uninstall("fixture-bevel");
        Assert.Contains("not found", Refused(document.Save).Message);
        Assert.True(document.IsDirty);
    }

    [Fact]
    public void Save_of_an_unsaved_theme_asks_for_save_as()
    {
        var document = StyledThemeDocument.Create("new-one", "New", "", "modern-light", null);
        Assert.Contains("Save As", Refused(document.Save).Message);
        Assert.Contains("save the theme first", Refused(() => document.ReadSavedFiles()).Message);
    }

    // ── Save As ──────────────────────────────────────────────────────────────

    [Fact]
    public void Save_as_creates_the_folder_and_leaves_the_source_alone()
    {
        using var files = new ThemeTestFiles();
        var document = OpenCopy(files, "fixture-lights-dark");
        string source = document.FilePath!;
        byte[] before = File.ReadAllBytes(source);
        document.SetColor("colors.accent", OtherColour(document.GetColor("colors.accent")));
        string target = Path.Combine(files.Root, "mine", "themes");
        document.SaveAs(target, "my-mac", "My Mac");

        Assert.Equal(Path.Combine(target, "my-mac", "theme.json"), document.FilePath);
        Assert.Equal(("my-mac", "My Mac", false), (document.Id, document.Name, document.IsDirty));
        Assert.Equal(before, File.ReadAllBytes(source));
        Assert.Equal([Path.Combine(target, "my-mac")], Directory.GetDirectories(target));
        Assert.Equal("my-mac", Resolved(target, "my-mac").Id);
    }

    [Fact]
    public void Save_as_copies_the_logo_and_bundled_fonts_with_relative_paths()
    {
        using var files = new ThemeTestFiles();
        byte[] logo = ThemeTestFiles.Png(4, 3), font = ThemeTestFiles.FakeFont();
        files.WriteFile("branded", "img/logo.png", logo);
        files.WriteFile("branded", "fonts/Brand.ttf", font);
        files.WriteFile("branded", "unrelated.txt", "x"u8.ToArray());
        string folder = files.Theme("branded", ThemeTestFiles.Json("branded", extra: """
            "typography": { "uiFont": "fonts/Brand.ttf" }, "assets": { "logo": { "path": "img/logo.png", "opacity": 0.5 } }
            """));
        var document = StyledThemeDocument.Open(FileOf(folder));
        string target = Path.Combine(files.Root, "target");
        document.SaveAs(target, "copy", "Copy");

        string copy = Path.Combine(target, "copy");
        Assert.Equal(logo, File.ReadAllBytes(Path.Combine(copy, "img", "logo.png")));
        Assert.Equal(font, File.ReadAllBytes(Path.Combine(copy, "fonts", "Brand.ttf")));
        Assert.False(File.Exists(Path.Combine(copy, "unrelated.txt")));
        StyledTheme theme = Resolved(target, "copy");
        Assert.Equal(0.5f, theme.Logo!.Opacity);
        Assert.Equal(Path.Combine(copy, "fonts", "Brand.ttf"), theme.Typography.RegularPath);
        Assert.Equal(["copy/fonts/Brand.ttf", "copy/img/logo.png", "copy/theme.json"], document.ReadSavedFiles().Keys);
    }

    [Fact]
    public void Save_as_refuses_collisions_and_leaves_the_document_as_it_was()
    {
        using var files = new ThemeTestFiles();
        files.Install("fixture-bevel");
        files.Folder("occupied");
        files.Theme("elsewhere", ThemeTestFiles.Json("claimed"));
        var document = StyledThemeDocument.Create("fresh", "Fresh", "", "modern-light", null);
        document.SetColor("colors.accent", "#010203");

        foreach ((string id, string message) in new[]
                 {
                     ("fixture-bevel", "duplicate id"), ("claimed", "duplicate id"), ("occupied", "already exists"),
                     ("modern-light", "reserved"), ("Bad Id", "must be 1-48"), ("../up", "must be 1-48"), ("con", "device name"),
                 })
        {
            Assert.Contains(message, Refused(() => document.SaveAs(files.Root, id, "Fresh")).Message);
            Assert.Null(document.FilePath);
            Assert.Equal("fresh", document.Id);
        }
        Assert.Contains("full path", Refused(() => document.SaveAs("relative", "fresh", "Fresh")).Message);
        Assert.Contains("is a theme folder",
            Refused(() => document.SaveAs(Path.Combine(files.Root, "fixture-bevel"), "fresh", "Fresh")).Message);
        Assert.Equal("#010203", document.GetColor("colors.accent"));
    }

    [Fact]
    public void Save_as_copies_missing_parents_only_when_asked()
    {
        using var files = new ThemeTestFiles();
        files.Install("fixture-bevel");
        var document = OpenCopy(files, "fixture-bevel-child");
        string target = Path.Combine(files.Root, "target");
        Assert.Equal(["fixture-bevel"], document.GetMissingBaseThemes(target));
        Assert.Contains("lacks the base theme", Refused(() => document.SaveAs(target, "teal", "Teal")).Message);
        Assert.False(Directory.Exists(target));

        StyledTheme expected = Resolved(files.Root, "fixture-bevel-child");
        document.SaveAs(target, "teal", "Teal", copyMissingBaseThemes: true);
        Assert.Equal(File.ReadAllBytes(FileOf(Path.Combine(files.Root, "fixture-bevel"))),
            File.ReadAllBytes(FileOf(Path.Combine(target, "fixture-bevel"))));
        Assert.True(StyledThemeDocument.SameAppearance(expected, Resolved(target, "teal")));
        Assert.Empty(document.GetMissingBaseThemes(target));
    }

    [Fact]
    public void Save_as_refuses_a_different_parent_under_the_same_id()
    {
        using var files = new ThemeTestFiles();
        files.Install("fixture-bevel");
        var document = OpenCopy(files, "fixture-bevel-child");
        string target = Path.Combine(files.Root, "target");
        Directory.CreateDirectory(Path.Combine(target, "fixture-bevel"));
        File.WriteAllText(FileOf(Path.Combine(target, "fixture-bevel")), ThemeTestFiles.Json("fixture-bevel"));

        Assert.Contains("differs", Refused(() => document.SaveAs(target, "teal", "Teal", copyMissingBaseThemes: true)).Message);
        Assert.Equal([Path.Combine(target, "fixture-bevel")], Directory.GetDirectories(target)); // nothing half made
        Assert.Equal("fixture-bevel-child", document.Id);
    }

    [Fact]
    public void Save_as_respects_the_folder_limit()
    {
        using var files = new ThemeTestFiles();
        for (int i = 0; i < StyledThemeCatalog.MaxThemes; i++) files.Folder($"f{i:00}");
        var document = StyledThemeDocument.Create("late", "Late", "", "modern-light", null);
        Assert.Contains("at most", Refused(() => document.SaveAs(files.Root, "late", "Late")).Message);
    }

    [Fact]
    public void A_linked_theme_or_asset_folder_is_refused()
    {
        using var files = new ThemeTestFiles();
        string real = files.Theme("real", ThemeTestFiles.Json("real"));
        string link = Path.Combine(files.Root, "linked");
        try { Directory.CreateSymbolicLink(link, real); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; } // links need a privilege here
        try { Assert.Contains("link", Refused(() => StyledThemeDocument.Open(FileOf(link))).Message); }
        finally { Directory.Delete(link); }
    }

    // ── Preview files ────────────────────────────────────────────────────────

    [Fact]
    public void Saved_files_are_the_theme_and_its_parents_without_unsaved_edits()
    {
        using var files = new ThemeTestFiles();
        files.Install("fixture-bevel");
        files.Install("fixture-lights"); // unrelated
        var document = OpenCopy(files, "fixture-bevel-child");
        byte[] saved = File.ReadAllBytes(document.FilePath!);
        document.SetColor("colors.accent", "#FF00FF");
        IReadOnlyDictionary<string, byte[]> copy = document.ReadSavedFiles();
        Assert.Equal(["fixture-bevel-child/theme.json", "fixture-bevel/theme.json"], copy.Keys);
        Assert.Equal(saved, copy["fixture-bevel-child/theme.json"]);
    }

    // ── End to end ───────────────────────────────────────────────────────────

    [Fact]
    public void Authoring_round_trip_resolves_to_exactly_the_edited_model_at_every_step()
    {
        using var files = new ThemeTestFiles();
        var document = StyledThemeDocument.Create("ocean", "Ocean", "Deep blue", "modern-dark", null);
        Assert.True(document.SetColor("colors.accent", "#136A8A"));
        Assert.True(document.SetColor("cellPalette.cyan", "#1FA0B0"));
        document.SaveAs(files.Root, "ocean", "Ocean");

        StyledTheme expected = StyledTheme.Dark with
        {
            Id = "ocean", Name = "Ocean", Description = "Deep blue", Source = StyledThemeSource.External, BaseId = "modern-dark",
            Accent = 0x136A8AFF,
            CellPalette = StyledTheme.Dark.CellPalette.With(new Dictionary<int, uint> { [3] = 0x1FA0B0 }),
        };
        Assert.Equal(expected, Resolved(files.Root, "ocean"));

        var target = new ThemeTestFiles.Target();
        var manager = new StyledThemeManager(target, files.Root);
        Assert.True(manager.Apply("ocean").Success);
        Assert.Equal(expected, target.Applied[^1]);

        var reopened = StyledThemeDocument.Open(document.FilePath!);
        Assert.Equal(("#136A8A", "#1FA0B0"), (reopened.GetColor("colors.accent"), reopened.GetColor("cellPalette.cyan")));
        Assert.True(reopened.SetColor("colors.accent", "#0E5670"));
        reopened.ResetColor("cellPalette.cyan");
        reopened.Save();
        Assert.True(manager.ReloadActive().Success);
        Assert.Equal(expected with { Accent = 0x0E5670FF, CellPalette = StyledTheme.Dark.CellPalette }, target.Applied[^1]);
        Assert.False(Root(reopened.FilePath!).TryGetProperty("cellPalette", out _));
    }

    [Fact]
    public void Reading_the_repository_themes_never_writes_them()
    {
        string[] paths = Directory.GetFiles(PackagedThemes.Directory, "*", SearchOption.AllDirectories);
        byte[][] before = paths.Select(File.ReadAllBytes).ToArray();
        foreach (string folder in Directory.GetDirectories(PackagedThemes.Directory))
        {
            var document = StyledThemeDocument.Open(FileOf(folder));
            document.SetColor("colors.accent", OtherColour(document.GetColor("colors.accent")));
            _ = document.Errors;
            document.Revert();
            document.Save();
            _ = document.ReadSavedFiles();
        }
        for (int i = 0; i < paths.Length; i++) Assert.Equal(before[i], File.ReadAllBytes(paths[i]));
    }
}
