using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using TSharpVision.Tvf;

namespace TSharpVision.Drivers.SDL.Gpu.Styled;

/// <summary>
/// One parsed, validated, <b>unresolved</b> <c>theme.json</c> (overrides over its <see cref="BaseTheme"/>). Assets
/// are already checked and decoded: resolving a definition never touches the disk.
/// </summary>
internal sealed class StyledThemeDefinition
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string BaseTheme { get; init; }
    /// <summary>The theme folder's name (diagnostics; never an absolute path).</summary>
    public required string FolderName { get; init; }
    public bool? IsDark { get; set; }
    /// <summary>The file's <c>description</c> (empty when absent); not inherited from the base.</summary>
    public string Description { get; init; } = "";
    public Dictionary<string, uint> Colors { get; } = new(StringComparer.Ordinal);
    /// <summary><c>cellPalette</c> overrides, index (0-15) → <c>0xRRGGBB</c>; other indices are inherited.</summary>
    public Dictionary<int, uint> CellPalette { get; } = new();
    public float? ControlRadius, WindowRadius, MenuRadius, BorderWidth, FocusRingWidth, FocusRingGap, ShadowOffset;
    // Metrics (null = inherited).
    public float? VerticalScrollBarThickness, HorizontalScrollBarThickness, WindowCloseInset, WindowZoomInset;
    public StyledCornerStyle? Corners;
    public StyledButtonStyle? Buttons;
    public StyledShadowStyle? Shadows;
    public StyledWindowButtonStyle? WindowButtons;
    public StyledCheckMarkStyle? CheckMark;
    public StyledTitleAlignment? TitleAlignment;
    // Decorations (null = inherited).
    public StyledTitleBarStyle? TitleBar;
    public StyledTitleFill? TitleFill;
    public StyledWindowFrameStyle? WindowFrame;
    public StyledCloseIcon? CloseIcon;
    public StyledZoomIcon? ZoomIcon;
    public StyledDefaultButtonStyle? DefaultButton;
    public StyledFieldStyle? Fields;
    public StyledCheckBoxStyle? CheckBoxes;
    public StyledScrollBarStyle? ScrollBars;
    public StyledArrowStyle? Arrows;
    public StyledFocusStyle? Focus;
    public StyledBarHighlightStyle? BarHighlight;
    public StyledDesktopPattern? DesktopPattern;
    // Decorations (null = inherited).
    public StyledWindowButtonPlacement? WindowButtonPlacement;
    public StyledListFrameStyle? ListFrame;
    // Decorations (null = inherited).
    public StyledHotkeyEmphasis? HotkeyEmphasis;
    public StyledMenuAttachment? MenuAttachment;
    /// <summary>
    /// The <c>typography</c> keys the file sets; every other typography field is inherited from the base theme
    /// (earlier versions replaced the base typography as a whole). Null when the file has no <c>typography</c> object.
    /// </summary>
    public StyledTypographyOverride? Typography;
    public StyledLogo? Logo;
    // The logo object's own options (null = StyledLogo's default) and its path as written, for editors.
    public StyledLogoPlacement? LogoPlacement;
    public int? LogoMaxWidthCells, LogoMaxHeightCells;
    public float? LogoOpacity;
    public string? LogoPath;
    public List<string> Warnings { get; } = new();
}

/// <summary>
/// The typography keys one theme file sets (null = inherited). Setting <see cref="UiFont"/> (a path or the
/// cell font) also replaces the base's semibold face, which then comes from <see cref="UiFontSemibold"/> or is
/// synthesised from the new regular face, so a family never mixes two typefaces.
/// </summary>
internal sealed record StyledTypographyOverride
{
    public bool SetsUiFont { get; init; }
    public string? UiFont { get; init; }
    public bool CellFont { get; init; }
    public string? UiFontSemibold { get; init; }
    // Content hashes, of .tvf faces only.
    public string UiFontContent { get; init; } = "";
    public string UiFontSemiboldContent { get; init; } = "";
    /// <summary><c>uiFont</c> as written (editors show it); resolving never reads it.</summary>
    public IReadOnlyList<string>? UiFontDeclared { get; init; }
    /// <summary><c>uiFontSemibold</c> as written.</summary>
    public IReadOnlyList<string>? UiFontSemiboldDeclared { get; init; }
    public float? SizeScale { get; init; }
    public StyledTextRendering? Rendering { get; init; }
    public float? TitleSizeScale { get; init; }
    public StyledTitleWeight? TitleWeight { get; init; }
    public StyledTitleCentering? TitleCentering { get; init; }
    public float? TitleOffset { get; init; }
    public StyledGraphicGlyphs? GraphicGlyphs { get; init; }
    public StyledPixelScaling? PixelScaling { get; init; }
    public float? PixelGridWidth { get; init; }
    public float? PixelGridHeight { get; init; }
    public StyledBoldSynthesis? BoldSynthesis { get; init; }
    public StyledCellGrid? CellGrid { get; init; }
    // Resolved by the catalog into StyledTheme.CellFace, apart from the UI typography.
    public bool SetsCellFace { get; init; }
    /// <summary>Null with <see cref="SetsCellFace"/>: the built-in cell font (<c>cell</c>, or no installed reference).</summary>
    public StyledCellFace? CellFace { get; init; }
    /// <summary><c>cellFont</c> as written.</summary>
    public IReadOnlyList<string>? CellFontDeclared { get; init; }

