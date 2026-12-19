using TSharpVision.FontDesigner.HelpSystem;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.FontDesigner.Views;

/// <summary>What is on the desktop while there is no document: the three ways to begin, and the guide.</summary>
internal sealed class WelcomeWindow : TDialog
{
    public const int Width = 68, Height = 18;

    private const int ButtonRight = 24, TextLeft = 26;

    public WelcomeWindow() : base(new TRect(0, 0, Width, Height), "Font Designer - Welcome")
    {
        options |= Tv.ofCentered;
        flags = Tv.wfMove;
        helpCtx = HelpTopics.GettingStarted;
        Insert(new TStaticText(new TRect(3, 2, Width - 3, 3), "Create, import and combine bitmap fonts (.tvf)."));
        NewFont = Row(4, "~N~ew Font", Cmd.New, "Choose a cell size and draw the glyphs.", isDefault: true);
        ImportFont = Row(7, "~I~mport Font", Cmd.Import, "Convert a font or bitmap, with preview.");
        OpenTvf = Row(10, "~O~pen TVF", Cmd.Open, "Continue editing a saved .tvf font.");
        Guide = Row(13, "~G~etting Started", Cmd.GettingStarted, "Seven short tasks, up to a theme.");
        Insert(new TStaticText(new TRect(3, 16, Width - 3, 17), "Tab chooses, Enter runs. F1 Help, F10 menu, Alt+X exit."));
        NewFont.Select();
    }

    public TButton NewFont { get; }

    public TButton ImportFont { get; }

    public TButton OpenTvf { get; }

    public TButton Guide { get; }

    // Centered at every size of the desktop: there is nothing beside it to make room for.
    public override void CalcBounds(ref TRect bounds, TPoint delta)
    {
        TPoint room = owner?.size ?? size;
        int left = Math.Max(0, (room.x - size.x) / 2), top = Math.Max(0, (room.y - size.y) / 2);
        bounds = new TRect(left, top, left + size.x, top + size.y);
    }

    private TButton Row(int y, string title, ushort command, string meaning, bool isDefault = false)
    {
        var button = new TButton(new TRect(3, y, ButtonRight, y + 2), title, command,
            isDefault ? ButtonConstants.bfDefault : ButtonConstants.bfNormal);
        Insert(button);
        Insert(new TStaticText(new TRect(TextLeft, y, Width - 2, y + 1), meaning));
        return button;
    }
}
