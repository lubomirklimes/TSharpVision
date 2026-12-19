using System.Globalization;
using TSharpVision.FontDesigner.HelpSystem;
using TSharpVision.FontDesigner.Import;
using TSharpVision.FontDesigner.Views;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Wizard;

/// <summary>Step 3: the candidate's options and the result as it would be imported. Every change previews again.</summary>
internal sealed class ConfigureStep : WizardStep
{
    private const string Sample = "AaGg 0123 @ Příliš žluťoučký kůň";
    private const int FieldLeft = 17, FieldRight = 31, PreviewLeft = 33;

    private readonly ImportDraft _draft;
    private readonly ImportCandidate _candidate;
    private readonly PreviewJobs _jobs;
    private readonly WatchedInput? _width, _height, _baseline, _count, _offset, _size, _ranges;
    private readonly ChoiceGroup? _layout, _order, _rendering;
    private readonly GlyphPane _pane;
    private readonly PreviewStrip _sample;
    private readonly TParamText _about, _result;
    private readonly bool _built;
    private ImportSettings _settings;
    private string? _invalid;

    public ConfigureStep(TPoint room, ImportDraft draft) : base(room, 3, "Configure and preview", HelpTopics.ImportConfigure)
    {
        _draft = draft;
        _candidate = draft.Candidate!;
        _settings = draft.SettingsOf(_candidate);
        _jobs = new PreviewJobs(this);

        ImportShape shape = _settings.Shape;
        ImportOptionSet options = _candidate.Options;
        if (options == ImportOptionSet.None)
        {
            Text(3, 2, FieldRight, 9, "The format or profile sets every measure.\n\nCheck the preview, then Next.");
        }
        else
        {
            _width = Field(2, "~W~idth", Text(shape.Width));
            _height = Field(3, "~H~eight", Text(shape.Height));
            _baseline = Field(4, "~B~aseline", Text(shape.Baseline));
            if (options == ImportOptionSet.Outline)
            {
                _size = Field(5, "~S~ize, 0=auto", _settings.PointSize.ToString(CultureInfo.InvariantCulture));
                _ranges = new WatchedInput(new TRect(3, 8, FieldRight, 9), 1024, Changed);
                _ranges.SetData(_settings.Ranges);
                Insert(new TLabel(new TRect(2, 7, FieldRight, 8), "Unicode ran~g~es, hex", _ranges));
                Insert(_ranges);
                _rendering = new ChoiceGroup(new TRect(3, 11, FieldRight, 14), (int)_settings.Rendering, Changed,
                    "Crisp, hinted", "Threshold, 50%", "Keep thin strokes");
                Insert(new TLabel(new TRect(2, 10, FieldRight, 11), "~M~ode", _rendering));
                Insert(_rendering);
            }
            else
            {
                _count = Field(5, options == ImportOptionSet.Raw ? "~G~lyphs, 0=all" : "~G~lyphs", Text(shape.Count));
                if (options == ImportOptionSet.Raw)
                {
                    _offset = Field(6, "~O~ffset", Text(_settings.Offset));
                    _layout = new ChoiceGroup(new TRect(3, 8, FieldRight, 10), _settings.Layout == ImportLayout.GemForm ? 1 : 0,
                        Changed, "Glyph by glyph", "Row by row (scanline)");
                    Insert(new TLabel(new TRect(2, 7, FieldRight, 8), "~L~ayout", _layout));
                    Insert(_layout);
                    _order = new ChoiceGroup(new TRect(3, 11, FieldRight, 13), (int)_settings.BitOrder,
                        Changed, "Bit 7 is at the left", "Bit 0 is at the left");
                    Insert(new TLabel(new TRect(2, 10, FieldRight, 11), "Bit o~r~der", _order));
                    Insert(_order);
                }
            }
        }

        int atlasBottom = size.y - 10;
        var bar = new TScrollBar(new TRect(Right - 15, 2, Right - 14, atlasBottom));
        Atlas = new GlyphGrid(new TRect(PreviewLeft, 2, Right - 15, atlasBottom), bar, NoFont, ShowGlyph) { EnterMoves = false };
        Insert(new TLabel(new TRect(PreviewLeft - 1, 1, PreviewLeft + 7, 2), "~A~tlas", Atlas));
        Text(PreviewLeft + 8, 1, Right, 2, ". blank, amber = no Unicode");
        Insert(bar);
        Insert(Atlas);
        _pane = new GlyphPane(new TRect(Right - 13, 2, Right, atlasBottom));
        Insert(_pane);
        _about = Text(PreviewLeft, atlasBottom, Right, atlasBottom + 1);
        _sample = new PreviewStrip(new TRect(3, size.y - 9, Right, size.y - 7));
        Insert(_sample);
        _result = Text(3, size.y - 7, Right, size.y - 5);
        AddNavigation(back: true, "~N~ext >");

        _built = true;
        ((TView?)_width ?? Atlas).Select();
        Changed();
    }

