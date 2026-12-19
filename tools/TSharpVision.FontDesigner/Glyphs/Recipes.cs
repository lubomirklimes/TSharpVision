using System.Globalization;
using System.Text;
using System.Text.Json;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Glyphs;

/// <summary>The operations a recipe can name. The list is fixed: a recipe file cannot add one.</summary>
internal enum RecipeOp { Copy, Compose, Accent, Generate, Bitmap, Alias }

/// <summary>The cell a recipe, or a whole recipe file, was written for; a document of another cell is refused.</summary>
internal sealed record RecipeExpectation(int? Width, int? Height, int? Baseline)
{
    public IEnumerable<string> Mismatches(TvfFont font)
    {
        if (Width is { } w && Height is { } h && (font.Width != w || font.Height != h))
            yield return $"the recipe expects a {w}x{h} cell; the font is {font.Width}x{font.Height}";
        if (Baseline is { } b && font.Baseline != b)
            yield return $"the recipe expects baseline {b}; the font's is {font.Baseline}";
    }

    public override string ToString() =>
        string.Join(", ", new[] { Width is { } w ? $"cell {w}x{Height}" : null, Baseline is { } b ? $"baseline {b}" : null }.OfType<string>());
}

/// <summary>
/// One declarative construction step: what to make (the target character), from what, and how. A recipe is data: it
/// names one operation from a fixed list with its parameters, and nothing in it is executed as code.
/// </summary>
/// <param name="Id">A unique name within the file.</param>
/// <param name="Target">The character it makes.</param>
/// <param name="Alternative">The glyph is added unmapped, as a distinct alternative glyph for the target; it never replaces.</param>
internal sealed record GlyphRecipe(
    string Id, int Target, RecipeOp Op, bool Alternative, ExistingPolicy OnExisting, OverflowPolicy Overflow,
    RecipeExpectation? Expect, string Note,
    GlyphRef? Source, IReadOnlyList<GlyphTransform> Transforms, IReadOnlyList<GlyphComponent> Components, IReadOnlyList<string>? Art,
    IReadOnlyList<(Mark Mark, MarkPlacement? Placement)>? Marks, AccentOptions? Accent, GraphicOptions? Graphic)
{
    /// <summary>The characters of the document this recipe reads, which other recipes may make first.</summary>
    public IEnumerable<int> Reads()
    {
        IEnumerable<GlyphRef?> refs = [Source, .. Components.Select(c => c.Source)];
        foreach (GlyphRef? r in refs)
            if (r is { Font: null, Scalar: { } s }) yield return s;
        if (Op == RecipeOp.Accent && Source == null && AccentComposer.Decompose(Target) is { } parts) yield return parts.Base;
    }

    public string Subject => $"{Id} ({FontWork.Scalar(Target)})";
}

/// <summary>A file of recipes, read strictly; versioned on its own, independent of TVF.</summary>
internal sealed record RecipeBook(string Display, RecipeExpectation? Expect, IReadOnlyList<GlyphRecipe> Recipes)
{
    public const string Format = "tsharpvision-glyph-recipes";
    public const int Version = 1;
    public const int MaxBytes = 1024 * 1024;
    public const int MaxRecipes = 4096;
    public const int MaxArtRows = TvfFormat.MaxSide;

    private static readonly string[] s_ops = ["copy", "transform", "compose", "accent", "generate", "bitmap", "alias"];

