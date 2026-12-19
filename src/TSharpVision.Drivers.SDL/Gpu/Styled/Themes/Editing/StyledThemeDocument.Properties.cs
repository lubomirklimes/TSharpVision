using TSharpVision.Drivers.SDL.Gpu.Styled;

namespace TSharpVision.Drivers.SDL.Themes;

// The typed keys (metrics, decoration, typography; The logo), over the table the loader
// parses them with.
public sealed partial class StyledThemeDocument
{
    // TV20-R2b: the root choice appearance (descriptive metadata) is edited like the typed keys, after them.
    private static readonly StyledPropertySpec[] s_editable = [.. StyledThemeProperties.All, StyledThemeProperties.Appearance];

    private static readonly IReadOnlyList<string> s_propertyKeys =
        Array.AsReadOnly(s_editable.Select(p => p.Key).ToArray());

    private static readonly Dictionary<string, StyledPropertySpec> s_propertiesByKey =
        s_editable.ToDictionary(p => p.Key, StringComparer.Ordinal);

    // The loader names these keys bare ("focus: expected ..."); no name occurs in two sections.
    private static readonly Dictionary<string, string> s_keyByName =
        s_editable.ToDictionary(p => p.Name, p => p.Key, StringComparer.Ordinal);

    /// <summary>
    /// Every editable typed key, in table order: <c>metrics.&lt;name&gt;</c>, <c>decoration.&lt;name&gt;</c>,
    /// <c>typography.&lt;name&gt;</c>, <c>assets.logo.&lt;name&gt;</c>, then the root choice <c>appearance</c>
    /// (descriptive metadata, inherited; it changes no rendering).
    /// </summary>
    public static IReadOnlyList<string> PropertyKeys => s_propertyKeys;

    /// <summary>A snapshot of one typed property: its rules, effective and inherited value, state and error.</summary>
    /// <param name="key">One of <see cref="PropertyKeys"/>.</param>
    /// <exception cref="ArgumentException"><paramref name="key"/> is not one of <see cref="PropertyKeys"/>.</exception>
    public StyledThemeProperty GetProperty(string key)
    {
        StyledPropertySpec spec = RequireProperty(key);
        Evaluation evaluation = Current;
        StyledThemeValue? own = _state.Properties.GetValueOrDefault(key);
        StyledThemeValue? inherited = Inherited(spec, evaluation);
        // Setting uiFont replaces the whole family, so the parent's semibold face no longer applies.
        bool cleared = spec == StyledThemeProperties.UiFontSemibold
            && _state.Properties.ContainsKey(StyledThemeProperties.UiFont.Key);
        // A logo object of this theme replaces the parent's whole, so its options fall back to the format's defaults.
        StyledThemeValue? fallback = IsLogoOption(spec) && HasOwnLogo ? Read(spec, s_logoDefaults) : inherited;
        var number = spec as StyledNumberSpec;
        return new StyledThemeProperty(key, spec.Section, KindOf(spec))
        {
            Minimum = number?.Minimum,
            Maximum = number?.Maximum,
            IsInteger = number?.IsInteger == true,
            Choices = spec is StyledChoiceSpec choice ? choice.Names : [],
            Value = own ?? (cleared ? null : fallback),
            InheritedValue = inherited,
            IsOverridden = own != null,
            IsEdited = !Equals(own, _json.Saved.Properties.GetValueOrDefault(key)),
            Error = evaluation.Errors.FirstOrDefault(e => Names(e, key)),
        };
    }

