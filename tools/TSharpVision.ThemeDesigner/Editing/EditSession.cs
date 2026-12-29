using System.Globalization;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.ThemeDesigner.Views;

namespace TSharpVision.ThemeDesigner.Editing;

/// <summary>A validation finding as the problems list shows it.</summary>
/// <param name="IsError">It blocks Save and Preview.</param>
/// <param name="Text">The row's text.</param>
/// <param name="Key">The property at fault.</param>
/// <param name="Keys">Every property involved, the one at fault first.</param>
/// <param name="IsNote">Below a warning: low by intent, or not text.</param>
internal sealed record Problem(bool IsError, string Text, string? Key = null, IReadOnlyList<string>? Keys = null,
    bool IsNote = false)
{
    public bool IsWarning => !IsError && !IsNote;
}

/// <summary>
/// The document plus what is typed but not yet a value, and where one undo step ends. The keystrokes of one field are
/// one step. An invalid entry is none: it stays visible as typed, the document holds the value from before the typing,
/// and Save and Preview are blocked until it is corrected, dropped or reset. It is never repaired or dropped by moving
/// away.
/// </summary>
internal sealed class EditSession(StyledThemeDocument document, bool overwriteConfirmed)
{
    private const string NoValue = "—";
    private const string LoadWarningPrefix = "low contrast: "; // the driver's load warnings, which the pairs cover
    private const string NotePrefix = "note: "; // the document's typography notes, below a warning

    // The last typed last: that is what Undo drops first. Why is the document's reason, for id, name and description.
    private readonly OrderedDictionary<string, (string Text, string? Why)> _invalid = new(StringComparer.Ordinal);
    private ThemeProperty? _typing;
    private IReadOnlyList<Problem>? _problems;
    private IReadOnlyList<StyledThemeContrast>? _contrast; // the last evaluation that resolved
    private IReadOnlyList<Problem> _preview = [];           // TV20-R2c: the live preview renderer's findings

    public StyledThemeDocument Document { get; } = document;

    /// <summary>True once the user agreed to overwrite the opened file, or when this session created it.</summary>
    public bool OverwriteConfirmed { get; set; } = overwriteConfirmed;

    /// <summary>
    /// A live preview's ear on <see cref="Try"/>: the candidate as an immutable theme, or why there is none. Null
    /// while nobody previews, and then no snapshot is made.
    /// </summary>
    public Action<StyledThemeSnapshot?, string?>? CandidateTried { get; set; }

    /// <summary>While set the typing in progress goes on: help has the focus only for as long as it is open.</summary>
    public bool HoldTyping { get; set; }

    public bool IsDirty => _invalid.Count > 0 || Document.IsDirty;

    public bool HasErrors => Problems.Any(p => p.IsError);

    public bool HasOwnLogo => Document.GetProperty(ThemeProperties.LogoPathKey).IsOverridden;

    public bool CanUndo => _invalid.Count > 0 || Document.CanUndo;

    // With text that is not a value yet there is an edit in progress, and nothing to redo onto.
    public bool CanRedo => _invalid.Count == 0 && Document.CanRedo;

    public IReadOnlyList<Problem> Problems => _problems ??= FindProblems();

    public bool IsInvalid(string key) => _invalid.ContainsKey(key);

    /// <summary>The prefix of a finding of the live preview's renderer in the problems list.</summary>
    public const string PreviewPrefix = "preview: ";

    /// <summary>
    /// TV20-R2c: the findings only the live preview's renderer knows (RW01-RW05), shown in the problems list after the
    /// document's own and linked to their property. They are no edit: nothing becomes dirty, no undo step is made, and
    /// nothing of them is saved. A warning of the renderer never blocks Save or Preview. True when the list changed.
    /// </summary>
    public bool SetPreviewFindings(IReadOnlyList<StyledThemePreviewFinding> findings)
    {
        Problem[] next = [.. findings.Select(f => new Problem(false, PreviewPrefix + f.Text,
            ThemeProperties.Rows.Any(r => r.Key == f.Property) ? f.Property : null, IsNote: f.IsNote))];
        if (next.SequenceEqual(_preview)) return false;
        _preview = next;
        _problems = null;
        return true;
    }

    /// <summary>True for an invalid entry and for a value the document reports an error on.</summary>
    public bool HasError(ThemeProperty property) =>
        _invalid.ContainsKey(property.Key) || (property.IsTyped && Document.GetProperty(property.Key).Error != null);