    /// <exception cref="GlyphOperationException">Unreadable, malformed, of another version or inconsistent: code <c>invalid-recipe</c>.</exception>
    public static RecipeBook ReadFile(string fullPath, string display)
    {
        byte[] bytes;
        try
        {
            using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > MaxBytes) throw Invalid($"{display}: the recipe file is larger than 1 MiB.");
            bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw Invalid($"{display}: the recipe file cannot be read ({ex.Message}).");
        }
        return Parse(bytes, display);
    }

    public static RecipeBook Parse(byte[] bytes, string display)
    {
        if (bytes.Length > MaxBytes) throw Invalid($"{display}: the recipe file is larger than 1 MiB.");
        ReadOnlyMemory<byte> text = bytes;
        if (text.Span.StartsWith("\uFEFF"u8)) text = text[3..];
        try { FontBuilding.StrictUtf8.GetCharCount(text.Span); }
        catch (DecoderFallbackException) { throw Invalid($"{display}: the recipe file is not valid UTF-8."); }
        JsonDocument document;
        try { document = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 16, AllowDuplicateProperties = false }); }
        catch (JsonException ex) { throw Invalid($"{display}: not valid JSON ({ex.Message})."); }
        using (document)
        {
            try { return Read(document.RootElement, display); }
            catch (InvalidOperationException ex) when (ex is not ObjectDisposedException)
            {
                throw Invalid($"{display}: a string is not valid Unicode text (a lone surrogate escape).");
            }
        }
    }

    /// <summary>
    /// The recipes as JSON text that reads back to the same recipes: ids, targets, operations, sources, transforms,
    /// components, art, marks, mode, policies, expectations, notes, and the accent and generator options the reader
    /// accepts. (Defaults of the file are written into each recipe.)
    /// </summary>
    /// <exception cref="GlyphOperationException">
    /// Code <c>invalid-recipe</c>: a recipe carries an option a recipe file cannot hold (made in code, not read), so
    /// writing it would lose it silently.
    /// </exception>
    public static string Write(RecipeExpectation? expect, IEnumerable<GlyphRecipe> recipes)
    {
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            json.WriteStartObject();
            json.WriteString("format", Format);
            json.WriteNumber("version", Version);
            if (expect != null) WriteExpect(json, expect);
            json.WriteStartArray("recipes");
            foreach (GlyphRecipe r in recipes)
            {
                json.WriteStartObject();
                json.WriteString("id", r.Id);
                json.WriteString("target", $"U+{r.Target:X4}");
                json.WriteString("op", r.Op.ToString().ToLowerInvariant());
                if (r.Alternative) json.WriteString("mode", "alternative");
                if (r.OnExisting != ExistingPolicy.Skip) json.WriteString("onExisting", r.OnExisting.ToString().ToLowerInvariant());
                if (r.Overflow != OverflowPolicy.Reject) json.WriteString("overflow", GlyphTransforms.Name(r.Overflow));
                if (r.Expect != null) WriteExpect(json, r.Expect);
                if (r.Source != null)
                {
                    json.WriteString("source", r.Source.Id is { } id ? $"#{id}" : $"U+{r.Source.Scalar:X4}");
                    if (r.Source.Font != null) json.WriteString("font", r.Source.Font);
                }
                if (r.Transforms.Count > 0)
                {
                    json.WriteStartArray("transforms");
                    foreach (GlyphTransform t in r.Transforms) json.WriteStringValue(t.Text);
                    json.WriteEndArray();
                }
                if (r.Components.Count > 0)
                {
                    json.WriteStartArray("components");
                    foreach (GlyphComponent c in r.Components) json.WriteStringValue(ComponentText(c));
                    json.WriteEndArray();
                }
                if (r.Art != null)
                {
                    json.WriteStartArray("art");
                    foreach (string row in r.Art) json.WriteStringValue(row);
                    json.WriteEndArray();
                }
                if (r.Marks != null)
                {
                    json.WriteStartArray("marks");
                    foreach ((Mark mark, MarkPlacement? placement) in r.Marks)
                        json.WriteStringValue(AccentComposer.Name(mark) + (placement is { } p ? ":" + p.ToString().ToLowerInvariant() : ""));
                    json.WriteEndArray();
                }
                if (r.Op == RecipeOp.Accent && r.Accent is { } accent) WriteAccent(json, r, accent);
                else if (r.Accent != null) throw Invalid($"Recipe '{r.Id}': accent options belong to an accent recipe; they cannot be written for {r.Op}.");
                if (r.Op == RecipeOp.Generate && r.Graphic is { } graphic) WriteGraphic(json, r, graphic);
                else if (r.Graphic != null) throw Invalid($"Recipe '{r.Id}': generator options belong to a generate recipe; they cannot be written for {r.Op}.");
                if (r.Note.Length > 0) json.WriteString("note", r.Note);
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteEndObject();
        }
        // The reader is the one authority on what a recipe file can hold (ranges, mark art, tiles, phases): a value it
        // would refuse is refused here, so Write never produces a file its own reader rejects.
        byte[] written = stream.ToArray();
        try { Parse(written, "the written recipe file"); }
        catch (GlyphOperationException ex) { throw Invalid($"A recipe file cannot hold these recipes: {ex.Message}"); }
        return Encoding.UTF8.GetString(written) + "\n";
    }

    /// <summary>The accent options that differ from what the reader assumes when they are absent.</summary>
    private static void WriteAccent(Utf8JsonWriter json, GlyphRecipe r, AccentOptions a)
    {
        if (a.Room != RoomPolicy.Shift) json.WriteString("room", a.Room.ToString().ToLowerInvariant());
        if (a.Gap != 1)
        {
            if (a.Gap is < 0 or > 4) throw Invalid($"Recipe '{r.Id}': the accent gap {a.Gap} is outside 0-4, which a recipe file cannot hold.");
            json.WriteNumber("gap", a.Gap);
        }
        if (a.AllowTouch) json.WriteBoolean("allowTouch", true);
        if (a.BesideLetters != "dtlL") json.WriteString("besideLetters", a.BesideLetters);
        if (a.MarkFont != null) json.WriteString("markFont", a.MarkFont);
        if (a.Art != null)
        {
            json.WriteStartObject("markArt");
            foreach ((Mark mark, IReadOnlyList<string> rows) in a.Art.OrderBy(p => p.Key))
            {
                json.WriteStartArray(AccentComposer.Name(mark));
                foreach (string row in rows) json.WriteStringValue(row);
                json.WriteEndArray();
            }
            json.WriteEndObject();
        }
        if (!a.Templates) json.WriteBoolean("templates", false);
    }

    /// <summary>The generator options that differ from what the reader assumes when they are absent.</summary>
    private static void WriteGraphic(Utf8JsonWriter json, GlyphRecipe r, GraphicOptions g)
    {
        if (g.Existing != ExistingPolicy.Skip || g.GeometryFrom != null)
            throw Invalid($"Recipe '{r.Id}': geometry from another font and a generator's own existing-glyph policy cannot be written to a recipe file.");
        if (g.ShadeTiles is { } tiles && (tiles.Count > 1 || tiles.Count == 1 && !tiles.ContainsKey(r.Target)))
            throw Invalid($"Recipe '{r.Id}': a recipe file holds one shade tile, for the recipe's own target.");
        if (g.Geometry is { } box)
        {
            void Number(string key, int? value)
            {
                if (value is { } v) json.WriteNumber(key, v);
            }
            Number("row", box.Row);
            Number("column", box.Column);
            Number("rows", box.Rows);
            Number("columns", box.Columns);
            Number("gap", box.Gap);
            if (box.Heavy != 2) json.WriteNumber("heavy", box.Heavy);
        }
        if (g.ShadeTiles is { Count: 1 } one) json.WriteString("tile", one[r.Target]);
        if (g.ShadePhase != default)
        {
            json.WriteStartArray("phase");
            json.WriteStringValue(g.ShadePhase.X.ToString(CultureInfo.InvariantCulture));
            json.WriteStringValue(g.ShadePhase.Y.ToString(CultureInfo.InvariantCulture));
            json.WriteEndArray();
        }
        if (g.AllowSeam) json.WriteBoolean("allowSeam", true);
        if (g.Symbols is { } symbols)
        {
            if (symbols.Margin != 0) json.WriteNumber("margin", symbols.Margin);
            if (symbols.Stroke != 0) json.WriteNumber("stroke", symbols.Stroke);
            if (symbols.Head != 0) json.WriteNumber("head", symbols.Head);
            if (symbols.Axis is { } axis) json.WriteNumber("axis", axis);
        }
    }

    private static void WriteExpect(Utf8JsonWriter json, RecipeExpectation expect)
    {
        json.WriteStartObject("expect");
        if (expect.Width is { } w) json.WriteString("cell", $"{w}x{expect.Height}");
        if (expect.Baseline is { } b) json.WriteNumber("baseline", b);
        json.WriteEndObject();
    }

    public static string ComponentText(GlyphComponent c)
    {
        var parts = new List<string> { c.Art != null ? "art=" + string.Join("/", c.Art) : c.Source!.Id is { } id ? $"#{id}" : $"U+{c.Source.Scalar:X4}" };
        if (c.Source?.Font != null) parts.Add("font=" + c.Source.Font);
        if (c.Dx != 0) parts.Add(string.Create(CultureInfo.InvariantCulture, $"dx={c.Dx}"));
        if (c.Dy != 0) parts.Add(string.Create(CultureInfo.InvariantCulture, $"dy={c.Dy}"));
        if (c.Mode != BlendMode.Or) parts.Add("mode=" + GlyphCompose.Name(c.Mode));
        parts.AddRange(c.Transforms.Select(t => "t=" + t.Text));
        return string.Join(";", parts);
    }

    internal static GlyphOperationException Invalid(string message) => new("invalid-recipe", message);

    private static RecipeBook Read(JsonElement root, string display)
    {
        var at = new JsonFields(display, "the recipe file");
        at.Object(root, ["$schema", "format", "version", "expect", "defaults", "recipes"]);
        if (at.String(root, "format", true) != Format) throw at.Error("format", $"must be \"{Format}\"");
        int version = at.Integer(root, "version", true)!.Value;
        if (version != Version) throw Invalid($"{display}: recipe version {version} is not supported; this build reads version {Version}.");
        at.String(root, "$schema", false);
        RecipeExpectation? expect = root.TryGetProperty("expect", out JsonElement e) ? Expectation(at, e) : null;
        var defaults = (Existing: ExistingPolicy.Skip, Overflow: OverflowPolicy.Reject);
        if (root.TryGetProperty("defaults", out JsonElement d))
        {
            var dat = new JsonFields(display, "defaults");
            dat.Object(d, ["onExisting", "overflow"]);
            defaults = (Existing(dat, d, ExistingPolicy.Skip), Overflow(dat, d, OverflowPolicy.Reject));
        }
        if (!root.TryGetProperty("recipes", out JsonElement list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() == 0)
            throw at.Error("recipes", "must be a list of at least one recipe");
        if (list.GetArrayLength() > MaxRecipes) throw at.Error("recipes", $"has more than {MaxRecipes} recipes");
        var recipes = new List<GlyphRecipe>();
        int index = 0;
        foreach (JsonElement item in list.EnumerateArray())
            recipes.Add(Recipe(new JsonFields(display, $"recipes[{++index}]"), item, defaults));
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var targets = new Dictionary<int, string>();
        foreach (GlyphRecipe r in recipes)
        {
            if (!ids.Add(r.Id)) throw Invalid($"{display}: two recipes are named '{r.Id}'.");
            if (!r.Alternative && !targets.TryAdd(r.Target, r.Id))
                throw new GlyphOperationException("mapping-conflict", $"{display}: '{targets[r.Target]}' and '{r.Id}' both make {GlyphRef.Describe(r.Target)}; make one an alternative.");
        }
        return new RecipeBook(display, expect, recipes);
    }

    private static RecipeExpectation Expectation(JsonFields at, JsonElement e)
    {
        var eat = at.At("expect");
        eat.Object(e, ["cell", "baseline"]);
        int? w = null, h = null;
        if (eat.String(e, "cell", false) is { } cell)
        {
            string[] parts = cell.Split('x');
            if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int pw)
                || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int ph)
                || pw is < 1 or > TvfFormat.MaxSide || ph is < 1 or > TvfFormat.MaxSide)
                throw eat.Error("cell", "is WxH, such as 8x16");
            (w, h) = (pw, ph);
        }
        return new RecipeExpectation(w, h, eat.Integer(e, "baseline"));
    }

    private static ExistingPolicy Existing(JsonFields at, JsonElement e, ExistingPolicy fallback) =>
        at.String(e, "onExisting", false) switch
        {
            null => fallback,
            "skip" => ExistingPolicy.Skip,
            "fail" => ExistingPolicy.Fail,
            "replace" => ExistingPolicy.Replace,
            _ => throw at.Error("onExisting", "takes skip, fail or replace"),
        };

    private static OverflowPolicy Overflow(JsonFields at, JsonElement e, OverflowPolicy fallback) =>
        at.String(e, "overflow", false) switch
        {
            null => fallback,
            "reject" => OverflowPolicy.Reject,
            "clip" => OverflowPolicy.Clip,
            _ => throw at.Error("overflow", "takes reject or clip"),
        };

    private static GlyphRecipe Recipe(JsonFields at, JsonElement e, (ExistingPolicy Existing, OverflowPolicy Overflow) defaults)
    {
        if (e.ValueKind != JsonValueKind.Object) throw Invalid($"{at.File}: {at.Where} must be a JSON object.");
        string op = at.String(e, "op", true)!;
        if (!s_ops.Contains(op)) throw at.Error("op", $"'{op}' is not an operation; the operations are {string.Join(", ", s_ops)}");
        string[] common = ["id", "target", "op", "mode", "onExisting", "overflow", "expect", "note"];
        string[] specific = op switch
        {
            "copy" or "transform" => ["source", "font", "transforms"],
            "compose" => ["components"],
            "accent" => ["source", "font", "marks", "room", "gap", "allowTouch", "besideLetters", "markFont", "markArt", "templates"],
            "generate" => ["row", "column", "rows", "columns", "gap", "heavy", "tile", "phase", "allowSeam", "margin", "stroke", "head", "axis"],
            "bitmap" => ["art"],
            _ => ["source"],
        };
        at.Object(e, [.. common, .. specific]);
        string id = at.String(e, "id", true)!;
        if (id.Length is < 1 or > 64 || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'))
            throw at.Error("id", "is 1-64 characters a-z, A-Z, 0-9, '-', '_' and '.'");
        at = at.At($"{at.Where} '{id}'");
        int target = Scalar(at, at.String(e, "target", true)!, "target");
        bool alternative = (at.String(e, "mode", false) ?? "map") switch
        {
            "map" => false,
            "alternative" => true,
            _ => throw at.Error("mode", "takes map or alternative"),
        };
        ExistingPolicy existing = Existing(at, e, defaults.Existing);
        OverflowPolicy overflow = Overflow(at, e, defaults.Overflow);
        RecipeExpectation? expect = e.TryGetProperty("expect", out JsonElement x) ? Expectation(at, x) : null;
        string note = at.String(e, "note", false) ?? "";
        if (note.Length > 500) throw at.Error("note", "is at most 500 characters");
        string? font = at.String(e, "font", false);
        GlyphRef? source = at.String(e, "source", false) is { } s ? Ref(at, s, font) : null;
        IReadOnlyList<GlyphTransform> transforms = [];
        IReadOnlyList<GlyphComponent> components = [];
        IReadOnlyList<string>? art = null;
        IReadOnlyList<(Mark, MarkPlacement?)>? marks = null;
        AccentOptions? accent = null;
        GraphicOptions? graphic = null;
        RecipeOp kind;
        switch (op)
        {
            case "copy" or "transform":
                kind = RecipeOp.Copy;
                if (source == null) throw at.Error("source", "is required");
                transforms = Guard(at, "transforms", () => GlyphTransform.ParseAll(at.Strings(e, "transforms", GlyphTransform.MaxSteps)));
                break;
            case "compose":
            {
                kind = RecipeOp.Compose;
                if (!e.TryGetProperty("components", out JsonElement list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() == 0)
                    throw at.Error("components", "must be a list of at least one component");
                if (list.GetArrayLength() > GlyphComponent.MaxComponents) throw at.Error("components", $"has more than {GlyphComponent.MaxComponents} components");
                var parsed = new List<GlyphComponent>();
                foreach (JsonElement c in list.EnumerateArray())
                {
                    if (c.ValueKind != JsonValueKind.String) throw at.Error("components", "must be a list of component strings");
                    string text = c.GetString()!;
                    GlyphComponent component = Guard(at, "components", () => GlyphCompose.ParseComponent(text));
                    if (component.Art is { Count: > MaxArtRows }) throw at.Error("components", $"art has at most {MaxArtRows} rows");
                    parsed.Add(component);
                }
                components = parsed;
                break;
            }
            case "accent":
            {
                kind = RecipeOp.Accent;
                var list = new List<(Mark, MarkPlacement?)>();
                foreach (string m in at.Strings(e, "marks", 4))
                {
                    string[] parts = m.Split(':');
                    Mark mark = AccentComposer.ParseMark(parts[0]) ?? throw at.Error("marks", $"'{parts[0]}' is not a mark; the marks are {string.Join(", ", Enum.GetValues<Mark>().Select(AccentComposer.Name))}");
                    MarkPlacement? placement = parts.Length == 1 ? null : parts[1] switch
                    {
                        "above" => MarkPlacement.Above,
                        "below" => MarkPlacement.Below,
                        "beside" => MarkPlacement.Beside,
                        _ => throw at.Error("marks", "places a mark above, below or beside, as caron:beside"),
                    };
                    list.Add((mark, placement));
                }
                if (list.Count > 0) marks = list;
                else if (source != null) throw at.Error("marks", "are required when the base is given");
                RoomPolicy room = (at.String(e, "room", false) ?? "shift") switch
                {
                    "reject" => RoomPolicy.Reject,
                    "shift" => RoomPolicy.Shift,
                    "elide" => RoomPolicy.Elide,
                    _ => throw at.Error("room", "takes reject, shift or elide"),
                };
                int gap = at.Integer(e, "gap") ?? 1;
                if (gap is < 0 or > 4) throw at.Error("gap", "is 0-4");
                Dictionary<Mark, IReadOnlyList<string>>? markArt = null;
                if (e.TryGetProperty("markArt", out JsonElement ma))
                {
                    if (ma.ValueKind != JsonValueKind.Object) throw at.Error("markArt", "is an object of marks and art rows");
                    markArt = [];
                    foreach (JsonProperty p in ma.EnumerateObject())
                    {
                        Mark mark = AccentComposer.ParseMark(p.Name) ?? throw at.Error("markArt", $"'{p.Name}' is not a mark");
                        if (p.Value.ValueKind != JsonValueKind.Array || p.Value.GetArrayLength() is 0 or > MaxArtRows || p.Value.EnumerateArray().Any(r => r.ValueKind != JsonValueKind.String))
                            throw at.Error("markArt", "gives each mark as a list of art rows");
                        markArt[mark] = [.. p.Value.EnumerateArray().Select(r => r.GetString()!)];
                        Guard(at, "markArt", () => Bitmaps.Piece(markArt[mark]));
                    }
                }
                string beside = at.String(e, "besideLetters", false) ?? "dtlL";
                if (beside.Length > 32) throw at.Error("besideLetters", "is at most 32 letters");
                accent = new AccentOptions(room, gap, at.Boolean(e, "allowTouch", false), beside, at.String(e, "markFont", false), markArt,
                    at.Boolean(e, "templates", true));
                break;
            }
            case "generate":
            {
                kind = RecipeOp.Generate;
                if (GraphicGenerator.KindOf(target) == null)
                    throw at.Error("target", $"{GlyphRef.Describe(target)} is not a character any generator draws");
                int? Small(string key, int max)
                {
                    int? v = at.Integer(e, key);
                    return v is null or (>= 0 and <= TvfFormat.MaxSide) && (v ?? 0) <= max ? v : throw at.Error(key, $"is 0-{max}");
                }
                int? row = Small("row", 63), column = Small("column", 63), rows = Small("rows", 32), columns = Small("columns", 32), gap = Small("gap", 16);
                int heavy = Small("heavy", 4) ?? 2;
                if (heavy < 2) throw at.Error("heavy", "is 2-4");
                if (rows == 0) throw at.Error("rows", "is 1-32");
                if (columns == 0) throw at.Error("columns", "is 1-32");
                string? tile = at.String(e, "tile", false);
                Dictionary<int, string>? tiles = tile != null ? new() { [target] = tile } : null;
                if (tile != null) Guard(at, "tile", () => Shades.Parse("tile", tile));
                (int, int) phase = default;
                List<string> phaseText = at.Strings(e, "phase", 2);
                if (phaseText.Count > 0)
                {
                    if (phaseText.Count != 2 || !int.TryParse(phaseText[0], NumberStyles.None, CultureInfo.InvariantCulture, out int px)
                        || !int.TryParse(phaseText[1], NumberStyles.None, CultureInfo.InvariantCulture, out int py) || px > 15 || py > 15)
                        throw at.Error("phase", "is two numbers 0-15 as text, such as [\"1\", \"0\"]");
                    phase = (px, py);
                }
                graphic = new GraphicOptions(ExistingPolicy.Skip, new BoxGeometry.Settings(row, column, rows, columns, gap, heavy), null,
                    tiles, phase, at.Boolean(e, "allowSeam", false),
                    new SymbolOptions(Small("margin", 16) ?? 0, Small("stroke", 16) ?? 0, Small("head", 32) ?? 0, Small("axis", 63)));
                break;
            }
            case "bitmap":
            {
                kind = RecipeOp.Bitmap;
                List<string> rows = at.Strings(e, "art", MaxArtRows);
                if (rows.Count == 0) throw at.Error("art", "is required: the glyph's rows of # and .");
                Guard(at, "art", () => Bitmaps.Piece(rows));
                art = rows;
                break;
            }
            default:
                kind = RecipeOp.Alias;
                if (source == null) throw at.Error("source", "is required: the glyph whose character is aliased");
                if (alternative) throw at.Error("mode", "cannot be alternative for an alias");
                break;
        }
        return new GlyphRecipe(id, target, kind, alternative, existing, overflow, expect, note, source, transforms, components, art, marks, accent, graphic);
    }

    private static int Scalar(JsonFields at, string text, string key)
    {
        try { return FontEdits.ParseScalar(text); }
        catch (FontEditException) { throw at.Error(key, $"'{text}' is not a character or a code point such as U+010C"); }
    }

    private static GlyphRef Ref(JsonFields at, string text, string? font)
    {
        if (font != null && font.Length is < 1 or > 40) throw at.Error("font", "is a reference font's name");
        return Guard(at, "source", () => GlyphRef.Parse(text, font));
    }

    private static T Guard<T>(JsonFields at, string key, Func<T> parse)
    {
        try { return parse(); }
        catch (GlyphOperationException ex) { throw Invalid($"{at.File}: {at.Where}: '{key}': {ex.Message}"); }
    }

    /// <summary>Strict reading of JSON objects with the location in every message.</summary>
    private sealed class JsonFields(string file, string where)
    {
        public string File => file;

        public string Where => where;

        public JsonFields At(string place) => new(file, place);

        public GlyphOperationException Error(string key, string problem) => Invalid($"{file}: {where}: '{key}' {problem}.");

        public void Object(JsonElement element, string[] allowed)
        {
            if (element.ValueKind != JsonValueKind.Object) throw Invalid($"{file}: {where} must be a JSON object.");
            foreach (JsonProperty property in element.EnumerateObject())
                if (!allowed.Contains(property.Name))
                    throw Invalid($"{file}: {where}: unknown property '{property.Name}'. Expected: {string.Join(", ", allowed)}.");
        }

        public string? String(JsonElement element, string key, bool required)
        {
            if (!element.TryGetProperty(key, out JsonElement value)) return required ? throw Error(key, "is required") : null;
            return value.ValueKind == JsonValueKind.String ? value.GetString() : throw Error(key, "must be a string");
        }

        public int? Integer(JsonElement element, string key, bool required = false)
        {
            if (!element.TryGetProperty(key, out JsonElement value)) return required ? throw Error(key, "is required") : null;
            return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int n) ? n : throw Error(key, "must be a whole number");
        }

        public bool Boolean(JsonElement element, string key, bool fallback)
        {
            if (!element.TryGetProperty(key, out JsonElement value)) return fallback;
            return value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => throw Error(key, "must be true or false"),
            };
        }

        public List<string> Strings(JsonElement element, string key, int max)
        {
            if (!element.TryGetProperty(key, out JsonElement value)) return [];
            if (value.ValueKind != JsonValueKind.Array || value.EnumerateArray().Any(i => i.ValueKind != JsonValueKind.String))
                throw Error(key, "must be a list of strings");
            if (value.GetArrayLength() > max) throw Error(key, $"has more than {max} items");
            return [.. value.EnumerateArray().Select(i => i.GetString()!)];
        }
    }
}

