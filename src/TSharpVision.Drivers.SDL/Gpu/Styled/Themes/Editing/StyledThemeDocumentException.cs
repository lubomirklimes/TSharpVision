using System.Diagnostics.CodeAnalysis;

namespace TSharpVision.Drivers.SDL.Themes;

/// <summary>A refused or failed <see cref="StyledThemeDocument"/> operation. The document is as it was before the call.</summary>
[Experimental(StyledThemeDocument.DiagnosticId)]
public sealed class StyledThemeDocumentException : Exception
{
    internal StyledThemeDocumentException(params string[] errors) : base(string.Join(Environment.NewLine, errors)) =>
        Errors = errors;

    /// <summary>The reasons, one user-facing line each; never empty.</summary>
    public IReadOnlyList<string> Errors { get; }
}