    public bool IsOwn(ThemeProperty property) => property.Kind switch
    {
        PropertyKind.Colour => Document.IsOverridden(property.Key),
        PropertyKind.Typed => Document.GetProperty(property.Key).IsOverridden,
        _ => false,
    };

    public bool IsEdited(ThemeProperty property) => property.Kind switch
    {
        PropertyKind.Colour => _invalid.ContainsKey(property.Key) || Document.IsEdited(property.Key),
        PropertyKind.Typed => _invalid.ContainsKey(property.Key) || Document.GetProperty(property.Key).IsEdited,
        _ => false,
    };

    /// <summary>True for a value that is picked in a dialog (a choice, fonts, the logo) and never typed into the value field.</summary>
    public bool IsPicked(ThemeProperty property) =>
        property.IsTyped && Document.GetProperty(property.Key).Kind != StyledThemePropertyKind.Number;

    /// <summary>What a list or a detail line shows: never empty for a typed value (null has a name).</summary>
    public string Shown(ThemeProperty property) =>
        property.IsTyped && !_invalid.ContainsKey(property.Key)
            ? Show(property, Document.GetProperty(property.Key).Value)
            : Text(property);

    /// <summary>A typed value for display. A list shows its first entry and how many follow.</summary>
    public static string Show(ThemeProperty property, StyledThemeValue? value) => value switch
    {
        null => property.Help?.WhenUnset ?? "-",
        { Kind: StyledThemePropertyKind.Font, Fonts.Count: > 1 } => $"{value.Fonts[0]} +{value.Fonts.Count - 1}",
        _ => value.ToString(),
    };

    /// <summary>What the value field shows: the entry as typed while it is invalid, else the effective value.</summary>
    public string Text(ThemeProperty property)
    {
        if (_invalid.TryGetValue(property.Key, out (string Text, string? Why) typed)) return typed.Text;
        return property.Kind switch
        {
            PropertyKind.Id => Document.Id,
            PropertyKind.Name => Document.Name,
            PropertyKind.Description => Document.Description,
            PropertyKind.Parent => Document.BaseThemeId,
            PropertyKind.Typed => TypedText(property),
            _ => Document.GetColor(property.Key) ?? "",
        };
    }

    public bool CanEdit(ThemeProperty property) => property.Kind switch
    {
        PropertyKind.Parent => false,
        PropertyKind.Id => Document.FilePath == null,
        PropertyKind.Typed => !IsPicked(property) && (!property.IsLogoOption || HasOwnLogo),
        _ => true,
    };

    /// <summary>One keystroke's result. The keystrokes until <see cref="EndEdit"/> are one step.</summary>
    public void Edit(ThemeProperty property, string text)
    {
        if (!CanEdit(property)) return;
        if (!Equals(_typing, property)) EndEdit();
        Document.BeginEdit();
        _typing = property;

        bool accepted;
        string? why = null;
        switch (property.Kind)
        {
            case PropertyKind.Colour:
                accepted = Document.SetColor(property.Key, text);
                break;
            case PropertyKind.Typed:
                // Invariant: a decimal comma, spaces or units are not a number. The document checks the range.
                const NumberStyles style =
                    NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent;
                accepted = double.TryParse(text, style, CultureInfo.InvariantCulture, out double number)
                    && Document.SetProperty(property.Key, StyledThemeValue.FromNumber(number), out _);
                break;
            default:
                why = SetIdentity(property.Kind, text);
                accepted = why == null;
                break;
        }

        _invalid.Remove(property.Key); // and back at the end, when it still is one
        if (!accepted)
        {
            _invalid.Add(property.Key, (text, why));
            // The value from before the typing, never the last valid prefix ("9" of "99"): an invalid edit is no step.
            Document.CancelEdit();
            _typing = null;
        }
        Changed();
    }

    /// <summary>The typing is finished (Enter, another row or control, a command): its step ends.</summary>
    public void EndEdit()
    {
        if (HoldTyping) return;
        _typing = null;
        Document.EndEdit();
    }

    /// <summary>Takes back one step; first an entry that is not a value yet. Returns the keys that changed.</summary>
    public IReadOnlyList<string> Undo()
    {
        EndEdit();
        IReadOnlyList<string> keys;
        if (_invalid.Count > 0)
        {
            keys = [_invalid.GetAt(_invalid.Count - 1).Key];
            _invalid.RemoveAt(_invalid.Count - 1);
        }
        else keys = Document.Undo();
        Changed();
        return keys;
    }

