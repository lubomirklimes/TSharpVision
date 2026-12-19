using System.Diagnostics;
using System.Runtime;
using System.Security.Cryptography;
using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using TSharpVision.Semantics;

namespace TSharpVision.StyledFrameProbe;

/// <summary>
/// The script of the probe: one step per idle pass. Input goes through the public event queue; frames are read back while
/// the application's own loop keeps running, so nothing here ever waits on the window's thread.
/// </summary>
internal sealed class FrameProbe(ProbeApp app, SDLGpuDriver? driver, string backend, string outDir, string? runtime, string? inject)
{
    private const string TypedText = "Ada 42";
    private const string OwnFontId = "fixture-computer", OwnFontFile = "fixture-computer.ttf"; // the theme with a font file
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    private readonly List<string> _failures = [];
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Dictionary<string, StyledTextRaster> _captions = [];
    private IEnumerator<bool>? _script;
    private bool _finished, _quit;
    private int _checks;
    private GpuFrameCapture? _classic;

    /// <summary>The JIT has compiled methods; a Native AOT executable has no JIT.</summary>
    public static string Runtime => JitInfo.GetCompiledMethodCount() > 0 ? "jit" : "aot";

    private SDLGpuRenderer Renderer => driver!.RendererForTesting!;

    public void Step()
    {
        if (_quit) return;
        if (_clock.Elapsed > Limit) { Fail($"not finished after {Limit.TotalSeconds:0} s"); Quit(); return; }
        try
        {
            _script ??= Script().GetEnumerator();
            if (_script.MoveNext()) return;
            _finished = true;
        }
        catch (Exception ex) { Fail($"the script ended with {ex}"); }
        Quit();
    }

    // Any open modal view ends first: cmQuit alone would only end that one.
    private void Quit()
    {
        _quit = true;
        if (app.Modal != null) Key(Keys.kbEsc, '\x1B');
        Command(Views.cmQuit);
    }

    public bool Report()
    {
        if (!_finished && _failures.Count == 0) Fail("the application ended before the script did");
        Console.WriteLine(_failures.Count == 0 ? $"PASSED {_checks} checks on {backend}" : $"FAILED {_failures.Count} of {_checks} checks on {backend}");
        return _failures.Count == 0;
    }

    public void Fail(string what) => Check(what, false);

    private void Check(string what, bool ok)
    {
        _checks++;
        if (!ok) _failures.Add(what);
        (ok ? Console.Out : Console.Error).WriteLine($"  {(ok ? "PASS" : "FAIL")}  {what}");
    }

    // ── the script ───────────────────────────────────────────────────────────

