using TSharpVision.Constants;
using TSharpVision.ThemeDesigner.Dialogs;
using TSharpVision.ThemeDesigner.Editing;

namespace TSharpVision.ThemeDesigner.Tests;

/// <summary>TV20e-8b-4: the steps that the colour tests share. They send events and never call a handler.</summary>
internal static class ColourScript
{
    public const string Accent = "colors.accent";

    /// <summary>Selects a property by Find and the arrow keys.</summary>
    public static DesignerHarness Select(DesignerHarness h, string key)
    {
        int down = ThemeProperties.Rows.Where(row => row.Matches(key)).ToList().FindIndex(row => row.Key == key);
        h.Key(Keys.kbCtrlF).Type(key).Key(Keys.kbEnter).Key(Keys.kbCtrlPgUp).Key(Keys.kbDown, down)
            .Do(() => Assert.Equal(key, h.Editor.Current!.Key), $"select {key}");
        return h;
    }

    /// <summary>Selects a colour and opens its picker with Enter.</summary>
    public static DesignerHarness Pick(DesignerHarness h, string key)
    {
        Select(h, key).Key(Keys.kbEnter).Do(() => Assert.IsType<ColourDialog>(h.Modal()), $"the picker of {key}");
        return h;
    }

    public static ColourDialog Picker(DesignerHarness h) => Assert.IsType<ColourDialog>(h.Modal());

    public static string? Colour(DesignerHarness h, string key = Accent) => h.Editor.Session.Document.GetColor(key);

    public static bool Own(DesignerHarness h, string key = Accent) => h.Editor.Session.Document.IsOverridden(key);

    /// <summary>Focuses a field of the picker by its label's Alt key.</summary>
    public static DesignerHarness Field(DesignerHarness h, PickerField field) => h.Key(field switch
    {
        PickerField.Hex => 0x2300,        // Alt+H
        PickerField.Red => 0x1300,        // Alt+R
        PickerField.Green => 0x2200,      // Alt+G
        PickerField.Blue => 0x3000,       // Alt+B
        PickerField.Alpha => 0x1E00,      // Alt+A
        PickerField.Hue => 0x1600,        // Alt+U
        PickerField.Saturation => 0x1F00, // Alt+S
        _ => (ushort)0x2F00,              // Alt+V
    });

    /// <summary>Replaces what a field holds by typing.</summary>
    public static DesignerHarness Enter(DesignerHarness h, PickerField field, string text)
    {
        Field(h, field).Do(() => Picker(h).Input(field)!.SelectAll(true), "select the field");
        return text.Length == 0 ? h.Key(Keys.kbDel) : h.Type(text);
    }

    /// <summary>The text of the modal window, its borders left out.</summary>
    public static string ModalText(DesignerHarness h)
    {
        TWindow dialog = h.Modal()!;
        TPoint from = dialog.MakeGlobal(new TPoint(1, 1));
        string[] screen = h.Screen().Split('\n');
        return string.Join('\n', Enumerable.Range(from.y, dialog.size.y - 2).Select(y => screen[y].Substring(from.x, dialog.size.x - 2)));
    }

    /// <summary>Every visible view inside the window, and no two in one cell.</summary>
    public static void AssertLayout(TGroup group)
    {
        var views = new List<TView>();
        group.ForEachView(view =>
        {
            if (view is not TFrame and not Views.RowSwatch && (view.state & Constants.Views.sfVisible) != 0) views.Add(view);
        });
        for (int i = 0; i < views.Count; i++)
        {
            TRect a = views[i].GetBounds();
            Assert.True(a.a.x >= 1 && a.a.y >= 1 && a.b.x <= group.size.x - 1 && a.b.y <= group.size.y - 1 && a.b.x > a.a.x && a.b.y > a.a.y,
                $"{views[i].GetType().Name} {a.a.x},{a.a.y}-{a.b.x},{a.b.y} leaves {group.size.x}x{group.size.y}");
            for (int j = i + 1; j < views.Count; j++)
            {
                TRect b = views[j].GetBounds();
                Assert.True(a.b.x <= b.a.x || b.b.x <= a.a.x || a.b.y <= b.a.y || b.b.y <= a.a.y,
                    $"{views[i].GetType().Name} {a.a.x},{a.a.y}-{a.b.x},{a.b.y} overlaps "
                    + $"{views[j].GetType().Name} {b.a.x},{b.a.y}-{b.b.x},{b.b.y}");
            }
        }
    }
}

/// <summary>A clipboard of one test.</summary>
internal sealed class TestClipboard : IClipboardService, IDisposable
{
    private readonly IClipboardService _previous = ClipboardService.Current;

    public TestClipboard(string? text = null)
    {
        Text = text;
        ClipboardService.Current = this;
    }

    public string? Text { get; private set; }

    public bool IsAvailable => true;

    public string? GetText() => Text;

    public bool TryGetText(out string text)
    {
        text = Text ?? "";
        return Text != null;
    }

    public bool SetText(string text)
    {
        Text = text;
        return true;
    }

    public void Dispose() => ClipboardService.Current = _previous;
}
