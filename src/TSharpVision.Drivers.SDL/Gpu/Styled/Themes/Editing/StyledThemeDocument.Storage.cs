using TSharpVision.Drivers.SDL.Gpu.Styled;

namespace TSharpVision.Drivers.SDL.Themes;

public sealed partial class StyledThemeDocument
{
    /// <summary>Opens a <c>theme.json</c> for editing, resolved against the other theme folders beside it.</summary>
    /// <param name="path">The file, in <c>&lt;themes&gt;/&lt;folder&gt;/theme.json</c>.</param>
    /// <exception cref="StyledThemeDocumentException">
    /// The file cannot be read, the runtime would refuse it (malformed JSON, unknown key, bad value, missing parent,
    /// cycle, duplicate id, missing asset), or it repeats a JSON key.
    /// </exception>
    public static StyledThemeDocument Open(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        string file;
        try { file = Path.GetFullPath(path); }
        catch (Exception ex) when (ThemeFiles.IsFailure(ex))
        {
            throw new StyledThemeDocumentException($"'{path}' is not a valid file path");
        }
        if (!Path.GetFileName(file).Equals(StyledThemeLoader.FileName, ThemeFolderSet.PathComparison))
            throw new StyledThemeDocumentException($"choose a {StyledThemeLoader.FileName} file (each theme is a folder with one)");

        string folder = Path.GetDirectoryName(file)!;
        string? directory = Path.GetDirectoryName(folder);
        if (directory == null)
            throw new StyledThemeDocumentException("a theme file must be inside its own folder of a themes directory");

        byte[] bytes = ThemeFiles.ReadThemeFile(file);
        StyledThemeLoadResult own = StyledThemeLoader.Load(folder, bytes);
        if (!own.IsValid) throw new StyledThemeDocumentException([.. own.Errors.Select(Qualify)]);

        ThemeFolderSet folders = ThemeFolderSet.Read(directory);
        RequireDiscoverable(folders, Path.GetFileName(folder));
        var document = new StyledThemeDocument(ThemeDocumentJson.Read(bytes, own.Definition!), file, bytes, folders);
        Evaluation evaluation = document.Current;
        if (evaluation.Errors.Count > 0) throw new StyledThemeDocumentException([.. evaluation.Errors]);
        return document;
    }

    /// <summary>
    /// Writes the edits to <see cref="FilePath"/> atomically, after validating them against the folders as they are now.
    /// Referenced imports (<see cref="ImportFont"/>, <see cref="ImportLogo"/>) are added to the folder first, never over
    /// a file, and taken back when the save fails. Without edits nothing is written. The saved state is the new clean
    /// one; earlier steps can still be undone.
    /// </summary>
    /// <exception cref="StyledThemeDocumentException">
    /// Invalid, never saved, read-only or inaccessible, changed on disk since it was read, or the change would
    /// invalidate a theme that extends this one. The document stays dirty.
    /// </exception>
    public void Save()
    {
        if (_file == null) throw new StyledThemeDocumentException("the theme has no file yet; use Save As");
        EndEdit();
        RequireUnchangedOnDisk();
        if (!IsDirty) return;

        ThemeFolderSet now = ThemeFolderSet.Read(_folders.Directory);
        string ownFolder = Path.GetFileName(Folder);
        RequireDiscoverable(now, ownFolder);
        Evaluation next = Evaluate(_state, now);
        if (next.Errors.Count > 0) throw new StyledThemeDocumentException([.. next.Errors]);

        StyledThemeLoadResult own = StyledThemeLoader.Load(Folder, next.Bytes, _imports);
        StyledThemeCatalog after = StyledThemeCatalog.Build([own, .. now.Others(ownFolder)], now.Directory, []);
        foreach (StyledThemeEntry before in now.Catalog.Entries)
        {
            if (!before.IsValid || before.Source != StyledThemeSource.External) continue;
            if (before.FolderName!.Equals(ownFolder, ThemeFolderSet.PathComparison)) continue;
            if (after.Entries.FirstOrDefault(e => e.FolderName == before.FolderName) is { IsValid: false } broken)
                throw new StyledThemeDocumentException($"the change would invalidate theme '{before.Id}': {broken.Errors[0]}");
        }

        ThemeDocumentJson saved = ThemeDocumentJson.Read(next.Bytes, own.Definition!);
        var added = new List<(string Path, byte[] Bytes)>();
        var createdFolders = new List<string>();
        List<(string Name, byte[] Bytes)> imports = ImportsToSave(_state);
        bool done = false;
        try
        {
            foreach ((string name, byte[] bytes) in imports)
            {
                ThemeFiles.CreateFolders(Folder, name, createdFolders);
                string destination = Path.Combine(Folder, name);
                if (ThemeFiles.AddFile(destination, bytes)) added.Add((destination, bytes));
            }
            // The runtime's own answer about the files as they now are, before the JSON names them.
            if (imports.Count > 0 && StyledThemeLoader.Load(Folder, next.Bytes) is { IsValid: false } unusable)
                throw new StyledThemeDocumentException([.. unusable.Errors.Select(Qualify)]);
            ThemeFiles.Replace(_file, next.Bytes);
            done = true;
        }
        finally
        {
            if (!done)
            {
                foreach ((string path, byte[] bytes) in added) ThemeFiles.TakeBack(path, bytes);
                ThemeFiles.TakeBackFolders(createdFolders);
            }
        }
        foreach ((string name, _) in imports) _imports.Remove(name); // files of the folder now
        _json = saved;
        _savedBytes = next.Bytes;
        _folders = now;
        Restore(saved.Saved);
        DropEmptySteps();
        DiscardUnusedImports();
    }