/// <summary>What a recipe made, or why it did not.</summary>
/// <param name="Glyph">The glyph, or null when it was refused or skipped.</param>
/// <param name="Status"><c>made</c>, <c>kept-existing</c>, <c>refused</c> or <c>blocked</c> (a recipe it depends on did not run).</param>
internal sealed record RecipeOutcome(GlyphRecipe Recipe, TvfGlyph? Glyph, string Status, string Message, int? Id);

/// <summary>A run of recipes: the outcomes in execution order and the resulting font.</summary>
internal sealed record RecipeRun(IReadOnlyList<RecipeOutcome> Outcomes, OperationResult Result)
{
    public bool Failed => Outcomes.Any(o => o.Status is "refused" or "blocked");
}

/// <summary>
/// Runs recipes in dependency order. A recipe that reads a character another recipe makes runs after it; among
/// independent recipes the file order stands, so the order is deterministic. A cycle is refused before anything runs.
/// Each recipe sees the document as the recipes before it left it; the reference fonts are never changed.
/// </summary>
internal static class RecipeRunner
{
    /// <summary>The execution order, or a cycle error naming the recipes in it.</summary>
    public static IReadOnlyList<GlyphRecipe> Order(IReadOnlyList<GlyphRecipe> recipes)
    {
        var makers = recipes.Where(r => !r.Alternative).ToDictionary(r => r.Target, r => r);
        var after = recipes.ToDictionary(r => r, r => r.Reads().Where(makers.ContainsKey).Select(s => makers[s]).Where(m => m != r).Distinct().ToList());
        // A recipe that reads its own target edits the glyph the document already has: that is not a dependency.
        var order = new List<GlyphRecipe>();
        var state = new Dictionary<GlyphRecipe, int>(); // 1 visiting, 2 done
        var path = new Stack<GlyphRecipe>();
        void Visit(GlyphRecipe r)
        {
            if (state.GetValueOrDefault(r) == 2) return;
            if (state.GetValueOrDefault(r) == 1)
            {
                string cycle = string.Join(" -> ", path.Reverse().SkipWhile(p => p != r).Append(r).Select(p => p.Id));
                throw new GlyphOperationException("cyclic-recipe", $"The recipes depend on each other in a cycle: {cycle}.");
            }
            state[r] = 1;
            path.Push(r);
            foreach (GlyphRecipe dependency in after[r]) Visit(dependency);
            path.Pop();
            state[r] = 2;
            order.Add(r);
        }
        foreach (GlyphRecipe r in recipes) Visit(r);
        return order;
    }

