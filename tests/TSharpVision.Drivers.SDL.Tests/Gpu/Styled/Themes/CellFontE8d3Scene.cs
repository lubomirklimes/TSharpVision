using TSharpVision.Constants;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-8d-3: stock views whose content is cells (input lines, a memo, an editor, a list, scroll bars, raw text) beside
/// those of the UI text path, on 100x30 (the most that a capture holds at density 2).
/// </summary>
internal sealed class CellFontE8d3Scene : IDisposable
{
    public const ushort Columns = 100, Rows = 30;

    public static readonly string[] Samples =
    [
        "ABCDEFGHIJKLMNOPQRSTUVWXYZ 0O 1Il",
        "abcdefghijklmnopqrstuvwxyz 0123456789",
        "!\"#$%&'()*+,-./:;<=>?@[\\]^_`{|}~",
        "Příliš žluťoučký kůň ÁČĎÉĚÍŇÓŘŠŤÚŮÝŽ",
        "┌─┬─┐ ╔═╦═╗ ░▒▓█ ▄▀▌▐ ►◄▲▼ ↑↓ •√",
        "│ │ │ ╚═╩═╝ ╭─╮ Ω ≈ “x” … – \u0E01 \uE123",
    ];

    public readonly ModernDialogScene Root = new(Columns, Rows);
    public readonly TDialog Dialog;
    public readonly TInputLine Input;
    public readonly TInputLine Disabled;
    public readonly TMemo Memo;
    public readonly TListBox List;
    public readonly TWindow EditWindow;
    public readonly TEditor Editor;

    public CellFontE8d3Scene()
    {
        TDeskTop desk = Root.App.DeskTop!;

        var samples = new TWindow(new TRect(0, 16, 50, 28), "Glyph samples", 2) { palette = (short)Views.wpBlueWindow };
        samples.Insert(new SampleView(new TRect(1, 1, 49, 11)));
        desk.Insert(samples);

        EditWindow = new TWindow(new TRect(0, 0, 50, 16), "Editor", 1);
        var horizontal = new TScrollBar(new TRect(18, 15, 48, 16));
        var vertical = new TScrollBar(new TRect(49, 1, 50, 15));
        var indicator = new TIndicator(new TRect(2, 15, 17, 16));
        EditWindow.Insert(horizontal);
        EditWindow.Insert(vertical);
        EditWindow.Insert(indicator);
        Editor = new TEditor(new TRect(1, 1, 49, 15), horizontal, vertical, indicator, 4096);
        EditWindow.Insert(Editor);
        Editor.InsertText(string.Join("\n",
            "10 REM ATARI BASIC",
            "20 DIM NAME$(32),A(10)",
            "30 FOR I=0 TO 10:A(I)=I*I:NEXT I",
            "40 IF A(1)<>1 THEN PRINT \"ERROR #1\"",
            "50 OPEN #1,4,0,\"D1:FILE.DAT\"",
            "60 GOSUB 1000:POKE 710,144",
            "{ brace } [bracket] ~tilde~ `tick`",
            "mail@example.org C:\\ATARI\\DOS_25",
            "A selected part of the text, then a long line that runs past the edge",
            "Žluťoučký kůň pěl ďábelské ódy"));
        Editor.SetSelect(Editor.LineStart(Editor.bufLen), Editor.bufLen, false);
        Editor.ScrollTo(0, 0);
        desk.Insert(EditWindow);

        Dialog = new TDialog(new TRect(50, 0, 100, 28), "Cell content");
        Input = new TInputLine(new TRect(14, 2, 47, 3), 80) { Data = "D1:GAME*.XEX @#$ {0O 1I}" };
        Dialog.Insert(Input);
        Dialog.Insert(new TLabel(new TRect(2, 2, 13, 3), "~F~ile", Input));
        Disabled = new TInputLine(new TRect(14, 4, 47, 5), 80) { Data = "Disabled field 1024 KB" };
        Dialog.Insert(Disabled);
        Dialog.Insert(new TLabel(new TRect(2, 4, 13, 5), "Cartridge", Disabled));
        Disabled.SetState(Views.sfDisabled, true);

        var memoBar = new TScrollBar(new TRect(46, 7, 47, 12));
        Dialog.Insert(memoBar);
        Memo = new TMemo(new TRect(3, 7, 46, 12), null, memoBar, null, 1024);
        Dialog.Insert(Memo);
        Dialog.Insert(new TLabel(new TRect(2, 6, 13, 7), "~N~otes", Memo));
        Memo.InsertText("Line one of the memo\nSelected words here\nA longer line of the memo that does not fit\n"
            + "4: POKE 712,0\n5: RUN\n6: after scrolling\n7: last line");
        Memo.SetSelect(Memo.LineStart(Memo.bufLen), Memo.bufLen, false);
        Memo.ScrollTo(0, 2); // scrolled, with the selection in view

        var listBar = new TScrollBar(new TRect(46, 14, 47, 19));
        Dialog.Insert(listBar);
        List = new TListBox(new TRect(3, 14, 46, 19), 1, listBar);
        var files = new TStringCollection();
        foreach (string name in new[] { "AUTORUN.SYS   037", "BASIC.ROM     008K", "DOS.SYS       039",
                     "DUP.SYS       042", "GAME{1}.XEX   064", "readme.txt    002", "Žába.txt      001" })
            files.Insert(name);
        List.NewList(files);
        List.FocusItem(2);
        Dialog.Insert(List);
        Dialog.Insert(new TLabel(new TRect(2, 13, 13, 14), "~D~irectory", List));

        var options = new TCheckBoxes(new TRect(3, 20, 25, 22), new TSItem("~S~canlines", new TSItem("S~t~ereo", null)));
        options.value = 1;
        Dialog.Insert(options);
        Dialog.Insert(new TRadioButtons(new TRect(26, 20, 47, 22), new TSItem("800~X~L", new TSItem("130X~E~", null))));
        Dialog.Insert(new TButton(new TRect(3, 24, 15, 26), "O~K~", Views.cmOK, ButtonConstants.bfDefault));
        Dialog.Insert(new TButton(new TRect(16, 24, 30, 26), "Cancel", Views.cmCancel, ButtonConstants.bfNormal));
        desk.Insert(Dialog);
        FocusInput();
    }

    public void FocusInput()
    {
        Dialog.Select();
        Dialog.SetCurrent(Input, TView.selectMode.normalSelect);
        Input.SelectAll(true);
        Root.App.Redraw();
    }

    public void FocusMemo()
    {
        Dialog.Select();
        Dialog.SetCurrent(Memo, TView.selectMode.normalSelect);
        Root.App.Redraw();
    }

    public void FocusEditor()
    {
        EditWindow.Select();
        EditWindow.SetCurrent(Editor, TView.selectMode.normalSelect);
        Root.App.Redraw();
    }

    public void Dispose() => Root.Dispose();

    private sealed class SampleView(TRect bounds) : TView(bounds)
    {
        public override void Draw()
        {
            for (int y = 0; y < size.y; y++)
            {
                var buffer = new TDrawBuffer();
                buffer.moveChar(0, ' ', (ushort)0x1E, size.x);
                if (y < Samples.Length)
                {
                    string text = Samples[y];
                    buffer.moveStr(1, text[..Math.Min(text.Length, size.x - 1)], (ushort)0x1E);
                }
                WriteLine(0, y, size.x, 1, buffer);
            }
        }
    }
}
