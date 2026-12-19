using TSharpVision.Drivers.SDL.Gpu.Styled;

namespace TSharpVision.Drivers.SDL.Gpu;

// Experimental styled rendering (internal, opt-in: TSHARPVISION_SDLGPU_STYLE or [sdl] style; classic by default).
// While on, one StyledSceneSession links the presenting program's semantic publisher to this driver's renderer. Classic
// mode creates nothing: no session, no publisher, no scene observer, no scene work; the renderer pins no scene.
public partial class SDLGpuDriver
{
    private StyledSceneSession? _styledSession;
    private StyledTheme? _styledTheme;

    /// <summary>The live styled session (null in classic mode). Tests.</summary>
    internal StyledSceneSession? StyledSessionForTesting => _styledSession;

    /// <summary>The active experimental theme, or null in classic mode.</summary>
    internal StyledTheme? StyledTheme => _styledTheme;

    // Initialize, after the renderer is up: the configured style (null = classic).
    private void ApplyConfiguredStyle(StyledTheme? style)
    {
        if (style == null || _gpuRenderer == null) return;
        EnableStyled(style);
        _themeManager?.SyncActive(style);   // A configured external theme is the manager's active theme
        if (!_gpuRenderer.ShaderPipelineActive)
            Console.Error.WriteLine(
                "[SDLGpu] Styled rendering needs the shader pipeline; the CPU-compositing fallback renders classic cells.");
        else if (_diagnosticsEnabled)
            Console.Error.WriteLine($"[SDLGpu] Experimental styled rendering on (theme {style.Id}).");
    }

    /// <summary>
    /// Switches the experimental styled mode on with <paramref name="theme"/>, changes its theme (a scene-only change:
    /// the publisher recaptures and the driver presents), or switches it off (null): the session is disposed, the
    /// renderer's scene is cleared and the next frame is classic. UI thread.
    /// </summary>
    internal void SetStyledTheme(StyledTheme? theme)
    {
        if (theme == null) { DisableStyled(); return; }
        if (_styledSession == null) { EnableStyled(theme); return; }
        if (ReferenceEquals(theme, _styledTheme)) return;
        _styledTheme = theme;
        if (_gpuRenderer != null) _gpuRenderer.StyledTheme = theme;
        _styledSession.Invalidate();
    }

    private void EnableStyled(StyledTheme theme)
    {
        if (_gpuRenderer == null) return;
        _styledTheme = theme;
        _gpuRenderer.StyledTheme = theme;
        _gpuRenderer.StyledEnabled = true;
        SDLGpuRenderer renderer = _gpuRenderer;
        _styledSession = new StyledSceneSession(this,
            available: () => renderer.StyledAvailable,
            publish: s => { renderer.SceneFrame = s; OnStyledScenePublished(); },
            requestPresent: RequestFullRepaint);
        RequestFullRepaint();
    }

    private void DisableStyled()
    {
        _styledSession?.Dispose();
        _styledSession = null;
        _styledTheme = null;
        _styledHoverTarget = default;
        _hitMap?.Update(null, null, 0, 0, 0f);
        _cursors?.Apply(StyledPointerCursor.Default);
        if (_gpuRenderer != null)
        {
            _gpuRenderer.StyledEnabled = false;
            _gpuRenderer.SceneFrame = null;
            _gpuRenderer.SetStyledHover(-1, -1);
        }
        RequestFullRepaint();
    }

    // ── hover ───────────────────────────────────────────────────────────────

    private StyledHoverTarget _styledHoverTarget;

    /// <summary>Presents caused by a hover target change (tests: no idle redraw from hover).</summary>
    internal int StyledHoverPresents { get; private set; }

    /// <summary>
    /// UI thread, on pointer motion in styled mode: resolves the hovered styled target (a button face, window icon, check
    /// box or radio item, scroll arrow or thumb, menu or status item, list row, input field) from the latest published scene. Only when the
    /// target changes does it tell the renderer and present once; moving inside one target, or over nothing hoverable,
    /// costs one scene lookup and no frame. Never touches a view, the event queue or hit testing.
    /// </summary>
    internal void UpdateStyledHover(int x, int y)
    {
        if (_gpuRenderer == null) return;
        StyledHoverTarget target = x < 0 || y < 0 ? default : FindStyledHoverTarget(_gpuRenderer.SceneFrame, x, y);
        if (target == _styledHoverTarget) return;
        _styledHoverTarget = target;
        _gpuRenderer.SetStyledHover(target.IsNone ? -1 : x, target.IsNone ? -1 : y);
        StyledHoverPresents++;
        RequestFullRepaint();
    }

