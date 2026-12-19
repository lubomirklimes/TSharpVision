using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

namespace TSharpVision.Drivers.SDL.Tests;

/// <summary>
/// TV20e-7: the Windows 3.1, Atari ST GEM and macOS themes as the driver really gets them since they stopped being
/// built-ins: resolved from the repository's data folders (<c>themes/&lt;id&gt;/theme.json</c>) by the production
/// catalog, once per test process. Suites that used the former <c>PackagedThemes.Windows31</c> etc. use these instead, so
/// every rendering, chrome, hit-map and native test exercises the shipped data.
/// </summary>
internal static class PackagedThemes
{
    /// <summary>The ids of the four optional data themes, in their former built-in order.</summary>
    public static readonly string[] Ids = ["windows-31", "atari-st-gem", "macos-light", "macos-dark"];

    private static readonly Lazy<StyledThemeCatalog> s_catalog = new(() => StyledThemeCatalog.Discover(Directory));

    /// <summary>The repository's themes folder (the canonical source of the optional data themes).</summary>
    public static string Directory => Path.Combine(StyledThemeEngineTests.RepositoryRoot(), "themes");

    /// <summary>The catalog of the repository's themes folder (shared, immutable).</summary>
    public static StyledThemeCatalog Catalog => s_catalog.Value;

    public static StyledTheme Windows31 => Get("windows-31");
    public static StyledTheme AtariStGem => Get("atari-st-gem");
    public static StyledTheme MacOSLight => Get("macos-light");
    public static StyledTheme MacOSDark => Get("macos-dark");

    private static readonly Lazy<StyledThemeLoadResult[]> s_data = new(() => Ids.Select(id => StyledThemeLoader.Load(Path.Combine(Directory, id))).ToArray());

    /// <summary>
    /// The four data folders as loaded (unresolved) definitions, for suites that resolve their own definitions with
    /// <see cref="StyledThemeCatalog.Build"/> over a data theme: <c>Build([mine, .. PackagedThemes.Data], ...)</c>.
    /// </summary>
    public static IReadOnlyList<StyledThemeLoadResult> Data => s_data.Value;

    /// <summary>
    /// The six styled themes in their former built-in order (Modern Light/Dark built in, the other four from data):
    /// what suites that covered "every built-in theme" before TV20e-7 now cover.
    /// </summary>
    public static readonly string[] AllIds = [.. StyledTheme.BuiltInIds, .. Ids];

    /// <summary>The themes of <see cref="AllIds"/>.</summary>
    public static IEnumerable<StyledTheme> All => AllIds.Select(Get);

    /// <summary>
    /// TV20e-8b-2: <see cref="Get"/> as it resolves from a copy of the folder in <paramref name="directory"/>: a bundled
    /// font's path is the copy's.
    /// </summary>
    public static StyledTheme InDirectory(string id, string directory)
    {
        StyledTheme theme = Get(id);
        return theme with
        {
            Typography = theme.Typography with { RegularPath = Moved(theme.Typography.RegularPath), SemiboldPath = Moved(theme.Typography.SemiboldPath) },
            CellFace = theme.CellFace is { } face ? face with { Path = Moved(face.Path)! } : null,
        };

        string? Moved(string? path) => path != null && path.StartsWith(Directory, StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(directory, Path.GetRelativePath(Directory, path))
            : path;
    }

    /// <summary>The valid theme <paramref name="id"/> of the repository folder (the same instance on every call).</summary>
    public static StyledTheme Get(string id)
    {
        StyledThemeEntry? e = Catalog.Find(id);
        if (e is not { IsValid: true, Theme: { } theme })
            throw new InvalidOperationException($"packaged theme '{id}' is missing or invalid: {string.Join("; ", e?.Errors ?? ["not found"])}");
        return theme;
    }
}
