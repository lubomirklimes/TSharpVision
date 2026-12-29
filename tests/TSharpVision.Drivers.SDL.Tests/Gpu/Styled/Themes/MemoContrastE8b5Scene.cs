using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>TV20e-8b-5 fixture: a settings dialog with a stock memo, an input line, check boxes, a list and buttons.</summary>
internal sealed class MemoContrastE8b5Scene : IDisposable
{
    /// <summary>The themes of the phase; TV20-R3d: with the fixture themes, and the Atari ones while they are there.</summary>
    public static readonly string[] Themes =
    [
        "modern-light", "modern-dark", PackagedThemes.ComputerId, PackagedThemes.LinedId, .. AtariAssets.Among("atari-8", "atari-st-gem"),
        "fixture-bevel", "fixture-lights", "fixture-lights-dark",
    ];

    /// <summary>Line 0 is normal text and line 1 is selected; a full block shows the exact ink, the blank after it the paper.</summary>
    public const string Text = "\u2588 normal memo text\n\u2588 selected memo text\nthird line\nfourth line";

    private readonly VisualClosureE6bScene _host = new();
    public readonly TDialog Dialog = new(new TRect(0, 0, 64, 21), "Emulator settings");
    public readonly TInputLine Input = new(new TRect(16, 2, 60, 3), 64);
    public readonly TListBox List;
    public readonly TMemo Memo;

    public MemoContrastE8b5Scene(Func<TRect, TMemo>? memo = null)
    {
        Input.SetData("roms/atarixl.rom");
        Dialog.Insert(new TLabel(new TRect(2, 2, 15, 3), "~R~OM file", Input));
        Dialog.Insert(Input);
        Dialog.Insert(new TCheckBoxes(new TRect(2, 4, 28, 7),
            new TSItem("~B~ASIC", new TSItem("~S~tereo", new TSItem("~T~urbo", null)))));
        var bar = new TScrollBar(new TRect(59, 4, 60, 7));
        Dialog.Insert(bar);
        List = new TListBox(new TRect(30, 4, 59, 7), 1, bar);
        Dialog.Insert(List);
        var items = new TStringCollection();
        foreach (string s in new[] { "Atari 400", "Atari 800XL", "Atari 130XE" }) items.Insert(s);
        List.NewList(items);
        var vertical = new TScrollBar(new TRect(59, 9, 60, 15));
        Dialog.Insert(vertical);
        var bounds = new TRect(3, 9, 59, 15);
        Memo = memo?.Invoke(bounds) ?? new TMemo(bounds, null, vertical, null, 2048);
        Dialog.Insert(Memo);
        Dialog.Insert(new TButton(new TRect(36, 17, 46, 19), "O~K~", Views.cmOK, ButtonConstants.bfDefault));
        Dialog.Insert(new TButton(new TRect(48, 17, 60, 19), "Cancel", Views.cmCancel, ButtonConstants.bfNormal));
        _host.Show(Dialog);
        SetText(Text);
        Memo.Select();
        Redraw();
    }

    public ScreenBuffer Screen => _host.Screen;

    public SemanticSnapshot Capture() => _host.Capture();

    public (int X, int Y, ushort Type) Caret() => _host.Caret();

    public void Redraw() => _host.App.Redraw();

    public void Key(ushort key) => _host.Key(key);

    public void SetText(string text)
    {
        var data = new TMemoData(2048) { length = (uint)text.Length };
        text.CopyTo(0, data.buffer, 0, text.Length);
        Memo.SetData(data);
        Redraw();
    }

    /// <summary>Selects the whole second line, its line break included.</summary>
    public void SelectSecondLine()
    {
        uint start = (uint)Text.IndexOf('\n') + 1;
        Memo.SetSelect(start, (uint)Text.IndexOf('\n', (int)start) + 1, false);
        Redraw();
    }

    public TPoint At(int x, int y) => Memo.MakeGlobal(new TPoint(x, y));

    public static StyledTheme Theme(string id) => StyledTheme.FromId(id) ?? PackagedThemes.Get(id);

    public void Dispose() => _host.Dispose();
}