    /// <summary>The external parents a <see cref="SaveAs"/> into <paramref name="themesDirectory"/> would have to copy.</summary>
    /// <exception cref="StyledThemeDocumentException">The directory or a parent cannot be read.</exception>
    public IReadOnlyList<string> GetMissingBaseThemes(string themesDirectory)
    {
        ArgumentNullException.ThrowIfNull(themesDirectory);
        HashSet<string> present = Ids(ThemeFolderSet.Read(themesDirectory));
        return Ancestors(ThemeFolderSet.Read(_folders.Directory), _state.BaseTheme)
            .Where(a => !present.Contains(a.Id)).Select(a => a.Id).ToArray();
    }

    /// <summary>
    /// Saves as the new folder <c>&lt;themesDirectory&gt;/&lt;id&gt;</c> with the referenced logo and bundled fonts,
    /// imported ones included, and continues on that file. Never overwrites: the source theme and every existing folder
    /// stay as they are. The undo history continues there with the new id (and the name, when a new one is given), as
    /// far back as its parents resolve in that directory.
    /// </summary>
    /// <param name="themesDirectory">An absolute themes directory (created when absent).</param>
    /// <param name="id">The new theme's id and folder name.</param>
    /// <param name="name">The new theme's display name.</param>
    /// <param name="copyMissingBaseThemes">
    /// Also copy the external parents the directory lacks (<see cref="GetMissingBaseThemes"/>). False refuses instead.
    /// </param>
    /// <exception cref="StyledThemeDocumentException">
    /// Invalid, a collision, a parent that is missing or different there, or a failed write. Nothing is left half made.
    /// </exception>
    public void SaveAs(string themesDirectory, string id, string name, bool copyMissingBaseThemes = false)
    {
        ArgumentNullException.ThrowIfNull(themesDirectory);
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(name);
        EndEdit();
        if (!Path.IsPathFullyQualified(themesDirectory))
            throw new StyledThemeDocumentException("give the themes directory as a full path");
        if (ThemeFiles.FolderNameError(id) is { } idError) throw new StyledThemeDocumentException(idError);

        ThemeFolderSet target = ThemeFolderSet.Read(themesDirectory);
        string directory = target.Directory!;
        if (File.Exists(Path.Combine(directory, StyledThemeLoader.FileName)))
            throw new StyledThemeDocumentException($"'{directory}' is a theme folder; choose the themes directory that contains it");
        if (target.Results.FirstOrDefault(r => r.Definition?.Id == id) is { } twin)
            throw new StyledThemeDocumentException($"duplicate id '{id}' (already defined in folder '{twin.FolderName}')");

        ThemeFolderSet source = ThemeFolderSet.Read(_folders.Directory);
        ThemeEditState next = _state with { Id = id, Name = name };
        Evaluation expected = Evaluate(next, source, uniqueId: false); // unique in the target, which is checked above
        if (expected.Errors.Count > 0) throw new StyledThemeDocumentException([.. expected.Errors]);

        List<Ancestor> parents = Ancestors(source, next.BaseTheme);
        HashSet<string> present = Ids(target);
        List<Ancestor> missing = parents.Where(a => !present.Contains(a.Id)).ToList();
        if (missing.Count > 0 && !copyMissingBaseThemes)
            throw new StyledThemeDocumentException(
                $"'{directory}' lacks the base theme(s) {string.Join(", ", missing.Select(a => $"'{a.Id}'"))}; copy them too");

        var copies = new List<(string Id, string SourceFolder, ThemeDocumentJson Json, byte[] Bytes)>();
        foreach (Ancestor parent in missing)
        {
            if (ThemeFiles.FolderNameError(parent.Id) is { } parentError) throw new StyledThemeDocumentException(parentError);
            byte[] bytes = ThemeFiles.ReadThemeFile(Path.Combine(parent.Folder, StyledThemeLoader.FileName));
            copies.Add((parent.Id, parent.Folder, ThemeDocumentJson.Read(bytes, parent.Definition), bytes));
        }
        // The assets of what is being written: an edited font reference is not in the saved JSON yet.
        copies.Add((id, Folder, ThemeDocumentJson.Read(expected.Bytes, expected.Definition!), expected.Bytes));

        RequireRoom(directory, copies.Select(c => c.Id).ToArray());
        List<(string Name, byte[] Bytes)> imports = ImportsToSave(next);
        StyledThemeDocument saved = WriteNewFolders(directory, target, copies, imports,
            () => (expected.Theme!, parents), ReadEditedFont);
        List<(string Name, byte[] Bytes)> leftBehind = ReadHistoryAssets(); // of the folder being left
        bool renamed = name != _state.Name;
        foreach ((string import, _) in imports) _imports.Remove(import);
        _json = saved._json;
        _file = saved._file;
        _savedBytes = saved._savedBytes;
        _folders = saved._folders;
        Restore(saved._state);
        MoveHistory(Id, renamed ? Name : null);
        DropEmptySteps();
        foreach ((string asset, byte[] bytes) in leftBehind)
            if (!StyledThemePaths.TryResolveAsset(Folder, asset, out _, out _)) // else copied with the theme
                Stage(asset, bytes);
        DiscardUnusedImports();
        TrimToBytes();
    }

