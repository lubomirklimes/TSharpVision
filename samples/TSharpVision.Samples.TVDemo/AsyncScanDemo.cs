using System.Security.Cryptography;
using TSharpVision.Constants;

namespace TSharpVision.Samples.TVDemo;

/// <summary>
/// Demonstrates asynchronous UI work: Start reads every file of a folder with asynchronous file I/O and hashes
/// it, without blocking drawing or input. The operation runs through <see cref="TView.RunAsync"/>, so after each
/// <c>await</c> it is back on the UI thread and updates the progress bar and status line directly. Stop cancels it,
/// closing the dialog cancels it too, and a failure (simulated by the check box) is shown with a retry hint.
/// </summary>
internal sealed class AsyncScanDialog : TDialog
{
    public const ushort cmStart = 358, cmStop = 359;

    /// <summary>At most this many files are read, so a large folder stays a short demonstration.</summary>
    public const int MaxFiles = 200;

    private readonly string _folder;
    private readonly TCheckBoxes _options;
    private CancellationTokenSource? _stop;

    public AsyncScanDialog(TRect bounds, string folder) : base(bounds, "Asynchronous Scan")
    {
        _folder = folder;
        Insert(new TStaticText(new TRect(2, 2, size.x - 2, 3), "Folder: " + Shorten(folder, size.x - 12)));
        Progress = new TProgressBar(new TRect(2, 4, size.x - 2, 5)) { ShowPercentage = true };
        Insert(Progress);
        Status = new TParamText(new TRect(2, 6, size.x - 2, 7), "Press Start to read and hash the files.", 0);
        Insert(Status);
        _options = new TCheckBoxes(new TRect(2, 8, 32, 9), new TSItem("~S~imulate a read failure", null));
        Insert(_options);
        Insert(new TButton(new TRect(2, 10, 13, 12), "S~t~art", cmStart, ButtonConstants.bfDefault));
        Insert(new TButton(new TRect(14, 10, 24, 12), "St~o~p", cmStop, ButtonConstants.bfNormal));
        Insert(new TButton(new TRect(size.x - 12, 10, size.x - 2, 12), "~C~lose", Views.cmCancel, ButtonConstants.bfNormal));
        SelectNext(false);
    }

    public TProgressBar Progress { get; }

    public TParamText Status { get; }

    /// <summary>The running scan, or null. Tests await it; the dialog itself never does.</summary>
    public Task? Scan { get; private set; }

    public bool IsRunning => _stop != null;

    /// <summary>Reads one file and returns its length. Tests replace it to control completion.</summary>
    internal Func<string, CancellationToken, Task<long>> ReadFile { get; set; } = HashFileAsync;

    /// <summary>Lists the files to read. Tests replace it.</summary>
    internal Func<string, IReadOnlyList<string>> ListFiles { get; set; } =
        folder => Directory.EnumerateFiles(folder).Take(MaxFiles).ToArray();

    public bool SimulateFailure
    {
        get => (_options.value & 1) != 0;
        set { _options.value = value ? 1u : 0u; _options.DrawView(); }
    }

    public override void HandleEvent(ref TEvent @event)
    {
        base.HandleEvent(ref @event);
        if (@event.What != Events.evCommand) return;
        switch (@event.message.command)
        {
            case cmStart: Start(); break;
            case cmStop: _stop?.Cancel(); break;
            default: return;
        }
        ClearEvent(ref @event);
    }

    private void Start()
    {
        if (_stop != null) return;   // already running
        var stop = new CancellationTokenSource();
        _stop = stop;
        // RunAsync links the dialog's lifetime to the token: closing the dialog cancels the scan.
        Scan = RunAsync(token => ScanAsync(token), stop.Token);
    }

    private async Task ScanAsync(CancellationToken token)
    {
        bool fail = SimulateFailure;
        long bytes = 0;
        try
        {
            Status.SetText("Listing files...");
            // Listing a directory has no asynchronous API; it is the only work moved to the thread pool.
            IReadOnlyList<string> files = await Task.Run(() => ListFiles(_folder), token);
            token.ThrowIfCancellationRequested();   // back on the UI thread; the dialog may have been closed

            Progress.SetRange(0, Math.Max(1, files.Count));
            Progress.Reset();
            for (int i = 0; i < files.Count; i++)
            {
                Status.SetText("Reading {0} ({1} of {2})", Path.GetFileName(files[i]), i + 1, files.Count);
                if (fail && i == Math.Min(2, files.Count - 1))
                    throw new IOException($"Simulated read failure on {Path.GetFileName(files[i])}.");
                bytes += await ReadFile(files[i], token);
                token.ThrowIfCancellationRequested();
                Progress.Value = i + 1;
            }
            Status.SetText("Done: {0} files, {1:N0} bytes.", files.Count, bytes);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Stop, or the dialog closed. Only the first case still has a dialog to update.
            if (!IsShutDownRequested(token)) Status.SetText("Stopped after {0:N0} bytes.", bytes);
            throw;
        }
        catch (IOException ex)
        {
            // An expected failure: shown in place, Start again retries. Anything else reaches
            // TProgram.HandleAsyncFailure, which shows an error box.
            Status.SetText("Failed: {0} Press Start to retry.", ex.Message);
        }
        finally
        {
            _stop?.Dispose();
            _stop = null;
        }
    }

    // The user's Stop leaves the dialog open; a canceled token without Stop means the dialog is shutting down.
    private bool IsShutDownRequested(CancellationToken token) => _stop == null || !_stop.IsCancellationRequested;

    private static async Task<long> HashFileAsync(string path, CancellationToken token)
    {
        // A helper that never touches a view: it stays off the UI thread between its reads.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite,
            bufferSize: 16 * 1024, useAsync: true);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[16 * 1024];
        long total = 0;
        int read;
        while ((read = await stream.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
        {
            hash.AppendData(buffer, 0, read);
            total += read;
        }
        _ = hash.GetHashAndReset();
        return total;
    }

    private static string Shorten(string text, int width) =>
        text.Length <= width || width < 4 ? text : "..." + text[^(width - 3)..];
}

public partial class TVDemoApp
{
    internal AsyncScanDialog BuildAsyncScanDialog(string folder)
    {
        var dlg = new AsyncScanDialog(new TRect(0, 0, 60, 13), folder);
        if (DeskTop != null)
            dlg.MoveTo((DeskTop.size.x - 60) / 2, (DeskTop.size.y - 13) / 2);
        return dlg;
    }

    private void OpenAsyncScanDialog()
    {
        if (DeskTop == null) return;
        var dlg = BuildAsyncScanDialog(AppContext.BaseDirectory);
        if (ValidView(dlg) == null) return;
        // Modal: the scan's continuations are delivered by the dialog's own nested loop.
        DeskTop.ExecView(dlg);
        dlg.ShutDown();
    }
}