    /// <summary>
    /// Whether the file names the typography key <paramref name="name"/> itself (diagnostics: which theme of a chain a
    /// value comes from). <c>uiFontSemibold</c> counts as declared by the file that sets <c>uiFont</c>, which replaces it.
    /// </summary>
    public bool Declares(string name) => name switch
    {
        "uiFont" => SetsUiFont,
        "uiFontSemibold" => SetsUiFont || UiFontSemiboldDeclared != null,
        "cellFont" => SetsCellFace,
        "sizeScale" => SizeScale != null,
        "rendering" => Rendering != null,
        "titleSizeScale" => TitleSizeScale != null,
        "titleWeight" => TitleWeight != null,
        "titleCentering" => TitleCentering != null,
        "titleOffset" => TitleOffset != null,
        "graphicGlyphs" => GraphicGlyphs != null,
        "pixelScaling" => PixelScaling != null,
        "pixelGridWidth" => PixelGridWidth != null,
        "pixelGridHeight" => PixelGridHeight != null,
        "boldSynthesis" => BoldSynthesis != null,
        "cellGrid" => CellGrid != null,
        _ => false,
    };

    public StyledTypography ApplyTo(StyledTypography b) => b with
    {
        RegularPath = SetsUiFont ? UiFont : b.RegularPath,
        CellFont = SetsUiFont ? CellFont : b.CellFont,
        SemiboldPath = SetsUiFont ? UiFontSemibold : UiFontSemibold ?? b.SemiboldPath,
        RegularContent = SetsUiFont ? UiFontContent : b.RegularContent,
        SemiboldContent = SetsUiFont || UiFontSemibold != null ? UiFontSemiboldContent : b.SemiboldContent,
        SizeScale = SizeScale ?? b.SizeScale,
        Rendering = Rendering ?? b.Rendering,
        TitleSizeScale = TitleSizeScale ?? b.TitleSizeScale,
        TitleWeight = TitleWeight ?? b.TitleWeight,
        TitleCentering = TitleCentering ?? b.TitleCentering,
        TitleOffset = TitleOffset ?? b.TitleOffset,
        GraphicGlyphs = GraphicGlyphs ?? b.GraphicGlyphs,
        PixelScaling = PixelScaling ?? b.PixelScaling,
        PixelGridWidth = PixelGridWidth is float w ? (int)w : b.PixelGridWidth,
        PixelGridHeight = PixelGridHeight is float h ? (int)h : b.PixelGridHeight,
        BoldSynthesis = BoldSynthesis ?? b.BoldSynthesis,
        CellGrid = CellGrid ?? b.CellGrid,
    };
}

/// <summary>Outcome of loading one theme folder: a definition, or the reasons it is invalid.</summary>
internal sealed record StyledThemeLoadResult(StyledThemeDefinition? Definition, IReadOnlyList<string> Errors, string FolderName)
{
    public bool IsValid => Definition != null && Errors.Count == 0;
}

/// <summary>
/// External theme format, schema version 1 (see <c>docs/styled-themes.md</c>). Strict: unknown keys, unknown
/// colour tokens, bad values, unsafe or missing asset paths, oversized files and corrupt images are errors; the theme is
/// then listed as invalid and never applied. Reads only the given folder: <c>theme.json</c> and the files it names.
/// No code, shader or expression is ever loaded.
/// </summary>
internal static class StyledThemeLoader
{
    internal const int SchemaVersion = 1;
    internal const string FileName = "theme.json";
    internal const int MaxThemeFileBytes = 64 * 1024;
    internal const long MaxFontBytes = 32L * 1024 * 1024;
    internal const int MaxNameLength = 64;
    internal const int MaxDescriptionLength = 512;
    /// <summary>Entries of a <c>uiFont</c> / <c>uiFontSemibold</c> fallback list.</summary>
    internal const int MaxFontFallbacks = 8;

    private static readonly HashSet<string> RootKeys = new(StringComparer.Ordinal)
    {
        "$schema", "schemaVersion", "id", "name", "description", "baseTheme", "appearance",
        "colors", "metrics", "decoration", "typography", "assets", "cellPalette",
    };

    /// <summary>Loads <c>theme.json</c> of <paramref name="themeFolder"/> (an existing directory).</summary>
    public static StyledThemeLoadResult Load(string themeFolder)
    {
        string folderName = Path.GetFileName(Path.TrimEndingDirectorySeparator(themeFolder));
        try
        {
            if (IsReparsePoint(themeFolder)) return Fail("the theme folder is a symbolic link or junction");
            string file = Path.Combine(themeFolder, FileName);
            if (!File.Exists(file)) return Fail($"{FileName} not found");
            if (IsReparsePoint(file)) return Fail($"{FileName} is a symbolic link");
            byte[] bytes;
            using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (fs.Length > MaxThemeFileBytes) return Fail($"{FileName} is larger than {MaxThemeFileBytes / 1024} KiB");
                bytes = new byte[fs.Length];
                fs.ReadExactly(bytes);
            }
            return Load(themeFolder, bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Fail($"{FileName} could not be read ({ex.GetType().Name})");
        }

        StyledThemeLoadResult Fail(string message) => new(null, [message], folderName);
    }