    /// <summary>
    /// Runs the chosen recipes (all when <paramref name="only"/> is null) against the document. With
    /// <paramref name="keepGoing"/> false, the first refusal stops the run and nothing is changed; with true, refused
    /// recipes and those depending on them are reported and the rest are applied.
    /// </summary>
    public static RecipeRun Run(FontSet fonts, RecipeBook book, IReadOnlyCollection<string>? only = null, bool keepGoing = false)
    {
        TvfFont start = fonts.Document;
        if (book.Expect is { } expect && expect.Mismatches(start).ToList() is { Count: > 0 } problems)
            throw new GlyphOperationException("incompatible-geometry", $"{book.Display}: {string.Join("; ", problems)}.");
        if (only != null)
            foreach (string id in only)
                if (book.Recipes.All(r => r.Id != id)) throw new GlyphOperationException("missing-source", $"{book.Display} has no recipe '{id}'.");
        IReadOnlyList<GlyphRecipe> order = Order(book.Recipes);
        var selected = only == null ? null : new HashSet<string>(only, StringComparer.Ordinal);
        var work = new FontWork(start);
        var outcomes = new List<RecipeOutcome>();
        var failed = new HashSet<int>();
        var makers = book.Recipes.Where(r => !r.Alternative).ToDictionary(r => r.Target, r => r);
        foreach (GlyphRecipe recipe in order)
        {
            if (selected != null && !selected.Contains(recipe.Id)) continue;
            if (recipe.Reads().Where(failed.Contains).Select(s => (int?)s).FirstOrDefault() is { } blocker)
            {
                outcomes.Add(new RecipeOutcome(recipe, null, "blocked", $"{GlyphRef.Describe(blocker)}, which it reads, was not made.", null));
                failed.Add(recipe.Target);
                continue;
            }
            fonts.Document = work.Font;
            try
            {
                outcomes.Add(RunOne(fonts, recipe, work));
            }
            catch (GlyphOperationException ex) when (ex.Code is not "invalid-recipe")
            {
                if (!keepGoing)
                {
                    fonts.Document = start;
                    throw new GlyphOperationException(ex.Code, $"Recipe '{recipe.Id}' ({GlyphRef.Describe(recipe.Target)}): {ex.Message} Nothing was changed.");
                }
                outcomes.Add(new RecipeOutcome(recipe, null, "refused", ex.Message, null));
                if (makers.GetValueOrDefault(recipe.Target) == recipe) failed.Add(recipe.Target);
                work.Note("refused", recipe.Subject, ex.Message);
            }
        }
        fonts.Document = start;
        foreach (RecipeOutcome o in outcomes.Where(o => o.Status == "blocked")) work.Note("blocked", o.Recipe.Subject, o.Message);
        return new RecipeRun(outcomes, work.Result());
    }

