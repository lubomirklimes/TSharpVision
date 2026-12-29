using System.Diagnostics.CodeAnalysis;
using TSharpVision.Drivers.SDL.Gpu.Styled;

namespace TSharpVision.Drivers.SDL.Themes;

/// <summary>
/// An immutable, resolved state of a <see cref="StyledThemeDocument"/>, unsaved edits and imports included, for
/// <see cref="StyledThemePreviewView"/>. It holds no file, handle or reference to the document, and it is no theme of
/// any catalog.
/// </summary>
/// <remarks>Experimental.</remarks>
[Experimental(StyledThemeDocument.DiagnosticId)]
public sealed class StyledThemeSnapshot
{
    internal StyledThemeSnapshot(StyledTheme theme, IReadOnlyDictionary<string, byte[]> fonts)
    {
        Theme = theme;
        Fonts = fonts;
    }

    /// <summary>The resolved theme. A font file's path is replaced by an identity of its content.</summary>
    internal StyledTheme Theme { get; }

    /// <summary>The content of those fonts, by identity. Never modified.</summary>
    internal IReadOnlyDictionary<string, byte[]> Fonts { get; }
}
