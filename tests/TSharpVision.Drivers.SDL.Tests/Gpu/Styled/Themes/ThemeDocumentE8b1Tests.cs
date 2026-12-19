using System.Globalization;
using System.Reflection;
using System.Text.Json;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Themes;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-8b-1 Checkpoints B and D: the 42 typed keys of the theme document over the real loader and catalog. The
/// expected values come from the schema, the files and the records (by reflection), not from the table under test.
/// </summary>
public sealed class ThemeDocumentE8b1Tests
{
    private const string UiFont = "typography.uiFont";
    private const string Semibold = "typography.uiFontSemibold";
    private const string CellFontKey = "typography.cellFont"; // TV20e-8d-3
    private const string Absent = "system:tsv-no-such-font.ttf";
    private const string AbsentToo = "system:tsv-no-such-font-either.ttf";

    private static readonly string[] Sections = ["metrics", "decoration", "typography"];

    private static readonly JsonElement Schema = JsonDocument
        .Parse(File.ReadAllBytes(PackagedThemes.SchemaPath))
        .RootElement.GetProperty("properties").Clone();

    private static readonly string[] SchemaKeys = Sections
        .SelectMany(s => Schema.GetProperty(s).GetProperty("properties").EnumerateObject().Select(p => $"{s}.{p.Name}"))
        .ToArray();

    public static IEnumerable<object[]> EveryKey() => SchemaKeys.Select(k => new object[] { k });

    public static IEnumerable<object[]> NumberKeys() =>
        SchemaKeys.Where(k => SchemaOf(k).TryGetProperty("minimum", out _)).Select(k => new object[] { k });

    public static IEnumerable<object[]> ChoiceKeys() =>
        SchemaKeys.Where(k => SchemaOf(k).TryGetProperty("enum", out _)).Select(k => new object[] { k });

    public static IEnumerable<object[]> DataThemes() => PackagedThemes.Ids.Select(id => new object[] { id });

    public static IEnumerable<object[]> EveryRepositoryTheme() =>
        RepositoryThemeFolders().Select(d => new object[] { Path.GetFileName(d) });

    // A folder still being made has no theme.json yet and is no theme to the runtime either.
    private static string[] RepositoryThemeFolders() =>
        Directory.GetDirectories(PackagedThemes.Directory).Where(d => File.Exists(FileOf(d))).ToArray();

    private static (string Section, string Name) Split(string key) => (key[..key.IndexOf('.')], key[(key.IndexOf('.') + 1)..]);

    private static JsonElement SchemaOf(string key) =>
        Schema.GetProperty(Split(key).Section).GetProperty("properties").GetProperty(Split(key).Name);

    private static string FileOf(string folder) => Path.Combine(folder, StyledThemeLoader.FileName);

    private static JsonElement Root(string file) => JsonDocument.Parse(File.ReadAllBytes(file)).RootElement.Clone();

    private static JsonElement? Saved(string file, string key)
    {
        (string section, string name) = Split(key);
        return Root(file).TryGetProperty(section, out JsonElement s) && s.TryGetProperty(name, out JsonElement value) ? value : null;
    }

    private static StyledThemeDocument New(string parent = "modern-light", string? directory = null) =>
        StyledThemeDocument.Create("child", "Child", "", parent, directory);

    private static StyledThemeDocument Open(ThemeTestFiles files, string id, string extra, string parent = "modern-light") =>
        StyledThemeDocument.Open(FileOf(files.Theme(id, ThemeTestFiles.Json(id, parent, extra))));

    private static StyledTheme Resolved(string directory, string id)
    {
        StyledThemeEntry? entry = StyledThemeCatalog.Discover(directory).Find(id);
        Assert.True(entry is { IsValid: true }, string.Join("; ", entry?.Errors ?? ["not found"]));
        return entry!.Theme!;
    }

    private static void Set(StyledThemeDocument document, string key, StyledThemeValue value) =>
        Assert.True(document.SetProperty(key, value, out string? error), error);

    private static StyledThemeValue Number(double value) => StyledThemeValue.FromNumber(value);

    private static StyledThemeValue Choice(string value) => StyledThemeValue.FromChoice(value);

    private static StyledThemeValue Fonts(params string[] references) => StyledThemeValue.FromFonts(references);

    // Every representative legal value of a key, from the schema.
    private static StyledThemeValue[] LegalValues(string key)
    {
        JsonElement schema = SchemaOf(key);
        if (schema.TryGetProperty("enum", out JsonElement names))
            return names.EnumerateArray().Select(n => Choice(n.GetString()!)).ToArray();
        if (schema.TryGetProperty("minimum", out JsonElement minimum))
        {
            double low = minimum.GetDouble(), high = schema.GetProperty("maximum").GetDouble();
            bool integer = schema.TryGetProperty("type", out JsonElement type) && type.GetString() == "integer"; // TV20-R1e.2
            return [Number(low), Number(high), Number(integer ? Math.Floor((low + high) / 2) : Math.Round((low + high) / 2, 3))];
        }
        return key is UiFont or CellFontKey ? [Fonts(Absent), Fonts(Absent, AbsentToo), Fonts("cell")] : [Fonts(Absent), Fonts(Absent, AbsentToo)];
    }

    // TV20-R1e.2: typography numbers held as integers by the record.
    private static readonly HashSet<string> IntegerKeys = ["typography.pixelGridWidth", "typography.pixelGridHeight"];

    private static string Pascal(string name) => char.ToUpperInvariant(name[0]) + name[1..];

    // What the record holds for a key, found by name.
    private static object? Runtime(StyledTheme theme, string key)
    {
        (string section, string name) = Split(key);
        object part = section switch { "metrics" => theme.Metrics, "decoration" => theme.Decoration, _ => theme.Typography };
        PropertyInfo? property = part.GetType().GetProperty(Pascal(name));
        Assert.True(property != null, $"{key}: no record property");
        return property!.GetValue(part);
    }

    private static void AssertRuntime(StyledTheme theme, string key, StyledThemeValue value)
    {
        if (key == UiFont)
        {
            Assert.Equal(value.Fonts is ["cell"], theme.Typography.CellFont);
            Assert.Null(theme.Typography.RegularPath); // the test's fonts are never installed
        }
        else if (key == Semibold) Assert.Null(theme.Typography.SemiboldPath);
        else if (key == CellFontKey) Assert.Null(theme.CellFace); // the test's fonts are never installed
        else if (value.Kind == StyledThemePropertyKind.Number && IntegerKeys.Contains(key)) // TV20-R1e.2: whole source pixels
            Assert.Equal((int)value.Number, Assert.IsType<int>(Runtime(theme, key)));
        else if (value.Kind == StyledThemePropertyKind.Number) Assert.Equal((float)value.Number, Assert.IsType<float>(Runtime(theme, key)));
        else Assert.Equal(Pascal(value.Choice), Runtime(theme, key)!.ToString());
    }

