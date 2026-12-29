using System.Buffers.Binary;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.Import;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests;

/// <summary>TV20e-8d-4c: detection, interpretations and isolated import jobs, on synthetic and licensed files.</summary>
public sealed class ImportPipelineTests
{
    private static readonly ImportRegistry s_registry = ImportRegistry.CreateDefault();

    private static string OutlineFile => Synthetic.Outline;

    private static Detection Detect(string name, byte[] bytes, bool compatibility = false) =>
        ImportRegistry.CreateDefault(compatibility).Detect(FontSource.Of(name, bytes));

    private static async Task<ImportOutcome> ImportOne(FontSource source, ImportRequest request, ImportRegistry? registry = null) =>
        (await (registry ?? s_registry).RunAsync(source, [request], CancellationToken.None))[0];

    // ── Detection ────────────────────────────────────────────────────────────

    [Fact]
    public void A_signature_is_certain_and_suppresses_the_raw_guesses()
    {
        byte[] tvf = Synthetic.Font().ToArray();
        Detection found = Detect("font.tvf", tvf);
        Assert.Equal(["tvf", RawFormatImporter.ManualKey], found.Candidates.Select(c => c.Key));
        Assert.Equal(ImportConfidence.Certain, found.Candidates[0].Confidence);
        Assert.Equal(ImportConfidence.Manual, found.Candidates[1].Confidence);
        Assert.Empty(found.Notes);

        // Padded to a size that a raw layout fits: the signature still wins.
        byte[] padded = [.. tvf, .. new byte[1024 - tvf.Length]];
        Assert.DoesNotContain(Detect("font.bin", padded).Candidates, c => c.Confidence == ImportConfidence.Possible);

        Detection outline = Detect("font.ttf", File.ReadAllBytes(OutlineFile));
        Assert.Equal(["outline", RawFormatImporter.ManualKey], outline.Candidates.Select(c => c.Key));
        Assert.Equal(ImportConfidence.Certain, outline.Candidates[0].Confidence);
    }

    [Theory]
    [InlineData(1024, "raw:8x8x128")]
    [InlineData(2048, "raw:8x8x256,raw:8x16x128")]
    [InlineData(4096, "raw:8x16x256,raw:16x16x128,raw:8x8x512")]
    [InlineData(1536, "raw:8x12x128,raw:8x16x96")]
    public void A_size_gives_possible_layouts_and_never_more(int length, string expected)
    {
        ImportCandidate[] guesses = [.. Detect("data.bin", Synthetic.Noise(length)).Candidates.Where(c => c.Key != RawFormatImporter.ManualKey)];
        Assert.Equal(expected.Split(','), guesses.Select(c => c.Key));
        Assert.All(guesses, c =>
        {
            Assert.Equal(ImportConfidence.Possible, c.Confidence);
            Assert.Contains("does not prove", c.Reason);
            Assert.NotEmpty(c.Warnings);
        });
    }

    [Fact]
    public void A_narrow_layout_is_offered_only_with_clear_padding_bits()
    {
        byte[] rows = Synthetic.Rows(6, 6, 256);
        Assert.Contains(Detect("data", rows).Candidates, c => c.Key == "raw:6x6x256");
        rows[40] |= 2;
        Assert.DoesNotContain(Detect("data", rows).Candidates, c => c.Key == "raw:6x6x256");
    }

    [Fact]
    public void The_order_is_the_same_each_time_and_the_surer_come_first()
    {
        byte[] bytes = Synthetic.Noise(4096);
        string[] first = [.. Detect("a.bin", bytes, true).Candidates.Select(c => c.Key)];
        for (int i = 0; i < 20; i++) Assert.Equal(first, Detect("a.bin", bytes, true).Candidates.Select(c => c.Key));

        ImportConfidence[] ranks = [.. Detect("a.bin", bytes, true).Candidates.Select(c => c.Confidence)];
        Assert.Equal(ranks.Order(), ranks);
        Assert.Equal(first.Length, first.Distinct().Count());
    }

