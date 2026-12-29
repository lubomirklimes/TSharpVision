using System.Collections.Immutable;

namespace TSharpVision.Tvf;

/// <summary>What a legacy map does with the codes 128-255.</summary>
public enum TvfInversePolicy : byte
{
    /// <summary>Every code has its own entry, or none.</summary>
    None = 0,

    /// <summary>Entries are for the codes 0-127. Code 128 + n is the glyph of code n with ink and paper exchanged.</summary>
    HighBitInverse = 1,
}

/// <summary>
/// A named map from the bytes of a historical character set to glyph IDs. It is apart from Unicode: it never decides what
/// a text shows. Immutable.
/// </summary>
public sealed class TvfLegacyMap
{
    private readonly ImmutableSortedDictionary<int, int> _entries;

    /// <summary>Creates a map.</summary>
    /// <param name="name">1-32 characters a-z, 0-9, '-' and '.', starting with a letter or digit, such as <c>cp437</c>.</param>
    /// <param name="inversePolicy">What the codes 128-255 are.</param>
    /// <param name="entries">Pairs of a code (0-255, or 0-127 with <see cref="TvfInversePolicy.HighBitInverse"/>) and a glyph ID. The
    /// font that gets the map checks the IDs.</param>
    /// <exception cref="TvfException">A wrong name, policy or code, or a code that occurs twice.</exception>
    public TvfLegacyMap(string name, TvfInversePolicy inversePolicy = TvfInversePolicy.None, IEnumerable<KeyValuePair<int, int>>? entries = null)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (TvfFormat.LegacyMapNameError(name) is { } error) throw new TvfException(error);
        if (inversePolicy > TvfInversePolicy.HighBitInverse) throw new TvfException($"map '{name}' has an unknown inverse policy");
        int limit = CodeLimit(inversePolicy);
        var sorted = ImmutableSortedDictionary.CreateBuilder<int, int>();
        foreach ((int code, int id) in entries ?? [])
        {
            if (code < 0 || code >= limit) throw new TvfException($"map '{name}' cannot store code 0x{code:X}");
            if (sorted.ContainsKey(code)) throw new TvfException($"map '{name}' has code 0x{code:X2} twice");
            sorted.Add(code, id);
        }
        Name = name;
        InversePolicy = inversePolicy;
        _entries = sorted.ToImmutable();
    }

    /// <summary>The name of the character set.</summary>
    public string Name { get; }

    /// <summary>What the codes 128-255 are.</summary>
    public TvfInversePolicy InversePolicy { get; }

    /// <summary>The stored entries, from code to glyph ID, in the order of the codes. A derived inverse code is none of them.</summary>
    public IReadOnlyDictionary<int, int> Entries => _entries;

    /// <summary>The glyph ID of a code and whether the glyph is shown inverse. False for a code without a glyph.</summary>
    public bool TryResolve(int code, out int glyphId, out bool inverse)
    {
        inverse = InversePolicy == TvfInversePolicy.HighBitInverse && code is >= 128 and <= 255;
        return _entries.TryGetValue(inverse ? code - 128 : code, out glyphId);
    }

    internal static int CodeLimit(TvfInversePolicy policy) => policy == TvfInversePolicy.HighBitInverse ? 128 : 256;
}
