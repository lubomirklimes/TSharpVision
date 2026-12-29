using TSharpVision.Constants;

namespace TSharpVision.StyledFrameProbe;

/// <summary>An ordinary application with stock controls. The probe steps it from its idle passes.</summary>
internal sealed class ProbeApp : TApplication
{
    public const ushort CmApply = 1100, CmOpen = 1101, CmLocked = 1102;
    public const string DialogTitle = "Styled frame probe", ApplyCaption = "Apply", LockedCaption = "Locked";

    public Action? Step;
    public readonly TDialog Main;
    public readonly TInputLine Input;
    public readonly TCheckBoxes Boxes;
    public readonly TListBox List;
    public readonly TScrollBar Bar;
    public readonly TButton Apply, Open, Locked;

    public int ApplyCount, LockedCount, ModalCount;
    public ushort ModalResult;
    public TDialog? Modal;

    public ProbeApp()
    {
        DisableCommand(CmLocked);

        var notes = new TWindow(new TRect(56, 3, 78, 12), "Notes", Views.wnNoNumber);
        notes.Insert(new TStaticText(new TRect(2, 2, 20, 4), "Inactive window"));
        DeskTop!.Insert(notes);

        Main = new TDialog(new TRect(3, 1, 53, 20), DialogTitle);
        Input = new TInputLine(new TRect(11, 2, 40, 3), 40) { Data = "initial" };
        Main.Insert(Input);
        Main.Insert(new TLabel(new TRect(2, 2, 10, 3), "~N~ame", Input));
        Boxes = new TCheckBoxes(new TRect(3, 4, 24, 7),
            new TSItem("~B~old", new TSItem("~I~talic", new TSItem("~U~nderline", null))));
        Main.Insert(Boxes);
        Bar = new TScrollBar(new TRect(30, 8, 31, 13));
        Main.Insert(Bar);
        List = new TListBox(new TRect(3, 8, 30, 13), 1, Bar);
        var items = new TStringCollection();
        foreach (string s in new[] { "alpha", "beta", "gamma", "delta", "epsilon", "zeta", "eta", "theta", "iota" }) items.Insert(s);
        List.NewList(items);
        Main.Insert(List);
        Apply = new TButton(new TRect(3, 15, 17, 17), "~A~pply", CmApply, ButtonConstants.bfNormal);
        Main.Insert(Apply);
        Open = new TButton(new TRect(18, 15, 32, 17), "~O~pen", CmOpen, ButtonConstants.bfNormal);
        Main.Insert(Open);
        Locked = new TButton(new TRect(33, 15, 47, 17), LockedCaption, CmLocked, ButtonConstants.bfNormal);
        Main.Insert(Locked);
        Main.SelectNext(false);
        DeskTop.Insert(Main);
    }

    public override TMenuBar InitMenuBar(TRect r)
    {
        r.b.y = r.a.y + 1;
        return new TMenuBar(r,
            new TSubMenu("~F~ile", Keys.kbAltF) +
                new TMenuItem("E~x~it", Views.cmQuit, Keys.kbAltX, Views.hcNoContext, "Alt+X") +
            new TSubMenu("~P~robe", Keys.kbAltP) +
                new TMenuItem("~O~pen", CmOpen, Keys.kbNoKey));
    }

    public override TStatusLine InitStatusLine(TRect r)
    {
        r.a.y = r.b.y - 1;
        return new TStatusLine(r, new TStatusDef(0, 0xFFFF) + new TStatusItem("~Alt+X~ Exit", Keys.kbAltX, Views.cmQuit));
    }

    public override void HandleEvent(ref TEvent ev)
    {
        base.HandleEvent(ref ev);
        if (ev.What != Events.evCommand) return;
        switch (ev.message.command)
        {
            case CmApply: ApplyCount++; ClearEvent(ref ev); break;
            case CmLocked: LockedCount++; ClearEvent(ref ev); break;
            case CmOpen: ClearEvent(ref ev); RunModal(); break;
        }
    }

    private void RunModal()
    {
        var dialog = new TDialog(new TRect(22, 6, 58, 14), "Modal");
        dialog.Insert(new TStaticText(new TRect(3, 2, 33, 3), "Opened with ExecView"));
        dialog.Insert(new TButton(new TRect(12, 5, 24, 7), "O~K~", Views.cmOK, ButtonConstants.bfDefault));
        dialog.SelectNext(false);
        Modal = dialog;
        ModalCount++;
        try { ModalResult = DeskTop!.ExecView(dialog); }
        finally { Modal = null; dialog.ShutDown(); }
    }

    // Short waits: the probe's steps and the frame read-back are both advanced by the passes of this loop.
    protected override int GetIdleWaitTimeout() => 1;

    public override void Idle()
    {
        base.Idle();
        Step?.Invoke();
    }
}
