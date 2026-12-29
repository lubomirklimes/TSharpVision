using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Themes;

namespace TSharpVision.ThemeDesigner.Preview;

/// <summary>
/// Preview / Apply Saved over the driver's own theme service: copies the saved theme and its parents into the private
/// themes directory of this process, then Rescan + Apply, or Reload when that theme is active. Runs only when asked.
/// </summary>
/// <remarks>
/// A staged folder is named by id and asset content, so an edit of the JSON never rewrites a font the renderer holds
/// open (Windows would refuse). Unchanged bytes of the active theme make no service call at all.
/// </remarks>
internal sealed class ThemePreview
{
    private const string ThemeFile = "theme.json";

    private readonly Func<IPresentationThemeService?> _service;
    private readonly string _staging;
    private bool _needsScan;
    private string? _look;

    public ThemePreview(Func<IPresentationThemeService?> service, string stagingDirectory)
    {
        _service = service;
        _staging = stagingDirectory;
    }

    public string StagingDirectory => _staging;

    /// <summary>The editor's own presentation, restored when the preview closes: classic or a built-in.</summary>
    public string EditorLook
    {
        get
        {
            if (_look != null) return _look;
            string active = _service()?.ActiveThemeId ?? "modern-light";
            return _look = active is "classic" or "modern-light" or "modern-dark" ? active : "modern-light";
        }
    }

    /// <summary>Applies the saved version of <paramref name="document"/>. On failure the last good theme stays.</summary>
    public PresentationThemeResult Show(StyledThemeDocument document)
    {
        if (_service() is not { } service)
            return new(false, "Preview needs the SDL GPU driver (TSHARPVISION_DRIVER=SDLGpuDriver).");
        _ = EditorLook; // what to return to, taken before the first preview changes it
        string id = document.Id;
        try
        {
            IReadOnlyDictionary<string, byte[]> files = document.ReadSavedFiles();
            var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var theme in files.GroupBy(f => f.Key[..f.Key.IndexOf('/')]))
            {
                var entries = theme.Select(f => (Relative: f.Key[(theme.Key.Length + 1)..], f.Value))
                    .OrderBy(f => f.Relative == ThemeFile).ToArray(); // the JSON last: never before its assets
                string folder = $"{theme.Key}-{AssetHash(entries.Where(f => f.Relative != ThemeFile))}";
                keep.Add(folder);
                foreach ((string relative, byte[] bytes) in entries)
                    WriteIfChanged(Path.Combine([_staging, folder, .. relative.Split('/')]), bytes);
            }
            List<string> stale = Directory.GetDirectories(_staging).Where(d => !keep.Contains(Path.GetFileName(d))).ToList();
            foreach (string old in stale)
            {
                string json = Path.Combine(old, ThemeFile);
                if (!File.Exists(json)) continue;
                File.Delete(json); // out of the catalog first: two folders must not offer one id
                _needsScan = true;
            }

            bool active = service.ActiveThemeId == id;
            if (active && !_needsScan) return new(true, $"Preview of '{id}' is up to date.");

            PresentationThemeResult result;
            if (active) result = service.ReloadActive();
            else
            {
                if (_needsScan && service.Rescan() is { Success: false } failed) return failed;
                result = service.Apply(id);
            }
            if (!result.Success) return result;
            _needsScan = false;
            foreach (string old in stale) DeleteQuietly(old);
            return result;
        }
        catch (StyledThemeDocumentException ex)
        {
            return new(false, $"Preview failed: {ex.Message}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new(false, $"Preview failed: {ex.Message}");
        }
    }

    /// <summary>Puts the editor's own presentation back.</summary>
    public PresentationThemeResult Restore()
    {
        if (_service() is not { } service) return new(true, "");
        string look = EditorLook;
        return service.ActiveThemeId == look ? new(true, "") : service.Apply(look);
    }

    /// <summary>Changes the editor's own presentation (classic or a built-in).</summary>
    public PresentationThemeResult SetEditorLook(string id)
    {
        if (_service() is not { } service) return new(false, "This driver has no themes.");
        PresentationThemeResult result = service.Apply(id);
        if (result.Success) _look = id;
        return result;
    }

    private void WriteIfChanged(string path, byte[] bytes)
    {
        if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes)) return;
        _needsScan = true;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + ".tmp";
        File.WriteAllBytes(temporary, bytes);
        File.Move(temporary, path, overwrite: true);
    }

    private static string AssetHash(IEnumerable<(string Relative, byte[] Bytes)> assets)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> length = stackalloc byte[4];
        foreach ((string relative, byte[] bytes) in assets.OrderBy(a => a.Relative, StringComparer.Ordinal))
        {
            foreach (byte[] part in new[] { Encoding.UTF8.GetBytes(relative), bytes })
            {
                BinaryPrimitives.WriteInt32LittleEndian(length, part.Length);
                hash.AppendData(length);
                hash.AppendData(part);
            }
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset())[..16];
    }

    private static void DeleteQuietly(string folder)
    {
        // A font the renderer still holds cannot be deleted yet; the next preview or exit removes it.
        try { Directory.Delete(folder, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
