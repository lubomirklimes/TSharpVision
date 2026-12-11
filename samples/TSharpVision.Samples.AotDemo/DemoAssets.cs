namespace TSharpVision.Samples.AotDemo;

/// <summary>The help contexts of <c>Assets/aotdemo-help.txt</c>; svhc writes the same values to its symbol file.</summary>
internal static class AotDemoHelpCtx
{
    public const ushort Contents = 0;
    public const ushort Index = 1;
    public const ushort UnicodeWindow = 2;
    public const ushort ResourceDialog = 3;

    public static readonly ushort[] All = [Contents, Index, UnicodeWindow, ResourceDialog];
}

/// <summary>A help or resource file that is missing, is not of the expected format or lacks an expected entry.</summary>
internal sealed class DemoAssetException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// The compiled help file and resource file that the build places beside the executable. Both are opened read-only
/// from <see cref="AppContext.BaseDirectory"/>, never from the working directory, and checked when the application
/// starts, so a missing or damaged file stops the program with a message that names it.
/// </summary>
internal sealed class DemoAssets : IDisposable
{
    public const string HelpFileName = "aotdemo.hlp";
    public const string HelpRelativePath = "Help/" + HelpFileName;
    public const string ResourceFileName = "aotdemo.tvr";
    public const string StringsKey = "aotdemo.strings";
    public const string DialogKey = "dialog.greeting";

    private readonly Fpstream _helpStream;

    private DemoAssets(string helpPath, Fpstream helpStream, THelpFile help, string resourcePath,
                       IReadOnlyDictionary<string, string> strings)
    {
        HelpPath = helpPath;
        _helpStream = helpStream;
        Help = help;
        ResourcePath = resourcePath;
        Strings = strings;
    }

    public string HelpPath { get; }
    public THelpFile Help { get; }
    public string ResourcePath { get; }
    public IReadOnlyDictionary<string, string> Strings { get; }

    /// <summary>Opens and checks both files in <paramref name="baseDirectory"/>.</summary>
    /// <exception cref="DemoAssetException">A file is missing, damaged or incomplete.</exception>
    public static DemoAssets Load(string baseDirectory)
    {
        // Every streamable class is registered by its own static instance: nothing is discovered by reflection.
        // This covers the help topics and index, the resource index and string table, and the dialog, its controls
        // and its validator.
        StreamableRegistration.RegisterAll();

        string resourcePath = Path.Combine(baseDirectory, ResourceFileName);
        IReadOnlyDictionary<string, string> strings = WithResourceFile(resourcePath, file =>
        {
            if (file.Get(StringsKey) is not TStringResource table)
                throw new DemoAssetException($"{resourcePath} has no string table \"{StringsKey}\".");
            if (file.Get(DialogKey) is not TDialog dialog)
                throw new DemoAssetException($"{resourcePath} has no dialog \"{DialogKey}\".");
            dialog.ShutDown();
            return new Dictionary<string, string>(table.Strings, StringComparer.Ordinal);
        });

        string helpPath = Path.Combine(baseDirectory, "Help", HelpFileName);
        Fpstream helpStream = OpenRead(helpPath, "help file");
        try
        {
            var help = new THelpFile(helpStream);
            // THelpFile starts an empty index when the header is not a help header; for a reader that means damage.
            if (help.modified)
                throw new DemoAssetException($"{helpPath} is not a TSharpVision help file.");
            foreach (ushort context in AotDemoHelpCtx.All)
            {
                if (help.index.Position(context) <= 0)
                    throw new DemoAssetException($"{helpPath} has no topic for help context {context}.");
            }
            return new DemoAssets(helpPath, helpStream, help, resourcePath, strings);
        }
        catch (Exception ex) when (ex is not DemoAssetException and not OutOfMemoryException)
        {
            helpStream.Close();
            throw new DemoAssetException($"{helpPath} could not be read: {ex.Message}", ex);
        }
        catch
        {
            helpStream.Close();
            throw;
        }
    }

    /// <summary>Reads the string <paramref name="key"/> of the resource string table.</summary>
    public string String(string key)
        => Strings.TryGetValue(key, out string? value)
            ? value
            : throw new DemoAssetException($"{ResourcePath} has no string \"{key}\".");

    /// <summary>Deserializes a new instance of the resource dialog from the resource file.</summary>
    public TDialog LoadDialog()
        => WithResourceFile(ResourcePath, file => file.Get(DialogKey) as TDialog
            ?? throw new DemoAssetException($"{ResourcePath} has no dialog \"{DialogKey}\"."));

    /// <summary>The text of a help topic, wrapped at <paramref name="width"/> columns, one line per entry.</summary>
    public List<string> TopicLines(int context, int width = 64)
    {
        THelpTopic topic = Help.GetTopic(context);
        topic.SetWidth(width);
        var lines = new List<string>();
        char[] buffer = new char[256];
        for (int line = 1; line <= topic.NumLines(); line++)
        {
            topic.GetLine(line, buffer);
            int end = Array.IndexOf(buffer, '\0');
            lines.Add(new string(buffer, 0, end < 0 ? buffer.Length : end).TrimEnd());
        }
        return lines;
    }

    /// <summary>The help contexts the cross-references of a topic lead to, in order.</summary>
    public List<int> CrossReferences(int context)
    {
        THelpTopic topic = Help.GetTopic(context);
        topic.SetWidth(64);
        var targets = new List<int>();
        TPoint location = default;
        for (int i = 0; i < topic.GetNumCrossRefs(); i++)
        {
            topic.GetCrossRef(i, ref location, out _, out int target);
            targets.Add(target);
        }
        return targets;
    }

    public void Dispose() => _helpStream.Close();

    private static T WithResourceFile<T>(string path, Func<TResourceFile, T> read)
    {
        Fpstream stream = OpenRead(path, "resource file");
        try
        {
            var file = new TResourceFile(stream);
            if (file.Count() == 0)
                throw new DemoAssetException($"{path} is not a TSharpVision resource file, or it is empty.");
            return read(file);
        }
        catch (Exception ex) when (ex is not DemoAssetException and not OutOfMemoryException)
        {
            throw new DemoAssetException($"{path} could not be read: {ex.Message}", ex);
        }
        finally
        {
            stream.Close();
        }
    }

    private static Fpstream OpenRead(string path, string what)
    {
        if (!File.Exists(path))
            throw new DemoAssetException($"The {what} {path} was not found. It is built from the sample's Assets folder.");
        try
        {
            return new Fpstream(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read), ownsStream: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new DemoAssetException($"The {what} {path} could not be opened: {ex.Message}", ex);
        }
    }
}
