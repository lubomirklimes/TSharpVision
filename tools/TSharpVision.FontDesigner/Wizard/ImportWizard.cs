using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.FontDesigner.Wizard;

/// <summary>
/// Four modal steps over one draft. Back keeps what was entered. The working document is touched only by
/// <c>commit</c>, after Finish.
/// </summary>
internal static class ImportWizard
{
    /// <param name="host">The desktop.</param>
    /// <param name="preferred">The destination that starts selected.</param>
    /// <param name="hasDocument">Whether a reference can be taken.</param>
    /// <param name="browse">The file dialog.</param>
    /// <param name="commit">Takes the result, or returns false to stay in the last step.</param>
    public static void Run(TGroup host, ImportDestination preferred, bool hasDocument, Func<string?> browse,
        Func<ImportDraft, bool> commit)
    {
        var draft = new ImportDraft(preferred);
        int at = 1;
        while (true)
        {
            WizardStep step = at switch
            {
                1 => new SourceStep(host.size, draft, browse),
                2 => new InterpretStep(host.size, draft),
                3 => new ConfigureStep(host.size, draft),
                _ => new DestinationStep(host.size, draft, hasDocument),
            };
            ushort ended;
            try { ended = host.ExecView(step); }
            finally { step.ShutDown(); }

            if (ended == Cmd.WizardBack) at = Math.Max(1, at - 1);
            else if (ended != Cmd.WizardNext) return; // Cancel, Esc, or the application quits
            else if (at < 4) at++;
            else if (commit(draft)) return;
        }
    }
}