    private IEnumerable<bool> Script()
    {
        string actual = Runtime;
        Console.WriteLine($"runtime={actual} framework={System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}");
        if (runtime != null) Check($"runtime is {runtime} (found {actual})", actual == runtime);
        Check("the active driver is the registered SDLGpuDriver", driver != null && ReferenceEquals(TDisplay.driver, driver));
        Check($"the backend is {backend} (found {Renderer.Backend})", Renderer.Backend == backend);
        uint properties = SDL3.SDL.GetGPUDeviceProperties(Renderer.DeviceForTesting);
        string Property(string name) => SDL3.SDL.GetStringProperty(properties, name, "unknown") is { Length: > 0 } text ? text : "unknown";
        Console.WriteLine($"gpu backend={Renderer.Backend} device=\"{Property(SDL3.SDL.Props.GPUDeviceNameString)}\" driver=\"{Property(SDL3.SDL.Props.GPUDeviceDriverNameString)} "
            + $"{Property(SDL3.SDL.Props.GPUDeviceDriverInfoString)}\" video={SDL3.SDL.GetCurrentVideoDriver()}");
        Check("SDL runs on the main thread", SDL3.SDL.IsMainThread());
        Check("the shader pipeline is active", Renderer.ShaderPipelineActive);
        SDL3.SDL.GetWindowPosition(driver!.WindowForTesting, out int left, out int top);
        Console.WriteLine($"window at {left},{top} flags={SDL3.SDL.GetWindowFlags(driver.WindowForTesting)}");
        Check($"the grid is 80x25 (found {TScreen.ScreenWidth}x{TScreen.ScreenHeight})", TScreen.ScreenWidth == 80 && TScreen.ScreenHeight == 25);

        Apply("modern-light");
        foreach (bool _ in Settle()) yield return true;

        // Keyboard: type over the selected text, Tab to the check boxes, Space, Tab to the list, Down twice, Tab, Space.
        foreach (char c in TypedText) Type(c);
        Key(Keys.kbTab, '\t');
        foreach (bool _ in Settle()) yield return true;
        string expected = inject == "model" ? TypedText + "!" : TypedText;
        Check($"typed text is \"{expected}\" (found \"{app.Input.Data}\")", app.Input.Data == expected);
        Check("Tab moved the focus to the check boxes", Focused(app.Boxes));
        Key(Keys.kbSpace, ' ');
        Key(Keys.kbTab, '\t');
        Key(Keys.kbDown, '\0');
        Key(Keys.kbDown, '\0');
        foreach (bool _ in Settle()) yield return true;
        Check($"Space checked the first box (value {app.Boxes.value})", app.Boxes.value == 1);
        Check($"Down moved the list to row 2 (found {app.List.focused})", Focused(app.List) && app.List.focused == 2);
        Check($"the scroll bar follows the list (found {app.Bar.value})", app.Bar.value == 2);
        Key(Keys.kbTab, '\t');
        Key(Keys.kbSpace, ' ');
        foreach (bool _ in Settle()) yield return true;
        Check($"the keyboard pressed Apply once (found {app.ApplyCount})", Focused(app.Apply) && app.ApplyCount == 1);

        // Mouse: Apply again, the disabled button, then Open, whose dialog runs in ExecView while this script goes on.
        Click(app.Apply, 5, 0);
        foreach (bool _ in Settle()) yield return true;
        Check($"the mouse pressed Apply (found {app.ApplyCount})", app.ApplyCount == 2);
        Click(app.Locked, 5, 0);
        foreach (bool _ in Settle()) yield return true;
        Check("the disabled button did nothing", app.LockedCount == 0 && !app.Locked.GetState(Views.sfFocused));
        Click(app.Open, 5, 0);
        foreach (bool _ in Settle()) yield return true;
        Check("the mouse opened the modal dialog", app.ModalCount == 1 && app.Modal != null && ReferenceEquals(app.TopView(), app.Modal));

        foreach (bool _ in Capture()) yield return true;
        Save("modern-light-modal", _captured!);
        SemanticSnapshot modalScene = Renderer.PinnedSceneForTesting!;
        Check("the frame describes the dialog as modal", modalScene != null
            && modalScene.Nodes.ToArray().Any(n => n.Role == SemanticRole.Dialog && (n.State & SemanticState.Modal) != 0));
        Key(Keys.kbEnter, '\r');
        foreach (bool _ in Settle()) yield return true;
        Check($"Enter closed it with cmOK (found {app.ModalResult})", app.Modal == null && app.ModalResult == Views.cmOK);

        Click(app.Input, 3, 0);
        foreach (bool _ in Settle()) yield return true;
        Check("a click moved the focus to the input line", Focused(app.Input) && !app.Bar.GetState(Views.sfVisible));
        Click(app.List, 4, 2);
        foreach (bool _ in Settle()) yield return true;
        Check("a click moved it to the list, which shows its scroll bar", Focused(app.List) && app.List.focused == 2 && app.Bar.GetState(Views.sfVisible));

        // The same user interface in the classic presentation and three themes.
        foreach (string id in new[] { "classic", "modern-light", "modern-dark", OwnFontId })
        {
            Apply(id);
            foreach (bool _ in Settle()) yield return true;
            long presented = Renderer.FramesPresented;
            foreach (bool _ in Capture()) yield return true;
            GpuFrameCapture first = _captured!;
            foreach (bool _ in Capture()) yield return true;
            GpuFrameCapture frame = _captured!;
            Console.WriteLine($"-- {id}: {frame.Width}x{frame.Height} cell {Renderer.CellWidth}x{Renderer.CellHeight} {frame.NativeFormat} {frame.Mode}");
            Check($"{id}: drawn twice, the picture is the same", first.Rgba.AsSpan().SequenceEqual(frame.Rgba));
            Check($"{id}: the window presented its frames ({Renderer.FramesPresented - presented} for 2 captures)", Renderer.FramesPresented - presented >= 2);
            Check($"{id}: drawn by the shaders on {backend}", frame.Mode == "shader" && frame.Backend == backend);
            Save(id, frame);
            if (id == "classic")
            {
                Check("classic: the frame is not styled", !frame.Styled && Renderer.LastPinResult == StyledPinResult.Classic);
                _classic = frame;
            }
            else CheckTheme(id, frame);
        }
        Check("no styled frame was drawn with an outdated scene", Renderer.StyledGenerationMismatches == 0 && Renderer.StyledSizeMismatches == 0);
    }