    /// <summary>
    /// Validates <paramref name="bytes"/> as the <c>theme.json</c> of <paramref name="themeFolder"/>, whose
    /// assets they may name. The file entry point and the editing document both end here, so they cannot disagree.
    /// </summary>
    internal static StyledThemeLoadResult Load(string themeFolder, byte[] bytes) => Load(themeFolder, bytes, staged: null);

    /// <summary>
    /// As <see cref="Load(string, byte[])"/>, for the editing document only: <paramref name="staged"/>
    /// (theme-relative paths with content that was checked when staged: fonts and the logo) count as files
    /// of the folder, where Save will put them.
    /// </summary>
    internal static StyledThemeLoadResult Load(string themeFolder, byte[] bytes, IReadOnlyDictionary<string, byte[]>? staged)
    {
        string folderName = Path.GetFileName(Path.TrimEndingDirectorySeparator(themeFolder));
        if (bytes.Length > MaxThemeFileBytes) return Fail($"{FileName} is larger than {MaxThemeFileBytes / 1024} KiB");
        var errors = new List<string>();
        try
        {
            // TV20-R2b: a key that occurs twice in one object is ambiguous (a parser keeps either value), so the
            // theme is invalid, as the editing document has always refused it. Earlier loaders kept the last value.
            if (StyledThemeJson.FindDuplicateKey(bytes) is { } duplicate) return Fail(StyledThemeJson.DuplicateKeyMessage(duplicate));
            using JsonDocument doc = JsonDocument.Parse(bytes, new JsonDocumentOptions
            {
                MaxDepth = 16, CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
            });
            StyledThemeDefinition? def = Parse(doc.RootElement, Path.GetFullPath(themeFolder), folderName, errors, staged);
            return new StyledThemeLoadResult(errors.Count == 0 ? def : null, errors, folderName);
        }
        catch (JsonException ex)
        {
            return Fail($"{FileName} is not valid JSON (line {(ex.LineNumber ?? 0) + 1})");
        }
        catch (InvalidOperationException)
        {
            // JsonElement.GetString / JsonProperty.Name on bytes that are not UTF-8 (a file saved as ANSI) or on an
            // escaped lone surrogate. One such file must not take the catalog or the editor down.
            return Fail($"{FileName} has text that is not valid Unicode (save the file as UTF-8)");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Fail($"{FileName} could not be read ({ex.GetType().Name})");
        }

        StyledThemeLoadResult Fail(string message) => new(null, [message], folderName);
    }

    private static StyledThemeDefinition? Parse(JsonElement root, string folder, string folderName, List<string> errors,
        IReadOnlyDictionary<string, byte[]>? staged)
    {
        if (root.ValueKind != JsonValueKind.Object) { errors.Add("the root must be a JSON object"); return null; }
        foreach (JsonProperty p in root.EnumerateObject())
            if (!RootKeys.Contains(p.Name)) errors.Add($"unknown key '{Clip(p.Name)}'");

        if (!root.TryGetProperty("schemaVersion", out JsonElement sv) || sv.ValueKind != JsonValueKind.Number)
            errors.Add("schemaVersion is required");
        else if (!sv.TryGetInt32(out int version) || version != SchemaVersion)
            errors.Add($"unsupported schemaVersion {Clip(sv.GetRawText())} (this build reads {SchemaVersion})");

        string? id = RequiredString(root, "id", errors);
        if (id != null && !IsValidId(id))
        {
            errors.Add($"id '{Clip(id)}' must be 1-48 characters a-z, 0-9 and '-', starting with a letter or digit");
            id = null;
        }
        else if (id != null && StyledTheme.IsReservedId(id))
        {
            errors.Add($"id '{id}' is reserved for a built-in theme");
            id = null;
        }
        string? name = RequiredString(root, "name", errors);
        if (name != null && (name.Length > MaxNameLength || name.Any(char.IsControl)))
        {
            errors.Add($"name must be at most {MaxNameLength} printable characters");
            name = null;
        }
        string? baseTheme = RequiredString(root, "baseTheme", errors);
        if (baseTheme != null && baseTheme.Equals("classic", StringComparison.OrdinalIgnoreCase))
        {
            errors.Add($"baseTheme 'classic' is the cell renderer and has no tokens; use one of {string.Join(", ", StyledTheme.BuiltInIds)}");
            baseTheme = null;
        }
        else if (baseTheme != null && StyledTheme.FromId(baseTheme) is { } builtIn) baseTheme = builtIn.Id;
        else if (baseTheme != null && !IsValidId(baseTheme)) { errors.Add($"baseTheme '{Clip(baseTheme)}' is not a valid id"); baseTheme = null; }

        bool? isDark = null;
        if (root.TryGetProperty("appearance", out JsonElement ap))
        {
            string? a = ap.ValueKind == JsonValueKind.String ? ap.GetString() : null;
            if (a == "light") isDark = false;
            else if (a == "dark") isDark = true;
            else errors.Add("appearance must be \"light\" or \"dark\"");
        }
        string description = "";
        if (root.TryGetProperty("description", out JsonElement desc))
        {
            if (desc.ValueKind != JsonValueKind.String) errors.Add("description must be a string");
            else if (desc.GetString()!.Length > MaxDescriptionLength || desc.GetString()!.Any(char.IsControl))
                errors.Add($"description must be at most {MaxDescriptionLength} printable characters");
            else description = desc.GetString()!.Trim();
        }

        var def = new StyledThemeDefinition
        {
            Id = id ?? "", Name = name ?? "", BaseTheme = baseTheme ?? "", FolderName = folderName, IsDark = isDark,
            Description = description,
        };
        // TV20-R2b: $schema is an editor hint that is never read. Any value is still accepted (no theme stops loading
        // over it), but a value that is not a string is reported, as the schema refuses it.
        if (root.TryGetProperty("$schema", out JsonElement schemaHint) && schemaHint.ValueKind != JsonValueKind.String)
            def.Warnings.Add("$schema should be a string (the path or URL of theme.schema.json); it is ignored");
        if (root.TryGetProperty("colors", out JsonElement colors)) ParseColors(colors, def, errors);
        if (root.TryGetProperty("cellPalette", out JsonElement cellPalette)) ParseCellPalette(cellPalette, def, errors);
        if (root.TryGetProperty("metrics", out JsonElement metrics)) ParseMetrics(metrics, def, errors);
        if (root.TryGetProperty("decoration", out JsonElement deco)) ParseDecoration(deco, def, errors);
        if (root.TryGetProperty("typography", out JsonElement typo)) ParseTypography(typo, folder, def, errors, staged);
        if (root.TryGetProperty("assets", out JsonElement assets)) ParseAssets(assets, folder, def, errors, staged);
        return def;
    }

