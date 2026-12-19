using System.Reflection;
using TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;
using TSharpVision.Drivers.SDL.Tests.Unicode;
using Xunit.Sdk;

namespace TSharpVision.Drivers.SDL.Tests;

/// <summary>
/// The Atari themes and their fonts are not in this repository. <see cref="Variable"/> can name a themes
/// folder outside it that has them. Tests whose subject is one of those folders are
/// reported as skipped, with this reason, when it is absent; what they guard in general is tested with
/// <see cref="PackagedThemes.Lined"/> and <see cref="PackagedThemes.Computer"/>, which are always there.
/// </summary>
internal static class AtariAssets
{
    /// <summary>
    /// The environment variable with the external themes folder: the themes as the repository had them, with the fonts
    /// atarcc__.ttf and SF Atarian System.ttf.
    /// </summary>
    public const string Variable = "TSHARPVISION_TEST_THEMES";

    /// <summary>The external themes folder, or null.</summary>
    public static string? Directory { get; } =
        Environment.GetEnvironmentVariable(Variable) is { } dir && !string.IsNullOrWhiteSpace(dir) ? Path.GetFullPath(dir.Trim()) : null;

    /// <summary>True for the ids that are looked up in <see cref="Directory"/>.</summary>
    public static bool IsAtari(string id) => id is "atari-8" or "atari-st-gem";

    /// <summary>True when the external folder has the theme.</summary>
    public static bool Present(string id) => Directory != null && File.Exists(Path.Combine(Directory, id, "theme.json"))
        && File.Exists(Path.Combine(Directory, id, id == "atari-8" ? "atarcc__.ttf" : "SF Atarian System.ttf"));

    /// <summary>Why a test of these themes cannot run, or null when both folders are there.</summary>
    public static string? SkipReason(params string[] ids)
    {
        string[] missing = [.. ids.Where(id => !Present(id))];
        return missing.Length == 0 ? null : $"Atari theme assets are private; set {Variable} to a themes folder that has them: {string.Join(", ", missing)}.";
    }

    /// <summary>Those of the given theme ids that are there.</summary>
    public static IEnumerable<string> Among(params string[] ids) => ids.Where(Present);
}

/// <summary>A fact about the Atari themes: skipped when their folders are absent.</summary>
public sealed class AtariFactAttribute : FactAttribute
{
    public AtariFactAttribute() => Skip = AtariAssets.SkipReason("atari-8", "atari-st-gem")!;
}

/// <summary>A theory about the Atari themes: skipped when their folders are absent.</summary>
public sealed class AtariTheoryAttribute : TheoryAttribute
{
    public AtariTheoryAttribute() => Skip = AtariAssets.SkipReason("atari-8", "atari-st-gem")!;
}

/// <summary>An <see cref="AtariFactAttribute"/> that also needs the fonts of <see cref="SystemFontsFactAttribute"/>.</summary>
public sealed class AtariSystemFontsFactAttribute : FactAttribute
{
    public AtariSystemFontsFactAttribute() =>
        Skip = AtariAssets.SkipReason("atari-8", "atari-st-gem") ?? new SystemFontsFactAttribute().Skip;
}

/// <summary>One row of a theory for the Atari themes among its arguments, the first at least: skipped when a folder is absent.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class AtariInlineDataAttribute : DataAttribute
{
    private readonly object[] _data;

    public AtariInlineDataAttribute(string id, params object[] rest)
    {
        _data = [id, .. rest];
        Skip = AtariAssets.SkipReason([.. _data.OfType<string>().Where(s => s is "atari-8" or "atari-st-gem").Distinct()])!;
    }

    public override IEnumerable<object[]> GetData(MethodInfo testMethod) => [_data];
}
