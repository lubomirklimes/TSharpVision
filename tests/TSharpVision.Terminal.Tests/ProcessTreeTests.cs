using Xunit;

namespace TSharpVision.Terminal.Tests;

/// <summary>
/// The rule that finds descendants, on invented process tables: ids that Windows gave out again must not make a
/// foreign process look like a child.
/// </summary>
public sealed class ProcessTreeTests
{
    // The shell got id 500 at time 1000. An earlier process had the same id.
    private static readonly ProcessRecord Shell = new(Id: 500, ParentId: 40, Started: 1000);

    [Fact]
    public void AProcessOlderThanTheShell_IsNotItsChild()
    {
        var foreign = new ProcessRecord(Id: 600, ParentId: 500, Started: 200); // its real parent, the earlier 500, has ended
        var child = new ProcessRecord(Id: 700, ParentId: 500, Started: 1010);

        Assert.Equal([child], ProcessTree.DescendantsOf(Shell, [Shell, foreign, child]));
    }

    [Fact]
    public void AProcessStartedAfterTheParentEnded_IsNotItsChild()
    {
        ProcessRecord ended = Shell with { Ended = 2000 };
        var later = new ProcessRecord(Id: 500, ParentId: 40, Started: 3000); // the id again
        var foreign = new ProcessRecord(Id: 600, ParentId: 500, Started: 3010);
        var child = new ProcessRecord(Id: 700, ParentId: 500, Started: 1500);
        ProcessRecord[] table = [ended, later, foreign, child];

        Assert.Equal([child], ProcessTree.DescendantsOf(ended, table));
        Assert.Equal([foreign], ProcessTree.DescendantsOf(later, table));
    }

    [Fact]
    public void AReusedIdBelowTheShell_BringsInNeitherTheForeignProcessNorItsChildren()
    {
        var child = new ProcessRecord(Id: 700, ParentId: 500, Started: 1010);
        var foreign = new ProcessRecord(Id: 800, ParentId: 700, Started: 300);
        var foreignChild = new ProcessRecord(Id: 900, ParentId: 800, Started: 1020);

        Assert.Equal([child], ProcessTree.DescendantsOf(Shell, [Shell, child, foreign, foreignChild]));
    }

    [Fact]
    public void AGrandchildWhoseParentEnded_IsStillADescendant()
    {
        var middle = new ProcessRecord(Id: 700, ParentId: 500, Started: 1010, Ended: 1100);
        var orphan = new ProcessRecord(Id: 800, ParentId: 700, Started: 1050);

        Assert.Equal([middle, orphan], ProcessTree.DescendantsOf(Shell, [orphan, middle, Shell]));
    }

    [Fact]
    public void IdsThatFormACircle_EndTheSearch()
    {
        var root = new ProcessRecord(Id: 500, ParentId: 700, Started: 1000);
        var child = new ProcessRecord(Id: 700, ParentId: 500, Started: 1000);
        var own = new ProcessRecord(Id: 0, ParentId: 0, Started: 0);

        Assert.Equal([child], ProcessTree.DescendantsOf(root, [root, child, own]));
        Assert.Empty(ProcessTree.DescendantsOf(own, [root, child, own]));
    }
}
