namespace TSharpVision.DialogDesigner.Io;

/// <summary>
/// Thrown when a file cannot be read as a valid TSharpVision Dialog Document.
/// </summary>
public sealed class DesignDocumentFormatException : Exception
{
    public DesignDocumentFormatException(string message)
        : base(message) { }

    public DesignDocumentFormatException(string message, Exception inner)
        : base(message, inner) { }
}
