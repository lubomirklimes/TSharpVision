using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Tvf;

namespace TSharpVision.Drivers.SDL.Rendering.Fonts;

/// <summary>
/// The cell a theme asks for (<c>typography.cellGrid</c>): <see cref="Grid"/> null keeps the base font's cell, and then
/// <see cref="Reason"/> says why when the theme asked for its font's cell (null when it did not).
/// </summary>
/// <param name="Grid">The theme font's grid, or null for the base cell.</param>
/// <param name="Reason">Why a theme that asked for its font's cell keeps the base cell, or null.</param>
/// <param name="Source">What owns the cell, for diagnostics: <c>base</c>, or the font's format and file name.</param>
internal readonly record struct SdlThemeGridChoice(SdlBitmapGrid? Grid, string? Reason, string Source)
{
    public static readonly SdlThemeGridChoice Base = new(null, null, "base");

    public static SdlThemeGridChoice Refused(string reason) => new(null, reason, "base");
}

/// <summary>
/// Decides whether a theme's cell font owns the terminal cell. Only a theme with <c>cellGrid: font</c> and
/// a cell font can: a <c>.tvf</c> (its native box), or a TrueType font declared as a pixel face (<c>pixelScaling</c>
/// uniform or independent, <c>pixelGridWidth</c> and <c>pixelGridHeight</c>) that passes the pixel-face check. The
/// factors are the whole ones nearest to the base logical cell (<see cref="SdlBitmapGrid.Nearest"/>): one for both axes,
/// or one per axis under <c>independent</c>. Everything else keeps the base cell, with the reason.
/// <para>
/// Files are read once per content: results are kept by the face's content identity (<see cref="StyledCellFace.Content"/>,
/// the SHA-256 the loader took) when it has one, else by full path, length and write time, so switching back to a theme
/// costs nothing and a changed file is read again after a reload, also when it kept its length and write time. The TrueType check needs SDL_ttf, which the caller
/// supplies (the renderer runs it in the call). Window thread; not thread-safe.
/// </para>
/// </summary>
internal sealed class SdlThemeGridResolver
{
    private const int MostEntries = 64;

    // Identity: "sha256:<content>" for a face the loader hashed (length and time are then 0 and default), else the full
    // path with the file's length and write time.
    private readonly Dictionary<(string Identity, long Length, DateTime Written), (int W, int H, int B, string? Problem)> _bitmaps = new();
    private readonly Dictionary<(string Identity, long Length, DateTime Written, int W, int H), (int Baseline, string? Problem)> _faces = new();
    private readonly Dictionary<(string Identity, long Length, DateTime Written, int W, int H), Task<(int Baseline, string? Problem)>> _pending = new();

    /// <summary>The reason a theme keeps the base cell while its TrueType pixel-face check has not answered.</summary>
    public const string PendingProblem = "its pixel-face check has not finished yet; the base cell is kept until it does";

    /// <summary>Part of the reason a TrueType cell font keeps the base cell when the theme does not declare it a pixel face.</summary>
    internal const string NoPixelFaceDeclared = "owns the cell only as a pixel face";

    private const string TimedOutProblem = "the pixel face check timed out";
    private const string ClosedProblem = "the renderer is closed";
    private const string CanceledProblem = "the pixel face check was canceled";

    /// <summary>TrueType pixel-face checks run so far (not answered from the cache). Tests.</summary>
    public int FaceChecks { get; private set; }

    /// <summary>Bitmap font headers read so far (not answered from the cache). Tests.</summary>
    public int BitmapReads { get; private set; }

    /// <summary>
    /// The grid <paramref name="theme"/> asks for over a base logical cell of <paramref name="baseWidth"/> x
    /// <paramref name="baseHeight"/>. <paramref name="checkFace"/> answers a TrueType font's baseline at a declared grid,
    /// or why it is no pixel face.
    /// </summary>
    public SdlThemeGridChoice Resolve(StyledTheme? theme, int baseWidth, int baseHeight,
        Func<byte[], int, int, (int Baseline, string? Problem)> checkFace) =>
        Resolve(theme, baseWidth, baseHeight, (b, w, h) => Task.FromResult(checkFace(b, w, h)), TimeSpan.Zero);

