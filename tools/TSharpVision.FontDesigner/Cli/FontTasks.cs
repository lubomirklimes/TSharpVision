using System.Buffers.Binary;
using System.Globalization;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.Import;
using TSharpVision.FontDesigner.Mapping;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Cli;

/// <summary>A TVF that was read, with what identifies it.</summary>
internal sealed record LoadedFont(string Display, string FullPath, byte[] Bytes, TvfFont Font)
{
    public FileIdentity Identity(string role) => new(role, Display, Bytes);
}

/// <param name="Family">The family name, or null to keep it.</param>
/// <param name="Description">The description, or null to keep it.</param>
/// <param name="Source">The source text, or null to keep it.</param>
/// <param name="Attribution">The attribution, or null to keep it.</param>
/// <param name="Baseline">Rows above the baseline, or null to keep it. In the same cell no pixel moves.</param>
/// <param name="Cell">A new cell, or null. Glyphs are padded on the baseline as File > Cell size does; ink is never cropped.</param>
/// <param name="RemoveMaps">Legacy maps to remove, first.</param>
/// <param name="AddMaps">Legacy maps to add, empty, with their inverse policy.</param>
/// <param name="Inverse">Inverse policies to set, last.</param>
internal sealed record EditRequest(
    string? Family = null, string? Description = null, string? Source = null, string? Attribution = null, int? Baseline = null,
    (int Width, int Height)? Cell = null, IReadOnlyList<string>? RemoveMaps = null,
    IReadOnlyList<(string Name, bool Inverse)>? AddMaps = null, IReadOnlyList<(string Name, bool Inverse)>? Inverse = null)
{
    public bool IsEmpty => Family == null && Description == null && Source == null && Attribution == null && Baseline == null
        && Cell == null && (RemoveMaps?.Count ?? 0) == 0 && (AddMaps?.Count ?? 0) == 0 && (Inverse?.Count ?? 0) == 0;

    public bool Structural => Baseline != null || Cell != null;
}

