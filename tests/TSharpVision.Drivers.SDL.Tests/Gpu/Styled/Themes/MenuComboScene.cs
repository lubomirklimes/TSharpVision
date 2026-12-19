using System.Reflection;
using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Semantics;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-5: an 80x25 program with a real menu bar and status line (<see cref="ModernDialogApp"/>) that shows, as the
/// menu loop and the combo box would leave them on screen (drawn, not executed):
/// <list type="bullet">
/// <item>the File title current and its box placed exactly where <see cref="TMenuView"/> places a sub-view
/// (<see cref="TMenuView.GetItemRect"/> of the title, row below the bar), optionally with a cascading submenu placed by
/// the same rule from the box's "Preferences..." item;</item>
/// <item>the TVDemo "Combo Boxes" dialog (<c>Controls.cs BuildComboBoxDemoDialog</c> geometry: a selection-only
/// <c>Case</c> and an editable <c>Encoding</c> combo), optionally with a dropdown open, placed by
/// <see cref="TComboBox.PlaceDropDown"/> on the desktop as <see cref="TComboBox.OpenDropDown"/> does.</item>
/// </list>
/// Disposing restores <see cref="TDisplay.driver"/> and the event queue.
/// </summary>
internal sealed class MenuComboScene : IDisposable
{
    private readonly IDriver? _previousDriver;
    public readonly NullDriver Driver;
    public readonly ModernDialogApp App;
    public TDialog Dialog = null!;
    public TComboBox Case = null!;
    public TComboBox Encoding = null!;
    public OpenMenuBox? Box;
    public OpenMenuBox? Sub;
    public TComboBoxDropDown? DropDown;

    public MenuComboScene(ushort cols = 80, ushort rows = 25)
    {
        _previousDriver = TDisplay.driver;
        Driver = new NullDriver(cols, rows);
        Driver.Initialize();
        TDisplay.driver = Driver;
        TScreen.ScreenBuffer = Driver.AllocateScreenBuffer();
        StyledTestScene.ResetQueue();
        App = new ModernDialogApp();
    }

    public OpenMenuBar Bar => (OpenMenuBar)App.MenuBar!;

    /// <summary>The TVDemo combo dialog (centred on the desktop), Case focused.</summary>
    public MenuComboScene WithComboDialog()
    {
        Dialog = new TDialog(new TRect(0, 0, 56, 13), "Combo Boxes");
        Dialog.MoveTo((App.DeskTop!.size.x - 56) / 2, (App.DeskTop.size.y - 13) / 2);
        Case = new TComboBox(new TRect(13, 2, 31, 3), new[] { "Keep", "Lower", "Upper" });
        Case.SelectedIndex = 0;
        Dialog.Insert(new TLabel(new TRect(2, 2, 12, 3), "C~a~se:", Case));
        Dialog.Insert(Case);
        Encoding = new TComboBox(new TRect(13, 4, 35, 5),
            new[] { "UTF-8", "UTF-16 LE", "Windows-1250", "ISO-8859-2" }, editable: true, maxLength: 40);
        Encoding.Text = "UTF-8";
        Dialog.Insert(new TLabel(new TRect(2, 4, 12, 5), "~E~ncoding:", Encoding));
        Dialog.Insert(Encoding);
        Dialog.Insert(new TStaticText(new TRect(2, 6, 54, 9),
            "Alt+Down / F4 opens; Enter chooses.\nEsc cancels the list; Tab commits and moves focus.\nCase: choose only. Encoding: type your own text."));
        Dialog.Insert(new TButton(new TRect(10, 10, 21, 12), "~O~K", Views.cmOK, ButtonConstants.bfDefault));
        Dialog.Insert(new TButton(new TRect(23, 10, 34, 12), "~C~ancel", Views.cmCancel, ButtonConstants.bfNormal));
        App.DeskTop.Insert(Dialog);
        Case.Select();
        App.Redraw();
        return this;
    }