    /// <summary>
    /// The saved theme and its external parents as files, for a preview copy: <c>&lt;id&gt;/theme.json</c> and the
    /// referenced assets as <c>&lt;id&gt;/&lt;relative path&gt;</c>. Unsaved edits are not included.
    /// </summary>
    /// <exception cref="StyledThemeDocumentException">Never saved, changed or removed on disk, or no longer valid.</exception>
    public IReadOnlyDictionary<string, byte[]> ReadSavedFiles()
    {
        if (_file == null) throw new StyledThemeDocumentException("save the theme first");
        RequireUnchangedOnDisk();

        ThemeFolderSet now = ThemeFolderSet.Read(_folders.Directory);
        string ownFolder = Path.GetFileName(Folder);
        RequireDiscoverable(now, ownFolder);
        StyledThemeEntry entry = now.Catalog.Entries.First(e => e.FolderName?.Equals(ownFolder, ThemeFolderSet.PathComparison) == true);
        if (!entry.IsValid) throw new StyledThemeDocumentException([.. entry.Errors]);

        List<Ancestor> chain = Ancestors(now, _json.Saved.BaseTheme);
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        Add(_json.Saved.Id, Folder, _savedBytes!, _json);
        foreach (Ancestor parent in chain)
        {
            byte[] bytes = ThemeFiles.ReadThemeFile(Path.Combine(parent.Folder, StyledThemeLoader.FileName));
            Add(parent.Id, parent.Folder, bytes, ThemeDocumentJson.Read(bytes, parent.Definition));
        }
        return files;

        void Add(string id, string folder, byte[] bytes, ThemeDocumentJson json)
        {
            files[$"{id}/{StyledThemeLoader.FileName}"] = bytes;
            try
            {
                foreach ((string relative, string full) in ThemeFiles.Assets(folder, json))
                    files[$"{id}/{relative}"] = File.ReadAllBytes(full);
            }
            catch (Exception ex) when (ThemeFiles.IsFailure(ex))
            {
                throw new StyledThemeDocumentException($"cannot read the assets of '{id}': {ThemeFiles.Describe(ex)}");
            }
        }
    }

