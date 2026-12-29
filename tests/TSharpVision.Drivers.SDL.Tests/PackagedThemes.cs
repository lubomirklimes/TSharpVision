using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

namespace TSharpVision.Drivers.SDL.Tests;

/// <summary>
/// TV20e-7: the data themes as the driver really gets them since they stopped being built-ins: resolved from the
/// data folders of <see cref="Directory"/> by the production catalog, once per test process, so that every rendering,
/// chrome, hit-map and native test exercises external data.
/// <para>
/// TV20-R7a: the repository distributes no optional theme. The themes here are synthetic fixtures that never leave the
/// tests folder: they use the decoration vocabulary (bevels, sizing frames, traffic lights, a logo) with colours of their own.
/// </para>
/// <para>
/// TV20-R3d: the suite needs no Atari asset. What those themes were the example of (lined title bars, a checkered desktop,
/// fonts beside the theme file) is exercised with two themes of <see cref="FixtureDirectory"/>, whose fonts
/// <see cref="Gpu.Styled.Themes.PixelFontFixture"/> generates. The Atari themes are covered as well when a folder outside the repository is named; tests
/// about them alone are skipped without it (<see cref="AtariAssets"/>).
/// </para>
/// </summary>
internal static class PackagedThemes
{
    /// <summary>
    /// The themes of <see cref="Directory"/> that define a look of their own over a built-in.
    /// </summary>
    public static readonly string[] ShippedIds =
        ["fixture-bevel", "fixture-lights", "fixture-lights-dark"];

    /// <summary>The data themes that suites about any data theme cover: the bevel fixture, the lined fixture, the others.</summary>
    public static readonly string[] Ids = [ShippedIds[0], LinedId, .. AtariAssets.Among("atari-st-gem"), .. ShippedIds[1..]];

    /// <summary>Lined title bars, a checkered desktop, outlined square controls, a proportional display font.</summary>
    public const string LinedId = "fixture-lined";

    /// <summary>Dark, square, outlined, no shadows, an 8x8 computer font.</summary>
    public const string ComputerId = "fixture-computer";

    /// <summary>File names of the fixture themes' fonts.</summary>
    public const string LinedFont = "Fixture Display.ttf", ComputerFont = "fixture-computer.ttf";

    private static readonly Lazy<StyledThemeCatalog> s_catalog = new(() => StyledThemeCatalog.Discover(Directory));
    private static readonly Lazy<StyledThemeCatalog> s_fixtures = new(() => StyledThemeCatalog.Discover(FixtureDirectory));
    private static readonly Lazy<StyledThemeCatalog> s_atari = new(() => StyledThemeCatalog.Discover(AtariAssets.Directory!));

    /// <summary>A themes folder as an application has one: complete themes, a child of another data theme, a logo, two engine fixtures.</summary>
    public static string Directory => Path.Combine(StyledThemeEngineTests.RepositoryRoot(), "tests", "Fixtures", "ThemeCatalog");

    /// <summary>The published editor schema of <c>theme.json</c>.</summary>
    public static string SchemaPath => Path.Combine(StyledThemeEngineTests.RepositoryRoot(), "themes", "theme.schema.json");

    /// <summary>The folder of the test themes with generated fonts. Nothing in it is deployed.</summary>
    public static string FixtureDirectory => Path.Combine(StyledThemeEngineTests.RepositoryRoot(), "tests", "Fixtures", "Themes");

    /// <summary>The folder of the theme <paramref name="id"/>.</summary>
    public static string FolderOf(string id) =>
        Path.Combine(id is LinedId or ComputerId ? FixtureDirectory : AtariAssets.IsAtari(id) ? AtariAssets.Directory! : Directory, id);

    /// <summary>The lined fixture, and Atari ST GEM, whose place it took, when that is present.</summary>
    public static readonly string[] LinedIds = [LinedId, .. AtariAssets.Among("atari-st-gem")];

    /// <summary>The computer fixture, and Atari 8-bit when that is present.</summary>
    public static readonly string[] ComputerIds = [ComputerId, .. AtariAssets.Among("atari-8")];

    /// <summary>The themes of <see cref="LinedIds"/>.</summary>
    public static IEnumerable<StyledTheme> LinedThemes => LinedIds.Select(Get);

    /// <summary>The font file beside the theme file of <paramref name="id"/>, a fixture or an Atari theme.</summary>
    public static string FontPathOf(string id) => Get(id).CellFace!.Path;

    /// <summary>The file name of <see cref="FontPathOf"/>.</summary>
    public static string FontOf(string id) => Path.GetFileName(FontPathOf(id));

    /// <summary>A generated outline font that is no pixel font.</summary>
    public static string OutlineFontPath =>
        Path.Combine(StyledThemeEngineTests.RepositoryRoot(), "tests", "Fixtures", "Fonts", "fixture-outline.ttf");

    /// <summary>The font files of the two fixture themes.</summary>
    public static string LinedFontPath => Path.Combine(FolderOf(LinedId), LinedFont);
    public static string ComputerFontPath => Path.Combine(FolderOf(ComputerId), ComputerFont);

    /// <summary>The catalog of <see cref="Directory"/> (shared, immutable).</summary>
    public static StyledThemeCatalog Catalog => s_catalog.Value;

    public static StyledTheme Bevel => Get("fixture-bevel");
    public static StyledTheme Lined => Get(LinedId);
    public static StyledTheme Computer => Get(ComputerId);
    public static StyledTheme Lights => Get("fixture-lights");
    public static StyledTheme LightsDark => Get("fixture-lights-dark");

    private static readonly Lazy<StyledThemeLoadResult[]> s_data = new(() => Ids.Select(id => StyledThemeLoader.Load(FolderOf(id))).ToArray());

    /// <summary>
    /// The folders of <see cref="Ids"/> as loaded (unresolved) definitions, for suites that resolve their own definitions with
    /// <see cref="StyledThemeCatalog.Build"/> over a data theme: <c>Build([mine, .. PackagedThemes.Data], ...)</c>.
    /// </summary>
    public static IReadOnlyList<StyledThemeLoadResult> Data => s_data.Value;

    /// <summary>
    /// The styled themes in their former built-in order (Modern Light/Dark built in, then <see cref="Ids"/>): what suites
    /// that covered "every built-in theme" before TV20e-7 now cover.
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

        string? Moved(string? path)
        {
            string from = FolderOf(id);
            return path != null && path.StartsWith(from, StringComparison.OrdinalIgnoreCase)
                ? Path.Combine(directory, id, Path.GetRelativePath(from, path))
                : path;
        }
    }

    /// <summary>The valid theme <paramref name="id"/> of its folder (the same instance on every call).</summary>
    public static StyledTheme Get(string id)
    {
        StyledThemeEntry? e = (id is LinedId or ComputerId ? s_fixtures.Value : AtariAssets.IsAtari(id) ? s_atari.Value : Catalog).Find(id);
        if (e is not { IsValid: true, Theme: { } theme })
            throw new InvalidOperationException($"packaged theme '{id}' is missing or invalid: {string.Join("; ", e?.Errors ?? ["not found"])}");
        return theme;
    }
}
