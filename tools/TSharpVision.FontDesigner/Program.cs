// TSharpVision.FontDesigner - edits TVF bitmap fonts. See README.md.
//
//   dotnet run --project tools/TSharpVision.FontDesigner -- [path\to\font.tvf]
using TSharpVision;
using TSharpVision.FontDesigner;

if (CommandLine.TryRun(args, Console.Out, Console.Error) is { } exitCode) return exitCode;

string? open = args.Length > 0 ? args[0] : null;
return TSharpVisionRuntime.Run(() => new FontDesignerApp(open), "Font Designer");