    private void Apply(string id)
    {
        IPresentationThemeService service = driver!;
        PresentationThemeResult result = service.Apply(id);
        Check($"theme {id} applied ({result.Message})", result.Success && service.ActiveThemeId == id);
    }

    // Enough passes for the queue to be empty, the scene to be published and the frame to be presented.
    private static IEnumerable<bool> Settle()
    {
        for (int i = 0; i < 6; i++) yield return true;
    }

    private GpuFrameCapture? _captured;

    private IEnumerable<bool> Capture()
    {
        _captured = null;
        Task<GpuFrameCapture> pending = Renderer.RequestCaptureForTesting((uint)(Renderer.CellWidth * TScreen.ScreenWidth),
            (uint)(Renderer.CellHeight * TScreen.ScreenHeight), TimeSpan.FromSeconds(10));
        app.Redraw();
        while (!pending.IsCompleted) yield return true;
        _captured = pending.GetAwaiter().GetResult();
    }

    // ── one styled frame ─────────────────────────────────────────────────────

    private void CheckTheme(string id, GpuFrameCapture frame)
    {
        SDLGpuRenderer r = Renderer;
        StyledTheme theme = r.PinnedThemeForTesting;
        SemanticSnapshot? pinned = r.PinnedSceneForTesting;
        Check($"{id}: the frame is styled with this theme ({r.StyledUnavailableReason ?? "available"})",
            frame.Styled && theme.Id == id && pinned != null);
        if (!frame.Styled || pinned == null) return;
        SemanticSnapshot scene = pinned;

        // Meaning: the scene the frame was drawn from, and the treatment of its cells.
        var roles = new HashSet<SemanticRole>();
        foreach (SemanticNode n in scene.Nodes)
        {
            roles.Add(n.Role);
            foreach (SemanticPart p in scene.PartsOf(n)) roles.Add(p.Role);
        }
        SemanticRole[] wanted =
        [
            SemanticRole.Background, SemanticRole.Dialog, SemanticRole.Window, SemanticRole.TitleBar, SemanticRole.Button, SemanticRole.ButtonFace,
            SemanticRole.InputLine, SemanticRole.InputField, SemanticRole.CheckBox, SemanticRole.ListBox, SemanticRole.ListRow,
            SemanticRole.ScrollBar, SemanticRole.ScrollThumb, SemanticRole.MenuBar, SemanticRole.MenuItem, SemanticRole.StatusLine,
            SemanticRole.StatusItem, SemanticRole.Label,
        ];
        SemanticRole[] missing = [.. wanted.Where(w => !roles.Contains(w))];
        Check($"{id}: all {wanted.Length} expected roles are in the scene{(missing.Length == 0 ? "" : " (missing " + string.Join(", ", missing) + ")")}", missing.Length == 0);
        ReadOnlySpan<byte> mask = r.PipelineForTesting!.LastStyledMaskForTesting;
        int replaced = mask.Count(CellTreatmentMask.Replace), recoloured = mask.Count(CellTreatmentMask.GlyphOnly);
        Check($"{id}: the cell mask replaces {replaced} and recolours {recoloured} of {mask.Length} cells",
            mask.Length == scene.Columns * scene.Rows && replaced > 500 && recoloured > 20);
        Check($"{id}: shapes and text runs were drawn ({r.PipelineForTesting.LastStyledUnderlayCount} shapes, {r.PipelineForTesting.LastStyledTextQuads} text quads)",
            r.PipelineForTesting.LastStyledUnderlayCount > 20 && r.PipelineForTesting.LastStyledTextQuads > 10);

        // The parts of the interface, found by meaning.
        (SemanticNode mainFrame, SemanticPart title) = Find(scene, SemanticRole.TitleBar, (n, _) => n.Content?.Text == ProbeApp.DialogTitle);
        (_, SemanticPart apply) = Find(scene, SemanticRole.ButtonFace, (_, p) => p.Text == ProbeApp.ApplyCaption);
        (SemanticNode lockedNode, SemanticPart locked) = Find(scene, SemanticRole.ButtonFace, (_, p) => p.Text == ProbeApp.LockedCaption);
        (SemanticNode inputNode, SemanticPart field) = Find(scene, SemanticRole.InputField, (n, _) => n.Role == SemanticRole.InputLine);
        (_, SemanticPart row) = Find(scene, SemanticRole.ListRow, (_, p) => (p.State & SemanticState.Current) != 0);
        // Not the first row: the list's frame is drawn over its top line.
        (_, SemanticPart plainRow) = Find(scene, SemanticRole.ListRow, (_, p) => p.Index == 1);
        (_, SemanticPart box) = Find(scene, SemanticRole.CheckBox, (_, p) => p.Index == 0);
        (_, SemanticPart secondBox) = Find(scene, SemanticRole.CheckBox, (_, p) => p.Index == 1);
        (_, SemanticPart thumb) = Find(scene, SemanticRole.ScrollThumb, (_, _) => true);
        Check($"{id}: states: input enabled, Locked disabled, first box checked, row 2 current and focused",
            (inputNode.State & SemanticState.Enabled) != 0 && (lockedNode.State & SemanticState.Enabled) == 0
            && (box.State & SemanticState.Checked) != 0 && row.Index == 2
            && (row.State & SemanticState.Focused) != 0);

        // Colours: exact token values at fixed points (cell coordinates), no tolerance.
        uint desktop = inject == "pixel" ? theme.Desktop ^ 0x01000000 : theme.Desktop;
        Point(id, frame, "desktop", 0.5, 12.5, desktop);
        Point(id, frame, "desktop, lower right", 78.5, 22.5, theme.Desktop);
        Point(id, frame, "active title", title.Bounds.X + title.Bounds.Width * 0.22, mainFrame.Bounds.Y + 0.5, theme.TitleActive);
        Point(id, frame, "dialog panel", mainFrame.Bounds.X + 45.5, mainFrame.Bounds.Y + 9.5, theme.Panel);
        Point(id, frame, "button face", apply.Bounds.X + 1.5, apply.Bounds.Y + 0.5, theme.Button);
        Point(id, frame, "disabled button face", locked.Bounds.X + 1.5, locked.Bounds.Y + 0.5, theme.Button);
        Point(id, frame, "input field", field.Bounds.Right - 2.5, field.Bounds.Y + 0.5, theme.Field);
        Point(id, frame, "selected list row", row.Bounds.Right - 3.5, row.Bounds.Y + 0.5, theme.Accent);
        Point(id, frame, "list", plainRow.Bounds.Right - 3.5, plainRow.Bounds.Y + 0.5, theme.List);
        Point(id, frame, "scroll thumb", thumb.Bounds.X + 0.5, thumb.Bounds.Y + 0.5, theme.Thumb);
        Point(id, frame, "menu bar", 40.5, 0.5, theme.MenuBar);
        Point(id, frame, "status line", 60.5, 24.5, theme.StatusBar);
        // A plain check box draws its mark in the text colour, any other is filled with the accent. Only the box's columns count.
        bool plain = theme.Decoration.CheckBoxes == StyledCheckBoxStyle.Plain;
        int marked = CountColour(frame, box.Bounds with { Width = 4 }, plain ? theme.Text : theme.Accent);
        int unmarked = CountColour(frame, secondBox.Bounds with { Width = 4 }, plain ? theme.Text : theme.Accent);
        Check($"{id}: the checked box shows its mark, the next one none ({marked} and {unmarked} pixels)", marked > 10 && unmarked == 0);

        int different = 0;
        if (_classic is { } classic && classic.Rgba.Length == frame.Rgba.Length)
            for (int i = 0; i < frame.Rgba.Length; i += 4)
                if (!frame.Rgba.AsSpan(i, 4).SequenceEqual(classic.Rgba.AsSpan(i, 4))) different++;
        int percent = different * 100 / (frame.Width * frame.Height);
        Check($"{id}: {percent}% of the pixels differ from the classic picture", percent >= 50);

        CheckFonts(id, theme, frame, title, apply, locked, plainRow);
    }

