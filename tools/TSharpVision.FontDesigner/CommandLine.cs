using System.Globalization;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.Import;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner;

/// <summary>The command line: a file to open, or one conversion through the importers the editor uses.</summary>
internal static class CommandLine
{
    public const string Usage = """
        Usage: TSharpVision.FontDesigner [font.tvf]
               TSharpVision.FontDesigner --import <profile> <input> <output.tvf> [--shape WxHxCOUNT] [--baseline N]
               TSharpVision.FontDesigner --inspect <font.tvf>

        Profiles: rows, outline
        Compatibility profiles, for files made for them: atari8, capek21, tos6x6, tos8x8, tos8x16, gemform
          --shape     measures, for rows, gemform and outline (outline ignores COUNT)
          --baseline  rows above the baseline, for the same profiles
        An import never overwrites a file.
        """;

    /// <summary>Runs a conversion, or returns null when the arguments ask for the editor.</summary>
    public static int? TryRun(string[] args, TextWriter output, TextWriter error)
    {
        if (args.Length == 0 || (args.Length == 1 && !args[0].StartsWith('-'))) return null;
        try
        {
            switch (args[0])
            {
                case "-h" or "--help":
                    output.WriteLine(Usage);
                    return 0;
                case "--inspect" when args.Length == 2:
                {
                    TvfFont font = TvfReader.ReadFile(args[1]);
                    output.WriteLine($"{font.Metadata.Family}: {font.Width}x{font.Height}, baseline {font.Baseline}, "
                        + $"{font.Glyphs.Count} glyphs, {font.Unicode.Count} Unicode mappings");
                    foreach (TvfLegacyMap map in font.Maps.Values)
                        output.WriteLine($"  map {map.Name}: {map.Entries.Count} entries"
                            + (map.Policy == TvfInversePolicy.HighBitInverse ? ", 80-FF inverse" : ""));
                    return 0;
                }
                case "--import" when args.Length >= 4:
                    return Import(args, output);
                default:
                    error.WriteLine(Usage);
                    return 2;
            }
        }
        catch (Exception ex) when (ex is FontImportException or FontEditException or TvfException)
        {
            error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static int Import(string[] args, TextWriter output)
    {
        ImportProfile profile = ImportProfile.Find(args[1]) ?? throw new FontImportException($"Unknown profile '{args[1]}'.");
        string input = args[2], target = args[3];
        if (!TvfFormat.IsTvfPath(target)) throw new FontImportException("The output name must end in .tvf.");
        if (File.Exists(target)) throw new FontImportException($"'{target}' already exists. An import never overwrites.");

        ImportShape shape = profile.Shape;
        for (int i = 4; i < args.Length; i += 2)
        {
            if (i + 1 == args.Length) throw new FontImportException($"{args[i]} needs a value.");
            if (!profile.Editable) throw new FontImportException($"The measures of profile {profile.Id} are fixed.");
            switch (args[i])
            {
                case "--shape":
                    string[] parts = args[i + 1].Split('x');
                    if (parts.Length != 3) throw new FontImportException("--shape takes WxHxCOUNT.");
                    shape = shape with { Width = Number(parts[0]), Height = Number(parts[1]), Count = Number(parts[2]) };
                    break;
                case "--baseline":
                    shape = shape with { Baseline = Number(args[i + 1]) };
                    break;
                default:
                    throw new FontImportException($"Unknown option '{args[i]}'.");
            }
        }

        TvfFont font = profile.Layout == ImportLayout.Outline
            ? OutlineImport.Import(input, new OutlineOptions(shape, 0, OutlineRendering.Crisp, OutlineOptions.DefaultRanges)).Font
            : BitmapImport.Import(profile, FontSource.ReadBytes(input, TvfFormat.MaxFileBytes), shape, Path.GetFileName(input));
        new FontSession(font, unsaved: true).SaveAs(target);
        output.WriteLine($"{target}: {font.Glyphs.Count} glyphs {font.Width}x{font.Height}, {font.Unicode.Count} Unicode mappings");
        return 0;

        static int Number(string text) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value
            : throw new FontImportException($"'{text}' is not a whole number.");
    }
}