    private static RecipeOutcome RunOne(FontSet fonts, GlyphRecipe recipe, FontWork work)
    {
        TvfFont font = fonts.Document;
        if (recipe.Expect is { } expect && expect.Mismatches(font).ToList() is { Count: > 0 } problems)
            throw new GlyphOperationException("incompatible-geometry", string.Join("; ", problems) + ".");
        bool mapped = font.Unicode.ContainsKey(recipe.Target);
        if (!recipe.Alternative && mapped && recipe.OnExisting == ExistingPolicy.Skip)
        {
            work.Note("kept-existing", recipe.Subject, $"{GlyphRef.Describe(recipe.Target)} is already mapped; recipe '{recipe.Id}' kept it.");
            return new RecipeOutcome(recipe, null, "kept-existing", "already mapped; kept", font.Unicode[recipe.Target]);
        }
        if (!recipe.Alternative && mapped && recipe.OnExisting == ExistingPolicy.Fail)
            throw new GlyphOperationException("mapping-conflict", $"{GlyphRef.Describe(recipe.Target)} is already mapped to glyph {font.Unicode[recipe.Target]}.");
        if (recipe.Op == RecipeOp.Alias)
        {
            (TvfFont _, int sourceId, _) = recipe.Source!.Resolve(fonts);
            if (recipe.Source.Font != null)
                throw new GlyphOperationException("invalid-operation", "An alias maps a character to a glyph of the document; copy from a reference instead.");
            work.Alias(recipe.Target, sourceId, recipe.OnExisting);
            return new RecipeOutcome(recipe, font.Glyphs[sourceId], "made", $"aliased to glyph {sourceId}", sourceId);
        }
        (TvfGlyph glyph, Construction construction, IReadOnlyList<string> notes, int clipped) = Make(fonts, recipe);
        construction = construction.WithRecipe(recipe.Id);
        foreach (string note in notes) work.Note("note", recipe.Subject, note);
        if (clipped > 0) work.Note("clipped", recipe.Subject, $"{clipped} pixel(s) were clipped (overflow clip).");
        int id;
        if (recipe.Alternative) id = work.Add(glyph, construction, []);
        else id = work.Put(recipe.Target, glyph, construction, recipe.OnExisting)!.Value;
        return new RecipeOutcome(recipe, glyph, "made", string.Join("; ", notes), id);
    }

