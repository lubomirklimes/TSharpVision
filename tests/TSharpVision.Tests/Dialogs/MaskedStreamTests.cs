using System.Text;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.Tests.Dialogs;

/// <summary>A line that is or was masked is written to a stream without its text.</summary>
[Collection("NonParallel")]
public sealed class MaskedStreamTests : IDisposable
{
    private const string Canary = "canary-Přístup-7391";
    private readonly DriverScope _driver = new();

    public void Dispose() => _driver.Dispose();

    private static TInputLine Line(string text)
    {
        var line = new TInputLine(new TRect(1, 1, 12, 2), 41);
        line.SetData(text);
        line.CurPos = text.Length;
        line.FirstPos = Math.Max(0, text.Length - 9);
        line.SelStart = 0;
        line.SelEnd = text.Length;
        return line;
    }

    private static byte[] Write(TView view)
    {
        using var stream = new MemoryStream();
        new Opstream(stream).WritePointer(view).Flush();
        return stream.ToArray();
    }

    private static TInputLine Read(byte[] bytes) => (TInputLine)new Ipstream(new MemoryStream(bytes)).ReadPointer()!;

    private static bool Holds(byte[] bytes, string text) => bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(text)) >= 0
        || bytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes(text)) >= 0 || bytes.AsSpan().IndexOf(Encoding.ASCII.GetBytes(text[..6])) >= 0;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheTextIsLeftOut(bool shownAgain)
    {
        TInputLine line = Line(Canary);
        line.PasswordChar = '*';
        if (shownAgain) line.PasswordChar = null;

        byte[] bytes = Write(line);

        Assert.False(Holds(bytes, Canary));
        Assert.Equal(Canary, line.Data);                 // the line itself is not changed
        Assert.Equal(Canary.Length, line.SelEnd);
        TInputLine copy = Read(bytes);
        Assert.Equal(("", 0, 0, 0, 0, line.MaxLen), (copy.Data, copy.CurPos, copy.FirstPos, copy.SelStart, copy.SelEnd, copy.MaxLen));
        Assert.Equal(line.GetBounds(), copy.GetBounds());
        TInputLine empty = Line("");
        Assert.Equal(Write(empty), bytes);               // not even its length: the bytes are those of an empty line
    }

    [Fact]
    public void TheCaretOfADrawnLineIsLeftOut()
    {
        var app = new TProgram();
        try
        {
            var dialog = new TDialog(new TRect(1, 1, 50, 10), "T");
            var line = new TInputLine(new TRect(2, 2, 40, 3), 60) { PasswordChar = '*' };
            dialog.Insert(line);
            app.DeskTop!.Insert(dialog);
            line.Select();
            byte[] empty = Write(line);
            line.SetData(Canary);
            line.SelectAll(true);
            line.DrawView();
            int column = line.cursor.x;
            Assert.True(column > Canary.Length - 1);
            Assert.Equal(empty, Write(line));
            Assert.Equal(column, line.cursor.x);
        }
        finally { app.ShutDown(); }
    }

    [Fact]
    public void AnOrdinaryLineIsWrittenAsBefore()
    {
        byte[] bytes = Write(Line(Canary));
        Assert.True(Holds(bytes, Canary[..6]));
        TInputLine copy = Read(bytes);
        Assert.Equal((Canary, Canary.Length), (copy.Data, copy.SelEnd));
    }

    [Fact]
    public void AStreamThatHoldsTheTextIsStillRead()
    {
        // What an earlier version wrote for a masked line: the same as for an ordinary one.
        TInputLine copy = Read(Write(Line(Canary)));
        copy.PasswordChar = '*';
        Assert.Equal(Canary, copy.Data);
        Assert.False(Holds(Write(copy), Canary));        // and from now on it is not passed on
    }
}