    /// <summary>
    /// As <see cref="Resolve(StyledTheme?, int, int, Func{byte[], int, int, ValueTuple{int, string?}})"/> with
    /// a check that may answer later. A new check is waited for at most <paramref name="firstWait"/>;
    /// while it has not answered the base cell is kept with <see cref="PendingProblem"/> as the reason, nothing is
    /// remembered, and a later call for the same file does not start or wait for another check. Its answer is collected
    /// by <see cref="CollectFinishedChecks"/> (or the next call) and remembered like any other, except a closed renderer.
    /// </summary>
    public SdlThemeGridChoice Resolve(StyledTheme? theme, int baseWidth, int baseHeight,
        Func<byte[], int, int, Task<(int Baseline, string? Problem)>> startCheck, TimeSpan firstWait) =>
        Resolve(theme, baseWidth, baseHeight, startCheck, firstWait, memoryFonts: null);

    /// <summary>
    /// As above for a theme whose fonts may be held in memory (a designer snapshot names a font
    /// <c>memory-&lt;sha256&gt;/&lt;file&gt;</c> and carries its bytes in <paramref name="memoryFonts"/>). Such a face is
    /// never looked up on disk; its answers are kept under <c>sha256:&lt;hex&gt;</c>, the same identity a loaded theme's
    /// hashed face has, so the screen and a preview share them for equal bytes. The rules are the same for both.
    /// </summary>
    public SdlThemeGridChoice Resolve(StyledTheme? theme, int baseWidth, int baseHeight,
        Func<byte[], int, int, Task<(int Baseline, string? Problem)>> startCheck, TimeSpan firstWait,
        IReadOnlyDictionary<string, byte[]>? memoryFonts)
    {
        if (theme == null || theme.Typography.CellGrid != StyledCellGrid.Font) return SdlThemeGridChoice.Base;
        StyledTypography y = theme.Typography;
        if (theme.CellFace is not { } face)
            return SdlThemeGridChoice.Refused("cellGrid is font but the theme has no cellFont of its own");
        string name = Path.GetFileName(face.Path);
        bool independent = y.PixelScaling == StyledPixelScaling.Independent;

        FontSource source;
        if (memoryFonts != null && memoryFonts.TryGetValue(face.Path, out byte[]? held))
            source = FontSource.Memory(face.Path, held);
        else
        {
            FileInfo file;
            try
            {
                file = new FileInfo(face.Path);
                if (!file.Exists) return SdlThemeGridChoice.Refused($"cellFont '{name}' was not found");
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
                return SdlThemeGridChoice.Refused($"cellFont '{name}' could not be read ({ex.Message})");
            }
            source = FontSource.File(file, Identity(face, file));
        }

        var identity = source.Key;
        if (TvfFormat.IsTvfPath(face.Path))
        {
            (int w, int h, int b, string? problem) = Bitmap(source, identity);
            return problem != null
                ? SdlThemeGridChoice.Refused($"cellFont '{name}' could not be used ({problem})")
                : new SdlThemeGridChoice(SdlBitmapGrid.Nearest(w, h, b, baseWidth, baseHeight, independent), null, $"tvf '{name}'");
        }

        if (y.PixelScaling == StyledPixelScaling.Fit || y.PixelGridWidth is not int gw || y.PixelGridHeight is not int gh)
            return SdlThemeGridChoice.Refused(
                $"the TrueType cellFont '{name}' {NoPixelFaceDeclared}: set pixelScaling to uniform or independent, and pixelGridWidth and pixelGridHeight");
        (int baseline, string? fault) = Face(source, identity, gw, gh, startCheck, firstWait);
        if (fault == PendingProblem) return SdlThemeGridChoice.Refused($"the TrueType cellFont '{name}': {PendingProblem}");
        return fault != null
            ? SdlThemeGridChoice.Refused($"the TrueType cellFont '{name}' is no pixel face of {gw}x{gh} ({fault})")
            : new SdlThemeGridChoice(SdlBitmapGrid.Nearest(gw, gh, baseline, baseWidth, baseHeight, independent), null, $"ttf-pixel '{name}'");
    }

    // The cache identity of a face: its content when the loader hashed it, so that a file replaced with other bytes of the
    // same length and write time is not answered from an old result after an explicit reload.
    private static (string Identity, long Length, DateTime Written) Identity(StyledCellFace face, FileInfo file) =>
        face.Content.Length > 0 ? ("sha256:" + face.Content, 0, default) : (file.FullName, file.Length, file.LastWriteTimeUtc);