    private static string[] TextsOf(JsonElement value) => value.ValueKind == JsonValueKind.Array
        ? value.EnumerateArray().Select(e => e.GetString()!).ToArray()
        : [value.GetString()!];

    private static void AssertJson(JsonElement saved, StyledThemeValue value)
    {
        switch (value.Kind)
        {
            case StyledThemePropertyKind.Number: Assert.Equal(value.Number, saved.GetDouble()); break;
            case StyledThemePropertyKind.Choice: Assert.Equal(value.Choice, saved.GetString()); break;
            default:
                Assert.Equal(value.Fonts.Count == 1 ? JsonValueKind.String : JsonValueKind.Array, saved.ValueKind);
                Assert.Equal(value.Fonts, TextsOf(saved));
                break;
        }
    }

    // ── 1. Metadata parity ───────────────────────────────────────────────────

    [Fact]
    public void The_keys_are_exactly_the_schema_in_its_order_and_every_record_property()
    {
        // TV20e-8b-3 appends assets.logo, whose parity is ThemeLogoE8b3Tests'.
        // TV20-R2b appends the root appearance metadata key (OD-R2-3), which is not a section key.
        Assert.Equal(SchemaKeys, StyledThemeDocument.PropertyKeys.Where(k => !k.StartsWith("assets.", StringComparison.Ordinal) && k != "appearance"));
        Assert.Equal("appearance", StyledThemeDocument.PropertyKeys[^1]);
        Assert.Equal([11, 23, 15], Sections.Select(s => SchemaKeys.Count(k => Split(k).Section == s)));
        Assert.Equal(Settable(typeof(StyledMetrics)), Names("metrics"));
        Assert.Equal(Settable(typeof(StyledDecoration)), Names("decoration"));
        // The two UI font keys resolve to RegularPath + CellFont and SemiboldPath, cellFont to StyledTheme.CellFace.
        // TV20e-8d-4b: the two paths have their .tvf content hashes beside them, which no key sets.
        Assert.Equal(
            Settable(typeof(StyledTypography)).Except(["RegularPath", "CellFont", "SemiboldPath", "RegularContent", "SemiboldContent"]),
            Names("typography").Except(["UiFont", "UiFontSemibold", "CellFont"]));
        Assert.Equal(SchemaKeys.Length, SchemaKeys.Select(k => Split(k).Name).Distinct().Count()); // bare loader names qualify

        static string[] Settable(Type type) => type.GetProperties().Where(p => p.CanWrite).Select(p => p.Name).Order().ToArray();
        static string[] Names(string section) =>
            SchemaKeys.Where(k => Split(k).Section == section).Select(k => Pascal(Split(k).Name)).Order().ToArray();
    }

    [Theory]
    [MemberData(nameof(EveryKey))]
    public void Type_range_and_values_are_the_schemas(string key)
    {
        StyledThemeProperty property = New().GetProperty(key);
        JsonElement schema = SchemaOf(key);
        Assert.Equal((key, Split(key).Section), (property.Key, property.Section));
        if (schema.TryGetProperty("enum", out JsonElement names))
        {
            Assert.Equal(StyledThemePropertyKind.Choice, property.Kind);
            Assert.Equal(names.EnumerateArray().Select(n => n.GetString()!), property.Choices);
            Assert.Null(property.Minimum);
        }
        else if (schema.TryGetProperty("minimum", out JsonElement minimum))
        {
            Assert.Equal(StyledThemePropertyKind.Number, property.Kind);
            Assert.Equal((minimum.GetDouble(), schema.GetProperty("maximum").GetDouble()), (property.Minimum!.Value, property.Maximum!.Value));
            Assert.Empty(property.Choices);
        }
        else
        {
            Assert.Equal(StyledThemePropertyKind.Font, property.Kind);
            Assert.Null(property.Maximum);
        }
    }

    [Theory]
    [MemberData(nameof(ChoiceKeys))]
    public void The_values_are_exactly_the_runtime_enumeration(string key)
    {
        Type? type = Runtime(StyledTheme.Light, key)?.GetType();
        Assert.NotNull(type);
        Assert.Equal(Enum.GetNames(type!).Order(), New().GetProperty(key).Choices.Select(Pascal).Order());
    }

    // ── 2. Every key and value through save, reopen, catalog and manager ─────

    [Theory]
    [MemberData(nameof(EveryKey))]
    public void Every_value_saves_reopens_and_resolves_to_the_runtime(string key)
    {
        foreach (StyledThemeValue value in LegalValues(key))
        {
            using var files = new ThemeTestFiles();
            // A parent that differs, so that the value is always written.
            string parentValue = key is UiFont or Semibold or CellFontKey ? "" : Other(key, value);
            if (parentValue.Length > 0)
                files.Theme("parent", ThemeTestFiles.Json("parent", extra: $$""" "{{Split(key).Section}}": { "{{Split(key).Name}}": {{parentValue}} } """));
            var document = New(parentValue.Length > 0 ? "parent" : "modern-light", files.Root);
            if (key == Semibold) Set(document, UiFont, Fonts(AbsentToo));
            Set(document, key, value);
            Assert.Empty(document.Errors);
            document.SaveAs(files.Root, "child", "Child");

            AssertJson(Saved(document.FilePath!, key)!.Value, value);
            StyledThemeProperty reopened = StyledThemeDocument.Open(document.FilePath!).GetProperty(key);
            Assert.Equal(value, reopened.Value);
            Assert.True(reopened.IsOverridden);
            Assert.False(reopened.IsEdited);

            StyledTheme theme = Resolved(files.Root, "child");
            AssertRuntime(theme, key, value);
            var target = new ThemeTestFiles.Target();
            Assert.True(new StyledThemeManager(target, files.Root).Apply("child").Success);
            Assert.Equal(theme, target.Applied[^1]);
        }

        static string Other(string key, StyledThemeValue value)
        {
            StyledThemeValue other = LegalValues(key).First(v => !v.Equals(value));
            return other.Kind == StyledThemePropertyKind.Number ? other.ToString() : $"\"{other.Choice}\"";
        }
    }