    private sealed record Ancestor(string Id, string Folder, StyledThemeDefinition Definition, StyledTheme Theme);

    // The external parents, nearest first.
    private static List<Ancestor> Ancestors(ThemeFolderSet folders, string baseTheme)
    {
        var chain = new List<Ancestor>();
        string id = baseTheme;
        while (StyledTheme.FromId(id) == null)
        {
            if (folders.Results.FirstOrDefault(r => r.Definition?.Id == id)?.Definition is not { } definition
                || folders.Catalog.Find(id)?.Theme is not { } theme)
                throw new StyledThemeDocumentException($"base theme '{id}' was not found or is invalid in the source themes directory");
            if (chain.Any(a => a.Id == id))
                throw new StyledThemeDocumentException($"inheritance cycle at '{id}'");
            chain.Add(new Ancestor(id, Path.Combine(folders.Directory!, definition.FolderName), definition, theme));
            id = definition.BaseTheme;
        }
        return chain;
    }

    private static HashSet<string> Ids(ThemeFolderSet folders) =>
        folders.Results.Where(r => r.IsValid).Select(r => r.Definition!.Id).ToHashSet(StringComparer.Ordinal);

    private static void RequireDiscoverable(ThemeFolderSet folders, string folder)
    {
        if (!folders.Contains(folder))
            throw new StyledThemeDocumentException(
                $"the runtime would not find folder '{folder}': it is missing, starts with '.', or is beyond the first {StyledThemeCatalog.MaxThemes} folders");
    }

    private static void RequireRoom(string directory, string[] newFolders)
    {
        try
        {
            foreach (string name in newFolders)
            {
                string path = Path.Combine(directory, name);
                if (System.IO.Directory.Exists(path) || File.Exists(path))
                    throw new StyledThemeDocumentException($"'{path}' already exists; Save As never overwrites");
            }
            if (!System.IO.Directory.Exists(directory)) return;
            int count = System.IO.Directory.GetDirectories(directory).Count(f => !Path.GetFileName(f).StartsWith('.'));
            if (count + newFolders.Length > StyledThemeCatalog.MaxThemes)
                throw new StyledThemeDocumentException($"a themes directory holds at most {StyledThemeCatalog.MaxThemes} theme folders");
        }
        catch (Exception ex) when (ThemeFiles.IsFailure(ex))
        {
            throw new StyledThemeDocumentException($"cannot use '{directory}': {ThemeFiles.Describe(ex)}");
        }
    }

    private void RequireUnchangedOnDisk()
    {
        if (!ThemeFiles.ReadThemeFile(_file!).AsSpan().SequenceEqual(_savedBytes))
            throw new StyledThemeDocumentException($"'{_file}' changed on disk since it was read; open it again or use Save As");
    }

