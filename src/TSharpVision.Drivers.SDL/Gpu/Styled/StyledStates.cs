namespace TSharpVision.Drivers.SDL.Gpu.Styled;

/// <summary>The fill step a styled control shows (one vocabulary for buttons, rows, menu and bar items).</summary>
internal enum StyledFill : byte
{
    /// <summary>Resting surface.</summary>
    Rest,
    /// <summary>Pointer over an enabled, unpressed, unselected item: the lightest step.</summary>
    Hover,
    /// <summary>Persistent data selection (or the current item of an unfocused view): a neutral pill.</summary>
    Selected,
    /// <summary>The current/selected item of the focused view (keyboard position): the accent fill.</summary>
    SelectedFocused,
    /// <summary>Pressed (button drawn down): darker than hover, no lift shadow, inset by one device pixel.</summary>
    Pressed,
    /// <summary>Disabled: suppresses hover, pressed and the focus ring.</summary>
    Disabled,
}

/// <summary>The resolved presentation of one control or item: its fill step and whether the keyboard focus ring shows.</summary>
internal readonly record struct StyledVisualState(StyledFill Fill, bool FocusRing);

/// <summary>
/// State precedence of the styled presentation. Purely presentational: inputs are read from the immutable
/// semantic snapshot (and the renderer-local hover cell); nothing here writes focus, selection or any view state.
/// </summary>
/// <remarks>
/// Precedence of the fill: <b>disabled</b> &gt; <b>pressed</b> &gt; <b>selected</b> (accent when the selection is the
/// focused view's current item, neutral otherwise) &gt; <b>hover</b> &gt; rest. The focus ring is independent of the
/// fill (it coexists with hover, pressed and selection) and is suppressed only by disabled. Hover never paints over a
/// selected or pressed item, so a pointer resting on the selection cannot hide where the keyboard is.
/// </remarks>
internal static class StyledStates
{
    public static StyledVisualState Resolve(bool enabled, bool focused, bool selected, bool selectionFocused, bool hovered,
        bool pressed)
    {
        if (!enabled) return new StyledVisualState(StyledFill.Disabled, false);
        StyledFill fill = pressed ? StyledFill.Pressed
            : selected ? (selectionFocused ? StyledFill.SelectedFocused : StyledFill.Selected)
            : hovered ? StyledFill.Hover
            : StyledFill.Rest;
        return new StyledVisualState(fill, focused);
    }
}