    [Theory]
    [MemberData(nameof(NumberKeys))]
    public void The_document_and_the_loader_agree_at_and_around_both_bounds(string key)
    {
        (string section, string name) = Split(key);
        double low = SchemaOf(key).GetProperty("minimum").GetDouble(), high = SchemaOf(key).GetProperty("maximum").GetDouble();
        foreach (double value in new[] { low, high, low - 1, high + 1, low - 1e-6, high + 1e-6, (double)(float)low, (double)(float)high })
        {
            string json = value.ToString("R", CultureInfo.InvariantCulture);
            StyledThemeLoadResult loaded = StyledThemeLoader.Load(Path.GetTempPath(),
                System.Text.Encoding.UTF8.GetBytes(ThemeTestFiles.Json("bound", extra: $$""" "{{section}}": { "{{name}}": {{json}} } """)));
            var document = New();
            bool set = document.SetProperty(key, Number(value), out string? error);
            Assert.Equal(loaded.IsValid, set);
            if (value == low || value == high) Assert.True(set, $"{key} refuses its bound {json}: {error}");
            else if (value < low - 1e-7 || value > high + 1e-7) Assert.False(set, $"{key} takes {json}");
            if (set) continue;
            Assert.StartsWith(key + (IntegerKeys.Contains(key) ? ": expected an integer from" : ": expected a number from"), error);
            Assert.Equal($"{key}: {loaded.Errors.Single()[(name.Length + 2)..]}", error);
            Assert.False(document.GetProperty(key).IsOverridden);
        }
    }

    // TV20e-8b-1 bug fix: 0.6f widened to double is 0.60000002384, so the documented minimum was refused.
    [Theory]
    [InlineData("0.6", true)]
    [InlineData("0.60", true)]
    [InlineData("0.6000000238418579", true)]
    [InlineData("0.5999999", false)]
    [InlineData("1.0000001", false)]
    public void The_documented_title_scale_bound_is_accepted_by_the_runtime(string number, bool valid)
    {
        using var files = new ThemeTestFiles();
        files.Theme("bound", ThemeTestFiles.Json("bound", extra: $$""" "typography": { "titleSizeScale": {{number}} } """));
        StyledThemeEntry entry = StyledThemeCatalog.Discover(files.Root).Find("bound")
            ?? StyledThemeCatalog.Discover(files.Root).Find("invalid:bound")!;
        Assert.Equal(valid, entry.IsValid);
        if (valid) Assert.Equal(StyledTypography.MinTitleScale, entry.Theme!.Typography.TitleSizeScale);
    }