    // Builds every folder under a hidden name, checks that it resolves to what is being edited, then moves them in.
    private static StyledThemeDocument WriteNewFolders(string directory, ThemeFolderSet target,
        List<(string Id, string SourceFolder, ThemeDocumentJson Json, byte[] Bytes)> copies,
        List<(string Name, byte[] Bytes)> imports,
        Func<(StyledTheme Theme, List<Ancestor> Parents)> expectation, Func<string, byte[]> readEditedFont)
    {
        var temporary = new List<(string Temporary, string Final)>();
        var moved = new List<string>();
        bool createdDirectory = false, done = false;
        try
        {
            if (!System.IO.Directory.Exists(directory))
            {
                System.IO.Directory.CreateDirectory(directory);
                createdDirectory = true;
            }
            var staged = new List<StyledThemeLoadResult>();
            for (int i = 0; i < copies.Count; i++)
            {
                var copy = copies[i];
                // The edited theme is the last one; only it has imports.
                List<(string Name, byte[] Bytes)> own = i == copies.Count - 1 ? imports : [];
                string temp = Path.Combine(directory, $".{copy.Id}.{Guid.NewGuid():N}.tmp");
                System.IO.Directory.CreateDirectory(temp);
                temporary.Add((temp, Path.Combine(directory, copy.Id)));
                foreach ((string name, byte[] bytes) in own)
                {
                    string file = Path.Combine([temp, .. name.Split('/', '\\')]);
                    System.IO.Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                    ThemeFiles.WriteNew(file, bytes);
                }
                foreach ((string relative, string full) in ThemeFiles.Assets(copy.SourceFolder, copy.Json, own))
                {
                    string destination = Path.Combine([temp, .. relative.Split('/')]);
                    System.IO.Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    File.Copy(full, destination);
                }
                ThemeFiles.WriteNew(Path.Combine(temp, StyledThemeLoader.FileName), copy.Bytes);
                StyledThemeLoadResult loaded = StyledThemeLoader.Load(temp);
                if (!loaded.IsValid) throw new StyledThemeDocumentException([.. loaded.Errors]);
                staged.Add(loaded);
            }

            StyledThemeCatalog catalog = StyledThemeCatalog.Build([.. staged, .. target.Results], directory, []);
            (StyledTheme expected, List<Ancestor> parents) = expectation();
            foreach (Ancestor parent in parents)
                if (catalog.Find(parent.Id)?.Theme is not { } there || !SameAppearance(there, parent.Theme))
                    throw new StyledThemeDocumentException(
                        $"the base theme '{parent.Id}' in '{directory}' differs from the one being edited; choose another folder");
            if (catalog.Find(staged[^1].Definition!.Id)?.Theme is not { } result || !SameAppearance(result, expected, readEditedFont))
                throw new StyledThemeDocumentException($"the theme would not resolve to the edited values in '{directory}'");

            foreach ((string temp, string final) in temporary)
            {
                System.IO.Directory.Move(temp, final);
                moved.Add(final);
            }
            StyledThemeDocument saved = Open(Path.Combine(moved[^1], StyledThemeLoader.FileName));
            done = true;
            return saved;
        }
        catch (Exception ex) when (ThemeFiles.IsFailure(ex))
        {
            throw new StyledThemeDocumentException($"cannot write to '{directory}': {ThemeFiles.Describe(ex)}");
        }
        finally
        {
            if (!done)
            {
                // Only what this call created: its hidden folders, the folders it moved in, an empty directory it made.
                foreach (string folder in temporary.Select(t => t.Temporary).Concat(moved)) DeleteQuietly(folder, recursive: true);
                if (createdDirectory) DeleteQuietly(directory, recursive: false);
            }
        }
    }

    private static void DeleteQuietly(string folder, bool recursive)
    {
        try
        {
            if (System.IO.Directory.Exists(folder)) System.IO.Directory.Delete(folder, recursive);
        }
        catch (Exception ex) when (ThemeFiles.IsFailure(ex)) { }
    }

    // Equal in everything drawn. Bundled fonts live in different folders, so they compare by content.
    internal static bool SameAppearance(StyledTheme a, StyledTheme b, Func<string, byte[]>? readB = null)
    {
        readB ??= File.ReadAllBytes;
        return Plain(a) == Plain(b)
            && SameFont(a.Typography.RegularPath, b.Typography.RegularPath)
            && SameFont(a.Typography.SemiboldPath, b.Typography.SemiboldPath)
            && SameFont(a.CellFace?.Path, b.CellFace?.Path);

        static StyledTheme Plain(StyledTheme t) => t with
        {
            Id = "", Name = "", Description = "", BaseId = null, Source = StyledThemeSource.External,
            Typography = t.Typography with { RegularPath = null, SemiboldPath = null, RegularContent = "", SemiboldContent = "" },
            CellFace = null,
        };

        bool SameFont(string? x, string? y) =>
            x == y || (x != null && y != null && File.ReadAllBytes(x).AsSpan().SequenceEqual(readB(y)));
    }
}