    [Fact]
    public void An_extension_is_a_hint_and_never_the_proof()
    {
        Detection misnamed = Detect("picture.bin", File.ReadAllBytes(OutlineFile));
        Assert.Equal("outline", misnamed.Candidates[0].Key);
        Assert.Contains(misnamed.Candidates[0].Warnings, w => w.Contains("content decides"));

        Detection renamed = Detect("font.bin", Synthetic.Font().ToArray());
        Assert.Contains(renamed.Candidates[0].Warnings, w => w.Contains("content decides"));

        foreach (string name in new[] { "fake.ttf", "fake.otf", "fake.tvf" })
        {
            Detection fake = Detect(name, Synthetic.Noise(1024));
            Assert.DoesNotContain(fake.Candidates, c => c.Confidence is ImportConfidence.Certain or ImportConfidence.Likely);
            Assert.Contains(fake.Notes, n => n.Contains("signature"));
        }
    }

    [Fact]
    public async Task Corrupt_and_truncated_signed_files_lose_certainty_and_fail_alone()
    {
        byte[] tvf = Synthetic.Font().ToArray();
        byte[] newer = (byte[])tvf.Clone();
        BinaryPrimitives.WriteUInt16LittleEndian(newer.AsSpan(4), 2);
        byte[] ttf = File.ReadAllBytes(OutlineFile);

        foreach ((string name, byte[] bytes) in new[]
                 {
                     ("cut.tvf", tvf[..^3]), ("magic.tvf", tvf[..5]), ("newer.tvf", newer), ("cut.ttf", ttf[..200]),
                     ("head.ttf", ttf[..12]), ("magic.ttf", ttf[..4]), ("tiny.ttc", "ttcf"u8.ToArray()),
                 })
        {
            FontSource source = FontSource.Of(name, bytes);
            Detection found = s_registry.Detect(source);
            ImportCandidate signed = found.Candidates[0];
            Assert.Equal(ImportConfidence.Likely, signed.Confidence);
            Assert.NotEmpty(signed.Warnings);
            Assert.DoesNotContain(found.Notes, n => n.Contains("could not examine"));

            ImportOutcome outcome = await ImportOne(source, new ImportRequest(signed));
            Assert.Null(outcome.Result);
            Assert.False(string.IsNullOrEmpty(outcome.Error), name);
        }

        byte[] flipped = (byte[])tvf.Clone();
        flipped[^1] ^= 1;
        FontSource damaged = FontSource.Of("flipped.tvf", flipped);
        Assert.Contains("CRC", (await ImportOne(damaged, new ImportRequest(s_registry.Detect(damaged).Candidates[0]))).Error);
    }

    [Fact]
    public void Formats_without_an_importer_are_named_and_not_guessed_as_bitmaps()
    {
        (string Name, byte[] Head)[] formats =
        [
            ("WOFF", [.. "wOFF"u8]),
            ("program", [.. "MZ"u8]),
        ];
        foreach ((string name, byte[] head) in formats)
        {
            Detection found = Detect("file.bin", [.. head, .. new byte[1024 - head.Length]]);
            Assert.Equal([RawFormatImporter.ManualKey], found.Candidates.Select(c => c.Key));
            Assert.Contains(found.Notes, n => n.Contains(name));
        }

        // Since R1e.5 these have importers of their own: they are offered as themselves, never guessed as raw bitmaps.
        (string Name, string Key, byte[] Head)[] own =
        [
            ("PNG", "atlas:manual", [0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10]),
            ("BDF", "bdf", [.. "STARTFONT 2.1\n"u8]),
            ("PSF version 2", "psf", [0x72, 0xB5, 0x4A, 0x86]),
            ("PSF version 1", "psf", [0x36, 0x04, 0, 2]),
        ];
        foreach ((string name, string key, byte[] head) in own)
        {
            Detection found = Detect("file.bin", [.. head, .. new byte[1024 - head.Length]]);
            Assert.Equal([key, RawFormatImporter.ManualKey], found.Candidates.Select(c => c.Key));
            Assert.Contains(found.Notes, n => n.Contains(name));
        }

        Detection text = Detect("readme", [.. Enumerable.Repeat((byte)'a', 1024)]);
        Assert.Equal([RawFormatImporter.ManualKey], text.Candidates.Select(c => c.Key));
        Assert.Contains(text.Notes, n => n.Contains("text"));
    }

    [Fact]
    public void An_empty_file_has_no_candidates_and_says_why()
    {
        Detection found = Detect("empty.bin", [], compatibility: true);
        Assert.Empty(found.Candidates);
        Assert.Contains(found.Notes, n => n.Contains("empty"));
    }