    /// <summary>A hovered styled part: node id and part index (default: none).</summary>
    internal readonly record struct StyledHoverTarget(Semantics.SemanticId Node, int Part)
    {
        public bool IsNone => Node.IsNone;
    }

    /// <summary>The hoverable part of <paramref name="scene"/> under cell (<paramref name="x"/>, <paramref name="y"/>), or none.</summary>
    internal static StyledHoverTarget FindStyledHoverTarget(Semantics.SemanticSnapshot? scene, int x, int y)
    {
        if (scene == null) return default;
        ReadOnlySpan<Semantics.SemanticNode> nodes = scene.Nodes;
        // The node that owns the cell: visible regions are disjoint, the topmost painter wins.
        for (int n = nodes.Length - 1; n >= 0; n--)
        {
            ref readonly Semantics.SemanticNode node = ref nodes[n];
            ReadOnlySpan<Semantics.SemanticPart> parts = scene.PartsOf(node);
            bool owns = false;
            foreach (Semantics.CellRect r in scene.VisibleOf(node)) if (r.Contains(x, y)) { owns = true; break; }
            if (!owns) continue;
            for (int p = 0; p < parts.Length; p++)
            {
                if (!IsHoverable(parts[p].Role)) continue;
                foreach (Semantics.CellRect r in scene.VisibleOf(parts[p]))
                    if (r.Contains(x, y)) return new StyledHoverTarget(node.Id, p);
            }
            return default;
        }
        return default;
    }

    private static bool IsHoverable(Semantics.SemanticRole role) => role is Semantics.SemanticRole.ButtonFace
        or Semantics.SemanticRole.CloseButton or Semantics.SemanticRole.ZoomButton
        // The minimize gadget shares the window-button hover.
        or Semantics.SemanticRole.MinimizeButton
        or Semantics.SemanticRole.CheckBox or Semantics.SemanticRole.RadioButton or Semantics.SemanticRole.MultiCheckBox
        or Semantics.SemanticRole.ScrollThumb or Semantics.SemanticRole.ScrollArrowBack or Semantics.SemanticRole.ScrollArrowForward
        or Semantics.SemanticRole.MenuItem or Semantics.SemanticRole.StatusItem
        // List rows and input fields share the state vocabulary (hover border / hover row).
        or Semantics.SemanticRole.ListRow or Semantics.SemanticRole.InputField
        // The history drop-down shares the button hover.
        or Semantics.SemanticRole.DropDownButton;

    // ── pointer routing and native cursors ────────────────────────────────────

    private StyledChromeHitMap? _hitMap;
    private SdlSystemCursors? _cursors;
    private bool _pointerCaptured;
    private int _captureDx, _captureDy;
    private bool _pointerInside;
    private int _lastPointerX, _lastPointerY;
    private Semantics.SemanticSnapshot? _styledInputSceneForTesting;

    /// <summary>The presentation hit map (tests).</summary>
    internal StyledChromeHitMap StyledHitMapForTesting => StyledHitMap();

    /// <summary>The native cursor state (tests).</summary>
    internal SdlSystemCursors CursorsForTesting => Cursors();

    /// <summary>
    /// Device-free tests: styled pointer input (routing, hover target, cursor) over <paramref name="scene"/> with
    /// <paramref name="theme"/>, without a renderer or styled session. Null restores normal operation.
    /// </summary>
    internal void SetStyledInputForTesting(Semantics.SemanticSnapshot? scene, StyledTheme? theme)
    {
        _styledInputSceneForTesting = scene;
        _styledTheme = theme;
        if (scene != null) { OnStyledScenePublished(); return; }
        // As DisableStyled: no styled input, the default cursor.
        _hitMap?.Update(null, null, 0, 0, 0f);
        _cursors?.Apply(StyledPointerCursor.Default);
    }

    private bool StyledInputActive => _styledSession != null || _styledInputSceneForTesting != null;

    private StyledChromeHitMap StyledHitMap()
    {
        _hitMap ??= new StyledChromeHitMap();
        Semantics.SemanticSnapshot? scene = _styledInputSceneForTesting ?? _gpuRenderer?.SceneFrame;
        _hitMap.Update(StyledInputActive ? scene : null, _styledTheme, _metrics.PixelWidth, _metrics.PixelHeight, _metrics.Density);
        return _hitMap;
    }