    [Theory]
    [MemberData(nameof(NumberKeys))]
    public void A_number_that_is_not_finite_is_refused_and_changes_nothing(string key)
    {
        var document = New();
        StyledThemeValue? before = document.GetProperty(key).Value;
        foreach (double bad in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity, double.MaxValue })
        {
            Assert.False(document.SetProperty(key, Number(bad), out string? error));
            Assert.StartsWith(key, error);
            Assert.Equal(before, document.GetProperty(key).Value);
            Assert.Empty(document.Errors);
        }
    }

    [Theory]
    [MemberData(nameof(ChoiceKeys))]
    public void A_value_outside_the_set_is_refused_including_case_spaces_and_booleans(string key)
    {
        var document = New();
        string first = document.GetProperty(key).Choices[0];
        foreach (string bad in new[] { "", first.ToUpperInvariant(), " " + first, first + " ", "true", "false", "null", "0" })
        {
            Assert.False(document.SetProperty(key, Choice(bad), out string? error), bad);
            Assert.StartsWith(key + ": expected one of", error);
            Assert.False(document.GetProperty(key).IsOverridden);
        }
    }

    [Theory]
    [MemberData(nameof(EveryKey))]
    public void Null_and_booleans_are_errors_that_name_the_whole_key(string key)
    {
        (string section, string name) = Split(key);
        foreach (string bad in new[] { "null", "true", "false" })
        {
            using var files = new ThemeTestFiles();
            string folder = files.Theme("bad", ThemeTestFiles.Json("bad", extra: $$""" "{{section}}": { "{{name}}": {{bad}} } """));
            string[] errors = Assert.Throws<StyledThemeDocumentException>(() => StyledThemeDocument.Open(FileOf(folder))).Errors.ToArray();
            Assert.Contains(errors, e => e.StartsWith(key, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void An_unknown_key_or_a_value_of_another_type_is_a_programming_error()
    {
        var document = New();
        Assert.Throws<ArgumentException>(() => document.GetProperty("metrics.noSuchMetric"));
        Assert.Throws<ArgumentException>(() => document.GetProperty("controlRadius"));
        Assert.Throws<ArgumentException>(() => document.GetProperty("colors.accent"));
        Assert.Throws<ArgumentException>(() => document.ResetProperty("typography.font"));
        Assert.Throws<ArgumentException>(() => document.SetProperty("metrics.controlRadius", Choice("3"), out _));
        Assert.Throws<ArgumentException>(() => document.SetProperty("decoration.corners", Number(1), out _));
        Assert.Throws<ArgumentException>(() => document.SetProperty(UiFont, Choice("cell"), out _));
        Assert.Throws<ArgumentException>(() => document.GetColor("metrics.controlRadius"));
        Assert.Throws<InvalidOperationException>(() => Choice("x").Number);
        Assert.Throws<InvalidOperationException>(() => Number(1).Fonts);
    }

    [Fact]
    public void A_value_is_immutable_equal_by_value_and_prints_invariant()
    {
        string[] source = ["a.ttf", "b.ttf"];
        StyledThemeValue value = StyledThemeValue.FromFonts(source);
        source[0] = "changed.ttf";
        Assert.Equal(Fonts("a.ttf", "b.ttf"), value);
        Assert.NotEqual(Fonts("b.ttf", "a.ttf"), value);
        Assert.Equal(Fonts("a.ttf", "b.ttf").GetHashCode(), value.GetHashCode());

        CultureInfo culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("cs-CZ");
            Assert.Equal("2.5", Number(2.5).ToString());
            using var files = new ThemeTestFiles();
            var document = New();
            Set(document, "metrics.controlRadius", Number(3.25));
            document.SaveAs(files.Root, "comma", "Comma");
            Assert.Contains("\"controlRadius\": 3.25", File.ReadAllText(document.FilePath!));
            Assert.False(document.SetProperty("typography.sizeScale", Number(0.1), out string? error));
            Assert.Contains("from 0.7 to 1", error);
        }
        finally { CultureInfo.CurrentCulture = culture; }
    }

    [Fact]
    public void A_typed_zero_is_written_as_zero_also_when_typed_negative()
    {
        foreach (double zero in new[] { 0.0, double.NegativeZero })
        {
            using var files = new ThemeTestFiles();
            var document = New();
            Set(document, "metrics.controlRadius", Number(zero));
            document.SaveAs(files.Root, "zero", "Zero");
            Assert.Equal("0", Saved(document.FilePath!, "metrics.controlRadius")!.Value.GetRawText());
        }
    }

    // ── 3. Inheritance ───────────────────────────────────────────────────────

    [Theory]
    [InlineData("modern-light")]
    [InlineData("modern-dark")]
    [InlineData("fixture-bevel")]
    [InlineData("fixture-lined")]
    [AtariInlineData("atari-st-gem")]
    [InlineData("fixture-lights")]
    [InlineData("fixture-lights-dark")]
    public void A_child_inherits_every_key_as_the_runtime_resolves_it(string parent)
    {
        using var files = new ThemeTestFiles();
        foreach (string id in PackagedThemes.Ids) files.Install(id);
        StyledTheme runtime = Resolved(files.Root, parent);
        var document = New(parent, files.Root);
        bool builtIn = StyledTheme.FromId(parent) != null;

        foreach (string key in SchemaKeys)
        {
            StyledThemeProperty property = document.GetProperty(key);
            Assert.False(property.IsOverridden || property.IsEdited, key);
            Assert.Equal(property.InheritedValue, property.Value);
            if (key is UiFont or Semibold or CellFontKey)
            {
                JsonElement? declared = builtIn ? null : Saved(FileOf(Path.Combine(files.Root, parent)), key);
                if (declared == null) Assert.Null(property.Value);
                else Assert.Equal(TextsOf(declared.Value), property.Value!.Fonts);
            }
            else if (Runtime(runtime, key) is { } expected)
            {
                if (expected is float number) Assert.Equal(number, (float)property.Value!.Number);
                else Assert.Equal(expected.ToString(), Pascal(property.Value!.Choice));
            }
            else Assert.Null(property.Value); // the renderer's formula
        }
        // A float is shown as the decimal it was written as.
        if (parent == "fixture-bevel") Assert.Equal("0.8", document.GetProperty("typography.sizeScale").Value!.ToString());
    }

    [Theory]
    [MemberData(nameof(EveryKey))]
    public void A_new_edit_back_to_the_parent_leaves_no_override_except_for_fonts(string key)
    {
        using var files = new ThemeTestFiles();
        files.Install("fixture-bevel");
        var document = New("fixture-bevel", files.Root);
        StyledThemeValue? inherited = document.GetProperty(key).InheritedValue;
        Set(document, key, LegalValues(key).First(v => !v.Equals(inherited)));
        Assert.True(document.GetProperty(key).IsOverridden);

        if (inherited != null)
        {
            Set(document, key, inherited);
            bool font = key is UiFont or Semibold or CellFontKey;
            Assert.Equal(font, document.GetProperty(key).IsOverridden);
            Assert.Equal(inherited, document.GetProperty(key).Value);
        }
        document.ResetProperty(key);
        StyledThemeProperty reset = document.GetProperty(key);
        Assert.False(reset.IsOverridden || reset.IsEdited);
        Assert.Equal(inherited, reset.Value);
    }

    [Fact]
    public void An_explicit_value_equal_to_the_parent_stays_until_it_is_reset()
    {
        using var files = new ThemeTestFiles();
        var document = Open(files, "kept",
            """ "metrics": { "controlRadius": 5, "borderWidth": 2 }, "decoration": { "corners": "rounded" } """);
        StyledThemeProperty radius = document.GetProperty("metrics.controlRadius");
        Assert.True(radius.IsOverridden);
        Assert.Equal(radius.InheritedValue, radius.Value);

        Set(document, "metrics.controlRadius", Number(7));
        Set(document, "metrics.controlRadius", Number(5));
        Set(document, "metrics.borderWidth", Number(1)); // typed to the parent's value, but the file had an entry
        document.Save();
        Assert.Equal(5, Saved(document.FilePath!, "metrics.controlRadius")!.Value.GetDouble());
        Assert.Equal(1, Saved(document.FilePath!, "metrics.borderWidth")!.Value.GetDouble());
        Assert.Equal("rounded", Saved(document.FilePath!, "decoration.corners")!.Value.GetString());

        document.ResetProperty("decoration.corners");
        document.Save();
        Assert.False(Root(document.FilePath!).TryGetProperty("decoration", out _)); // the last key took the section along
    }

    [Fact]
    public void Absence_is_the_only_auto_and_a_reset_follows_the_parent()
    {
        Assert.Null(New().GetProperty("metrics.windowRadius").Value);

        using var files = new ThemeTestFiles();
        files.Install("fixture-lights");
        var document = New("fixture-lights", files.Root);
        Set(document, "metrics.windowRadius", Number(3));
        document.ResetProperty("metrics.windowRadius");
        Assert.Equal(Number(10), document.GetProperty("metrics.windowRadius").Value); // not the formula
    }

    [Fact]
    public void Changing_the_parent_keeps_typed_overrides_and_changes_the_inherited_values()
    {
        using var files = new ThemeTestFiles();
        files.Install("fixture-bevel");
        files.Install("fixture-lights-dark");
        var document = New("fixture-bevel", files.Root);
        Set(document, "metrics.controlRadius", Number(9));
        Set(document, "decoration.shadows", Choice("hard"));
        document.SetBaseTheme("fixture-lights-dark");

        Assert.Equal(Number(9), document.GetProperty("metrics.controlRadius").Value);
        Assert.Equal(Number(6), document.GetProperty("metrics.controlRadius").InheritedValue);
        Assert.Equal(Choice("soft"), document.GetProperty("decoration.shadows").InheritedValue);
        Assert.Equal(Choice("hard"), document.GetProperty("decoration.shadows").Value);
        Assert.Equal(Choice("traffic"), document.GetProperty("decoration.windowButtons").Value);
        Assert.Null(document.GetProperty(UiFont).Value);
    }

    [Fact]
    public void Fonts_come_from_the_nearest_ancestor_that_sets_the_family()
    {
        using var files = new ThemeTestFiles();
        files.Theme("family", ThemeTestFiles.Json("family",
            extra: $$""" "typography": { "uiFont": ["{{Absent}}", "{{AbsentToo}}"], "uiFontSemibold": "{{AbsentToo}}" } """));
        files.Theme("middle", ThemeTestFiles.Json("middle", "family", """ "typography": { "sizeScale": 0.9 } """));
        var document = New("middle", files.Root);
        Assert.Equal(Fonts(Absent, AbsentToo), document.GetProperty(UiFont).Value);
        Assert.Equal(Fonts(AbsentToo), document.GetProperty(Semibold).Value);

        // An own UI font resets the semibold face: the parent's is still shown as the parent's, and is not in effect.
        Set(document, UiFont, Fonts(Absent, AbsentToo));
        StyledThemeProperty semibold = document.GetProperty(Semibold);
        Assert.Null(semibold.Value);
        Assert.Equal(Fonts(AbsentToo), semibold.InheritedValue);
        Assert.False(semibold.IsOverridden);
    }

    [Fact]
    public void A_parent_changed_on_disk_is_seen_at_save_and_reopen()
    {
        using var files = new ThemeTestFiles();
        string parent = files.Theme("base", ThemeTestFiles.Json("base", extra: """ "metrics": { "menuRadius": 4 } """));
        var child = Open(files, "child", "", "base");
        Assert.Equal(Number(4), child.GetProperty("metrics.menuRadius").Value);
        File.WriteAllText(FileOf(parent), ThemeTestFiles.Json("base", extra: """ "metrics": { "menuRadius": 8 } """));
        Set(child, "metrics.borderWidth", Number(2));
        child.Save();
        Assert.Equal(Number(8), child.GetProperty("metrics.menuRadius").Value);
        Assert.Equal(8f, Resolved(files.Root, "child").Metrics.MenuRadius);
    }

    // ── 4. Preservation and deterministic output ─────────────────────────────

    [Theory]
    [MemberData(nameof(EveryRepositoryTheme))]
    public void One_edit_of_any_key_changes_only_that_member_of_a_shipped_file(string id)
    {
        using var files = new ThemeTestFiles();
        foreach (string folder in Directory.GetDirectories(PackagedThemes.Directory)) files.Install(Path.GetFileName(folder));
        string file = FileOf(Path.Combine(files.Root, id));
        byte[] original = File.ReadAllBytes(file);
        StyledTheme before = Resolved(files.Root, id);

        foreach (string key in SchemaKeys)
        {
            var document = StyledThemeDocument.Open(file);
            StyledThemeProperty property = document.GetProperty(key);
            StyledThemeValue[] others = LegalValues(key).Where(v => !v.Equals(property.Value)).ToArray();
            Set(document, key, others.FirstOrDefault(v => !v.Equals(property.InheritedValue)) ?? others[0]);
            if (document.Errors.Count > 0)
            {
                // The schema's one cross-key rule: a semibold face needs the file's own proportional uiFont.
                Assert.Contains(key, new[] { UiFont, Semibold });
                Assert.Contains("uiFont", string.Join(";", document.Errors));
                Assert.Throws<StyledThemeDocumentException>(document.Save);
                Assert.Equal(original, File.ReadAllBytes(file));
                continue;
            }
            StyledThemeValue edited = document.GetProperty(key).Value!;
            document.Save();

            JsonElement after = Root(file);
            AssertEveryOtherMemberEqual(JsonDocument.Parse(original).RootElement, after, key);
            StyledTheme theme = Resolved(files.Root, id);
            AssertRuntime(theme, key, edited);
            foreach (string other in SchemaKeys.Where(k => k != key && k is not (UiFont or Semibold or CellFontKey)))
                Assert.Equal(Runtime(before, other), Runtime(theme, other));
            if (key != CellFontKey) Assert.Equal(before.CellFace, theme.CellFace);
            Assert.Equal(before, theme with
            {
                Metrics = before.Metrics, Decoration = before.Decoration, Typography = before.Typography, CellFace = before.CellFace,
            });

            File.WriteAllBytes(file, original);
        }
    }

    private static void AssertEveryOtherMemberEqual(JsonElement before, JsonElement after, string key)
    {
        (string section, string name) = Split(key);
        string[] names = Members(before).Union(Members(after)).ToArray();
        foreach (string member in names)
        {
            bool had = before.TryGetProperty(member, out JsonElement b), has = after.TryGetProperty(member, out JsonElement a);
            if (member != section)
            {
                Assert.True(had && has && JsonElement.DeepEquals(b, a), $"{key}: {member} changed");
                continue;
            }
            foreach (string inner in (had ? Members(b) : []).Union(has ? Members(a) : []).Where(n => n != name))
                Assert.True(had && has && b.TryGetProperty(inner, out JsonElement x) && a.TryGetProperty(inner, out JsonElement y)
                    && JsonElement.DeepEquals(x, y), $"{key}: {member}.{inner} changed");
            if (had && has) // the members that were there keep their order
                Assert.Equal(Members(b).Where(n => n != name), Members(a).Where(n => n != name));
        }
        Assert.Equal(Members(before).Where(n => n != section), Members(after).Where(n => n != section));

        static string[] Members(JsonElement e) => e.EnumerateObject().Select(p => p.Name).ToArray();
    }

    [Theory]
    [MemberData(nameof(DataThemes))]
    public void An_edit_of_a_scalar_in_a_data_theme_changes_exactly_one_line(string id)
    {
        foreach (string key in new[] { "metrics.controlRadius", "decoration.shadows", "typography.sizeScale" })
        {
            using var files = new ThemeTestFiles();
            var document = StyledThemeDocument.Open(FileOf(files.Install(id)));
            string[] before = File.ReadAllLines(document.FilePath!);
            Set(document, key, LegalValues(key).First(v => !v.Equals(document.GetProperty(key).Value)));
            document.Save();
            string[] after = File.ReadAllLines(document.FilePath!);
            Assert.Equal(before.Length, after.Length);
            Assert.Contains($"\"{Split(key).Name}\"", Assert.Single(after.Where((line, i) => line != before[i])));
        }
    }

    [Theory]
    [MemberData(nameof(DataThemes))]
    public void Every_key_edited_and_undone_by_hand_saves_byte_identical(string id)
    {
        using var files = new ThemeTestFiles();
        string file = FileOf(files.Install(id));
        byte[] original = File.ReadAllBytes(file);
        var document = StyledThemeDocument.Open(file);
        foreach (string key in SchemaKeys)
        {
            StyledThemeProperty saved = document.GetProperty(key);
            Set(document, key, LegalValues(key).First(v => !v.Equals(saved.Value)));
            if (document.Errors.Count == 0) document.Save();
            if (saved.IsOverridden) Set(document, key, saved.Value!);
            else document.ResetProperty(key);
            Assert.Empty(document.Errors);
            document.Save();
            Assert.Equal(original, File.ReadAllBytes(file));
            Assert.False(document.IsDirty);
        }
    }

    [Theory]
    [MemberData(nameof(EveryRepositoryTheme))]
    public void Setting_each_value_to_itself_is_clean_and_saving_writes_nothing(string id)
    {
        using var files = new ThemeTestFiles();
        foreach (string folder in Directory.GetDirectories(PackagedThemes.Directory)) files.Install(Path.GetFileName(folder));
        string file = FileOf(Path.Combine(files.Root, id));
        byte[] original = File.ReadAllBytes(file);
        var stamp = new DateTime(2020, 1, 2, 3, 4, 6, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(file, stamp);
        var document = StyledThemeDocument.Open(file);
        foreach (string key in SchemaKeys)
        {
            StyledThemeProperty property = document.GetProperty(key);
            if (property.IsOverridden) Set(document, key, property.Value!);
        }
        Assert.False(document.IsDirty);
        document.Save();
        Assert.Equal(original, File.ReadAllBytes(file));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(file));
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void Untouched_spelling_font_forms_and_line_endings_are_kept(string newLine)
    {
        using var files = new ThemeTestFiles();
        string json = $$"""
            {
              "schemaVersion": 1,
              "id": "format",
              "name": "Format",
              "baseTheme": "modern-light",
              "metrics": {
                "borderWidth": 1.50,
                "controlRadius": 5.0e0
              },
              "typography": {
                "titleOffset": -0.0,
                "uiFont": [
                  "{{Absent}}"
                ]
              }
            }
            """.ReplaceLineEndings(newLine) + newLine;
        string file = FileOf(files.Theme("format", json));
        var document = StyledThemeDocument.Open(file);

        Set(document, "metrics.controlRadius", Number(8));
        Set(document, "metrics.controlRadius", Number(5)); // the file's value again
        Set(document, "typography.sizeScale", Number(0.9));
        document.Save();

        string saved = File.ReadAllText(file);
        Assert.Contains("\"borderWidth\": 1.50", saved);
        Assert.Contains("\"controlRadius\": 5.0e0", saved);
        Assert.Contains("\"titleOffset\": -0.0", saved);
        Assert.Equal(JsonValueKind.Array, Saved(file, UiFont)!.Value.ValueKind);
        Assert.Equal(newLine == "\r\n", saved.Contains('\r'));

        Set(document, UiFont, Fonts(AbsentToo)); // still the file's form
        document.Save();
        Assert.Equal(JsonValueKind.Array, Saved(file, UiFont)!.Value.ValueKind);
        Set(document, UiFont, Fonts("cell")); // never inside a list
        document.Save();
        Assert.Equal(JsonValueKind.String, Saved(file, UiFont)!.Value.ValueKind);
    }

    [Fact]
    public void All_42_keys_are_written_as_one_delta_whatever_the_edit_order()
    {
        using var files = new ThemeTestFiles();
        files.Install("fixture-bevel");
        string forward = Write("forward", SchemaKeys);
        string backward = Write("backward", SchemaKeys.Reverse().ToArray());
        Assert.Equal(forward.Replace("forward", "same"), backward.Replace("backward", "same"));

        JsonElement root = JsonDocument.Parse(forward).RootElement;
        Assert.Equal(["schemaVersion", "id", "name", "baseTheme", .. Sections], root.EnumerateObject().Select(p => p.Name));
        Assert.Equal(SchemaKeys, Sections.SelectMany(s => root.GetProperty(s).EnumerateObject().Select(p => $"{s}.{p.Name}")));
        Assert.Equal(forward, File.ReadAllText(FileOf(Path.Combine(files.Root, "forward"))));

        string Write(string id, string[] order)
        {
            var document = StyledThemeDocument.Create(id, id, "", "fixture-bevel", files.Root);
            foreach (string key in order)
            {
                StyledThemeValue? inherited = document.GetProperty(key).InheritedValue;
                StyledThemeValue value = key == UiFont ? Fonts(Absent, AbsentToo) : LegalValues(key).First(v => !v.Equals(inherited));
                Set(document, key, value);
            }
            document.SaveAs(files.Root, id, id);
            return File.ReadAllText(document.FilePath!);
        }
    }

    [Fact]
    public void A_new_child_writes_exactly_this_text()
    {
        using var files = new ThemeTestFiles();
        var document = New();
        Set(document, UiFont, Fonts(Absent, AbsentToo));
        Set(document, "decoration.corners", Choice("square"));
        Set(document, "metrics.focusRingGap", Number(0.75));
        Assert.True(document.SetColor("colors.accent", "#123456"));
        document.SaveAs(files.Root, "child", "Child");
        string expected = $$"""
            {
              "schemaVersion": 1,
              "id": "child",
              "name": "Child",
              "baseTheme": "modern-light",
              "colors": {
                "accent": "#123456"
              },
              "metrics": {
                "focusRingGap": 0.75
              },
              "decoration": {
                "corners": "square"
              },
              "typography": {
                "uiFont": [
                  "{{Absent}}",
                  "{{AbsentToo}}"
                ]
              }
            }
            """;
        Assert.Equal(expected.ReplaceLineEndings("\n") + "\n", File.ReadAllText(document.FilePath!));
    }

    [Fact]
    public void Revert_and_returning_to_the_saved_value_are_clean()
    {
        using var files = new ThemeTestFiles();
        var document = StyledThemeDocument.Open(FileOf(files.Install("fixture-bevel")));
        StyledThemeValue fonts = document.GetProperty(UiFont).Value!;
        Set(document, "metrics.borderWidth", Number(3));
        Assert.True(document.IsDirty && document.GetProperty("metrics.borderWidth").IsEdited);
        Set(document, "metrics.borderWidth", Number(1));
        Assert.False(document.IsDirty);

        Set(document, UiFont, Fonts("cell"));
        Set(document, "decoration.buttons", Choice("flat"));
        document.Revert();
        Assert.False(document.IsDirty);
        Assert.Equal(fonts, document.GetProperty(UiFont).Value);
        Assert.Equal(Choice("bevel"), document.GetProperty("decoration.buttons").Value);
    }

    [Fact]
    public void A_failed_save_keeps_the_file_and_the_edit()
    {
        using var files = new ThemeTestFiles();
        var document = StyledThemeDocument.Open(FileOf(files.Install("fixture-lights")));
        Set(document, "metrics.controlRadius", Number(11));
        byte[] original = File.ReadAllBytes(document.FilePath!);
        File.SetAttributes(document.FilePath!, FileAttributes.ReadOnly);
        try { Assert.Throws<StyledThemeDocumentException>(document.Save); }
        finally { File.SetAttributes(document.FilePath!, FileAttributes.Normal); }
        Assert.Equal(original, File.ReadAllBytes(document.FilePath!));
        Assert.True(document.IsDirty);
        Assert.Equal(Number(11), document.GetProperty("metrics.controlRadius").Value);
    }

    // ── 5. Fonts ─────────────────────────────────────────────────────────────

    [Fact]
    public void The_bevel_fallback_list_survives_an_edit_and_can_be_reordered()
    {
        using var files = new ThemeTestFiles();
        var document = StyledThemeDocument.Open(FileOf(files.Install("fixture-bevel")));
        string[] original = TextsOf(Saved(document.FilePath!, UiFont)!.Value);
        Assert.Equal(4, original.Length);
        Assert.Equal(original, document.GetProperty(UiFont).Value!.Fonts);

        Set(document, "decoration.shadows", Choice("hard"));
        document.Save();
        Assert.Equal(original, TextsOf(Saved(document.FilePath!, UiFont)!.Value));

        string[] reordered = [original[1], original[0], original[3], original[2]];
        Set(document, UiFont, Fonts(reordered));
        document.Save();
        Assert.Equal(reordered, TextsOf(Saved(document.FilePath!, UiFont)!.Value));
        Assert.Equal(reordered, StyledThemeDocument.Open(document.FilePath!).GetProperty(UiFont).Value!.Fonts);
    }

    [Theory]
    [InlineData("fixture-lined")]
    [AtariInlineData("atari-st-gem")]
    public void A_cell_font_beside_a_font_file_survives_and_is_a_string(string lined)
    {
        using var files = new ThemeTestFiles();
        // A copy of a theme with a font file that chose the cell font again.
        string file = FileOf(files.Install(lined));
        File.WriteAllText(file, File.ReadAllText(file).Replace($"\"{PackagedThemes.FontOf(lined)}\"", "\"cell\""));
        var document = StyledThemeDocument.Open(file);
        Assert.Equal(Fonts("cell"), document.GetProperty(UiFont).Value);
        Set(document, "typography.rendering", Choice("smooth"));
        document.Save();
        Assert.Equal("cell", Saved(document.FilePath!, UiFont)!.Value.GetString());
        Assert.True(Resolved(files.Root, lined).Typography.CellFont);
    }

    public static IEnumerable<object[]> BadFonts() =>
    [
        [UiFont, new string[0], "1 to 8"],
        [UiFont, Enumerable.Repeat(Absent, 9).ToArray(), "1 to 8"],
        [UiFont, new[] { "cell", Absent }, "cannot be part of a font list"],
        [Semibold, new[] { "cell" }, "expected a .ttf"],
        [UiFont, new[] { "" }, "expected a .ttf"],
        [UiFont, new[] { "Verdana" }, "expected a .ttf"],
        [UiFont, new[] { "system:Verdana" }, "takes a font file name"],
        [UiFont, new[] { "system:../evil.ttf" }, "takes a font file name"],
        [UiFont, new[] { "system:" + new string('x', 70) + ".ttf" }, "takes a font file name"],
        [UiFont, new[] { " system:arial.ttf" }, "absolute paths"],
        [UiFont, new[] { "C:/Windows/Fonts/arial.ttf" }, "absolute paths"],
        [UiFont, new[] { "/usr/share/x.ttf" }, "absolute paths"],
        [UiFont, new[] { "../outside.ttf" }, "may not contain"],
        [UiFont, new[] { "fonts/missing.ttf" }, "not found"],
        [UiFont, new[] { Absent, "fonts/missing.ttf" }, "not found"],
        [UiFont, new[] { "fonts/Good.ttf", "fonts/missing.ttf" }, "not found"],
        [UiFont, new[] { "fonts/NotAFont.ttf" }, "not a"],
        [UiFont, new[] { "a.ttf,b.ttf" }, "not found"], // commas never make a list
    ];

    [Theory]
    [MemberData(nameof(BadFonts))]
    public void A_bad_font_value_is_refused_with_the_runtimes_reason(string key, string[] references, string reason)
    {
        using var files = new ThemeTestFiles();
        files.WriteFile("fonts-test", "fonts/Good.ttf", ThemeTestFiles.FakeFont());
        files.WriteFile("fonts-test", "fonts/NotAFont.ttf", "plain text"u8.ToArray());
        var document = Open(files, "fonts-test", $$""" "typography": { "uiFont": "{{Absent}}" } """);
        Assert.False(document.SetProperty(key, Fonts(references), out string? error));
        Assert.StartsWith(key, error);
        Assert.Contains(reason, error);
        Assert.False(document.IsDirty);
        Assert.Empty(document.Errors);
        Assert.Equal(Fonts(Absent), document.GetProperty(UiFont).Value);
    }

    // Not theory data: the test runner's serializer replaces a lone surrogate.
    [Fact]
    public void A_font_with_a_lone_surrogate_is_refused_instead_of_saved_as_other_text()
    {
        var document = New();
        Assert.False(document.SetProperty(UiFont, Fonts("system:" + (char)0xD800 + ".ttf"), out string? error));
        Assert.Contains("Unicode", error);
        Assert.False(document.GetProperty(UiFont).IsOverridden);
    }

    [Fact]
    public void A_system_font_that_is_not_installed_warns_and_saves()
    {
        using var files = new ThemeTestFiles();
        var document = New();
        Set(document, UiFont, Fonts(Absent, AbsentToo));
        Assert.Empty(document.Errors);
        Assert.Contains(document.Warnings, w => w.StartsWith(UiFont, StringComparison.Ordinal) && w.Contains("installed"));
        document.SaveAs(files.Root, "warns", "Warns");
        Assert.Null(Resolved(files.Root, "warns").Typography.RegularPath);
    }

    [Fact]
    public void An_unsaved_theme_has_no_folder_to_take_a_bundled_font_from()
    {
        var document = New();
        Assert.False(document.SetProperty(UiFont, Fonts("fonts/Brand.ttf"), out string? error));
        Assert.Contains("not found in the theme folder", error);
    }

    [Fact]
    public void A_parents_bundled_path_is_not_the_childs_file()
    {
        using var files = new ThemeTestFiles();
        files.WriteFile("family", "fonts/Family.ttf", ThemeTestFiles.FakeFont());
        files.Theme("family", ThemeTestFiles.Json("family", extra: """ "typography": { "uiFont": "fonts/Family.ttf" } """));
        var child = Open(files, "child", "", "family");
        Assert.Equal(Fonts("fonts/Family.ttf"), child.GetProperty(UiFont).Value);
        Assert.False(child.SetProperty(UiFont, Fonts("fonts/Family.ttf"), out string? error)); // importing is 8b-2
        Assert.Contains("not found", error);

        files.WriteFile("child", "fonts/Family.ttf", [.. ThemeTestFiles.FakeFont(), 42]); // the same text, another file
        Set(child, UiFont, Fonts("fonts/Family.ttf"));
        Assert.True(child.GetProperty(UiFont).IsOverridden);
        child.Save();
        Assert.Equal(Path.Combine(files.Root, "child", "fonts", "Family.ttf"), Resolved(files.Root, "child").Typography.RegularPath);
    }

    [Fact]
    public void Semibold_needs_an_own_proportional_ui_font_and_is_never_dropped_for_it()
    {
        using var files = new ThemeTestFiles();
        var document = Open(files, "weights", "");
        Set(document, Semibold, Fonts(Absent));
        Assert.Contains("needs typography.uiFont", document.GetProperty(Semibold).Error);
        Assert.Null(document.GetProperty(UiFont).Error); // "uiFont" must not match "uiFontSemibold"
        Assert.Throws<StyledThemeDocumentException>(document.Save);

        Set(document, UiFont, Fonts(AbsentToo));
        Assert.Empty(document.Errors);
        document.Save();

        Set(document, UiFont, Fonts("cell"));
        Assert.Contains("cannot be combined", document.GetProperty(Semibold).Error);
        document.ResetProperty(UiFont);
        Assert.Contains("needs typography.uiFont", document.GetProperty(Semibold).Error);
        Assert.Equal(Fonts(Absent), document.GetProperty(Semibold).Value);
        document.ResetProperty(Semibold);
        Assert.Empty(document.Errors);
        document.Save();
        Assert.False(Root(document.FilePath!).TryGetProperty("typography", out _));
    }

    [Fact]
    public void A_bundled_font_that_vanishes_is_an_error_on_its_key()
    {
        using var files = new ThemeTestFiles();
        files.WriteFile("bundled", "fonts/Brand.ttf", ThemeTestFiles.FakeFont());
        var document = Open(files, "bundled", """ "typography": { "uiFont": "fonts/Brand.ttf" } """);
        File.Delete(Path.Combine(files.Root, "bundled", "fonts", "Brand.ttf"));
        Set(document, "metrics.borderWidth", Number(2));
        Assert.Contains("not found", document.GetProperty(UiFont).Error);
        Assert.Throws<StyledThemeDocumentException>(document.Save);
    }

    [Fact]
    public void Save_as_copies_the_fonts_of_the_edit_and_not_of_the_saved_file()
    {
        using var files = new ThemeTestFiles();
        byte[] first = ThemeTestFiles.FakeFont(), second = [.. ThemeTestFiles.FakeFont(), 1, 2, 3];
        files.WriteFile("source", "fonts/First.ttf", first);
        files.WriteFile("source", "fonts/Second.ttf", second);
        var document = Open(files, "source", """ "typography": { "uiFont": "fonts/First.ttf" } """);
        Set(document, UiFont, Fonts("fonts/Second.ttf"));
        string target = Path.Combine(files.Root, "target");
        document.SaveAs(target, "copy", "Copy");

        Assert.Equal(second, File.ReadAllBytes(Path.Combine(target, "copy", "fonts", "Second.ttf")));
        Assert.False(File.Exists(Path.Combine(target, "copy", "fonts", "First.ttf")));
        Assert.Equal(["copy/fonts/Second.ttf", "copy/theme.json"], document.ReadSavedFiles().Keys);
        Assert.Contains("First.ttf", File.ReadAllText(FileOf(Path.Combine(files.Root, "source"))));
    }

    [Theory]
    [InlineData("fixture-lined")]
    [AtariInlineData("atari-st-gem")]
    public void Saved_files_for_a_preview_exclude_unsaved_typed_edits(string lined)
    {
        using var files = new ThemeTestFiles();
        var document = StyledThemeDocument.Open(FileOf(files.Install(lined)));
        byte[] saved = File.ReadAllBytes(document.FilePath!);
        Set(document, "metrics.controlRadius", Number(13));
        Set(document, UiFont, Fonts(Absent));
        Assert.Equal(saved, document.ReadSavedFiles()[lined + "/theme.json"]);
    }

    [Fact]
    public void Round_trip_of_all_three_sections_is_the_whole_record()
    {
        using var files = new ThemeTestFiles();
        var document = New("modern-dark");
        Set(document, "metrics.windowRadius", Number(13));
        Set(document, "metrics.verticalScrollBarThickness", Number(6));
        Set(document, "decoration.windowButtons", Choice("traffic"));
        Set(document, "decoration.windowButtonPlacement", Choice("left"));
        Set(document, "typography.titleSizeScale", Number(0.6));
        Set(document, "typography.titleWeight", Choice("regular"));
        Set(document, UiFont, Fonts("cell"));
        document.SaveAs(files.Root, "whole", "Whole");

        StyledTheme expected = StyledTheme.Dark with
        {
            Id = "whole", Name = "Whole", Source = StyledThemeSource.External, BaseId = "modern-dark",
            Metrics = StyledMetrics.Modern with { WindowRadius = 13, VerticalScrollBarThickness = 6 },
            Decoration = StyledDecoration.Modern with
            {
                WindowButtons = StyledWindowButtonStyle.Traffic, WindowButtonPlacement = StyledWindowButtonPlacement.Left,
            },
            Typography = StyledTypography.System with
            {
                CellFont = true, TitleSizeScale = 0.6f, TitleWeight = StyledTitleWeight.Regular,
            },
        };
        Assert.Equal(expected, Resolved(files.Root, "whole"));
        var again = StyledThemeDocument.Open(document.FilePath!);
        Assert.False(again.IsDirty);
        Assert.Equal(7, SchemaKeys.Count(k => again.GetProperty(k).IsOverridden));
    }

    [Fact]
    public void Editing_the_repository_themes_in_memory_never_writes_them()
    {
        string[] paths = Directory.GetFiles(PackagedThemes.Directory, "*", SearchOption.AllDirectories);
        byte[][] before = paths.Select(File.ReadAllBytes).ToArray();
        foreach (string folder in RepositoryThemeFolders())
        {
            var document = StyledThemeDocument.Open(FileOf(folder));
            foreach (string key in SchemaKeys) Set(document, key, LegalValues(key)[^1]);
            _ = document.Errors;
            document.Revert();
            document.Save();
        }
        for (int i = 0; i < paths.Length; i++) Assert.Equal(before[i], File.ReadAllBytes(paths[i]));
    }
}