    /// <summary>Applies again what <see cref="Undo"/> took back. Returns the keys that changed.</summary>
    public IReadOnlyList<string> Redo()
    {
        EndEdit();
        if (!CanRedo) return [];
        IReadOnlyList<string> keys = Document.Redo();
        Changed();
        return keys;
    }

    /// <summary>Drops an invalid entry: the value from before the typing is shown again.</summary>
    public bool CancelInvalid(ThemeProperty property)
    {
        if (!_invalid.Remove(property.Key)) return false;
        Changed();
        return true;
    }

    /// <summary>Sets a choice. Returns why not, or null.</summary>
    public string? Choose(ThemeProperty property, string value) => Set(property, StyledThemeValue.FromChoice(value));

    /// <summary>Sets font references. Returns why not, or null.</summary>
    public string? SetFonts(ThemeProperty property, IReadOnlyList<string> references) =>
        Set(property, StyledThemeValue.FromFonts(references));

    /// <summary>
    /// Sets this theme's logo file, as one step. Over an inherited logo the options in use become this theme's own
    /// (the format would reset them), so only the picture changes. Returns why not, or null.
    /// </summary>
    public string? SetLogo(string path)
    {
        EndEdit();
        var inUse = new List<(string Key, StyledThemeValue Value)>();
        if (!HasOwnLogo)
            foreach (ThemeProperty option in ThemeProperties.Rows.Where(r => r.IsLogoOption))
                if (Document.GetProperty(option.Key).Value is { } value) inUse.Add((option.Key, value));

        Document.BeginEdit();
        if (!Document.SetProperty(ThemeProperties.LogoPathKey, StyledThemeValue.FromAsset(path), out string? error))
        {
            Document.CancelEdit();
            return error;
        }
        // Each was read from a valid theme. One equal to the format's default leaves no key.
        foreach ((string key, StyledThemeValue value) in inUse) Document.SetProperty(key, value, out _);
        Document.EndEdit();
        Changed();
        return null;
    }

    /// <summary>Resets a colour or typed property to inherited.</summary>
    public bool Reset(ThemeProperty property)
    {
        if (!property.IsColour && !property.IsTyped) return false;
        EndEdit();
        bool had = _invalid.Remove(property.Key) | IsOwn(property);
        if (property.IsColour) Document.ResetColor(property.Key);
        else Document.ResetProperty(property.Key);
        if (property.Key == ThemeProperties.LogoPathKey) // its options went with it
            foreach (ThemeProperty option in ThemeProperties.Rows.Where(r => r.IsLogoOption)) _invalid.Remove(option.Key);
        Changed();
        return had;
    }

    /// <summary>Back to the saved theme, with a new history: what was discarded cannot come back.</summary>
    public void Revert()
    {
        _invalid.Clear();
        _typing = null;
        Document.Revert();
        Changed();
    }

    /// <summary>The document changed outside <see cref="Edit"/> (saved, parent changed): recompute.</summary>
    public void Changed() => _problems = null;

    /// <summary>
    /// What the document makes of a candidate. It is asked inside an edit that is cancelled before this returns, so the
    /// value, the history and the redo are as they were, and the rules and the ratios are the document's own.
    /// </summary>
    public ColourTrial Try(ThemeProperty row, ColourCandidate candidate)
    {
        EndEdit(); // or CancelEdit would take back what is being typed
        Document.BeginEdit();
        try
        {
            if (candidate.Inherit) Document.ResetColor(row.Key);
            else if (candidate.Text is not { } text || !Document.SetColor(row.Key, text))
            {
                CandidateTried?.Invoke(null, $"'{candidate.Text}' is not a color");
                return new ColourTrial(false, false, null);
            }
            if (CandidateTried is { } tried) OfferCandidate(tried, row.Key);
            return new ColourTrial(true, Document.IsOverridden(row.Key), Document.GetContrast());
        }
        finally { Document.CancelEdit(); }
    }

    // Inside the trial's BeginEdit, so it is the candidate. The snapshot outlives the CancelEdit that follows.
    private void OfferCandidate(Action<StyledThemeSnapshot?, string?> tried, string key)
    {
        try
        {
            StyledThemeSnapshot snapshot = Document.CreateSnapshot();
            // The entry this candidate replaces no longer counts; any other still blocks.
            string? blocked = _invalid.Keys.FirstOrDefault(invalid => invalid != key);
            tried(snapshot, blocked == null ? null : $"{blocked} has an invalid entry");
        }
        catch (StyledThemeDocumentException ex)
        {
            tried(null, ex.Errors.FirstOrDefault() ?? ex.Message);
        }
    }