    // ── Sections ──────────────────────────────────────────────────────────────

    private static void ParseColors(JsonElement e, StyledThemeDefinition def, List<string> errors)
    {
        if (!Object(e, "colors", errors)) return;
        foreach (JsonProperty p in e.EnumerateObject())
        {
            if (!StyledThemeTokens.TryGet(p.Name, out _)) { errors.Add($"colors.{Clip(p.Name)}: unknown color token"); continue; }
            if (p.Value.ValueKind != JsonValueKind.String || !TryParseColor(p.Value.GetString()!, out uint rgba))
            {
                errors.Add($"colors.{p.Name}: expected \"#RRGGBB\" or \"#RRGGBBAA\"");
                continue;
            }
            def.Colors[p.Name] = rgba;
        }
    }

    // The 16 classic cell colours by name, each optional (inherited), opaque "#RRGGBB" only.
    private static void ParseCellPalette(JsonElement e, StyledThemeDefinition def, List<string> errors)
    {
        if (!Object(e, "cellPalette", errors)) return;
        foreach (JsonProperty p in e.EnumerateObject())
        {
            int index = Array.IndexOf(StyledCellPalette.Names, p.Name);
            if (index < 0) { errors.Add($"cellPalette.{Clip(p.Name)}: unknown cell color (expected one of {string.Join(", ", StyledCellPalette.Names)})"); continue; }
            string? s = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() : null;
            if (s is not { Length: 7 } || !TryParseColor(s, out uint rgba))
            {
                errors.Add($"cellPalette.{p.Name}: expected \"#RRGGBB\"");
                continue;
            }
            def.CellPalette[index] = rgba >> 8;
        }
    }

    // Names, bounds and value names are StyledThemeProperties, shared with the editing document.
    private static void ParseMetrics(JsonElement e, StyledThemeDefinition def, List<string> errors)
    {
        if (!Object(e, "metrics", errors)) return;
        foreach (JsonProperty p in e.EnumerateObject())
        {
            if (StyledThemeProperties.TryGet(StyledThemeProperties.Metrics, p.Name, out StyledScalarSpec spec)) spec.Parse(p, def, errors);
            else errors.Add($"metrics.{Clip(p.Name)}: unknown metric");
        }
    }

    private static void ParseDecoration(JsonElement e, StyledThemeDefinition def, List<string> errors)
    {
        if (!Object(e, "decoration", errors)) return;
        foreach (JsonProperty p in e.EnumerateObject())
        {
            if (StyledThemeProperties.TryGet(StyledThemeProperties.Decoration, p.Name, out StyledScalarSpec spec)) spec.Parse(p, def, errors);
            else errors.Add($"decoration.{Clip(p.Name)}: unknown decoration");
        }
    }

