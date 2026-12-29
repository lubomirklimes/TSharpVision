namespace TSharpVision.Drivers.SDL.Gpu.Styled;

/// <summary>One selectable theme: a built-in, or an external theme folder (valid, or invalid with its errors).</summary>
internal sealed class StyledThemeEntry
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required StyledThemeSource Source { get; init; }
    /// <summary>The resolved theme; null for <c>classic</c> and for invalid entries.</summary>
    public StyledTheme? Theme { get; init; }
    public bool IsClassic { get; init; }
    /// <summary>External: the folder name under the themes directory.</summary>
    public string? FolderName { get; init; }
    public IReadOnlyList<string> Errors { get; init; } = [];
    public IReadOnlyList<string> Warnings { get; init; } = [];
    /// <summary>
    /// Findings that describe intended or harmless behaviour (typography notes); never shown as a warning.
    /// </summary>
    public IReadOnlyList<string> Notes { get; init; } = [];
    public bool IsValid => Errors.Count == 0 && (IsClassic || Theme != null);
}

/// <summary>
/// The built-in themes plus the external themes of one themes directory, resolved and validated. Immutable: a
/// rescan builds a new catalog. Discovery reads <c>&lt;dir&gt;/&lt;folder&gt;/theme.json</c> one level deep only (sorted,
/// at most <see cref="MaxThemes"/> folders, folders starting with '.' and links skipped), never the current directory.
/// </summary>
internal sealed class StyledThemeCatalog
{
    internal const int MaxThemes = 64;
    internal const int MaxInheritanceDepth = 8;
    internal const string DefaultFolderName = "themes";

    private readonly Dictionary<string, StyledThemeEntry> _byId;

    private StyledThemeCatalog(IReadOnlyList<StyledThemeEntry> entries, string? directory, IReadOnlyList<string> notes)
    {
        Entries = entries;
        Directory = directory;
        Notes = notes;
        _byId = new Dictionary<string, StyledThemeEntry>(StringComparer.Ordinal);
        foreach (StyledThemeEntry e in entries) _byId.TryAdd(e.Id, e);
    }

    /// <summary>classic, the built-in styled themes (<see cref="StyledTheme.BuiltInIds"/> order), then the external themes by id (invalid ones included, with errors).</summary>
    public IReadOnlyList<StyledThemeEntry> Entries { get; }

    /// <summary>The scanned themes directory (absolute), or null when none was scanned.</summary>
    public string? Directory { get; }

    /// <summary>Directory-level notes (missing directory, too many folders).</summary>
    public IReadOnlyList<string> Notes { get; }

    /// <summary>
    /// The entry for an id or a built-in alias, or null. External ids are matched case-insensitively too (valid
    /// ids are lower-case), so a configuration naming <c>Windows-31</c> selects the data theme as it selected the former
    /// built-in; an exact match (e.g. an <c>invalid:&lt;Folder&gt;</c> entry) is tried first.
    /// </summary>
    public StyledThemeEntry? Find(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        string key = id.Trim();
        if (key.Equals("classic", StringComparison.OrdinalIgnoreCase)) key = "classic";
        else if (StyledTheme.FromId(key) is { } builtIn) key = builtIn.Id;
        return _byId.GetValueOrDefault(key) ?? _byId.GetValueOrDefault(key.ToLowerInvariant());
    }

    /// <summary>The themes directory for a configured value: null → <c>&lt;app base&gt;/themes</c>; relative → under the app base.</summary>
    public static string ResolveDirectory(string? configured, string? appBase = null)
    {
        string baseDir = appBase ?? AppContext.BaseDirectory;
        if (string.IsNullOrWhiteSpace(configured)) return Path.GetFullPath(Path.Combine(baseDir, DefaultFolderName));
        string value = configured.Trim();
        return Path.GetFullPath(Path.IsPathRooted(value) ? value : Path.Combine(baseDir, value));
    }

    /// <summary>Built-ins only (no disk access).</summary>
    public static StyledThemeCatalog BuiltInOnly() => Build([], null, []);

