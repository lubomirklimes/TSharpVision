using System.Text;
using TSharpVision.DialogDesigner.Document;
using TSharpVision.DialogDesigner.Editing;

namespace TSharpVision.DialogDesigner.Tests;

/// <summary>Repository files used as real-world test input.</summary>
internal static class RepoFiles
{
    public static string Root { get; } = FindRoot();

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "TSharpVision.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    /// <summary>Every .trc script of the repository (localization, samples, compiler fixtures).</summary>
    public static IEnumerable<string> AllTrc()
    {
        foreach (var folder in new[] { "resources", "samples", Path.Combine("tests", "TSharpVision.ResourceCompiler.Tests", "Fixtures") })
        {
            string path = Path.Combine(Root, folder);
            if (!Directory.Exists(path)) continue;
            foreach (var file in Directory.EnumerateFiles(path, "*.trc", SearchOption.AllDirectories)
                                          .Where(f => !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)
                                                   && !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar))
                                          .OrderBy(f => f, StringComparer.Ordinal))
                yield return Path.GetRelativePath(Root, file);
        }
    }

    public static IEnumerable<object[]> AllTrcData() => AllTrc().Select(f => new object[] { f });

    public static string Full(string relative) => Path.Combine(Root, relative);
}

/// <summary>A temporary folder removed at the end of the test.</summary>
internal sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "svdlgdsn-tests-" + Guid.NewGuid().ToString("N")[..8]);

    public TempDir() => Directory.CreateDirectory(Path);

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public string Write(string name, string text, bool bom = false)
    {
        string path = File(name);
        var bytes = new UTF8Encoding(bom).GetPreamble().Concat(Encoding.UTF8.GetBytes(text)).ToArray();
        System.IO.File.WriteAllBytes(path, bytes);
        return path;
    }

    public void Dispose()
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(Path, "*", SearchOption.AllDirectories))
                System.IO.File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>A session and editor over a script text.</summary>
internal static class Scripts
{
    public static (DesignDocumentSession Session, DocumentEditor Editor) Open(TempDir dir, string text, string name = "test.trc", bool bom = false)
    {
        string path = dir.Write(name, text, bom);
        var session = DesignDocumentSession.Open(path);
        return (session, new DocumentEditor(session));
    }

    public const string Dialog = """
        // Sample script
        const cmGreet = 1000;

        resource dialog "dialog.about" {
          bounds (0, 0, 40, 12);
          title "About";
          // the greeting
          static "~H~ello" bounds=(2, 2, 30, 3);
          button "O~K~" bounds=(14, 8, 24, 10) command=cmOK default; // closes
        }

        resource strings "app.strings" {
          Greeting = "Hello";
          Farewell = "Bye";
        }
        """;
}