    private static (SemanticNode Node, SemanticPart Part) Find(SemanticSnapshot scene, SemanticRole role, Func<SemanticNode, SemanticPart, bool> match)
    {
        foreach (SemanticNode n in scene.Nodes)
            foreach (SemanticPart p in scene.PartsOf(n))
                if (p.Role == role && match(n, p)) return (n, p);
        throw new InvalidOperationException($"The scene has no matching {role}.");
    }

    private void Point(string id, GpuFrameCapture frame, string what, double cellX, double cellY, uint token)
    {
        int x = (int)(cellX * Renderer.CellWidth), y = (int)(cellY * Renderer.CellHeight);
        uint found = Pixel(frame, x, y);
        Check($"{id}: {what} at {x},{y} is #{token >> 8:X6} (found #{found >> 8:X6})", found == token);
    }

    private static uint Pixel(GpuFrameCapture f, int x, int y)
    {
        int o = (y * f.Width + x) * 4;
        return (uint)(f.Rgba[o] << 24 | f.Rgba[o + 1] << 16 | f.Rgba[o + 2] << 8 | f.Rgba[o + 3]);
    }

    private int CountColour(GpuFrameCapture f, CellRect cells, uint colour)
    {
        int count = 0;
        for (int y = cells.Y * Renderer.CellHeight; y < cells.Bottom * Renderer.CellHeight; y++)
            for (int x = cells.X * Renderer.CellWidth; x < cells.Right * Renderer.CellWidth; x++)
                if (Pixel(f, x, y) == colour) count++;
        return count;
    }