    public GlyphGrid Atlas { get; }

    /// <summary>The preview of the settings as they are, or null.</summary>
    public ImportOutcome? Preview => _invalid == null ? _jobs[0] : null;

    public override string? Blocker => _invalid ?? Preview switch
    {
        null => "The preview is still being built. Wait a moment.",
        { Result: not null } => null,
        { Error: { } error } => error,
        _ => "The preview was canceled.",
    };

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);

    private WatchedInput Field(int row, string label, string value)
    {
        var input = new WatchedInput(new TRect(FieldLeft, row, FieldRight, row + 1), 16, Changed);
        input.SetData(value);
        Insert(new TLabel(new TRect(2, row, FieldLeft, row + 1), label, input));
        Insert(input);
        return input;
    }

    private void Changed()
    {
        if (!_built) return;
        _invalid = null;
        try
        {
            _settings = Entered();
            _jobs.Start(_draft.Registry, _draft.Source!, [new ImportRequest(_candidate, _settings)]);
        }
        catch (FontImportException ex)
        {
            _invalid = ex.Message;
            _jobs.Stop();
        }
        PreviewArrived();
    }

    private ImportSettings Entered()
    {
        if (_width == null) return _settings;
        var shape = new ImportShape(Number(_width, "Width"), Number(_height!, "Height"),
            _count != null ? Number(_count, "Glyphs") : 0, Number(_baseline!, "Baseline"));
        ImportSettings entered = _settings with { Shape = shape };
        if (_offset != null)
        {
            entered = entered with
            {
                Offset = Number(_offset, "Offset"),
                Layout = _layout!.Choice == 1 ? ImportLayout.GemForm : ImportLayout.Rows,
                BitOrder = (BitOrder)_order!.Choice,
            };
        }
        if (_size != null)
        {
            if (!float.TryParse(_size.Data, NumberStyles.Float, CultureInfo.InvariantCulture, out float points))
                throw new FontImportException("Size must be a number, or 0 for automatic.");
            OutlineImport.ParseRanges(_ranges!.Data);
            entered = entered with { PointSize = points, Ranges = _ranges.Data, Rendering = (OutlineRendering)_rendering!.Choice };
        }
        return entered;

        static int Number(TInputLine field, string name)
        {
            string text = field.Data.Trim();
            bool hex = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
            return int.TryParse(hex ? text.AsSpan(2) : text,
                    hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None, CultureInfo.InvariantCulture, out int value) && value >= 0
                ? value
                : throw new FontImportException($"{name} must be a whole number of 0 or more (decimal, or 0x and hexadecimal).");
        }
    }

    protected override void PreviewArrived()
    {
        if (_invalid == null && Preview == null)
        {
            // While it is built the last result stays, so the selection in the atlas survives each key.
            _result.SetText("Building the preview...");
            ShowState("");
            return;
        }
        TvfFont? font = Preview?.Result?.Font;
        Atlas.Show(font ?? NoFont, null);
        _sample.Show(font ?? NoFont, font == null ? [] : PreviewGlyph.OfText(font, Sample),
            font is { Unicode.IsEmpty: true } ? "Text preview: no Unicode yet. Map characters after import." : "");
        IReadOnlyList<string> notes = Preview?.Result is { Notes.Count: > 0 } made ? made.Notes : _candidate.Warnings;
        // One line each: what the result holds, and the first thing to check. Step 2 lists every warning.
        string first = notes.Count > 0 ? notes[0] : "";
        _result.SetText(font == null ? $"No result for these settings.\n{first}" : $"{Coverage(font)}\n{first}");
        ShowGlyph();
        ShowState("Next chooses the destination.");
    }

    private void ShowGlyph()
    {
        if (!_built) return;
        if (Preview?.Result?.Font is not { } font || Atlas.GlyphId is not { } id)
        {
            _pane.Show(null);
            _about.SetText("");
            return;
        }
        _pane.Show(font.Glyphs[id], font.Baseline);
        string from = "";
        if (_candidate.Options == ImportOptionSet.Raw)
        {
            long each = TvfGlyph.StrideOf(font.Width) * font.Height, first = _settings.Offset + id * each;
            from = _settings.Layout == ImportLayout.Rows
                ? $", source bytes {first}-{first + each - 1}"
                : $", interleaved from byte {_settings.Offset}";
        }
        _about.SetText($"ID {id} (0x{id:X2}){(font.Glyphs[id].IsBlank ? " blank" : "")}{from}");
    }

    protected override void Leave()
    {
        if (_invalid == null) _draft.Keep(_candidate, _settings);
        _draft.Accepted = Preview;
    }

    public override void ShutDown()
    {
        _jobs.Dispose();
        base.ShutDown();
    }
}
