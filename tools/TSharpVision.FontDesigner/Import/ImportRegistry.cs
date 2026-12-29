using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Import;

/// <summary>
/// The detectors and importers of one wizard. A format is added by writing the two roles and registering them here;
/// the wizard knows no format, only the option sets.
/// </summary>
internal sealed class ImportRegistry
{
    /// <summary>The imports that run at the same time.</summary>
    public const int DefaultParallelJobs = 3;

    private readonly IFontDetector[] _detectors;
    private readonly Dictionary<string, IFontImporter> _importers;

    public ImportRegistry(IEnumerable<IFontDetector> detectors, IEnumerable<IFontImporter> importers,
        int parallelJobs = DefaultParallelJobs)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(parallelJobs, 1);
        _detectors = [.. detectors];
        _importers = importers.ToDictionary(importer => importer.Id, StringComparer.Ordinal);
        ParallelJobs = parallelJobs;
    }

    public int ParallelJobs { get; }

    /// <param name="compatibility">Also the specialized profiles.</param>
    public static ImportRegistry CreateDefault(bool compatibility = false)
    {
        var tvf = new TvfFormatImporter();
        var outline = new OutlineFormatImporter();
        var raw = new RawFormatImporter();
        InterchangeFormatImporter[] interchange =
        [
            new PixelTrueTypeFormatImporter(), new PsfFormatImporter(), new BdfFormatImporter(), new AtlasSidecarFormatImporter(),
            new AtlasFormatImporter(), new RawSidecarFormatImporter(),
        ];
        // The exact interpretations come before their approximations: pixel TrueType before rasterizing it.
        List<IFontDetector> detectors = [tvf, interchange[0], outline, .. interchange[1..], raw];
        List<IFontImporter> importers = [tvf, outline, raw, .. interchange];
        if (compatibility)
        {
            detectors.Add(new CompatibilityFormats());
            importers.AddRange(CompatibilityFormats.Importers());
        }
        return new ImportRegistry(detectors, importers);
    }

    /// <summary>
    /// Every detector's candidates, the surer first and otherwise in the order of registration. A detector that fails
    /// is a note and costs no other candidate. Detection is cheap, so it runs where it is called.
    /// </summary>
    public Detection Detect(FontSource source)
    {
        var found = new List<ImportCandidate>();
        var notes = new List<string>();
        foreach (IFontDetector detector in _detectors)
        {
            try
            {
                Detection seen = detector.Detect(source);
                found.AddRange(seen.Candidates);
                notes.AddRange(seen.Notes);
            }
            catch (Exception ex)
            {
                notes.Add($"The {detector.Name} detector could not examine the file: {ex.Message}");
            }
        }
        return new Detection([.. found.OrderBy(candidate => candidate.Confidence)], notes); // OrderBy is stable
    }

    /// <summary>
    /// Runs the jobs on workers, at most <see cref="ParallelJobs"/> at once. Each fails or is canceled by itself.
    /// The result has the order of <paramref name="requests"/>, whatever finished first.
    /// </summary>
    /// <param name="finished">Called on a worker with the request's index.</param>
    public async Task<IReadOnlyList<ImportOutcome>> RunAsync(FontSource source, IReadOnlyList<ImportRequest> requests,
        CancellationToken cancel, Action<int, ImportOutcome>? finished = null)
    {
        using var slots = new SemaphoreSlim(ParallelJobs);
        Task<ImportOutcome>[] jobs = [.. requests.Select((request, index) => Task.Run(async () =>
        {
            ImportOutcome outcome;
            try
            {
                await slots.WaitAsync(cancel).ConfigureAwait(false);
                try { outcome = RunOne(source, request, cancel); }
                finally { slots.Release(); }
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                outcome = new ImportOutcome(request, null, null, null);
            }
            finished?.Invoke(index, outcome);
            return outcome;
        }, CancellationToken.None))];
        return await Task.WhenAll(jobs).ConfigureAwait(false);
    }

    private ImportOutcome RunOne(FontSource source, ImportRequest request, CancellationToken cancel)
    {
        try
        {
            cancel.ThrowIfCancellationRequested();
            if (!_importers.TryGetValue(request.Candidate.ImporterId, out IFontImporter? importer))
                return Failed($"No importer '{request.Candidate.ImporterId}' is registered.");
            ImportedFont made = importer.Import(source, request.Settings, cancel);
            cancel.ThrowIfCancellationRequested();
            ImportCandidate candidate = request.Candidate;
            return new ImportOutcome(request, made, null, new ImportProvenance(source.Name, importer.Id, candidate.Confidence,
                candidate.Options, request.Settings, made.Font.Width, made.Font.Height, made.Font.Glyphs.Count));
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { throw; }
        catch (FontImportException ex)
        {
            return Failed(ex.Message);
        }
        catch (TvfException ex)
        {
            return Failed(request.Candidate.ImporterId == TvfFormatImporter.ImporterId
                ? $"This TVF cannot be read: {ex.Message}."
                : $"The result cannot be saved as TVF: {ex.Message}.");
        }
        catch (Exception ex) // a defect or a missing native library costs this candidate only
        {
            return Failed($"The import failed: {ex.Message}");
        }

        ImportOutcome Failed(string reason) => new(request, null, reason, null);
    }
}