    /// <summary>A File box under the bar, placed by the sub-view rule; with <paramref name="cascade"/> a submenu too.</summary>
    public MenuComboScene OpenFileMenu(bool cascade = false, int title = 0)
    {
        TMenuItem item = Bar.Menu!.Items!;
        for (int i = 0; i < title && item.Next != null; i++) item = item.Next;
        Bar.Show(item);
        TRect r = Bar.GetItemRect(item);
        TMenu menu = ModernDialogApp.FileMenu();
        Box = new OpenMenuBox(new TRect(r.a.x + Bar.origin.x, r.b.y + Bar.origin.y, App.size.x, App.size.y), menu, Bar);
        // Current: "Save" (keyboard position in the open box).
        Box.Show(menu.Items?.Next?.Next);
        App.Insert(Box);
        if (cascade)
        {
            TMenuItem prefs = menu.Items!;
            while (prefs.Name != "~P~references...") prefs = prefs.Next!;
            Box.Show(prefs);
            TRect pr = Box.GetItemRect(prefs);
            var sub = new TMenu(new TMenuItem("~G~eneral", 2101, Keys.kbNoKey, Views.hcNoContext, null,
                new TMenuItem("~E~ditor", 2102, Keys.kbNoKey, Views.hcNoContext, "Ctrl+E",
                    new TMenuItem("~T~heme...", 2103, Keys.kbNoKey))));
            Sub = new OpenMenuBox(new TRect(pr.a.x + Box.origin.x, pr.b.y + Box.origin.y, App.size.x, App.size.y), sub, Box);
            Sub.Show(sub.Items?.Next);
            App.Insert(Sub);
        }
        App.Redraw();
        return this;
    }

    public void CloseMenus()
    {
        if (Sub != null) { App.Remove(Sub); Sub = null; }
        if (Box != null) { App.Remove(Box); Box = null; }
        Bar.Show(null);
        App.Redraw();
    }

    private static readonly FieldInfo s_dropDownField =
        typeof(TComboBox).GetField("_dropDown", BindingFlags.Instance | BindingFlags.NonPublic)!;

    /// <summary>
    /// Opens <paramref name="combo"/>'s dropdown on the desktop exactly where <see cref="TComboBox.OpenDropDown"/> puts it
    /// (drawn, not executed), and marks the combo box open (its arrow highlight).
    /// </summary>
    public TComboBoxDropDown OpenDropDown(TComboBox combo)
    {
        TDeskTop desk = App.DeskTop!;
        TPoint origin = desk.MakeGlobal(default), global = combo.MakeGlobal(default);
        int x = global.x - origin.x, y = global.y - origin.y;
        var control = new TRect(x, y, x + combo.size.x, y + 1);
        int longest = combo.Items.Max(i => CellText.Measure(i));
        TRect bounds = TComboBox.PlaceDropDown(control, desk.GetExtent(), combo.Items.Count, longest, combo.MaxDropDownRows)!.Value;
        DropDown = new TComboBoxDropDown(combo, bounds, Math.Max(0, combo.SelectedIndex));
        s_dropDownField.SetValue(combo, DropDown);
        desk.Insert(DropDown);
        App.Redraw();
        return DropDown;
    }

    public void CloseDropDown(TComboBox combo)
    {
        if (DropDown == null) return;
        s_dropDownField.SetValue(combo, null);
        App.DeskTop!.Remove(DropDown);
        DropDown.ShutDown();
        DropDown = null;
        App.Redraw();
    }

    public SemanticSnapshot Capture() => SemanticCapture.BuilderFor(App).Capture(App, ScreenGeneration.Current);

    public ScreenBuffer Screen => TScreen.ScreenBuffer!;

    public (int X, int Y, ushort Type) Caret()
    {
        TView? v = App.current;
        while (v is TGroup g && g.current != null) v = g.current;
        if (v == null || (v.state & Views.sfCursorVis) == 0 || (v.state & Views.sfFocused) == 0) return (-1, -1, 0);
        TPoint p = v.MakeGlobal(v.cursor);
        ushort type = (v.state & Views.sfCursorIns) != 0 ? (ushort)100 : (ushort)20;
        return (p.x, p.y, type);
    }

    public void Dispose()
    {
        TDisplay.driver = Driver;
        App.ShutDown();
        StyledTestScene.ResetQueue();
        TDisplay.driver = _previousDriver;
    }
}
