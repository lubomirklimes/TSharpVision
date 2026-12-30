# Custom views in styled themes

A view with its own `Draw` writes characters and colors into cells. The classic look shows exactly that. The Light and Dark
themes of `SDLGpuDriver` cannot know what the colors mean, so by default they draw such a view
[from its cells](../styled-themes.md#cell-palette): a menu bar with its own `Draw` stays light grey in Dark, and a viewer stays
blue in Light.

A view says what it shows by overriding `TView.DescribeSurface`, new in 2.0. The theme then chooses the colors.

- `Draw` and the palette stay as they are. The classic look and every other driver never call the method.
- Every character stays the one that `Draw` wrote, in its cell. Only colors change.
- A view without the override is drawn as before.

## A list with a cursor and marks

```csharp
using System;
using System.Collections.Generic;
using TSharpVision;
using TSharpVision.Constants;

public sealed class FileList(TRect bounds, IReadOnlyList<string> names) : TView(bounds)
{
    public HashSet<int> Marked { get; } = new();
    public int Current { get; private set; }

    public override void Draw()
    {
        Span<TScreenChar> cells = stackalloc TScreenChar[Math.Max(1, size.x)];
        var b = new TDrawBuffer(cells);
        for (int y = 0; y < size.y; y++)
        {
            ushort color = (ushort)(y == Current ? 0x71 : Marked.Contains(y) ? 0x1E : 0x17);
            b.moveChar(0, ' ', color, size.x);
            if (y < names.Count) b.moveStr(1, names[y], color);
            WriteLine(0, y, size.x, 1, b);
        }
    }

    protected override void DescribeSurface(SurfaceDescription surface)
    {
        surface.SetRole(SurfaceRole.List);
        for (int y = 0; y < Math.Min(size.y, names.Count); y++)
        {
            var state = SurfaceItemState.None;
            if (y == Current) state |= SurfaceItemState.Current;
            if (y == Current && (this.state & Views.sfFocused) != 0) state |= SurfaceItemState.Active;
            if (Marked.Contains(y)) state |= SurfaceItemState.Marked;
            surface.AddRegion(SurfaceRegion.Item, new TRect(0, y, size.x, y + 1), state);
        }
    }

    public void MoveTo(int row)
    {
        Current = row;
        DrawView(); // new cells, and so a new description
    }
}
```

## Roles

`SetRole` gives the whole view the surface and the text color of the theme, wherever the view is: in a window of any color or
directly on the desktop.

| Role | For |
|---|---|
| `Panel` | Text on a window surface: captions, information lines, the prompt of a command line |
| `List` | Lists, tables, trees |
| `Document` | Viewers and editors |
| `MenuBar`, `StatusLine` | Bars that do not derive from the framework's |

While the view has the focus, its caret is styled.

A **group** is described like a view, for the cells that it draws itself. The views in it are described on their own, and a stock
control in it gets the surface of the group around it.

`KeepTextColors(GetColor(1))` keeps the hue of text with another foreground color than the plain text, for example syntax classes.
Each color is adjusted until it reads on the surface.

## A framework control with its own Draw

A subclass of `TMenuBar`, `TStatusLine`, `TInputLine`, `TEditor` or another control that overrides `Draw` or `GetPalette` loses the
built-in description, because the framework cannot know what it draws. If the content is still that of the control, one line
brings it back:

```csharp
protected override void DescribeSurface(SurfaceDescription surface) => surface.UseBuiltInRole();
```

The items of a bar are taken from `GetItemRect` and from the status items, so a changed layout is followed. Text in the disabled and
the shortcut color of the palette keeps that meaning, wherever it is. `AddRegion` can say more afterwards.

`UseBuiltInRole` returns false for controls that a styled theme draws without their characters: buttons, check boxes and radio
buttons, labels, scroll bars, group boxes, progress bars and frames. Derive from them without overriding `Draw`, or describe a
role of your own.

## Regions

`AddRegion` says what some cells are. Coordinates are cells of the view; what lies outside does not matter.

| Region | Looks like |
|---|---|
| `Item` | Depends on its state, see below |
| `Heading` | Column titles |
| `Separator` | Faint, like the lines of the theme |
| `Selection` | Selected text of an editor |
| `SecondaryText` | Quieter than the text |
| `Hotkey` | A shortcut key |
| `Alert` | An error |
| `OriginalColors` | The cells in their own colors, for example a color sample |

| State of an item | Looks like |
|---|---|
| `Current` and `Active` | The current row of the focused list |
| `Current` | The current row of a list without the focus |
| `Marked` | A text color of its own, together with any of the others |
| `Disabled` | Dimmed text |

Regions are applied in their order. Where two overlap, the later one decides. A region that colors only text (`Separator`,
`SecondaryText`, `Hotkey`, `Alert`) keeps the background of the one below it, and its color is adjusted until it reads there. So add
rows first and columns after them. Over `OriginalColors` such a region lies on what is below that one. Views, dialogs and menus
above the view always cover it.

An explicit RGB foreground stays in described cells; an explicit background does not. Use `OriginalColors` to keep both.

## When it is called

- On the UI thread, for a frame in which something was drawn, and only with a styled theme. Call `DrawView` when a state changes, as
  for the drawing. A change of the theme needs nothing.
- Often. Read the state that `Draw` reads; do not change or draw anything and do no slow work.
- If it gives no role or throws, the view is drawn as without the override. The first exception of each view type is reported on
  the standard error output, with the type of the exception but not its message, which could quote what the view shows.
- A class derived from the view that overrides `Draw`, `WriteLine`, `GetPalette`, `GetColor` or `MapColor` must override
  `DescribeSurface` as well, if only to call the base method. Until then the description is not used.

The description is not part of [UI automation](../architecture/automation.md): it holds no text and automation does not read it.

The theme's colors themselves are not available to a view, because a view has no use for them: whatever it drew with them would be
wrong after a change of the theme. To know whether a styled theme is active, look at `TDisplay.PresentationThemes`; it is null under
drivers without themes.

TVDemo shows all of this in **Demo > Views and tools > Custom surfaces**.
