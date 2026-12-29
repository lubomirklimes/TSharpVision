using TSharpVision.Drivers.SDL.Themes;

namespace TSharpVision.ThemeDesigner.Editing;

/// <summary>What the picker would set. Immutable: each change is a new one, and only OK hands it to the document.</summary>
/// <param name="Text">The colour as the document takes it; null when there is none.</param>
/// <param name="Inherit">OK resets to the parent instead of setting <paramref name="Text"/>.</param>
internal sealed record ColourCandidate(string? Text, bool Inherit = false);

/// <summary>What the document says about a candidate, with nothing changed.</summary>
/// <param name="IsValid">The document accepts it.</param>
/// <param name="IsOwn">It would be this theme's own value.</param>
/// <param name="Pairs">The contrast with it, in the document's order; null when it cannot be measured.</param>
internal sealed record ColourTrial(bool IsValid, bool IsOwn, IReadOnlyList<StyledThemeContrast>? Pairs);