    // ── fonts ────────────────────────────────────────────────────────────────

    private void CheckFonts(string id, StyledTheme theme, GpuFrameCapture frame, SemanticPart title, SemanticPart apply, SemanticPart locked, SemanticPart plainRow)
    {
        SdlUiTextRasterizer? text = Renderer.UiTextForTesting;
        Check($"{id}: UI text is available", text != null);
        if (text == null) return;
        Console.WriteLine($"   {text.Describe()}");
        bool own = id == OwnFontId;
        string? expected = own ? Path.Combine(AppContext.BaseDirectory, "themes", OwnFontId, OwnFontFile) : SdlUiFontLocator.Probe().Regular;
        if (inject == "font" && own) expected = SdlUiFontLocator.Probe().Regular;
        Check($"{id}: the UI face in use is {expected} (found {text.RegularPath}, fallback: {Renderer.UiFontFallbackReason ?? "none"})",
            expected != null && Renderer.UiFontFallbackReason == null
            && string.Equals(Path.GetFullPath(text.RegularPath), Path.GetFullPath(expected), StringComparison.OrdinalIgnoreCase));

        // The ink in the frame is that face's: its own raster of a caption lies in the picture pixel for pixel.
        StyledTextRaster? caption = text.RasterizeText(ProbeApp.ApplyCaption, StyledFontWeight.Regular, 0, 0, 1);
        Check($"{id}: button text is in the frame", Shows(frame, apply.Bounds, caption, theme.ButtonText, theme.Button));
        Check($"{id}: disabled button text is in the frame", Shows(frame, locked.Bounds,
            text.RasterizeText(ProbeApp.LockedCaption, StyledFontWeight.Regular, 0, -1, 0), theme.TextDisabled, theme.Button));
        Check($"{id}: title text is in the frame", Shows(frame, title.Bounds,
            text.RasterizeText(ProbeApp.DialogTitle, theme.Typography.HasTitleFace ? StyledFontWeight.Title : StyledFontWeight.Semibold, 0, -1, 0),
            theme.TitleText, theme.TitleActive, theme.TitleSeparator));
        if (caption != null) _captions[id] = caption;

        if (!own)
        {
            Check($"{id}: no theme cell font", theme.CellFace == null && Renderer.CellSourceForTesting == null);
            return;
        }
        // The system face's raster of the same caption must not be found: the search above can tell the faces apart.
        Check($"{id}: the system font's button text is not in the frame",
            _captions.TryGetValue("modern-light", out StyledTextRaster? system) && !Shows(frame, apply.Bounds, system, theme.ButtonText, theme.Button));

        // The cell font: the first letter of the second list row is a cell glyph.
        SdlThemeCellGlyphs? cells = Renderer.CellFaceForTesting;
        Check($"{id}: the cell font in use is the theme's (fallback: {Renderer.CellFontFallbackReason ?? "none"})",
            cells != null && Renderer.CellFontFallbackReason == null
            && string.Equals(Path.GetFullPath(theme.CellFace!.Path), Path.GetFullPath(expected!), StringComparison.OrdinalIgnoreCase) && cells.Supplies('b'));
        if (cells == null) return;
        int column = -1, y = plainRow.Bounds.Y;
        for (int x = plainRow.Bounds.X; x < plainRow.Bounds.Right && column < 0; x++)
            if (TScreen.ScreenBuffer!.GetChar((uint)x, (uint)y).GetText() == "b") column = x;
        Check($"{id}: the list row starts with 'b' at column {column}", column >= 0);
        if (column < 0) return;
        var phase = cells.PhaseForCell(column, y, Renderer.CellWidth, Renderer.CellHeight);
        byte[]? themed = cells.GetAlpha(cells.CreateKey('b', phase)), builtIn = Renderer.GetAlpha(Renderer.CreateKey('b', phase));
        Check($"{id}: the list letter is the theme font's glyph", CellShows(frame, column, y, themed, theme.ListText, theme.List));
        Check($"{id}: it is not the built-in font's glyph", builtIn != null && !CellShows(frame, column, y, builtIn, theme.ListText, theme.List));
    }