    /// <summary>
    /// Overrides one typed value after checking it with the runtime loader's rules. An override the file already has
    /// stays explicit, even at the parent's value; a number or choice edit that returns an inherited entry to the
    /// parent's value leaves no override. A font value always stays explicit: the same text can mean another file in
    /// this theme's folder, and setting <c>uiFont</c> resets the semibold face. So does the logo's path. Its options
    /// need an own <c>assets.logo.path</c>, and one set back to the format's default leaves no override.
    /// </summary>
    /// <param name="key">One of <see cref="PropertyKeys"/>.</param>
    /// <param name="value">A value of the property's kind; nothing is clamped, trimmed or repaired.</param>
    /// <param name="error">Why the value was refused, starting with the key; null on success.</param>
    /// <returns>
    /// False, changing nothing, when the value is refused. A conflict between two font keys does not refuse either of
    /// them: it is reported by <see cref="Errors"/> and blocks saving.
    /// </returns>
    /// <exception cref="ArgumentException">An unknown key, or a value of another kind.</exception>
    public bool SetProperty(string key, StyledThemeValue value, out string? error)
    {
        StyledPropertySpec spec = RequireProperty(key);
        ArgumentNullException.ThrowIfNull(value);
        if (value.Kind != KindOf(spec))
            throw new ArgumentException($"'{key}' takes a {KindOf(spec)} value, not a {value.Kind}.", nameof(value));

        error = null;
        bool logoOption = IsLogoOption(spec);
        if (logoOption && !HasOwnLogo)
        {
            error = $"{key}: this theme has no logo of its own; set assets.logo.path first";
            return false;
        }
        StyledThemeValue? saved = _json.Saved.Properties.GetValueOrDefault(key);
        StyledThemeValue? next;
        switch (spec)
        {
            case StyledNumberSpec number:
            {
                double d = value.Number;
                if (!number.Accepts(d))
                {
                    error = $"{key}: {number.Expected}";
                    return false;
                }
                // The runtime keeps a float: the same float is the same value.
                float wanted = (float)d;
                if (saved != null) next = (float)saved.Number == wanted ? saved : value;
                else next = Basis() is { } basis && number.Read(basis) == wanted ? null : value;
                if (next == value && d == 0) next = StyledThemeValue.FromNumber(0); // a newly typed zero is never "-0"
                break;
            }
            case StyledChoiceSpec choice:
            {
                string name = value.Choice;
                if (!choice.Names.Contains(name, StringComparer.Ordinal))
                {
                    error = $"{key}: {choice.Expected}";
                    return false;
                }
                if (saved != null) next = saved.Choice == name ? saved : value;
                else next = Basis() is { } basis && choice.Read(basis) == name ? null : value;
                break;
            }
            default: // fonts and the logo's path
            {
                bool fonts = spec is StyledFontSpec;
                if (fonts ? value.Fonts.Any(HasLoneSurrogate) : HasLoneSurrogate(value.AssetPath))
                {
                    error = $"{key}: the text is not valid Unicode";
                    return false;
                }
                if (value.Equals(saved)) next = saved;
                else if (!fonts) next = value;
                else
                {
                    // One entry is written as the file had it; "cell" is only ever a plain string.
                    bool list = value.Fonts.Count != 1 || (saved is { IsList: true } && value.Fonts[0] != "cell");
                    next = value.AsList(list);
                }
                // The loader itself decides (syntax, files, signatures, the image), over the bytes a save would write.
                Evaluation candidate = Evaluate(WithProperty(key, next), _folders);
                if (candidate.Errors.FirstOrDefault(e => e.StartsWith(key + ":", StringComparison.Ordinal)) is { } refused)
                {
                    error = refused;
                    return false;
                }
                break;
            }
        }
        SetPropertyOverride(key, next);
        return true;

        // What an entry that is not in the file falls back to.
        StyledTheme? Basis() => logoOption ? s_logoDefaults : Current.Parent;
    }

    /// <summary>
    /// Removes this theme's override, so that the value is inherited. Only this key changes: resetting <c>uiFont</c>
    /// under an own <c>uiFontSemibold</c> is reported by <see cref="Errors"/>, not repaired. The exception is
    /// <c>assets.logo.path</c>: it is required, so resetting it removes this theme's whole logo, options included.
    /// </summary>
    /// <param name="key">One of <see cref="PropertyKeys"/>.</param>
    /// <exception cref="ArgumentException"><paramref name="key"/> is not one of <see cref="PropertyKeys"/>.</exception>
    public void ResetProperty(string key)
    {
        StyledPropertySpec spec = RequireProperty(key);
        if (spec != StyledThemeProperties.LogoPath)
        {
            SetPropertyOverride(key, null);
            return;
        }
        var kept = new Dictionary<string, StyledThemeValue>(_state.Properties, StringComparer.Ordinal);
        foreach (StyledPropertySpec member in StyledThemeProperties.All)
            if (member.Section == StyledThemeProperties.Logo) kept.Remove(member.Key);
        Change(_state with { Properties = kept });
    }

    private static StyledPropertySpec RequireProperty(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return s_propertiesByKey.TryGetValue(key, out StyledPropertySpec? found)
            ? found
            : throw new ArgumentException($"'{key}' is not a typed property; see {nameof(PropertyKeys)}.", nameof(key));
    }