    [Fact]
    public void Sources_are_bounded_snapshots()
    {
        using var work = new Workspace();
        string path = work.File("rows.bin", Synthetic.Rows(8, 8, 128));
        byte[] first = File.ReadAllBytes(path);
        FontSource source = FontSource.Read(path);
        File.WriteAllBytes(path, new byte[7]);
        Assert.Equal(first, source.Bytes);

        string large = work.At("large.bin");
        using (FileStream stream = File.Create(large)) stream.SetLength(FontSource.MaxBytes + 1L);
        Assert.Contains("larger", Assert.Throws<FontImportException>(() => FontSource.Read(large)).Message);
        Assert.Throws<FontImportException>(() => FontSource.Read(work.At("missing.bin")));

        Detection tooLargeForRaw = Detect("big.bin", new byte[TvfFormat.MaxFileBytes + 1]);
        Assert.Empty(tooLargeForRaw.Candidates);
        Assert.Contains(tooLargeForRaw.Notes, n => n.Contains("16 MiB"));
    }

    [Fact]
    public void The_generic_path_names_no_platform_and_the_profiles_are_asked_for()
    {
        string[] banned = ["atari", "capek", "čapek", "tos ", "antic", "gem "];
        foreach (int length in new[] { 1024, 1536, 2048, 4096 })
        {
            Detection generic = Detect("data.fnt", new byte[length]);
            string shown = string.Join('\n', generic.Candidates.SelectMany(c => (string[])[c.Key, c.Title, c.Reason, .. c.Warnings]));
            foreach (string word in banned) Assert.DoesNotContain(word, shown, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(generic.Candidates, c => c.ImporterId.StartsWith("compat:", StringComparison.Ordinal));
        }
        string[] asked = [.. Detect("data.fnt", new byte[1024], true).Candidates.Select(c => c.Key)];
        Assert.Superset(new HashSet<string> { "compat:atari8", "compat:capek21", "compat:gemform" }, asked.ToHashSet());
    }

    // ── Importing ────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_failing_detector_and_a_failing_importer_cost_only_themselves()
    {
        var registry = new ImportRegistry(
            [new ThrowingDetector(), new RawFormatImporter()],
            [new RawFormatImporter(), new FakeImporter("broken", (_, _) => throw new InvalidOperationException("broken on purpose"))]);
        FontSource source = FontSource.Of("data", Synthetic.Rows(8, 8, 128));

        Detection found = registry.Detect(source);
        Assert.Contains(found.Notes, n => n.Contains("detector on purpose"));
        ImportCandidate good = found.Candidates[0];

        IReadOnlyList<ImportOutcome> outcomes = await registry.RunAsync(source,
            [new(good with { ImporterId = "broken" }), new(good), new(good with { ImporterId = "unknown" })], CancellationToken.None);
        Assert.Contains("broken on purpose", outcomes[0].Error);
        Assert.Equal(128, outcomes[1].Result!.Font.Glyphs.Count);
        Assert.Contains("unknown", outcomes[2].Error);
    }

    [Fact]
    public async Task Jobs_are_bounded_and_their_order_is_that_of_the_requests()
    {
        const int limit = 3, count = 10;
        int running = 0, most = 0;
        var importer = new FakeImporter("fake", (settings, cancel) =>
        {
            int now = Interlocked.Increment(ref running);
            int seen;
            while (now > (seen = Volatile.Read(ref most)) && Interlocked.CompareExchange(ref most, now, seen) != seen) { }
            Thread.Sleep(10 + (count - settings.Shape.Count) * 5); // the later requests finish sooner
            Interlocked.Decrement(ref running);
            return Synthetic.Font(count: settings.Shape.Count);
        });
        var registry = new ImportRegistry([], [importer], limit);
        ImportCandidate candidate = Candidate("fake");
        ImportRequest[] requests =
            [.. Enumerable.Range(1, count).Select(i => new ImportRequest(candidate, new ImportSettings(new ImportShape(8, 8, i, 7))))];
        var finished = new System.Collections.Concurrent.ConcurrentBag<int>();

        IReadOnlyList<ImportOutcome> outcomes = await registry.RunAsync(FontSource.Of("x", [1]), requests, CancellationToken.None,
            (index, _) => finished.Add(index));

        Assert.Equal(Enumerable.Range(1, count), outcomes.Select(o => o.Result!.Font.Glyphs.Count));
        Assert.Equal(Enumerable.Range(0, count), finished.Order());
        Assert.InRange(most, 1, limit);
    }

    [Fact]
    public async Task Cancellation_ends_running_and_waiting_jobs_without_losing_finished_ones()
    {
        using var entered = new ManualResetEventSlim();
        using var cancel = new CancellationTokenSource();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var registry = new ImportRegistry([],
        [
            new FakeImporter("quick", (_, _) => Synthetic.Font()),
            new FakeImporter("slow", (_, token) =>
            {
                entered.Set();
                token.WaitHandle.WaitOne(TimeSpan.FromSeconds(20));
                token.ThrowIfCancellationRequested();
                return Synthetic.Font();
            }),
        ], parallelJobs: 2);

        Task<IReadOnlyList<ImportOutcome>> all = registry.RunAsync(FontSource.Of("x", [1]),
            [new(Candidate("quick")), new(Candidate("slow"))], cancel.Token,
            (index, _) =>
            {
                if (index == 0) done.SetResult();
            });
        await done.Task.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.True(await Task.Run(() => entered.Wait(TimeSpan.FromSeconds(20))));
        cancel.Cancel();

        IReadOnlyList<ImportOutcome> outcomes = await all.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.NotNull(outcomes[0].Result);
        Assert.True(outcomes[1].Canceled);

        IReadOnlyList<ImportOutcome> never = await registry.RunAsync(FontSource.Of("x", [1]), [new(Candidate("quick"))], cancel.Token);
        Assert.True(never[0].Canceled);
    }

    [Fact]
    public async Task An_import_keeps_every_mapping_and_records_its_provenance()
    {
        TvfFont font = FontEdits.MapScalar(FontEdits.MapScalar(Synthetic.Font(), 'A', 2), 'Α', 2);
        font = FontEdits.MapCode(FontEdits.AddMap(font, "raw"), "raw", 9, 3);
        byte[] bytes = font.ToArray();
        FontSource source = FontSource.Of("working.tvf", bytes);

        ImportOutcome outcome = await ImportOne(source, new ImportRequest(s_registry.Detect(source).Candidates[0]));

        Assert.Equal(bytes, outcome.Result!.Font.ToArray());
        ImportProvenance provenance = outcome.Provenance!;
        Assert.Equal(("working.tvf", "tvf", ImportConfidence.Certain, 8, 8, 4),
            (provenance.FileName, provenance.ImporterId, provenance.Confidence, provenance.Width, provenance.Height, provenance.Glyphs));
    }

    [Theory]
    [InlineData(8, 8, 0, false, false)]
    [InlineData(8, 8, 13, false, false)]
    [InlineData(12, 5, 4, false, true)]
    [InlineData(5, 7, 0, true, false)]
    [InlineData(6, 6, 3, true, true)]
    [InlineData(16, 3, 1, false, true)]
    public async Task Raw_options_read_offset_layout_and_bit_order(int width, int height, int offset, bool byRow, bool lowBitLeft)
    {
        const int count = 10;
        TvfFont expected = Synthetic.Font(width, height, count);
        int stride = byRow ? (width * count + 7) / 8 : (width + 7) / 8;
        var data = new byte[offset + stride * height * (byRow ? 1 : count)];
        foreach ((int id, TvfGlyph glyph) in expected.Glyphs)
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    if (!glyph[x, y]) continue;
                    int bit = byRow ? id * width + x : x;
                    int row = byRow ? y : id * height + y;
                    data[offset + row * stride + bit / 8] |= (byte)(lowBitLeft ? 1 << (bit % 8) : 0x80 >> (bit % 8));
                }

        FontSource source = FontSource.Of("extracted.bin", data);
        var settings = new ImportSettings(new ImportShape(width, height, count, height))
        {
            Offset = offset,
            Layout = byRow ? ImportLayout.GemForm : ImportLayout.Rows,
            BitOrder = lowBitLeft ? BitOrder.LeastSignificantFirst : BitOrder.MostSignificantFirst,
        };
        ImportOutcome outcome = await ImportOne(source, new ImportRequest(Manual(source), settings));

        Assert.Null(outcome.Error);
        TvfFont font = outcome.Result!.Font;
        Assert.Equal(expected.Glyphs, font.Glyphs);
        Assert.Empty(font.Unicode);
        Assert.Equal([BitmapImport.RawMap], font.LegacyMaps.Keys);
        Assert.Contains("extracted.bin", font.Metadata.Source);
        Assert.Equal(data, source.Bytes);
    }

