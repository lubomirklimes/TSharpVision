namespace TSharpVision.Tvf;

/// <summary>
/// Data that is no valid TVF, or a value that a TVF font cannot have. <see cref="Exception.Message"/> is the reason, as a
/// phrase without a capital letter or a full stop, so that it can be part of a longer message.
/// </summary>
public sealed class TvfException : Exception
{
    /// <summary>Creates the exception with the reason.</summary>
    public TvfException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with the reason and the exception behind it.</summary>
    public TvfException(string message, Exception? innerException)
        : base(message, innerException)
    {
    }
}