    /// <summary>The glyph of one recipe against the fonts as they are, without changing anything.</summary>
    public static (TvfGlyph Glyph, Construction Construction, IReadOnlyList<string> Notes, int Clipped) Make(FontSet fonts, GlyphRecipe recipe)
    {
        TvfFont font = fonts.Document;
        var parameters = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (recipe.Note.Length > 0) parameters["note"] = recipe.Note;
        switch (recipe.Op)
        {
            case RecipeOp.Copy:
            {
                (TvfFont from, _, TvfGlyph glyph) = recipe.Source!.Resolve(fonts);
                var notes = new List<string>();
                if (!ReferenceEquals(from, font))
                {
                    TvfGlyph? fitted = FontEdits.TryFit(glyph, from.Baseline, font.Width, font.Height, font.Baseline);
                    if (fitted == null && recipe.Overflow == OverflowPolicy.Reject)
                        throw new GlyphOperationException("incompatible-geometry",
                            $"{recipe.Source} ({glyph.Width}x{glyph.Height}) does not fit the {font.Width}x{font.Height} cell without losing ink.");
                    glyph = fitted ?? FontEdits.Fit(glyph, from.Baseline, font.Width, font.Height, font.Baseline);
                    notes.Add($"{recipe.Source} fitted from {from.Width}x{from.Height} into {font.Width}x{font.Height}{(fitted == null ? " with clipping" : "")}");
                }
                StepOutcome outcome = GlyphTransforms.Run(glyph, font.Baseline, recipe.Transforms);
                if (outcome.Clipped > 0 && recipe.Overflow == OverflowPolicy.Reject)
                    throw new GlyphOperationException("clipping", $"the transforms push {outcome.Clipped} pixel(s) out of the cell.");
                notes.AddRange(outcome.Notes);
                parameters["steps"] = string.Join(" ", recipe.Transforms.Select(t => t.Text));
                parameters["overflow"] = GlyphTransforms.Name(recipe.Overflow);
                string kind = recipe.Transforms.Count == 0 ? "copied" : "transformed";
                return (outcome.Glyph, Construction.Of(kind, "recipe-copy", parameters, [recipe.Source.Source(fonts)]), notes, outcome.Clipped);
            }
            case RecipeOp.Compose:
            {
                Composed composed = GlyphCompose.Compose(fonts, font.Width, font.Height, font.Baseline, recipe.Components, recipe.Overflow);
                for (int i = 0; i < recipe.Components.Count; i++) parameters[$"component{i + 1:D2}"] = RecipeBook.ComponentText(recipe.Components[i]);
                parameters["overflow"] = GlyphTransforms.Name(recipe.Overflow);
                return (composed.Glyph, Construction.Of("composed", "compose", parameters, composed.Sources), composed.Notes, composed.Clipped);
            }
            case RecipeOp.Accent:
            {
                AccentProposal proposal = AccentComposer.Make(fonts, recipe.Target, recipe.Source, recipe.Marks, recipe.Accent ?? new AccentOptions());
                if (proposal.Glyph is not { } glyph || proposal.Construction is not { } construction)
                    throw new GlyphOperationException("no-room", proposal.Note);
                var notes = new List<string> { proposal.Note };
                if (!proposal.IsSafe && !proposal.Note.Contains("check it", StringComparison.Ordinal)) notes.Add("check it: the letter was changed or the mark touches it");
                return (glyph, construction, notes, 0);
            }
            case RecipeOp.Generate:
            {
                GeneratedGlyph made = GraphicGenerator.Generate(font, recipe.Target, recipe.Graphic ?? new GraphicOptions());
                return (made.Glyph, made.Construction, made.Notes, 0);
            }
            default:
            {
                TvfGlyph art = Bitmaps.Piece(recipe.Art!);
                if (art.Width != font.Width || art.Height != font.Height)
                    throw new GlyphOperationException("incompatible-geometry",
                        $"the bitmap is {art.Width}x{art.Height}; the cell is {font.Width}x{font.Height}.");
                parameters["art"] = string.Join("/", recipe.Art!);
                return (art, Construction.Of("drawn", "bitmap", parameters), [], 0);
            }
        }
    }
}