    private static StyledThemePropertyKind KindOf(StyledPropertySpec spec) => spec switch
    {
        StyledNumberSpec => StyledThemePropertyKind.Number,
        StyledChoiceSpec => StyledThemePropertyKind.Choice,
        StyledAssetSpec => StyledThemePropertyKind.Asset,
        _ => StyledThemePropertyKind.Font,
    };

    // Only the options of the logo are read from it.
    private static readonly StyledTheme s_logoDefaults =
        StyledTheme.Light with { Logo = new StyledLogo { Image = new StyledThemeImage(1, 1, new byte[4]) } };

    private static bool IsLogoOption(StyledPropertySpec spec) =>
        spec.Section == StyledThemeProperties.Logo && spec != StyledThemeProperties.LogoPath;

    private bool HasOwnLogo => _state.Properties.ContainsKey(StyledThemeProperties.LogoPath.Key);

    private StyledThemeValue? Inherited(StyledPropertySpec spec, Evaluation evaluation)
    {
        if (evaluation.Parent is not { } parent) return null;
        return spec switch
        {
            // A resolved logo is an image: the path is the declaring ancestor's, a file of that theme's folder.
            StyledAssetSpec => Declaring(d => d.Logo != null)?.LogoPath is { } path ? StyledThemeValue.FromAsset(path) : null,
            StyledFontSpec => DeclaredFonts(spec) is { } fonts ? StyledThemeValue.FromFonts(fonts) : null,
            _ => Read(spec, parent),
        };
    }

    private static StyledThemeValue? Read(StyledPropertySpec spec, StyledTheme theme) => spec switch
    {
        StyledNumberSpec number => number.Read(theme) is { } value
            ? StyledThemeValue.FromNumber(StyledNumberSpec.ToDecimalDouble(value))
            : null,
        StyledChoiceSpec choice => choice.Read(theme) is { } name ? StyledThemeValue.FromChoice(name) : null,
        _ => null,
    };

    // A resolved theme keeps font paths only. The declared references come from the nearest ancestor that sets uiFont,
    // which is also the only one whose semibold face applies (StyledTypographyOverride.ApplyTo).
    // The cell font is inherited by itself.
    private IReadOnlyList<string>? DeclaredFonts(StyledPropertySpec spec)
    {
        if (spec == StyledThemeProperties.CellFont)
            return Declaring(d => d.Typography is { SetsCellFace: true })?.Typography?.CellFontDeclared;
        return Declaring(d => d.Typography is { SetsUiFont: true })?.Typography is not { } typography ? null
            : spec == StyledThemeProperties.UiFont ? typography.UiFontDeclared
            : typography.UiFontSemiboldDeclared;
    }

    // The nearest external ancestor that declares it.
    private StyledThemeDefinition? Declaring(Func<StyledThemeDefinition, bool> declares)
    {
        StyledThemeLoadResult[] others = _folders.Others(OwnFolder);
        string id = _state.BaseTheme;
        for (int depth = 0; depth <= StyledThemeCatalog.MaxInheritanceDepth && StyledTheme.FromId(id) == null; depth++)
        {
            if (others.FirstOrDefault(r => r.IsValid && r.Definition!.Id == id)?.Definition is not { } definition) return null;
            if (declares(definition)) return definition;
            id = definition.BaseTheme;
        }
        return null;
    }

    private ThemeEditState WithProperty(string key, StyledThemeValue? value)
    {
        var properties = new Dictionary<string, StyledThemeValue>(_state.Properties, StringComparer.Ordinal);
        if (value == null) properties.Remove(key);
        else properties[key] = value;
        return _state with { Properties = properties };
    }

    private void SetPropertyOverride(string key, StyledThemeValue? value)
    {
        if (Equals(_state.Properties.GetValueOrDefault(key), value)) return;
        Change(WithProperty(key, value));
    }

    private static bool Names(string error, string key) =>
        error.Length > key.Length && error.StartsWith(key, StringComparison.Ordinal) && error[key.Length] is ':' or ' ';

    private static string Qualify(string error)
    {
        int colon = error.IndexOf(':');
        return colon > 0 && s_keyByName.TryGetValue(error[..colon], out string? key) ? key + error[colon..] : error;
    }

    // The JSON writer would replace it, and the saved text would differ from what was set.
    private static bool HasLoneSurrogate(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (!char.IsSurrogate(text[i])) continue;
            if (i + 1 >= text.Length || !char.IsSurrogatePair(text[i], text[i + 1])) return true;
            i++;
        }
        return false;
    }
}