    [Fact]
    public async Task Raw_settings_count_what_fits_and_report_a_tail_or_refuse()
    {
        FontSource source = FontSource.Of("data", [.. Synthetic.Rows(8, 8, 10), 0xAA, 0x55, 0x99]);
        ImportCandidate manual = Manual(source);

        ImportOutcome all = await ImportOne(source, new ImportRequest(manual));
        Assert.Equal(10, all.Result!.Font.Glyphs.Count);
        Assert.Contains(all.Result.Notes, n => n.Contains("3 bytes"));

        ImportSettings start = manual.Defaults;
        ImportSettings[] bad =
        [
            start with { Shape = new ImportShape(0, 8, 0, 7) },
            start with { Shape = new ImportShape(65, 8, 0, 7) },
            start with { Shape = new ImportShape(8, 8, 11, 7) },
            start with { Shape = new ImportShape(8, 8, 0, 9) },
            start with { Shape = new ImportShape(64, 64, int.MaxValue, 60) },
            start with { Offset = 83 },
            start with { Offset = 80 },
            start with { Offset = -1 },
            start with { Offset = int.MaxValue },
        ];
        foreach (ImportSettings settings in bad)
            Assert.NotNull((await ImportOne(source, new ImportRequest(manual, settings))).Error);
    }

