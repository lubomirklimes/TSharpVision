using TSharpVision.FontDesigner.HelpSystem;
using TSharpVision.FontDesigner.Views;

namespace TSharpVision.FontDesigner.Wizard;

/// <summary>Step 4: a new document or a reference. Nothing is merged here.</summary>
internal sealed class DestinationStep : WizardStep
{
    private readonly ImportDraft _draft;
    private readonly bool _hasDocument;
    private readonly TParamText _meaning;
    private readonly bool _built;

    public DestinationStep(TPoint room, ImportDraft draft, bool hasDocument)
        : base(room, 4, "Destination", HelpTopics.ImportDestination)
    {
        _draft = draft;
        _hasDocument = hasDocument;
        Destination = new ChoiceGroup(new TRect(3, 2, Right, 4), (int)draft.Destination, Refresh,
            "A new editable document", "A reference font, to compare and copy from");
        Insert(new TLabel(new TRect(2, 1, 20, 2), "~I~mport as", Destination));
        Insert(Destination);
        _meaning = Text(3, 5, Right, 9);
        Text(3, 10, Right, Bottom - 2, $"Result\n{draft.Accepted!.Provenance}");
        AddNavigation(back: true, "~F~inish");
        _built = true;
        Destination.Select();
        Refresh();
    }

    public ChoiceGroup Destination { get; }

    private ImportDestination Chosen => (ImportDestination)Destination.Choice;

    public override string? Blocker => Chosen == ImportDestination.Reference && !_hasDocument
        ? "A reference needs a working font. Import as a new document, or open a font first."
        : null;

    private void Refresh()
    {
        if (!_built) return;
        _meaning.SetText(Chosen == ImportDestination.Reference
            ? "A read-only second font. It does not overwrite the working font and nothing is merged: "
              + "Tools > Compare / Merge shows every change before it is made."
            : "The result becomes the font you edit, not saved yet. You are asked first when the current font "
              + "has changes. Afterward check mappings and preview, then File > Save As a .tvf.");
        ShowState("Finish imports the result. Back changes it.");
    }

    protected override void Leave() => _draft.Destination = Chosen;
}