    private static void ParseTypography(JsonElement e, string folder, StyledThemeDefinition def, List<string> errors,
        IReadOnlyDictionary<string, byte[]>? staged)
    {
        if (!Object(e, "typography", errors)) return;
        def.Typography = new StyledTypographyOverride();
        string? regular = null, semibold = null;
        string[]? regularDeclared = null, semiboldDeclared = null;
        bool setsFont = false, cellFont = false, setsSemibold = false;
        bool setsFace = false;
        StyledCellFace? face = null;
        string[]? faceDeclared = null;
        string regularContent = "", semiboldContent = "";
        foreach (JsonProperty p in e.EnumerateObject())
        {
            if (!StyledThemeProperties.TryGet(StyledThemeProperties.Typography, p.Name, out StyledPropertySpec spec))
            {
                errors.Add($"typography.{Clip(p.Name)}: unknown key");
                continue;
            }
            int errorsBefore = errors.Count;
            if (spec is StyledScalarSpec scalar) scalar.Parse(p, def, errors);
            else if (spec == StyledThemeProperties.UiFont)
            {
                setsFont = true;
                // "cell" = the terminal cell font (monospace); no file is read.
                if (p.Value.ValueKind == JsonValueKind.String && p.Value.GetString() == "cell") cellFont = true;
                else
                {
                    regular = FontReferences(p, folder, def, errors, staged);
                    // A TVF is parsed here, so a damaged one is a theme error and no runtime surprise.
                    if (regular != null && TvfFormat.IsTvfPath(regular))
                        regularContent = ReadTvf(regular, p, folder, def, errors, staged) ?? "";
                    else if (regular != null) regularContent = OutlineContent(regular, p, folder, errors, staged);
                }
                if (errors.Count == errorsBefore) regularDeclared = DeclaredFonts(p.Value);
            }
            else if (spec == StyledThemeProperties.CellFont)
            {
                setsFace = true;
                // "cell" = the built-in cell font, which switches an inherited face off.
                if (p.Value.ValueKind != JsonValueKind.String || p.Value.GetString() != "cell")
                {
                    if (FontReferences(p, folder, def, errors, staged) is { } full)
                    {
                        if (!TvfFormat.IsTvfPath(full)) face = ReadFace(full, p, folder, errors, staged);
                        else if (ReadTvf(full, p, folder, def, errors, staged) is { } content) face = new StyledCellFace(full, content);
                    }
                }
                if (errors.Count == errorsBefore) faceDeclared = DeclaredFonts(p.Value);
            }
            else
            {
                setsSemibold = true;
                semibold = FontReferences(p, folder, def, errors, staged);
                if (semibold != null && TvfFormat.IsTvfPath(semibold))
                    semiboldContent = ReadTvf(semibold, p, folder, def, errors, staged) ?? "";
                else if (semibold != null) semiboldContent = OutlineContent(semibold, p, folder, errors, staged);
                if (errors.Count == errorsBefore) semiboldDeclared = DeclaredFonts(p.Value);
            }
        }
        if (setsSemibold && !setsFont) { errors.Add("typography.uiFontSemibold needs typography.uiFont"); semibold = null; }
        if (setsSemibold && cellFont) { errors.Add("typography.uiFontSemibold cannot be combined with uiFont \"cell\""); semibold = null; }
        def.Typography = def.Typography with
        {
            SetsUiFont = setsFont, UiFont = regular, CellFont = cellFont, UiFontSemibold = semibold,
            UiFontContent = regularContent, UiFontSemiboldContent = semiboldContent,
            UiFontDeclared = regularDeclared, UiFontSemiboldDeclared = semiboldDeclared,
            SetsCellFace = setsFace, CellFace = face, CellFontDeclared = faceDeclared,
        };
    }

    // A cell font that cannot be drawn would change all content at once, so beyond the signature its table
    // directory is checked: the required tables, each inside the file. The face is known by its content, not by file
    // times: an explicit reload sees a replaced file and an equal copy is the same face.
    private static StyledCellFace? ReadFace(string full, JsonProperty p, string folder, List<string> errors,
        IReadOnlyDictionary<string, byte[]>? staged)
    {
        byte[]? held = StagedContent(full, folder, staged);
        string shown = Clip(Path.GetFileName(full));
        try
        {
            // Its size was checked. Read as it is hashed: an edit loads the theme again, and a font can have megabytes.
            using Stream font = held != null ? new MemoryStream(held, writable: false) : File.OpenRead(full);
            if (HasWholeTables(font))
            {
                font.Position = 0;
                return new StyledCellFace(full, HashOf(font));
            }
            errors.Add($"typography.{p.Name}: '{shown}' is damaged or incomplete (its font tables cannot be read)");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            errors.Add($"typography.{p.Name}: '{shown}' could not be read ({ex.GetType().Name})");
        }
        return null;
    }

    // The whole TVF, parsed by the format's own reader. Returns the hash of its content, or null and
    // one error. A font that maps no character is valid and says so.
    private static string? ReadTvf(string full, JsonProperty p, string folder, StyledThemeDefinition def, List<string> errors,
        IReadOnlyDictionary<string, byte[]>? staged)
    {
        string where = $"typography.{p.Name}", shown = Clip(Path.GetFileName(full));
        try
        {
            byte[] bytes = StagedContent(full, folder, staged) ?? SdlTvfFile.ReadBytes(full);
            if (TvfFont.Load(bytes).Unicode.Count == 0)
                def.Warnings.Add($"{where}: '{shown}' maps no Unicode characters; all text uses the fallback fonts");
            return Convert.ToHexStringLower(SHA256.HashData(bytes));
        }
        catch (TvfException ex)
        {
            errors.Add($"{where}: '{shown}' is not a usable TVF font: {ex.Message}");
            return null;
        }
    }

    // TV20-R2b (R0-037a): a bundled outline UI face is known by its content, like a TVF or cell face, so that a file
    // replaced under the same name is another typography after an explicit reload. A system font keeps its path as its
    // identity (it is the machine's, not the theme's). Empty when the file cannot be read now; CheckFont already read it.
    private static string OutlineContent(string full, JsonProperty p, string folder, List<string> errors,
        IReadOnlyDictionary<string, byte[]>? staged)
    {
        byte[]? held = StagedContent(full, folder, staged);
        if (held == null && !IsInside(folder, full)) return "";
        try
        {
            using Stream font = held != null ? new MemoryStream(held, writable: false) : File.OpenRead(full); // its size was checked
            return HashOf(font);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            errors.Add($"typography.{p.Name}: '{Clip(Path.GetFileName(full))}' could not be read ({ex.GetType().Name})");
            return "";
        }
    }