    /// <summary>
    /// Sets what the picker returned, as one step. The colour it already has is left alone, spelling and override
    /// included. An entry that was not a colour is replaced.
    /// </summary>
    /// <returns>True when something changed.</returns>
    public bool Commit(ThemeProperty row, ColourCandidate candidate)
    {
        EndEdit();
        string key = row.Key;
        string? before = Document.GetColor(key);
        bool wasOwn = Document.IsOverridden(key);
        if (candidate.Inherit) Document.ResetColor(key);
        else if (candidate.Text is not { } text) return false;
        else if (!Colours.Same(text, before) && !Document.SetColor(key, text)) return false;
        bool hadEntry = _invalid.Remove(key);
        Changed();
        return hadEntry || wasOwn != Document.IsOverridden(key) || before != Document.GetColor(key);
    }

    /// <summary>The opaque surface to show a translucent colour on: the panel on the desktop, on black.</summary>
    public string? Backdrop(string key)
    {
        if (ThemeProperties.CellIndex(key) >= 0) return null;
        const string black = "#000000", desktopKey = "colors.desktop", panelKey = "colors.panel";
        if (key == desktopKey) return black;
        string desktop = Colours.Shown(Document.GetColor(desktopKey), black) is { } under ? Colours.Format(under, 255) : black;
        if (key == panelKey) return desktop;
        return Colours.Shown(Document.GetColor(panelKey), desktop) is { } panel ? Colours.Format(panel, 255) : desktop;
    }

    /// <summary>Where a value comes from, for the Source column.</summary>
    public string Source(ThemeProperty row)
    {
        if (row.IsColour)
        {
            if (!Document.IsOverridden(row.Key)) return "Inherited";
            return Document.GetColor(row.Key) == Document.GetInheritedColor(row.Key) ? "Own = parent" : "Own";
        }
        if (!row.IsTyped) return "This theme";
        StyledThemeProperty property = Document.GetProperty(row.Key);
        if (property.IsOverridden)
        {
            // The same font text can be another file in this theme's folder, so fonts are never "= parent".
            // An own logo's options never come from the parent's.
            bool comparable = property.Kind is StyledThemePropertyKind.Number or StyledThemePropertyKind.Choice && !row.IsLogoOption;
            return comparable && Equals(property.Value, property.InheritedValue) ? "Own = parent" : "Own";
        }
        if (row.IsLogoOption && HasOwnLogo) return "Logo default";
        return property.Value == null && property.InheritedValue != null ? "Reset by UI font" : "Inherited";
    }

    /// <summary>What the Parent column shows: a dash where there is no parent value.</summary>
    public string ShownParent(ThemeProperty row)
    {
        if (row.IsColour) return Document.GetInheritedColor(row.Key) ?? NoValue;
        if (!row.IsTyped) return NoValue;
        StyledThemeValue? parent = Document.GetProperty(row.Key).InheritedValue;
        // Without a value a parent leaves it to the renderer, which has a name ("Auto"). An absent logo has no value.
        if (parent == null && (row.Key.StartsWith(ThemeProperties.LogoPrefix, StringComparison.Ordinal) || row.Help?.WhenUnset is null or "-"))
            return NoValue;
        return Show(row, parent);
    }

    /// <summary>A value with nothing left out.</summary>
    public string WholeValue(ThemeProperty row) =>
        row.IsTyped && !_invalid.ContainsKey(row.Key) ? Whole(row, Document.GetProperty(row.Key).Value) : Text(row);

    /// <summary>The parent's value with nothing left out, or null where a parent has none to give.</summary>
    public string? WholeParent(ThemeProperty row)
    {
        if (!row.IsColour && !row.IsTyped) return null;
        string shown = ShownParent(row);
        return row.IsTyped && shown != NoValue ? Whole(row, Document.GetProperty(row.Key).InheritedValue) : shown;
    }

    private static string Whole(ThemeProperty row, StyledThemeValue? value) => value is { Kind: StyledThemePropertyKind.Font }
        ? string.Join(", ", value.Fonts)
        : Show(row, value);

    /// <summary>Sets a whole id, name or description as one step. Returns why not, or null; then nothing changed.</summary>
    public string? SetText(ThemeProperty row, string text)
    {
        EndEdit();
        if (!CanEdit(row) || row.IsColour || row.IsTyped) return $"{row.Label} is not edited as text.";
        if (!_invalid.ContainsKey(row.Key) && text == Text(row)) return null;
        Document.BeginEdit();
        if (SetIdentity(row.Kind, text) is { } why)
        {
            Document.CancelEdit();
            return why;
        }
        Document.EndEdit();
        _invalid.Remove(row.Key);
        Changed();
        return null;
    }