    [Fact]
    public async Task An_outline_job_converts_on_a_worker_and_several_at_once_agree()
    {
        FontSource source = FontSource.Read(OutlineFile);
        ImportCandidate outline = s_registry.Detect(source).Candidates[0];
        var settings = new ImportSettings(new ImportShape(8, 16, 0, 13)) { Ranges = "41-5A" };

        IReadOnlyList<ImportOutcome> outcomes = await s_registry.RunAsync(source,
            [new(outline, settings), new(outline, settings), new(outline, settings with { PointSize = 12 })], CancellationToken.None);

        Assert.All(outcomes, o => Assert.Null(o.Error));
        Assert.Equal(26, outcomes[0].Result!.Font.Unicode.Count);
        Assert.Equal(outcomes[0].Result!.Font.ToArray(), outcomes[1].Result!.Font.ToArray());
        Assert.Contains("clipped", outcomes[0].Result!.Notes[0]);
        Assert.Contains("fixture-outline.ttf", outcomes[0].Result!.Font.Metadata.Source);
    }

    [Theory]
    [InlineData("atari8")]
    [InlineData("capek21")]
    [InlineData("tos6x6")]
    [InlineData("tos8x8")]
    [InlineData("tos8x16")]
    public async Task A_compatibility_candidate_is_exactly_the_profile(string id)
    {
        ImportProfile profile = ImportProfile.Find(id)!;
        ImportShape shape = profile.Shape;
        byte[] bytes = Synthetic.Rows(shape.Width, shape.Height, shape.Count);
        FontSource source = FontSource.Of("set.fnt", bytes);
        ImportRegistry registry = ImportRegistry.CreateDefault(compatibility: true);
        ImportCandidate candidate = registry.Detect(source).Candidates.Single(c => c.Key == $"compat:{id}");

        ImportOutcome outcome = await ImportOne(source, new ImportRequest(candidate), registry);

        Assert.Equal(BitmapImport.Import(profile, bytes, shape, "set.fnt").ToArray(), outcome.Result!.Font.ToArray());
    }

    private static ImportCandidate Manual(FontSource source) =>
        s_registry.Detect(source).Candidates.Single(c => c.Key == RawFormatImporter.ManualKey);

    private static ImportCandidate Candidate(string importer) =>
        new(importer, importer, importer, ImportConfidence.Possible, "test", ImportOptionSet.None,
            new ImportSettings(new ImportShape(8, 8, 1, 7)), []);

    private sealed class ThrowingDetector : IFontDetector
    {
        public string Name => "Throwing";

        public Detection Detect(FontSource source) => throw new InvalidOperationException("detector on purpose");
    }

    private sealed class FakeImporter(string id, Func<ImportSettings, CancellationToken, TvfFont> make) : IFontImporter
    {
        public string Id => id;

        public ImportedFont Import(FontSource source, ImportSettings settings, CancellationToken cancel) => new(make(settings, cancel), []);
    }
}