    // SHA256.HashData(Stream) reads 4 KiB at a time, which takes longer than the hash.
    private static string HashOf(Stream content)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(256 * 1024);
        try
        {
            for (int read; (read = content.Read(buffer)) > 0;) hash.AppendData(buffer, 0, read);
        }
        finally { System.Buffers.ArrayPool<byte>.Shared.Return(buffer); }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private static bool IsInside(string folder, string full) =>
        full.StartsWith(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar,
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static byte[]? StagedContent(string full, string folder, IReadOnlyDictionary<string, byte[]>? staged) =>
        staged?.FirstOrDefault(s =>
            string.Equals(Path.Combine(folder, s.Key), full,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)).Value;

    internal static bool HasWholeTables(Stream font)
    {
        Span<byte> head = stackalloc byte[16];
        if (!Read(font, 0, head[..12])) return false;
        long start = 0;
        if (head.StartsWith("ttcf"u8)) // a collection: the first face is the one that is drawn
        {
            if (!Read(font, 0, head)) return false;
            start = BinaryPrimitives.ReadUInt32BigEndian(head[12..]);
            if (!Read(font, start, head[..12])) return false;
        }
        int tables = BinaryPrimitives.ReadUInt16BigEndian(head[4..]);
        if (tables is 0 or > 256) return false;

        int required = 0;
        for (int i = 0; i < tables; i++)
        {
            if (!Read(font, start + 12 + 16 * i, head)) return false;
            long offset = BinaryPrimitives.ReadUInt32BigEndian(head[8..]);
            long length = BinaryPrimitives.ReadUInt32BigEndian(head[12..]);
            if (offset + length > font.Length) return false;
            if (head.StartsWith("cmap"u8)) required |= 1;
            else if (head.StartsWith("head"u8)) required |= 2;
            else if (head.StartsWith("hhea"u8)) required |= 4;
            else if (head.StartsWith("maxp"u8)) required |= 8;
        }
        return required == 15;

        static bool Read(Stream stream, long at, Span<byte> into)
        {
            if (at + into.Length > stream.Length) return false;
            stream.Position = at;
            stream.ReadExactly(into);
            return true;
        }
    }

    // The references as written, for editors. Only of a value that passed, so every entry is a string.
    private static string[] DeclaredFonts(JsonElement e) => e.ValueKind == JsonValueKind.Array
        ? e.EnumerateArray().Select(item => item.GetString()!).ToArray()
        : [e.GetString()!];

    private static void ParseAssets(JsonElement e, string folder, StyledThemeDefinition def, List<string> errors,
        IReadOnlyDictionary<string, byte[]>? staged)
    {
        if (!Object(e, "assets", errors)) return;
        foreach (JsonProperty p in e.EnumerateObject())
        {
            if (p.Name != "logo") { errors.Add($"assets.{Clip(p.Name)}: unsupported asset (this build supports 'logo')"); continue; }
            if (!Object(p.Value, "assets.logo", errors)) continue;
            string? path = null;
            def.LogoPlacement = null;
            def.LogoMaxWidthCells = def.LogoMaxHeightCells = null;
            def.LogoOpacity = null;
            foreach (JsonProperty q in p.Value.EnumerateObject())
            {
                if (q.Name == StyledThemeProperties.LogoPath.Name)
                {
                    path = q.Value.ValueKind == JsonValueKind.String ? q.Value.GetString() : null;
                    if (path == null) errors.Add("assets.logo.path must be a string");
                }
                // Through the table, whose bounds accept a documented decimal such as opacity 0.05.
                else if (StyledThemeProperties.TryGet(StyledThemeProperties.Logo, q.Name, out StyledScalarSpec spec))
                    spec.Parse(q, def, errors);
                else errors.Add($"assets.logo.{Clip(q.Name)}: unknown key");
            }
            if (path == null) { errors.Add("assets.logo.path is required"); continue; }
            if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            {
                errors.Add("assets.logo.path: only PNG images are supported (SVG is not)");
                continue;
            }
            try
            {
                byte[]? png = staged?.GetValueOrDefault(path);
                if (png == null)
                {
                    if (!StyledThemePaths.TryResolveAsset(folder, path, out string full, out string? pathError))
                    {
                        errors.Add($"assets.logo.path: {pathError}");
                        continue;
                    }
                    if (new FileInfo(full).Length > StyledPngDecoder.MaxBytes)
                    {
                        errors.Add($"assets.logo.path: '{Clip(path)}' is larger than {StyledPngDecoder.MaxBytes / 1024} KiB");
                        continue;
                    }
                    png = File.ReadAllBytes(full);
                }
                var logo = new StyledLogo { Image = StyledPngDecoder.Decode(png) };
                def.Logo = logo with
                {
                    Placement = def.LogoPlacement ?? logo.Placement,
                    MaxWidthCells = def.LogoMaxWidthCells ?? logo.MaxWidthCells,
                    MaxHeightCells = def.LogoMaxHeightCells ?? logo.MaxHeightCells,
                    Opacity = def.LogoOpacity ?? logo.Opacity,
                };
                def.LogoPath = path;
            }
            catch (InvalidDataException ex) { errors.Add($"assets.logo.path: '{Clip(path)}' {ex.Message}"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                errors.Add($"assets.logo.path: '{Clip(path)}' could not be read ({ex.GetType().Name})");
            }
        }
    }

    // ── Values ────────────────────────────────────────────────────────────────

    // A font value: one reference, or an ordered fallback list of 1-8 references. The first entry that
    // resolves is used; later entries are only checked for syntax (never opened). A system font that is not installed
    // is not an error (themes are machine-independent data): when no entry resolves, one warning is reported and the
    // system UI font is used. A bundled (theme-relative) font must exist, in a list as alone.
    private static string? FontReferences(JsonProperty p, string folder, StyledThemeDefinition def, List<string> errors,
        IReadOnlyDictionary<string, byte[]>? staged)
    {
        string where = $"typography.{p.Name}";
        string builtIn = p.Name == StyledThemeProperties.CellFont.Name ? "the built-in cell font" : "the system UI font";
        var notInstalled = new List<string>();
        if (p.Value.ValueKind != JsonValueKind.Array)
        {
            string? one = FontReference(p.Value, where, folder, errors, notInstalled, staged, resolve: true);
            if (notInstalled.Count > 0) def.Warnings.Add($"{where}: system font '{notInstalled[0]}' is not installed; {builtIn} is used");
            return one;
        }
        int count = p.Value.GetArrayLength();
        if (count is < 1 or > MaxFontFallbacks)
        {
            errors.Add($"{where}: a font list has 1 to {MaxFontFallbacks} entries");
            return null;
        }
        int errorsBefore = errors.Count;
        string? found = null;
        foreach (JsonElement item in p.Value.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && item.GetString() == "cell")
            {
                errors.Add($"{where}: \"cell\" cannot be part of a font list");
                continue;
            }
            string? path = FontReference(item, where, folder, errors, notInstalled, staged, resolve: found == null);
            found ??= path;
        }
        if (errors.Count > errorsBefore) return null;
        if (found == null)
            def.Warnings.Add($"{where}: none of the system fonts {string.Join(", ", notInstalled.Select(f => $"'{f}'"))} is installed; {builtIn} is used");
        return found;
    }

    // One font reference: "system:<file>" (the OS font folders) or a path relative to the theme folder. Without
    // resolve only the syntax is checked. A system font that is not installed is added to notInstalled.
    private static string? FontReference(JsonElement e, string where, string folder, List<string> errors, List<string> notInstalled,
        IReadOnlyDictionary<string, byte[]>? staged, bool resolve)
    {
        if (e.ValueKind != JsonValueKind.String) { errors.Add($"{where} must be a string or a list of strings"); return null; }
        string value = e.GetString()!;
        if (value.StartsWith("system:", StringComparison.Ordinal))
        {
            string file = value["system:".Length..];
            if (!StyledThemePaths.IsPlainFontFileName(file))
            {
                errors.Add($"{where}: 'system:' takes a font file name such as system:arial.ttf");
                return null;
            }
            if (!resolve) return null;
            string? found = StyledThemePaths.FindSystemFont(file);
            if (found == null)
            {
                // Machine-dependent: the theme stays valid and the system UI font is used (reported as a warning).
                notInstalled.Add(file);
                return null;
            }
            return CheckFont(found, value, where, errors);
        }
        if (!StyledThemePaths.IsFontExtension(value)) { errors.Add($"{where}: expected a .ttf, .otf, .ttc or .tvf file"); return null; }
        if (staged != null && staged.ContainsKey(value)) return resolve ? Path.Combine(folder, value) : null;
        if (!StyledThemePaths.TryResolveAsset(folder, value, out string full, out string? pathError))
        {
            errors.Add($"{where}: {pathError}");
            return null;
        }
        return resolve ? CheckFont(full, value, where, errors) : null;
    }

    private static string? CheckFont(string full, string shown, string where, List<string> errors)
    {
        try
        {
            var info = new FileInfo(full);
            long limit = MaxBytesFor(full);
            if (info.Length > limit) { errors.Add($"{where}: '{Clip(shown)}' is larger than {limit >> 20} MiB"); return null; }
            if (TvfFormat.IsTvfPath(full)) return full; // ReadTvf checks the rest, with the reason
            Span<byte> magic = stackalloc byte[4];
            using (var fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read))
                if (fs.Read(magic) != 4) { errors.Add($"{where}: '{Clip(shown)}' is not a font file"); return null; }
            if (!IsFontSignature(magic)) { errors.Add($"{where}: '{Clip(shown)}' is not a TrueType/OpenType font"); return null; }
            return full;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            errors.Add($"{where}: '{Clip(shown)}' could not be read ({ex.GetType().Name})");
            return null;
        }
    }

