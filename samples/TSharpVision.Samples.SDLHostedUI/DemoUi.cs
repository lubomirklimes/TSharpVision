using TSharpVision.Constants;

namespace TSharpVision.Samples.SDLHostedUI;

/// <summary>
/// An ordinary TSharpVision application, written as for a window of its own: menus, a window and modal dialogs opened with
/// the synchronous <see cref="TGroup.ExecView"/>. The one thing it has from the host is what "Return" does.
/// </summary>
internal sealed class DemoUi : TApplication
{
    public const ushort cmReturn = 1001, cmDialog = 1002, cmNested = 1003, cmFail = 1004, cmFailDrawing = 1005,
        cmClassic = 1010, cmLight = 1011, cmDark = 1012;

    private readonly TStaticLine _result;

    public DemoUi()
    {
        var window = new TWindow(new TRect(2, 1, 50, 13), "A window", 1);
        window.Insert(new TStaticText(new TRect(2, 2, 46, 4), "The picture behind stands still while this\ninterface is open."));
        window.Insert(Input = new TInputLine(new TRect(2, 5, 40, 6), 60));
        window.Insert(_result = new TStaticLine(new TRect(2, 8, 46, 9)));
        window.Insert(new TButton(new TRect(2, 9, 16, 11), "~D~ialog...", cmDialog, ButtonConstants.bfNormal));
        window.SelectNext(false);
        DeskTop!.Insert(window);
    }

    /// <summary>What the menu's "Return" asks the host for.</summary>
    public Action? ReturnToHost { get; set; }

    /// <summary>Makes the next picture fail, as a fault of the renderer would.</summary>
    public Action? FailDrawing { get; set; }

    public TInputLine Input { get; }

    /// <summary>The command the last modal dialog returned (0: none yet), and the text entered in it.</summary>
    public ushort LastResult { get; private set; }

    public string LastText { get; private set; } = "";

    public int Dialogs { get; private set; }

    public override TMenuBar InitMenuBar(TRect r)
    {
        r.b.y = r.a.y + 1;
        return new TMenuBar(r,
            new TSubMenu("~I~nterface", Keys.kbAltI)
                + new TMenuItem("~R~eturn to the host", cmReturn, Keys.kbF10, Views.hcNoContext, "F10")
                + new TMenuItem("E~x~it the interface", Views.cmQuit, Keys.kbAltX, Views.hcNoContext, "Alt-X")
            + new TSubMenu("~M~odal", Keys.kbAltM)
                + new TMenuItem("~D~ialog...", cmDialog, Keys.kbF2, Views.hcNoContext, "F2")
                + new TMenuItem("~N~ested dialogs...", cmNested, Keys.kbF3, Views.hcNoContext, "F3")
            + new TSubMenu("~T~heme", Keys.kbAltT)
                + new TMenuItem("~C~lassic", cmClassic, Keys.kbNoKey)
                + new TMenuItem("Modern ~l~ight", cmLight, Keys.kbNoKey)
                + new TMenuItem("Modern ~d~ark", cmDark, Keys.kbNoKey)
            + new TSubMenu("~F~aults", Keys.kbAltF)
                + new TMenuItem("Throw in a ~h~andler", cmFail, Keys.kbNoKey)
                + new TMenuItem("Fail to d~r~aw", cmFailDrawing, Keys.kbNoKey));
    }

    public override TStatusLine InitStatusLine(TRect r)
    {
        r.a.y = r.b.y - 1;
        return new TStatusLine(r, new TStatusDef(0, 0xFFFF)
            + new TStatusItem("~F2~ Dialog", Keys.kbF2, cmDialog)
            + new TStatusItem("~F3~ Nested", Keys.kbF3, cmNested)
            + new TStatusItem("~F9~ Layout  ~F10~ Return  ~F11~ End session", Keys.kbNoKey, cmReturn));
    }

    public override void HandleEvent(ref TEvent @event)
    {
        base.HandleEvent(ref @event);
        if (@event.What != Events.evCommand) return;
        switch (@event.message.command)
        {
            case cmReturn: ReturnToHost?.Invoke(); break;
            case cmDialog: Show(nested: false); break;
            case cmNested: Show(nested: true); break;
            case cmClassic: TDisplay.PresentationThemes?.Apply("classic"); break;
            case cmLight: TDisplay.PresentationThemes?.Apply("modern-light"); break;
            case cmDark: TDisplay.PresentationThemes?.Apply("modern-dark"); break;
            case cmFail: throw new InvalidOperationException("A handler of the interface failed.");
            case cmFailDrawing: FailDrawing?.Invoke(); break;
            default: return;
        }
        ClearEvent(ref @event);
    }

    private void Show(bool nested)
    {
        var dialog = new QuestionDialog(nested ? "Outer dialog" : "Dialog", nested);
        Dialogs++;
        LastResult = DeskTop!.ExecView(dialog);
        LastText = dialog.Text.Data;
        dialog.ShutDown();
        _result.Set($"Result {LastResult switch { Views.cmOK => "OK", Views.cmCancel => "Cancel", _ => LastResult.ToString() }}, text \"{LastText}\"");
    }

    private sealed class TStaticLine(TRect bounds) : TStaticText(bounds, "")
    {
        private string _text = "No dialog yet";

        public void Set(string text)
        {
            _text = text;
            DrawView();
        }

        public override void GetText(out string result) => result = _text;
    }

    /// <summary>A question; the outer one of a nested pair opens another before it can be answered.</summary>
    internal sealed class QuestionDialog : TDialog
    {
        private const ushort cmInner = 1020;

        public QuestionDialog(string title, bool nested) : base(new TRect(0, 0, 46, 11), title)
        {
            options |= Views.ofCentered;
            Insert(new TStaticText(new TRect(3, 2, 43, 3), nested ? "The inner dialog answers first." : "Say something:"));
            Insert(Text = new TInputLine(new TRect(3, 4, 43, 5), 60));
            Insert(new TButton(new TRect(3, 7, 15, 9), "O~K~", Views.cmOK, ButtonConstants.bfDefault));
            Insert(new TButton(new TRect(17, 7, 29, 9), "Cancel", Views.cmCancel, ButtonConstants.bfNormal));
            if (nested) Insert(new TButton(new TRect(31, 7, 43, 9), "~I~nner...", cmInner, ButtonConstants.bfNormal));
            SelectNext(false);
        }

        public TInputLine Text { get; }

        public override void HandleEvent(ref TEvent @event)
        {
            base.HandleEvent(ref @event);
            if (@event.What == Events.evCommand && @event.message.command == cmFail) throw new InvalidOperationException("A handler of a dialog failed.");
            if (@event.What != Events.evCommand || @event.message.command != cmInner) return;
            ClearEvent(ref @event);
            var inner = new QuestionDialog("Inner dialog", nested: false);
            ushort answer = owner!.ExecView(inner);
            if (answer == Views.cmOK)
            {
                Text.SetData(inner.Text.Data);
                Text.DrawView();
            }
            inner.ShutDown();
        }
    }
}