    // A result is stored under the content it was computed from: when the file changed after the theme was loaded (no
    // reload yet), the bytes read now are another content, and their answer must not be found under the loaded hash.
    private static (string Identity, long Length, DateTime Written) Actual((string Identity, long Length, DateTime Written) key, byte[] bytes) =>
        key.Identity.StartsWith("sha256:", StringComparison.Ordinal)
            ? ("sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)), 0, default)
            : key;

    // A face's bytes: a file (read when needed) or a snapshot's memory (never a file).
    private readonly record struct FontSource(FileInfo? Info, byte[]? Held, (string Identity, long Length, DateTime Written) Key)
    {
        public static FontSource File(FileInfo info, (string, long, DateTime) key) => new(info, null, key);

        // memory-<sha256>/<file>: the identity is the content's hash, which the snapshot took of these bytes.
        public static FontSource Memory(string identity, byte[] bytes)
        {
            const string prefix = "memory-";
            int slash = identity.IndexOf('/');
            string hash = identity.StartsWith(prefix, StringComparison.Ordinal) && slash > prefix.Length
                ? identity[prefix.Length..slash]
                : Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
            return new(null, bytes, ("sha256:" + hash, 0, default));
        }

        public byte[] ReadTvf() => Held ?? SdlTvfFile.ReadBytes(Info!.FullName);

        public byte[] ReadAll() => Held ?? System.IO.File.ReadAllBytes(Info!.FullName);
    }

    private (int W, int H, int B, string? Problem) Bitmap(FontSource file, (string Identity, long Length, DateTime Written) key)
    {
        if (_bitmaps.TryGetValue(key, out var known)) return known;
        BitmapReads++;
        (int, int, int, string?) result;
        try
        {
            byte[] bytes = file.ReadTvf();
            key = Actual(key, bytes);
            if (_bitmaps.TryGetValue(key, out known)) return known;
            TvfFont font = TvfFont.Load(bytes);
            result = font.Unicode.Count == 0 ? (0, 0, 0, "it maps no Unicode character") : (font.Width, font.Height, font.Baseline, null);
        }
        catch (TvfException ex) { result = (0, 0, 0, ex.Message); }
        if (_bitmaps.Count >= MostEntries) _bitmaps.Clear();
        return _bitmaps[key] = result;
    }

    private (int Baseline, string? Problem) Face(FontSource file, (string Identity, long Length, DateTime Written) identity, int width, int height,
        Func<byte[], int, int, Task<(int Baseline, string? Problem)>> startCheck, TimeSpan firstWait)
    {
        var key = (identity.Identity, identity.Length, identity.Written, width, height);
        if (_faces.TryGetValue(key, out var known)) return known;
        if (!_pending.TryGetValue(key, out Task<(int Baseline, string? Problem)>? check))
        {
            byte[] bytes;
            try { bytes = file.ReadAll(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return (0, ex.Message);   // a file being written or locked now says nothing lasting: not remembered
            }
            var actual = Actual(identity, bytes);
            key = (actual.Identity, actual.Length, actual.Written, width, height);
            if (_faces.TryGetValue(key, out known)) return known;
            if (!_pending.TryGetValue(key, out check))
            {
                FaceChecks++;
                try { check = startCheck(bytes, width, height); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return (0, ex.Message);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    return Remember(key, (0, ex.Message));
                }
                if (!check.IsCompleted)
                {
                    _pending[key] = check;
                    try { check.Wait(firstWait); } catch (AggregateException) { }   // the answer is read below
                }
            }
        }
        if (!check.IsCompleted) return (0, PendingProblem);
        _pending.Remove(key);
        return Remember(key, Answer(check));
    }

    private static (int Baseline, string? Problem) Answer(Task<(int Baseline, string? Problem)> check) =>
        check.Status == TaskStatus.RanToCompletion ? check.Result
        : check.IsCanceled ? (0, CanceledProblem)
        : (0, check.Exception?.InnerException?.Message ?? "the pixel face check failed");

    // A closed renderer (or an old timeout answer) says nothing about the file: it is not remembered.
    private (int Baseline, string? Problem) Remember((string, long, DateTime, int, int) key, (int Baseline, string? Problem) result)
    {
        if (result.Problem is TimedOutProblem or ClosedProblem or CanceledProblem) return result;
        if (_faces.Count >= MostEntries) _faces.Clear();
        return _faces[key] = result;
    }

    /// <summary>
    /// Remembers the answers of checks that finished since they were started (UI thread, cheap when none is
    /// pending). True when one finished, so the caller resolves the theme again and applies the grid it may now own.
    /// </summary>
    public bool CollectFinishedChecks()
    {
        if (_pending.Count == 0) return false;
        List<(string, long, DateTime, int, int)>? finished = null;
        foreach (var (key, check) in _pending)
            if (check.IsCompleted) (finished ??= []).Add(key);
        if (finished == null) return false;
        foreach (var key in finished)
        {
            Remember(key, Answer(_pending[key]));
            _pending.Remove(key);
        }
        return true;
    }

    /// <summary>Checks started and not answered yet. Tests and diagnostics.</summary>
    public int PendingChecks => _pending.Count;
}
