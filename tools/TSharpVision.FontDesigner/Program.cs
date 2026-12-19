// svfd (TSharpVision.FontDesigner) - edits TVF bitmap fonts. See README.md.
//
//   svfd [path\to\font.tvf]
using TSharpVision;
using TSharpVision.FontDesigner;

// Redirected output is UTF-8 whatever the console code page, so JSON and names with diacritics reach a file or a
// pipe intact. A console keeps its own encoding.
TextWriter output = Console.IsOutputRedirected
    ? new StreamWriter(Console.OpenStandardOutput(), new System.Text.UTF8Encoding(false)) { AutoFlush = true }
    : Console.Out;
if (CommandLine.TryRun(args, output, Console.Error) is { } exitCode) return exitCode;

string? open = args.Length > 0 ? args[0] : null;
return TSharpVisionRuntime.Run(() => new FontDesignerApp(open), "Font Designer");
