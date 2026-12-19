// TV20-R4b.3: the list of the callers of WaitForSettledAsync by itself. A crowd that has gone leaves no room behind that
// every later wait would have to look through, and no caller stays in it.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TSharpVision;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.Tests.Automation;

[Collection("NonParallel")]
public sealed class SettledWaitersTests
{
    private const int Crowd = 5000;

    // The number of a pass that begins now, as the program takes it.
    private static long Pass() => TEventQueue.Wake();

    public enum End { Served, Canceled, Closed, SomeCanceledTheRestServed }

    [Theory]
    [InlineData(End.Served)]
    [InlineData(End.Canceled)]
    [InlineData(End.Closed)]
    [InlineData(End.SomeCanceledTheRestServed)]
    public void ACrowdLeavesNoRoomAndNoCallerBehind(End end)
    {
        var waiters = new SettledWaiters();
        using var cancel = new CancellationTokenSource();
        Task[] tasks = Enumerable.Range(0, Crowd)
            .Select(i => waiters.Add(end == End.Canceled || i % 2 == 0 ? cancel.Token : default)).ToArray();
        Assert.Equal(Crowd, waiters.Count);
        Assert.True(waiters.Capacity >= Crowd);
        switch (end)
        {
            case End.Canceled: cancel.Cancel(); break;
            case End.Closed: waiters.Close(); break;
            case End.SomeCanceledTheRestServed:
                cancel.Cancel();
                Assert.Equal(Crowd / 2, waiters.Count);
                waiters.Complete(Pass());
                break;
            default: waiters.Complete(Pass()); break;
        }
        Assert.False(waiters.Any);
        Assert.Equal(0, waiters.Count);
        Assert.True(waiters.Capacity <= 1000, $"room for {waiters.Capacity}");
        for (int i = 0; i < Crowd; i++)
        {
            bool served = end == End.Served || (end == End.SomeCanceledTheRestServed && i % 2 != 0);
            Assert.Equal(served ? TaskStatus.RanToCompletion : TaskStatus.Canceled, tasks[i].Status);
        }

        waiters.Open();
        Task next = waiters.Add(default);
        Assert.True(waiters.AnySince(Pass()));
        waiters.Complete(Pass());
        Assert.True(next.IsCompletedSuccessfully);
    }

    [Fact]
    public void OnlyThoseThatWereThereBeforeThePassAreServed()
    {
        var waiters = new SettledWaiters();
        List<Task> before = Enumerable.Range(0, Crowd).Select(_ => waiters.Add(default)).ToList();
        long pass = Pass();
        Task after = waiters.Add(default);
        waiters.Complete(pass);
        Assert.All(before, task => Assert.True(task.IsCompletedSuccessfully));
        Assert.False(after.IsCompleted);
        Assert.False(waiters.AnySince(pass));
        Assert.Equal(1, waiters.Count);
        Assert.True(waiters.Capacity <= 1000);                       // one that stays does not keep the room of the crowd
        waiters.Complete(Pass());
        Assert.True(after.IsCompletedSuccessfully);
        Assert.True(waiters.Capacity <= 1000);
    }

    [Fact]
    public void ACanceledCallerIsNotServedAndACallerWithACanceledTokenIsNotKept()
    {
        var waiters = new SettledWaiters();
        using var cancel = new CancellationTokenSource();
        Task waiting = waiters.Add(cancel.Token);
        cancel.Cancel();
        Assert.True(waiting.IsCanceled);
        Assert.True(waiters.Add(cancel.Token).IsCanceled);
        Assert.Equal(0, waiters.Count);
        waiters.Close();
        Assert.True(waiters.Add(default).IsCanceled);              // no loop is left
        Assert.Equal(0, waiters.Count);
    }

    [Fact]
    public async Task CancelingWhileOthersAreServedLosesNoCaller()
    {
        var waiters = new SettledWaiters();
        for (int round = 0; round < 50; round++)
        {
            using var cancel = new CancellationTokenSource();
            Task[] tasks = Enumerable.Range(0, 40).Select(i => waiters.Add(i % 2 == 0 ? cancel.Token : default)).ToArray();
            Task canceling = Task.Run(cancel.Cancel);
            waiters.Complete(Pass());
            await canceling;
            Assert.All(tasks, task => Assert.True(task.IsCompleted));
            for (int i = 1; i < tasks.Length; i += 2) Assert.True(tasks[i].IsCompletedSuccessfully);
            Assert.Equal(0, waiters.Count);
        }
    }
}