    /// <summary>A colour's state as a phrase.</summary>
    public string DescribeSource(ThemeProperty row)
    {
        string source = !Document.IsOverridden(row.Key) ? $"Inherited from {Document.BaseThemeId}"
            : Document.GetColor(row.Key) == Document.GetInheritedColor(row.Key) ? "Own value, equal to the parent"
            : "Own value";
        return Document.IsEdited(row.Key) ? source + ", not saved" : source;
    }

    /// <summary>Every contrast pair that uses a colour, one per line.</summary>
    public string DescribeContrast(string key) => Document.GetContrast() is { } pairs ? ContrastReport.Describe(pairs, key) : "";

    private string? Set(ThemeProperty property, StyledThemeValue value)
    {
        EndEdit();
        if (!Document.SetProperty(property.Key, value, out string? error)) return error;
        _invalid.Remove(property.Key);
        Changed();
        return null;
    }

    private string? SetIdentity(PropertyKind kind, string text)
    {
        IReadOnlyList<string> before = Document.Errors;
        if (kind == PropertyKind.Id) Document.SetId(text);
        else if (kind == PropertyKind.Name) Document.Name = text;
        else Document.Description = text;
        return Document.Errors.Except(before).FirstOrDefault();
    }

    private string TypedText(ThemeProperty property)
    {
        StyledThemeProperty now = Document.GetProperty(property.Key);
        if (now.Kind != StyledThemePropertyKind.Number) return Show(property, now.Value);
        return now.Value?.ToString() ?? "";
    }

    // Errors, the document's warnings, low contrast, then what is worth a note.
    private IReadOnlyList<Problem> FindProblems()
    {
        var found = new List<Problem>();
        foreach ((string key, (string text, string? why)) in _invalid) found.Add(new(true, Describe(key, text, why), key));
        foreach (string error in Document.Errors) found.Add(new(true, error, KeyOf(error)));
        var notes = new List<Problem>();
        foreach (string warning in Document.Warnings)
        {
            if (warning.StartsWith(LoadWarningPrefix, StringComparison.Ordinal)) continue;
            // TV20-R2b: a static typography note ("note: typography.boldSynthesis: ...") is a note, linked to its row.
            if (warning.StartsWith(NotePrefix, StringComparison.Ordinal))
            {
                string note = warning[NotePrefix.Length..];
                notes.Add(new(false, note, KeyOf(note), IsNote: true));
            }
            else found.Add(new(false, warning, KeyOf(warning)));
        }

        IReadOnlyList<StyledThemeContrast>? current = Document.GetContrast();
        if (current != null) _contrast = current;
        if (current == null)
        {
            found.Add(new(false, _contrast == null
                ? "contrast is unavailable until the theme resolves"
                : "contrast below is out of date until the errors are fixed", IsNote: true));
        }
        else if (_invalid.Keys.FirstOrDefault(IsColourKey) is { } typed)
            found.Add(new(false, $"contrast uses the last valid {typed}", typed, IsNote: true));
        if (_contrast != null) found.AddRange(ContrastReport.Findings(_contrast));
        found.AddRange(_preview.Where(p => p.IsWarning));
        found.AddRange(notes);
        found.AddRange(_preview.Where(p => p.IsNote));
        return found;

        static bool IsColourKey(string key) =>
            key.StartsWith("colors.", StringComparison.Ordinal) || key.StartsWith("cellPalette.", StringComparison.Ordinal);
    }

    private string Describe(string key, string typed, string? why)
    {
        ThemeProperty row = ThemeProperties.Rows.First(r => r.Key == key);
        if (row.IsColour) return $"{key}: '{typed}' is not a color ({row.Hint})";
        if (!row.IsTyped) return why ?? $"{key}: '{typed}' is not valid";
        StyledThemeProperty property = Document.GetProperty(key);
        string range = string.Create(CultureInfo.InvariantCulture, $"{property.Minimum} to {property.Maximum}");
        return $"{key}: '{typed}' is not a {(property.IsInteger ? "whole number" : "number")} from {range}";
    }

    // The property a message names ("colors.accent: ...", "assets.logo.path is required", "name must be ...").
    private static string? KeyOf(string message)
    {
        string first = message.Split(' ', ':')[0];
        return ThemeProperties.Rows.FirstOrDefault(r => r.Key == first)?.Key;
    }
}