    /// <summary>The size limit of a font reference: a TVF's own, else the outline fonts'.</summary>
    internal static long MaxBytesFor(string path) => TvfFormat.IsTvfPath(path) ? TvfFormat.MaxFileBytes : MaxFontBytes;

    internal static bool IsFontSignature(ReadOnlySpan<byte> head) =>
        head.StartsWith((ReadOnlySpan<byte>)[0, 1, 0, 0]) || head.StartsWith("OTTO"u8)
        || head.StartsWith("true"u8) || head.StartsWith("ttcf"u8);

    internal static bool TryParseColor(string s, out uint rgba)
    {
        rgba = 0;
        if (s.Length is not (7 or 9) || s[0] != '#') return false;
        if (!uint.TryParse(s.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint v)) return false;
        rgba = s.Length == 7 ? v << 8 | 0xFF : v;
        return true;
    }

    internal static bool IsValidId(string id)
    {
        if (id.Length is < 1 or > 48 || id[0] == '-') return false;
        foreach (char c in id) if (!(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')) return false;
        return true;
    }

    private static string? RequiredString(JsonElement root, string key, List<string> errors)
    {
        if (!root.TryGetProperty(key, out JsonElement v)) { errors.Add($"{key} is required"); return null; }
        if (v.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(v.GetString())) { errors.Add($"{key} must be a non-empty string"); return null; }
        return v.GetString()!.Trim();
    }

    private static bool Object(JsonElement e, string where, List<string> errors)
    {
        if (e.ValueKind == JsonValueKind.Object) return true;
        errors.Add($"{where} must be an object");
        return false;
    }

    internal static bool IsReparsePoint(string path)
    {
        try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    // Keeps diagnostics short and printable (file contents are echoed only as clipped keys/values).
    private static string Clip(string s)
    {
        string t = new(s.Where(c => !char.IsControl(c)).Take(40).ToArray());
        return s.Length > 40 ? t + "…" : t;
    }
}

/// <summary>Path rules for theme assets: relative, inside the theme folder, no links.</summary>
internal static class StyledThemePaths
{
    /// <summary>
    /// Resolves a theme-relative asset path. Refuses rooted paths, drive or stream syntax (<c>:</c>), empty, <c>.</c>
    /// and <c>..</c> segments, anything whose full path leaves <paramref name="folder"/>, missing files and any symbolic
    /// link or junction between the folder and the file. The error never contains an absolute path.
    /// </summary>
    public static bool TryResolveAsset(string folder, string relative, out string full, out string? error)
    {
        full = "";
        error = null;
        if (string.IsNullOrWhiteSpace(relative) || relative.Length > 200) { error = "the path is empty or too long"; return false; }
        if (Path.IsPathRooted(relative) || relative.Contains(':') || relative.StartsWith('/') || relative.StartsWith('\\'))
        {
            error = "absolute paths are not allowed; use a path relative to the theme folder";
            return false;
        }
        string[] segments = relative.Split('/', '\\');
        foreach (string seg in segments)
        {
            if (seg.Length == 0 || seg == "." || seg == ".." || seg.Any(c => char.IsControl(c) || Path.GetInvalidFileNameChars().Contains(c)))
            {
                error = "the path may not contain '..', '.', empty or invalid segments";
                return false;
            }
        }
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        string candidate = Path.GetFullPath(Path.Combine(root, Path.Combine(segments)));
        if (!candidate.StartsWith(root + Path.DirectorySeparatorChar, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            error = "the path leaves the theme folder";
            return false;
        }
        if (!File.Exists(candidate)) { error = $"'{relative}' not found in the theme folder"; return false; }
        // Every directory between the theme folder and the file, and the file itself, must be real (no link escape).
        string walk = root;
        foreach (string seg in segments)
        {
            walk = Path.Combine(walk, seg);
            if (StyledThemeLoader.IsReparsePoint(walk)) { error = $"'{relative}' goes through a symbolic link or junction"; return false; }
        }
        full = candidate;
        return true;
    }

    /// <summary>A file that a theme's font keys take: an outline font or a TVF.</summary>
    public static bool IsFontExtension(string path) => IsOutlineFontExtension(path) || TvfFormat.IsTvfPath(path);

    public static bool IsOutlineFontExtension(string path) =>
        path.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".otf", StringComparison.OrdinalIgnoreCase)
        || path.EndsWith(".ttc", StringComparison.OrdinalIgnoreCase);

    // system: names installed fonts, and a TVF is never one.
    public static bool IsPlainFontFileName(string name) =>
        name.Length is > 4 and <= 64 && IsOutlineFontExtension(name) && name.IndexOfAny(['/', '\\', ':']) < 0 && !name.StartsWith('.')
        && !name.Any(c => char.IsControl(c) || Path.GetInvalidFileNameChars().Contains(c));

    /// <summary>
    /// A font file name in the OS font folders, or null. Windows and macOS: a fixed list without subfolders. Elsewhere the
    /// folders of <see cref="SdlFontFolders.LinuxRoots()"/> with their subfolders, in any case when the exact name is missing.
    /// </summary>
    public static string? FindSystemFont(string fileName)
    {
        if (SdlFontFolders.Applies) return SdlFontFolders.Find(SdlFontFolders.Installed(), fileName);
        foreach (string dir in SystemFontFolders())
        {
            string p = Path.Combine(dir, fileName);
            if (File.Exists(p)) return p;
        }
        return null;
    }

    // Windows and macOS only.
    private static IEnumerable<string> SystemFontFolders()
    {
        if (OperatingSystem.IsWindows())
        {
            yield return Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Fonts");
        }
        else
        {
            yield return "/System/Library/Fonts";
            // Where macOS ships Arial, Verdana, Courier New and the other fonts that themes name for other systems.
            yield return "/System/Library/Fonts/Supplemental";
            yield return "/Library/Fonts";
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Fonts");
        }
    }
}