    /// <summary>Scans <paramref name="directory"/> (absolute) and resolves every theme. Reads the disk; UI thread, explicit calls only.</summary>
    public static StyledThemeCatalog Discover(string directory)
    {
        var notes = new List<string>();
        return Build(Scan(directory, notes), directory, notes);
    }

    /// <summary>
    /// The unresolved folders <see cref="Discover"/> resolves, in its order and under its limits (the editing
    /// document validates against exactly what the runtime would see).
    /// </summary>
    internal static List<StyledThemeLoadResult> Scan(string directory, List<string> notes)
    {
        var results = new List<StyledThemeLoadResult>();
        if (!System.IO.Directory.Exists(directory))
        {
            notes.Add("the themes directory does not exist; only built-in themes are available");
            return results;
        }
        string[] folders;
        try
        {
            folders = System.IO.Directory.GetDirectories(directory, "*", SearchOption.TopDirectoryOnly)
                .Where(f => !Path.GetFileName(f).StartsWith('.'))
                .OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal).ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            notes.Add($"the themes directory could not be listed ({ex.GetType().Name})");
            return results;
        }
        if (folders.Length > MaxThemes)
        {
            notes.Add($"{folders.Length} theme folders found; only the first {MaxThemes} (by name) are read");
            folders = folders[..MaxThemes];
        }
        foreach (string folder in folders) results.Add(StyledThemeLoader.Load(folder));
        return results;
    }

    /// <summary>Resolves loaded definitions over the built-ins (pure; device- and disk-free). Deterministic.</summary>
    internal static StyledThemeCatalog Build(IReadOnlyList<StyledThemeLoadResult> results, string? directory, IReadOnlyList<string> notes)
    {
        var entries = new List<StyledThemeEntry>
        {
            new() { Id = "classic", Name = "Classic", Source = StyledThemeSource.BuiltIn, IsClassic = true },
        };
        // Every built-in styled theme in its fixed order. Modern-light and modern-dark only; the external
        // themes follow below.
        foreach (StyledTheme builtIn in StyledTheme.BuiltIns) entries.Add(BuiltInEntry(builtIn));

        // Definitions by id: the first folder (ordinal) wins, later duplicates are invalid.
        var defs = new Dictionary<string, StyledThemeDefinition>(StringComparer.Ordinal);
        var external = new List<(string Id, string Name, string Folder, List<string> Errors, StyledThemeDefinition? Def)>();
        foreach (StyledThemeLoadResult r in results)
        {
            if (!r.IsValid)
            {
                external.Add(("", "", r.FolderName, r.Errors.ToList(), null));
                continue;
            }
            StyledThemeDefinition d = r.Definition!;
            if (defs.TryGetValue(d.Id, out StyledThemeDefinition? first))
            {
                external.Add((d.Id, d.Name, r.FolderName, [$"duplicate id '{d.Id}' (already defined in folder '{first.FolderName}')"], null));
                continue;
            }
            defs[d.Id] = d;
            external.Add((d.Id, d.Name, r.FolderName, [], d));
        }

        var resolved = new Dictionary<string, (StyledTheme? Theme, string? Error, int Depth)>(StringComparer.Ordinal);
        var ext = new List<StyledThemeEntry>();
        foreach (var x in external)
        {
            if (x.Def == null)
            {
                // Invalid folders are listed by folder name (their id may be unreadable). TV20-R2b (R2A-N07): so is a
                // duplicate of a valid theme's id, whose name it keeps: an entry id names one entry, and selecting the
                // invalid duplicate can never apply the theme that won the id.
                string id = $"invalid:{x.Folder}";
                ext.Add(new StyledThemeEntry
                {
                    Id = id, Name = x.Name.Length > 0 ? x.Name : x.Folder, Source = StyledThemeSource.External,
                    FolderName = x.Folder, Errors = x.Errors,
                });
                continue;
            }
            (StyledTheme? theme, string? error) = Resolve(x.Def.Id, defs, resolved, new List<string>());
            // TV20-R2b: typography findings over the resolved values, each naming the theme of the chain that declares it.
            IReadOnlyList<StyledTypographyDiagnostic> typography = theme == null ? []
                : StyledTypographyDiagnostics.Check(theme, x.Def.Id, name => StyledTypographyDiagnostics.DeclaredBy(Chain(x.Def, defs), name));
            ext.Add(new StyledThemeEntry
            {
                Id = x.Def.Id, Name = x.Def.Name, Source = StyledThemeSource.External, FolderName = x.Folder, Theme = theme,
                Errors = error == null ? [] : [error],
                Warnings = theme == null ? x.Def.Warnings
                    : x.Def.Warnings
                        .Concat(typography.Where(d => d.Severity == StyledDiagnosticSeverity.Warning).Select(d => d.Message))
                        .Concat(ContrastWarnings(theme)).ToList(),
                Notes = typography.Where(d => d.Severity == StyledDiagnosticSeverity.Note).Select(d => d.Message).ToList(),
            });
        }
        entries.AddRange(ext.OrderBy(e => e.Id, StringComparer.Ordinal));
        return new StyledThemeCatalog(entries, directory, notes);
    }

    // A theme and its external ancestors, nearest first (bounded like resolving; a cycle was already refused).
    private static IEnumerable<StyledThemeDefinition> Chain(StyledThemeDefinition def, Dictionary<string, StyledThemeDefinition> defs)
    {
        StyledThemeDefinition? at = def;
        for (int depth = 0; at != null && depth <= MaxInheritanceDepth; depth++)
        {
            yield return at;
            at = defs.GetValueOrDefault(at.BaseTheme);
        }
    }

    private static StyledThemeEntry BuiltInEntry(StyledTheme t) =>
        new() { Id = t.Id, Name = t.Name, Source = StyledThemeSource.BuiltIn, Theme = t };

    // Resolves one external theme; memo holds (theme, error, depth) where depth counts external levels down to a
    // built-in (a theme over a built-in has depth 1), so the depth limit holds whatever order themes are resolved in.
    private static (StyledTheme? Theme, string? Error) Resolve(string id, Dictionary<string, StyledThemeDefinition> defs,
        Dictionary<string, (StyledTheme? Theme, string? Error, int Depth)> memo, List<string> chain)
    {
        if (memo.TryGetValue(id, out var done)) return (done.Theme, done.Error);
        if (chain.Contains(id)) return (null, $"inheritance cycle: {string.Join(" → ", chain.Append(id))}");
        StyledThemeDefinition def = defs[id];
        StyledTheme? baseTheme;
        string? error = null;
        int depth = 1;
        if (StyledTheme.FromId(def.BaseTheme) is { } builtIn) baseTheme = builtIn;
        else if (defs.ContainsKey(def.BaseTheme))
        {
            chain.Add(id);
            (baseTheme, string? baseError) = Resolve(def.BaseTheme, defs, memo, chain);
            chain.RemoveAt(chain.Count - 1);
            if (baseTheme == null)
                error = baseError != null && baseError.StartsWith("inheritance", StringComparison.Ordinal)
                    ? baseError : $"base theme '{def.BaseTheme}' is invalid";
            else depth = memo[def.BaseTheme].Depth + 1;
        }
        else
        {
            baseTheme = null;
            // The base may be another external theme that was not deployed.
            error = $"base theme '{def.BaseTheme}' not found in the themes directory (deploy the theme folder that defines it)";
        }
        if (baseTheme != null && depth > MaxInheritanceDepth)
        {
            baseTheme = null;
            error = $"inheritance deeper than {MaxInheritanceDepth} levels";
        }
        (StyledTheme?, string?, int) result = baseTheme == null ? (null, error, depth) : (Apply(baseTheme, def), null, depth);
        memo[id] = result;
        return (result.Item1, result.Item2);
    }

    /// <summary>The theme <paramref name="def"/> describes over <paramref name="b"/>: a new immutable record.</summary>
    internal static StyledTheme Apply(StyledTheme b, StyledThemeDefinition def)
    {
        StyledTheme t = b;
        foreach (StyledThemeTokens.ColorToken token in StyledThemeTokens.Colors)
            if (def.Colors.TryGetValue(token.Name, out uint v)) t = token.With(t, v);
        // Cell palette entries override the base's entry by entry.
        if (def.CellPalette.Count != 0) t = t with { CellPalette = b.CellPalette.With(def.CellPalette) };
        StyledMetrics m = b.Metrics with
        {
            ControlRadius = def.ControlRadius ?? b.Metrics.ControlRadius,
            WindowRadius = def.WindowRadius ?? b.Metrics.WindowRadius,
            MenuRadius = def.MenuRadius ?? b.Metrics.MenuRadius,
            BorderWidth = def.BorderWidth ?? b.Metrics.BorderWidth,
            FocusRingWidth = def.FocusRingWidth ?? b.Metrics.FocusRingWidth,
            FocusRingGap = def.FocusRingGap ?? b.Metrics.FocusRingGap,
            ShadowOffset = def.ShadowOffset ?? b.Metrics.ShadowOffset,
            VerticalScrollBarThickness = def.VerticalScrollBarThickness ?? b.Metrics.VerticalScrollBarThickness,
            HorizontalScrollBarThickness = def.HorizontalScrollBarThickness ?? b.Metrics.HorizontalScrollBarThickness,
            WindowCloseInset = def.WindowCloseInset ?? b.Metrics.WindowCloseInset,
            WindowZoomInset = def.WindowZoomInset ?? b.Metrics.WindowZoomInset,
        };
        StyledDecoration d = b.Decoration with
        {
            Corners = def.Corners ?? b.Decoration.Corners,
            Buttons = def.Buttons ?? b.Decoration.Buttons,
            Shadows = def.Shadows ?? b.Decoration.Shadows,
            WindowButtons = def.WindowButtons ?? b.Decoration.WindowButtons,
            CheckMark = def.CheckMark ?? b.Decoration.CheckMark,
            TitleAlignment = def.TitleAlignment ?? b.Decoration.TitleAlignment,
            TitleBar = def.TitleBar ?? b.Decoration.TitleBar,
            TitleFill = def.TitleFill ?? b.Decoration.TitleFill,
            WindowFrame = def.WindowFrame ?? b.Decoration.WindowFrame,
            CloseIcon = def.CloseIcon ?? b.Decoration.CloseIcon,
            ZoomIcon = def.ZoomIcon ?? b.Decoration.ZoomIcon,
            DefaultButton = def.DefaultButton ?? b.Decoration.DefaultButton,
            Fields = def.Fields ?? b.Decoration.Fields,
            CheckBoxes = def.CheckBoxes ?? b.Decoration.CheckBoxes,
            ScrollBars = def.ScrollBars ?? b.Decoration.ScrollBars,
            Arrows = def.Arrows ?? b.Decoration.Arrows,
            Focus = def.Focus ?? b.Decoration.Focus,
            BarHighlight = def.BarHighlight ?? b.Decoration.BarHighlight,
            DesktopPattern = def.DesktopPattern ?? b.Decoration.DesktopPattern,
            WindowButtonPlacement = def.WindowButtonPlacement ?? b.Decoration.WindowButtonPlacement,
            ListFrame = def.ListFrame ?? b.Decoration.ListFrame,
            HotkeyEmphasis = def.HotkeyEmphasis ?? b.Decoration.HotkeyEmphasis,
            MenuAttachment = def.MenuAttachment ?? b.Decoration.MenuAttachment,
        };
        // Typography merges per key (an override of the font keeps the base's title settings, and so on).
        StyledTypography y = def.Typography?.ApplyTo(b.Typography) ?? b.Typography;
        return t with
        {
            Id = def.Id, Name = def.Name, Description = def.Description, Source = StyledThemeSource.External, BaseId = def.BaseTheme,
            IsDark = def.IsDark ?? b.IsDark,
            Metrics = m == b.Metrics ? b.Metrics : m,
            Decoration = d == b.Decoration ? b.Decoration : d,
            Typography = y == b.Typography ? b.Typography : y,
            // The path is already absolute, in the folder of the theme that declares it.
            CellFace = def.Typography is { SetsCellFace: true } own ? own.CellFace : b.CellFace,
            Logo = def.Logo ?? b.Logo,
        };
    }

    // ── Readability warnings (not errors: a brand may accept them knowingly) ─────────────────────────────────────

    internal static IEnumerable<string> ContrastWarnings(StyledTheme t)
    {
        // Pairs of the table the editing document reports from.
        foreach (StyledContrastRule rule in StyledContrastRules.CheckedOnLoad)
        {
            double ratio = rule.Ratio(t);
            if (ratio >= rule.Minimum) continue;
            string fg = rule.Ink["colors.".Length..], bg = rule.Background["colors.".Length..];
            yield return $"low contrast: {fg} on {bg} is {ratio:0.00}:1 (WCAG AA needs {rule.Minimum}:1)";
        }
    }

    internal static double Contrast(uint a, uint b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    private static double Luminance(uint rgba)
    {
        static double C(uint v)
        {
            double c = v / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * C(rgba >> 24 & 0xFF) + 0.7152 * C(rgba >> 16 & 0xFF) + 0.0722 * C(rgba >> 8 & 0xFF);
    }
}

/// <summary>What a theme change is applied to (the SDL GPU driver; a fake in device-free tests). UI thread.</summary>
internal interface IStyledThemeTarget
{
    /// <summary>Switches to <paramref name="theme"/> (null = classic) in one reference swap.</summary>
    void SetTheme(StyledTheme? theme);

    /// <summary>Non-null when styled themes cannot take effect (no GPU shader pipeline, styled resources failed).</summary>
    string? UnavailableReason { get; }
}

/// <summary>The outcome of a theme command, for status lines and message boxes.</summary>
internal readonly record struct StyledThemeResult(bool Success, string Message);

/// <summary>
/// Runtime theme control (internal): lists built-in and external themes, applies one at runtime
/// without touching any view, and reloads the active external theme from disk <b>only when <see cref="ReloadActive"/> is
/// called</b>. There is no file watcher, timer, polling or background thread: the disk is read in the constructor
/// (when a directory is given), in <see cref="Rescan"/> and in <see cref="ReloadActive"/>, nowhere else.
/// Every theme is fully parsed, validated, decoded and resolved before the swap; a failed apply or reload keeps the
/// last known-good theme active. UI thread only.
/// </summary>
internal sealed class StyledThemeManager
{
    private readonly IStyledThemeTarget _target;
    private readonly string? _directory;

    public StyledThemeManager(IStyledThemeTarget target, string? themesDirectory, string activeId = "classic", StyledTheme? activeTheme = null)
    {
        _target = target;
        _directory = themesDirectory;
        Catalog = themesDirectory == null ? StyledThemeCatalog.BuiltInOnly() : ScanDisk();
        ActiveId = activeTheme?.Id ?? activeId;
        ActiveTheme = activeTheme;
        Status = $"Theme: {ActiveName}";
    }

    public StyledThemeCatalog Catalog { get; private set; }

    /// <summary>The id of the theme in effect ("classic" when styled rendering is off).</summary>
    public string ActiveId { get; private set; }

    /// <summary>The theme in effect (null: classic).</summary>
    public StyledTheme? ActiveTheme { get; private set; }

    public string ActiveName => ActiveTheme?.Name is { Length: > 0 } n ? n : ActiveId == "classic" ? "Classic" : ActiveId;

    /// <summary>True when the active theme is an external theme (Reload is meaningful).</summary>
    public bool CanReload => ActiveTheme?.Source == StyledThemeSource.External;

    /// <summary>The last status message.</summary>
    public string Status { get; private set; }

    /// <summary>How many times the disk was read (tests: no read without an explicit call).</summary>
    public int DiskScans { get; private set; }

    public string? Directory => _directory;

    /// <summary>Applies the theme <paramref name="id"/> (an entry id or built-in alias).</summary>
    public StyledThemeResult Apply(string id)
    {
        StyledThemeEntry? entry = Catalog.Find(id);
        if (entry == null) return Done(false, $"Theme '{id}' is not available.");
        if (!entry.IsValid) return Done(false, $"Theme '{entry.Name}' is invalid: {entry.Errors.FirstOrDefault()}");
        return Swap(entry, verb: "Theme");
    }

    /// <summary>Re-reads the themes directory (explicit command); the active theme does not change.</summary>
    public StyledThemeResult Rescan()
    {
        if (_directory == null) return Done(false, "No themes directory is configured.");
        Catalog = ScanDisk();
        int ext = Catalog.Entries.Count(e => e.Source == StyledThemeSource.External);
        int bad = Catalog.Entries.Count(e => e.Source == StyledThemeSource.External && !e.IsValid);
        return Done(true, $"Found {ext} external theme(s){(bad > 0 ? $", {bad} invalid" : "")}.");
    }

    /// <summary>
    /// Reloads the active external theme from disk (explicit command only): the directory is re-read, the theme is
    /// validated and resolved again and swapped in atomically. On any error the previous theme stays active.
    /// </summary>
    public StyledThemeResult ReloadActive()
    {
        if (!CanReload || _directory == null) return Done(false, "Reload applies to external themes only.");
        string id = ActiveId;
        string? folder = Catalog.Find(id)?.FolderName;
        Catalog = ScanDisk();
        StyledThemeEntry? entry = Catalog.Find(id);
        // A folder whose file became unreadable is listed by folder name; report its error, not a removal.
        if (entry == null && folder != null && Catalog.Entries.FirstOrDefault(e => !e.IsValid && e.FolderName == folder) is { } broken)
            return Done(false, $"Reload failed: {broken.Errors.FirstOrDefault()}; keeping the last good version.");
        if (entry == null) return Done(false, $"Reload failed: theme '{id}' is no longer in the themes directory; keeping the last good version.");
        if (!entry.IsValid) return Done(false, $"Reload failed: {entry.Errors.FirstOrDefault()}; keeping the last good version.");
        return Swap(entry, verb: "Reloaded");
    }

    /// <summary>Records a theme that was applied outside the manager (the configured startup style). No target call.</summary>
    internal void SyncActive(StyledTheme? theme)
    {
        ActiveTheme = theme;
        ActiveId = theme?.Id ?? "classic";
        Status = $"Theme: {ActiveName}";
    }

    private StyledThemeResult Swap(StyledThemeEntry entry, string verb)
    {
        StyledTheme? theme = entry.IsClassic ? null : entry.Theme;
        // An unchanged reload resolves to an equal theme: keep the live instance (no reprojection, no texture upload).
        bool unchanged = theme != null && ActiveTheme != null && theme.Equals(ActiveTheme);
        if (unchanged) theme = ActiveTheme;
        _target.SetTheme(theme);
        ActiveId = entry.Id;
        ActiveTheme = theme;
        string message = unchanged && verb == "Reloaded" ? $"Reloaded: {entry.Name} (unchanged)." : $"{verb}: {entry.Name}.";
        if (theme != null && _target.UnavailableReason is { } why)
            message += $" Not shown: {why}.";
        if (entry.Warnings.Count > 0) message += $" Warning: {entry.Warnings[0]}";
        return Done(true, message);
    }

    private StyledThemeCatalog ScanDisk()
    {
        DiskScans++;
        return StyledThemeCatalog.Discover(_directory!);
    }

    private StyledThemeResult Done(bool ok, string message)
    {
        Status = message;
        return new StyledThemeResult(ok, message);
    }
}