    private SdlSystemCursors Cursors() => _cursors ??= new SdlSystemCursors(native: _window != IntPtr.Zero);

    /// <summary>
    /// The cell a button event at drawable pixel (<paramref name="px"/>, <paramref name="py"/>) is delivered to. Classic:
    /// the plain cell. Styled: the first press of a gesture asks the hit map (a drawn close / zoom box goes to its
    /// logical zone, a zone cell the box left goes to the title), and every later event of the gesture gets the same
    /// offset until all buttons are up (capture), so a drag never jumps.
    /// </summary>
    private TPoint RoutePointerButton(int px, int py, bool down)
    {
        int sx = px, sy = py;
        DrawablePixelToSource(ref sx, ref sy);
        TPoint natural = SdlMouseTranslator.PixelToCell(sx, sy, _metrics.PixelWidth, _metrics.PixelHeight);
        if (down && _heldButtons == 0)
        {
            _pointerCaptured = false;
            _captureDx = _captureDy = 0;
            if (StyledInputActive)
            {
                TPoint routed = StyledHitMap().Route(sx, sy, natural);
                _captureDx = routed.x - natural.x;
                _captureDy = routed.y - natural.y;
                _pointerCaptured = true;
            }
        }
        return ApplyPointerCapture(natural);
    }

    /// <summary>The captured gesture's offset applied to <paramref name="cell"/>, kept inside the grid.</summary>
    private TPoint ApplyPointerCapture(TPoint cell)
    {
        if (!_pointerCaptured || (_captureDx == 0 && _captureDy == 0)) return cell;
        int x = Math.Clamp(cell.x + _captureDx, 0, Math.Max(0, _cols - 1));
        int y = Math.Clamp(cell.y + _captureDy, 0, Math.Max(0, _rows - 1));
        return new TPoint(x, y);
    }

    /// <summary>All buttons released: the gesture ends; hover and cursor follow the pointer again.</summary>
    private void EndPointerCapture(int px, int py)
    {
        _pointerCaptured = false;
        _captureDx = _captureDy = 0;
        if (StyledInputActive) UpdateStyledPointer(px, py);
    }

    /// <summary>
    /// UI thread, styled pointer motion at drawable pixel (<paramref name="px"/>, <paramref name="py"/>): the hover target
    /// from the routed cell (so hover follows the drawn box) and, with no button held, the native cursor for the operation
    /// under the pointer. While a button is held the cursor stays what it was at the press.
    /// </summary>
    private void UpdateStyledPointer(int px, int py)
    {
        _pointerInside = true;
        _lastPointerX = px;
        _lastPointerY = py;
        int sx = px, sy = py;
        DrawablePixelToSource(ref sx, ref sy);
        TPoint natural = SdlMouseTranslator.PixelToCell(sx, sy, _metrics.PixelWidth, _metrics.PixelHeight);
        StyledChromeHitMap map = StyledHitMap();
        TPoint routed = _heldButtons != 0 ? ApplyPointerCapture(natural) : map.Route(sx, sy, natural);
        UpdateStyledHover(routed.x, routed.y);
        if (_heldButtons == 0) Cursors().Apply(map.CursorAt(sx, sy, natural));
    }

    private void PointerLeft()
    {
        _pointerInside = false;
        if (_heldButtons == 0) Cursors().Apply(StyledPointerCursor.Default);
    }

    /// <summary>A new scene reached the renderer: an idle pointer that did not move may now be over another operation.</summary>
    private void OnStyledScenePublished()
    {
        if (_pointerInside && _heldButtons == 0) UpdateStyledPointer(_lastPointerX, _lastPointerY);
    }

    /// <summary>Tests: a button event at window coordinates, through the same routing as SDL button events.</summary>
    internal TPoint RouteButtonForTesting(float x, float y, bool down, byte button = 1)
    {
        var (px, py) = _scale.WindowToPixel(x, y);
        TPoint cell = RoutePointerButton(px, py, down);
        if (down) _heldButtons |= button; else _heldButtons &= (byte)~button;
        if (_heldButtons == 0) EndPointerCapture(px, py);
        return cell;
    }

    /// <summary>Tests: pointer motion at window coordinates (hover and cursor, as SDL motion does).</summary>
    internal void PointerMotionForTesting(float x, float y)
    {
        var (px, py) = _scale.WindowToPixel(x, y);
        UpdateStyledPointer(px, py);
    }}
