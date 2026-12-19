using System.Globalization;
using TSharpVision.Drivers.SDL.Themes;

namespace TSharpVision.ThemeDesigner.Editing;

/// <summary>
/// The driver's contrast pairs as a short list: one row per foreground and rule with its worst surface first, and one
/// row for all the pairs that only raw-cell views use; and as the rows of one colour's pairs. Nothing is measured here.
/// </summary>
internal static class ContrastReport
{
    public static IReadOnlyList<Problem> Findings(IEnumerable<StyledThemeContrast> pairs)
    {
        // GroupBy keeps the driver's order; the sorts below are stable.
        return pairs.Where(IsLow)
            .GroupBy(pair => (pair.IsAdvisory, pair.Minimum,
                Ink: pair.IsAdvisory && IsCell(pair.ForegroundKey) ? "" : pair.ForegroundKey))
            .OrderBy(group => group.Key.IsAdvisory)
            .Select(group => Describe([.. group.OrderBy(pair => pair.Ratio)]))
            .ToArray();
    }

    /// <summary>Every pair that uses <paramref name="key"/>, passing ones included; empty when none does.</summary>
    public static string Describe(IEnumerable<StyledThemeContrast> pairs, string key) => string.Join("\n", pairs
        .Where(pair => pair.ForegroundKey == key || pair.BackgroundKey == key)
        .Select(pair =>
        {
            bool isInk = pair.ForegroundKey == key;
            string other = Name(isInk ? pair.BackgroundKey : pair.ForegroundKey);
            string mark = IsLow(pair) ? "low" : "ok";
            return $"{mark} {Number(pair.Ratio)} of {Number(pair.Minimum)} {(isInk ? "on" : "under")} {other}: {pair.Usage}";
        }));

    /// <summary>The pairs of one colour, warnings before notes and the worst first.</summary>
    public static StyledThemeContrast[] Of(IEnumerable<StyledThemeContrast> pairs, string key) =>
    [
        .. pairs.Where(pair => pair.ForegroundKey == key || pair.BackgroundKey == key)
            .OrderBy(pair => pair.IsAdvisory)
            .ThenBy(pair => pair.Ratio / pair.Minimum),
    ];

    /// <summary><c>ok</c>, <c>low</c> (what Validation warns about) or <c>note</c>.</summary>
    public static string Verdict(StyledThemeContrast pair) => !IsLow(pair) ? "ok" : pair.IsAdvisory ? "note" : "low";

    /// <summary>The pair by name, foreground first.</summary>
    public static string Relation(StyledThemeContrast pair) => $"{Name(pair.ForegroundKey)} / {Name(pair.BackgroundKey)}";

    /// <summary>The other colour of a pair as seen from <paramref name="key"/>: <c>on panel</c>, <c>under text</c>.</summary>
    public static string Other(StyledThemeContrast pair, string key) =>
        pair.ForegroundKey == key ? $"on {Name(pair.BackgroundKey)}" : $"under {Name(pair.ForegroundKey)}";

    /// <summary>Where a pair is drawn, in the cell palette table's words for a pair of cell colours.</summary>
    public static string Meaning(StyledThemeContrast pair) =>
        CellPairs.Find(pair.ForegroundKey, pair.BackgroundKey)?.As(pair).DrawnBy ?? pair.Usage;

    private static bool IsLow(StyledThemeContrast pair) => pair.Ratio < pair.Minimum;

    private static Problem Describe(StyledThemeContrast[] low)
    {
        StyledThemeContrast worst = low[0];
        string cells = IsCell(worst.ForegroundKey) ? "cell " : "";
        string more = low.Length > 1 ? $" (+{low.Length - 1})" : "";
        string text = $"low contrast: {cells}{Name(worst.ForegroundKey)} on {Name(worst.BackgroundKey)} "
            + $"{Number(worst.Ratio)}:1, needs {Number(worst.Minimum)}{more}";
        string[] keys = low.Select(pair => pair.ForegroundKey).Concat(low.Select(pair => pair.BackgroundKey)).Distinct().ToArray();
        return new Problem(false, text, worst.ForegroundKey, keys, IsNote: worst.IsAdvisory);
    }

    private static bool IsCell(string key) => key.StartsWith("cellPalette.", StringComparison.Ordinal);

    private static string Name(string key) => key[(key.IndexOf('.') + 1)..];

    // Rounded down, so that a failing pair never reads as the minimum it misses.
    public static string Number(double value) => (Math.Floor(value * 100) / 100).ToString("0.0#", CultureInfo.InvariantCulture);
}