/// <summary>
/// The steps that the command line and batches share. Each calls the same operation the editor uses; none opens a
/// window, starts SDL or asks a question.
/// </summary>
internal static class FontTasks
{
    /// <summary>Reads a TVF strictly, telling an unsupported version from a damaged file.</summary>
    /// <exception cref="CliFailure">unreadable, not-tvf, unsupported-version or invalid.</exception>
    public static LoadedFont Load(string display, string fullPath)
    {
        byte[] bytes;
        try { bytes = FontBuilding.ReadBytes(fullPath); }
        catch (TvfException ex)
        {
            string kind = File.Exists(fullPath) ? "unreadable" : "missing";
            throw new CliFailure(kind, File.Exists(fullPath) ? $"{display}: {ex.Message}." : $"{display}: the file does not exist.");
        }
        if (!TvfFormat.HasSignature(bytes))
            throw new CliFailure("not-tvf", $"{display}: this is not a TVF file (bad signature).");
        if (bytes.Length >= 6 && BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(4)) is var version && version != TvfFormat.Version)
            throw new CliFailure("unsupported-version", $"{display}: TVF version {version} is not supported; this build reads version {TvfFormat.Version}.");
        try { return new LoadedFont(display, fullPath, bytes, TvfFont.Load(bytes)); }
        catch (TvfException ex) { throw new CliFailure("invalid", $"{display}: {ex.Message}."); }
    }

    /// <summary>
    /// A mapping profile from a file, or a built-in one by its ID. An argument with a path separator or a
    /// <c>.json</c> ending is a file, relative to <paramref name="baseDirectory"/>.
    /// </summary>
    /// <exception cref="CliFailure">Unreadable, invalid or unknown.</exception>
    public static (MappingProfile Profile, string? FullPath) LoadProfile(string spec, string baseDirectory, MappingCatalog catalog)
    {
        (MappingProfile profile, string? full, _) = LoadProfileFiles(spec, baseDirectory, catalog);
        return (profile, full);
    }

    /// <summary>
    /// As <see cref="LoadProfile"/>, with every file read: the profile, what it extends, and built-in files. Each is an
    /// input that no output of the same command may replace.
    /// </summary>
    /// <exception cref="CliFailure">Unreadable, invalid or unknown.</exception>
    public static (MappingProfile Profile, string? FullPath, IReadOnlyList<(string FullPath, byte[] Bytes)> Files) LoadProfileFiles(
        string spec, string baseDirectory, MappingCatalog catalog)
    {
        bool isFile = spec.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || spec.Contains('/') || spec.Contains('\\');
        string full = isFile ? CliPaths.Resolve(spec, baseDirectory) : Path.Combine(catalog.Folder, spec + MappingProfileReader.Extension);
        if (!isFile && !File.Exists(full))
            throw new CliFailure("unknown-profile", $"'{spec}' is neither a profile file nor a built-in profile ID. "
                + $"Built in: {string.Join(", ", BuiltInProfiles(catalog))}.");
        var files = new List<(string, byte[])>();
        try { return (MappingProfileReader.ReadFile(full, catalog.Folder, files), isFile ? full : null, files); }
        catch (MappingProfileException ex) { throw new CliFailure("invalid-profile", ex.Message); }
    }

    public static IEnumerable<string> BuiltInProfiles(MappingCatalog catalog) =>
        catalog.Discover().Where(c => c is { BuiltIn: true, Profile: not null }).Select(c => c.Profile!.Id);

    /// <summary>An import as <c>--import</c> does it: the profile's measures, changed only where it allows.</summary>
    /// <exception cref="FontImportException">An unknown profile, fixed measures, or bytes that do not fit.</exception>
    /// <exception cref="CliUsageException">A malformed shape.</exception>
    public static TvfFont Import(string profileId, string inputPath, string? shapeText, int? baseline)
    {
        ImportProfile profile = ImportProfile.Find(profileId) ?? throw new FontImportException($"Unknown profile '{profileId}'.");
        ImportShape shape = profile.Shape;
        if ((shapeText != null || baseline != null) && !profile.Editable)
            throw new FontImportException($"The measures of profile {profile.Id} are fixed.");
        if (shapeText != null)
        {
            string[] parts = shapeText.Split('x');
            if (parts.Length != 3) throw new FontImportException("--shape takes WxHxCOUNT.");
            shape = shape with { Width = Number(parts[0]), Height = Number(parts[1]), Count = Number(parts[2]) };
        }
        if (baseline is { } rows) shape = shape with { Baseline = rows };
        return profile.Layout == ImportLayout.Outline
            ? OutlineImport.Import(inputPath, new OutlineOptions(shape, 0, OutlineRendering.Crisp, OutlineOptions.DefaultRanges)).Font
            : BitmapImport.Import(profile, FontSource.ReadBytes(inputPath, TvfFormat.MaxFileBytes), shape, Path.GetFileName(inputPath));

        static int Number(string text) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value
            : throw new FontImportException($"'{text}' is not a whole number.");
    }

    /// <summary>Metadata first, then the cell or baseline, then the legacy maps: remove, add, inverse.</summary>
    /// <exception cref="FontEditException">A value the format does not allow, or a cell that would crop ink.</exception>
    public static TvfFont Edit(TvfFont font, EditRequest request)
    {
        TvfMetadata was = font.Metadata;
        TvfFont next = FontEdits.SetMetadata(font, new TvfMetadata(request.Family ?? was.Family, request.Description ?? was.Description,
            request.Source ?? was.Source, request.Attribution ?? was.Attribution));
        if (request.Cell is { } cell) next = FontEdits.Resize(next, cell.Width, cell.Height, request.Baseline ?? next.Baseline);
        else if (request.Baseline is { } baseline) next = FontEdits.Resize(next, next.Width, next.Height, baseline);
        foreach (string name in request.RemoveMaps ?? [])
        {
            if (!next.LegacyMaps.ContainsKey(name)) throw new FontEditException($"The font has no map '{name}'.");
            next = FontEdits.RemoveMap(next, name);
        }
        foreach ((string name, bool inverse) in request.AddMaps ?? [])
        {
            next = FontEdits.AddMap(next, name);
            if (inverse) next = FontEdits.ToggleInverse(next, name);
        }
        foreach ((string name, bool inverse) in request.Inverse ?? [])
        {
            if (!next.LegacyMaps.TryGetValue(name, out TvfLegacyMap? map)) throw new FontEditException($"The font has no map '{name}'.");
            if ((map.InversePolicy == TvfInversePolicy.HighBitInverse) != inverse) next = FontEdits.ToggleInverse(next, name);
        }
        return next;
    }

    /// <summary><c>WxH</c>.</summary>
    /// <exception cref="CliUsageException">Malformed.</exception>
    public static (int, int) ParseCell(string text)
    {
        string[] parts = text.Split('x');
        if (parts.Length != 2) throw new CliUsageException($"A cell is WxH, such as 8x16; not '{text}'.");
        return (CliArgs.ParseNumber(parts[0], "cell width"), CliArgs.ParseNumber(parts[1], "cell height"));
    }

    /// <summary><c>glyphs</c> or <c>map:NAME</c>, or null for what the profile declares.</summary>
    /// <exception cref="CliUsageException">Malformed.</exception>
    public static MappingAddress? ParseAddress(string? text) => text switch
    {
        null => null,
        "glyphs" => MappingAddress.GlyphIds,
        _ when text.StartsWith("map:", StringComparison.Ordinal) && text.Length > 4 => new MappingAddress(text[4..]),
        _ => throw new CliUsageException($"A source is glyphs or map:NAME; not '{text}'."),
    };

    /// <summary>The one line that <c>--inspect</c> has always printed, and its map lines.</summary>
    public static IEnumerable<string> Describe(TvfFont font)
    {
        yield return $"{font.Metadata.Family}: {font.Width}x{font.Height}, baseline {font.Baseline}, "
            + $"{font.Glyphs.Count} glyphs, {font.Unicode.Count} Unicode mappings";
        foreach (TvfLegacyMap map in font.LegacyMaps.Values)
            yield return $"  map {map.Name}: {map.Entries.Count} entries"
                + (map.InversePolicy == TvfInversePolicy.HighBitInverse ? ", 80-FF inverse" : "");
    }
}
