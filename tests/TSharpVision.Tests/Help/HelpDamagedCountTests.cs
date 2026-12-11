// Help hardening: a help topic whose paragraph or cross-reference count is damaged to a large positive
// value used to read on past the end of the file for minutes. THelpTopic now rejects counts that cannot fit the rest
// of the file, THelpFile turns the failure into the "no help" topic, and the viewer keeps navigating.
using System.Diagnostics;
using System.IO;
using TSharpVision.Text;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.Tests.Help;

[Collection("NonParallel")]
public sealed class HelpDamagedCountTests : IDisposable
{
    private readonly StreamableRegistryScope _streams = new();
    private readonly TempDirectory _tmp = new();

    public void Dispose()
    {
        _tmp.Dispose();
        _streams.Dispose();
    }

    private string Build(string name)
    {
        THelpFile.RegisterStreamableTypes();
        string path = Path.Combine(_tmp.Path, name);
        var fp = new Fpstream(path);
        var hf = new THelpFile(fp, THelpFile.FormatV2Utf16, LegacyTextEncodings.Latin1);
        void Put(int context, string text, bool link)
        {
            var topic = new THelpTopic();
            foreach (string paragraph in text.Split('\n'))
                topic.AddParagraph(new TParagraph { wrap = false, Text = paragraph + "\n" });
            if (link) topic.AddCrossRef(new TCrossRef { @ref = 2, offset = 0, length = 4 });
            hf.RecordPositionInIndex(context);
            hf.PutTopic(topic);
        }
        Put(2, "Good\nreadable topic", link: false);
        Put(3, "Bad\nthis topic gets a damaged count\nthird paragraph", link: true);
        hf.Flush();
        fp.Close();
        return path;
    }

    [Fact]
    public void Large_positive_counts_anywhere_in_a_topic_fail_fast_as_no_help()
    {
        string path = Build("counts.hlp");
        long position, next;
        using (var probe = new THelpCollection())
        {
            THelpFile file = probe.Open(path);
            position = file.index.Position(3);
            next = file.indexPos;
        }
        byte[] original = File.ReadAllBytes(path);
        using var driver = new DriverScope();
        // 0x7FFFFFFF little-endian at every offset of the damaged topic covers the paragraph count, every paragraph
        // size and wrap field, and the cross-reference count.
        byte[] huge = [0xFF, 0xFF, 0xFF, 0x7F];
        var clock = Stopwatch.StartNew();
        for (long k = position; k + huge.Length <= next; k++)
        {
            byte[] bytes = (byte[])original.Clone();
            huge.CopyTo(bytes, (int)k);
            string damaged = Path.Combine(_tmp.Path, "counts-" + k + ".hlp");
            File.WriteAllBytes(damaged, bytes);
            using var help = new THelpCollection();
            help.Open(damaged);
            _ = help.GetTopic(3);
            var viewer = new THelpViewer(new TRect(0, 0, 50, 10), null, null, help, 3);
            viewer.NavigateTo(2);
            Assert.Contains("readable topic", THelpCollection.PlainText(viewer.topic));
            viewer.GoBack();
        }
        // Each damaged file is rejected by its counts, not by reading to the end: the whole sweep is quick.
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30), $"sweep took {clock.Elapsed}");
    }

    [Fact]
    public void Topic_read_rejects_a_paragraph_count_that_does_not_fit()
    {
        THelpFile.RegisterStreamableTypes();
        using var ms = new MemoryStream();
        // Paragraph count 1,000,000 with nothing after it.
        ms.Write(BitConverter.GetBytes(1_000_000));
        ms.Position = 0;
        var topic = new THelpTopic();
        var stream = new Ipstream(ms) { HelpFormatVersion = THelpFile.FormatV2Utf16 };
        var failure = Assert.Throws<InvalidDataException>(() => topic.Read(stream));
        Assert.Contains("paragraph count", failure.Message);
    }
}