    // Is the raster somewhere in the cells: full coverage in the text colour, no coverage in the surface colour, exactly.
    // Partly covered pixels are not judged; the hotkey letter has a colour of its own and is left out.
    // A title's descenders may stand on the separator line, whose colour then also counts as no ink.
    private bool Shows(GpuFrameCapture f, CellRect cells, StyledTextRaster? raster, uint ink, uint surface, uint? line = null)
    {
        if (raster == null) return false;
        int x0 = cells.X * Renderer.CellWidth, y0 = (cells.Y - 1) * Renderer.CellHeight;
        int x1 = cells.Right * Renderer.CellWidth - raster.Width, y1 = (cells.Bottom + 1) * Renderer.CellHeight - raster.Height;
        for (int y = Math.Max(0, y0); y <= y1; y++)
            for (int x = x0; x <= x1; x++)
                if (Matches(x, y)) return true;
        return false;

        bool Matches(int atX, int atY)
        {
            int full = 0;
            for (int ry = 0; ry < raster.Height; ry++)
                for (int rx = 0; rx < raster.Width; rx++)
                {
                    if (rx >= raster.HotkeyX0 && rx < raster.HotkeyX1) continue;
                    byte a = raster.Rgba[(ry * raster.Width + rx) * 4 + 3];
                    if (a == 255) { full++; if (Pixel(f, atX + rx, atY + ry) != ink) return false; }
                    // The empty rows of the line may reach over the edge of the face: only rows with ink are judged.
                    else if (a == 0 && RowHasInk(ry) && Pixel(f, atX + rx, atY + ry) is var p && p != surface && p != line) return false;
                }
            return full >= 20;
        }

        bool RowHasInk(int ry)
        {
            for (int rx = 0; rx < raster.Width; rx++) if (raster.Rgba[(ry * raster.Width + rx) * 4 + 3] == 255) return true;
            return false;
        }
    }

    private bool CellShows(GpuFrameCapture f, int column, int row, byte[]? alpha, uint ink, uint surface)
    {
        int w = Renderer.CellWidth, h = Renderer.CellHeight, full = 0;
        if (alpha == null || alpha.Length < w * h) return false;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                byte a = alpha[y * w + x];
                if (a is not (0 or 255)) continue;
                if (a == 255) full++;
                if (Pixel(f, column * w + x, row * h + y) != (a == 255 ? ink : surface)) return false;
            }
        return full >= 5;
    }

    // ── output ───────────────────────────────────────────────────────────────

    private void Save(string name, GpuFrameCapture frame)
    {
        string file = Path.Combine(outDir, name);
        File.WriteAllBytes(file + ".rgba", frame.Rgba);
        Png.Save(file + ".png", frame.Width, frame.Height, frame.Rgba);
        Console.WriteLine($"FRAME {name} {frame.Width}x{frame.Height} sha256={Convert.ToHexStringLower(SHA256.HashData(frame.Rgba))}");
    }

    // ── input ────────────────────────────────────────────────────────────────

    private static bool Focused(TView view) => view.GetState(Views.sfFocused);

    private static void Command(ushort command)
    {
        var ev = new TEvent { What = Events.evCommand };
        ev.message.command = command;
        TEventQueue.Enqueue(ev);
    }

    private static void Key(ushort keyCode, char c)
    {
        var ev = new TEvent { What = Events.evKeyDown };
        ev.keyDown.keyCode = keyCode;
        ev.keyDown.charScan.charCode = (byte)c;
        if (c >= ' ') ev.keyDown.text = c.ToString();
        TEventQueue.Enqueue(ev);
    }

    private static void Type(char c) => Key(c, c);

    private static void Click(TView view, int x, int y)
    {
        var ev = new TEvent { What = Events.evMouseDown };
        ev.mouse.where = view.MakeGlobal(new TPoint(x, y));
        ev.mouse.buttons = (byte)Events.mbLeftButton;
        TEventQueue.Enqueue(ev);
        ev.What = Events.evMouseUp;
        ev.mouse.buttons = 0;
        TEventQueue.Enqueue(ev);
    }
}
