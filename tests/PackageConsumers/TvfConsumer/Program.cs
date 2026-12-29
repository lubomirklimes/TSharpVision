// Runs the examples of docs/tvf-format.md in the current folder and checks their files. Exit code 0: all is right.
using System.Text;
using TSharpVision.Tvf;

Console.OutputEncoding = Encoding.UTF8;
Console.WriteLine($"framework={System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription} dynamic code: {System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported}");

TvfExamples.Create("box.tvf");
TvfExamples.Inspect("box.tvf");
TvfExamples.Change("box.tvf", "boxes.tvf");

byte[] file = File.ReadAllBytes("box.tvf");
TvfFont font = TvfFont.Load(file);
Check(font.ToArray().AsSpan().SequenceEqual(file), "a loaded font saves to the same bytes");
Check(font is { Width: 8, Height: 8, Baseline: 7, Glyphs.Count: 3, Unicode.Count: 3 }, "cell, baseline and counts");
Check(font.Metadata == new TvfMetadata("Box Demo", Attribution: "Public domain"), "metadata");
Check(font.GetLegacyGlyph("raw", 0)!.Equals(font.GetGlyph('\u25A1')), "the legacy map");
Check(font.GetGlyph(' ')!.IsBlank && font.GetGlyph('A') is null, "blank and missing");

TvfFont changed;
using (FileStream stream = File.OpenRead("boxes.tvf")) changed = TvfFont.Load(stream);
Check(changed.Glyphs.Count == 4 && changed.Metadata.Description == "With a filled box." && font.Glyphs.Count == 3, "a changed copy");

file[^1] ^= 1;
bool refused = false;
try { TvfFont.Load(file); }
catch (TvfException ex)
{
    refused = true;
    Console.WriteLine($"refused: {ex.Message}");
}
Check(refused, "a damaged file is refused");
Check(!AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name is { } name && (name.StartsWith("SDL") || name.Contains(".Drivers."))), "no driver is loaded");
Console.WriteLine("tvf consumer: ok");
return 0;

static void Check(bool ok, string what)
{
    if (!ok)
    {
        Console.WriteLine($"FAILED: {what}");
        Environment.Exit(1);
    }
    Console.WriteLine($"ok: {what}");
}
