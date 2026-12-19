// svtd (TSharpVision.ThemeDesigner) - edits schema-v1 styled themes (theme.json). See README.md.
//
//   svtd [path\to\theme.json] [--themes <directory>]
using TSharpVision;
using TSharpVision.Drivers;
using TSharpVision.ThemeDesigner;

const string ThemesVariable = "TSHARPVISION_SDLGPU_THEMES_DIR";

DesignerOptions options;
try
{
    options = DesignerOptions.Parse(args, Environment.GetEnvironmentVariable(ThemesVariable), AppContext.BaseDirectory);
}
catch (ArgumentException ex)
{
    Console.Error.WriteLine(ex.Message);
    Console.Error.WriteLine(DesignerOptions.Usage);
    return 2;
}
if (options.ShowUsage)
{
    Console.WriteLine(DesignerOptions.Usage);
    return 0;
}

if (options.ShowVersion)
{
    Console.WriteLine("TSharpVision ThemeDesigner " + DesignerOptions.ToolVersion);
    return 0;
}

// The driver reads one themes directory, fixed when it starts. This process gives it a private one, into which Preview
// copies saved themes, so any folder can be previewed and no application's themes folder is touched.
string staging = Directory.CreateTempSubdirectory("tsharpvision-theme-designer-").FullName;
Environment.SetEnvironmentVariable(ThemesVariable, staging);
try
{
    return TSharpVisionRuntime.Run(
        () => new ThemeDesignerApp(options, () => TDisplay.PresentationThemes, staging), "Theme Designer");
}
finally
{
    try
    {
        Directory.Delete(staging, recursive: true);
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
        Console.Error.WriteLine($"The preview folder '{staging}' could not be removed: {ex.Message}");
    }
}
