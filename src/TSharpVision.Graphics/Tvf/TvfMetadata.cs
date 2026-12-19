namespace TSharpVision.Tvf;

/// <summary>The four texts of a TVF font. All but the family may be empty.</summary>
/// <param name="Family">The name of the font: one line, at most 256 bytes of UTF-8.</param>
/// <param name="Description">What the font is, at most 4096 bytes.</param>
/// <param name="Source">Where its glyphs come from, at most 4096 bytes.</param>
/// <param name="Attribution">Who made it, at most 1024 bytes.</param>
public sealed record TvfMetadata(string Family, string Description = "", string Source = "", string Attribution = "")
{
    /// <summary>Why a TVF font cannot have these texts, or null when it can. The builder refuses them for the same reason.</summary>
    public string? Validate()
    {
        string[] text = ToStrings();
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] is null) return $"the {TvfFormat.Strings[i].Name} is null";
            if (TvfFormat.StringError(i, text[i]) is { } error) return error;
        }
        return null;
    }

    internal string[] ToStrings() => [Family, Description, Source, Attribution];
}
