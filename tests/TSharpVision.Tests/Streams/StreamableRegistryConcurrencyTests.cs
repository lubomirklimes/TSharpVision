using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.Tests.Streams;

/// <summary>
/// The registry of streamable types is used by every thread that creates a view for the first time, because a type
/// registers itself when it is first used. Only the registry is safe for that; views and streams are not shared.
/// </summary>
[Collection("NonParallel")]
public sealed class StreamableRegistryConcurrencyTests : IDisposable
{
    // Every descriptor registers itself in the process-wide registry; these stay out of the real one.
    private readonly TStreamableTypes _before = Pstream.types;

    public StreamableRegistryConcurrencyTests() => Pstream.DeInitTypes();

    public void Dispose() => Pstream.types = _before;

    private static TStreamableClass Descriptor(string name) => new(name, () => null!, 0);

    private static void InParallel(int threads, Action<int> body)
    {
        using var start = new Barrier(threads);
        var failures = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
        var all = Enumerable.Range(0, threads).Select(index => new Thread(() =>
        {
            try { start.SignalAndWait(); body(index); }
            catch (Exception ex) { failures.Enqueue(ex); }
        })).ToArray();
        foreach (Thread thread in all) thread.Start();
        foreach (Thread thread in all) thread.Join();
        Assert.Empty(failures);
    }

    [Fact]
    public void ConcurrentRegistrationLosesNothing()
    {
        const int Threads = 8, Each = 2000;
        for (int round = 0; round < 5; round++)
        {
            var registry = new TStreamableTypes();
            var made = Enumerable.Range(0, Threads * Each).Select(i => Descriptor("R" + i)).ToArray();
            InParallel(Threads, t =>
            {
                for (int i = 0; i < Each; i++)
                {
                    TStreamableClass own = made[t * Each + i];
                    registry.RegisterType(own);
                    // What a thread registered it finds at once, while the others make the table grow.
                    Assert.Same(own, registry.Lookup(own.name));
                    Assert.Null(registry.Lookup("missing"));
                    Assert.InRange(registry.Count, 1, made.Length);
                }
            });
            Assert.Equal(made.Length, registry.Count);
            Assert.All(made, descriptor => Assert.Same(descriptor, registry.Lookup(descriptor.name)));
        }
    }

    [Fact]
    public void ANameRegisteredAgainIsReplacedAndNeverMissing()
    {
        var registry = new TStreamableTypes();
        TStreamableClass[] same = Enumerable.Range(0, 8).Select(_ => Descriptor("Same")).ToArray();
        registry.RegisterType(same[0]);
        InParallel(same.Length, t =>
        {
            for (int i = 0; i < 5000; i++)
            {
                registry.RegisterType(same[t]);
                Assert.Contains(registry.Lookup("Same")!, same);
            }
        });
        Assert.Equal(1, registry.Count);

        registry.RegisterType(same[3]);
        Assert.Same(same[3], registry.Lookup("Same"));
    }

    [Fact]
    public void RegisteringAllTypesOnSeveralThreadsIsComplete()
    {
        StreamableRegistration.RegisterAll();
        int expected = Pstream.types.Count;

        Pstream.DeInitTypes();
        InParallel(8, _ => StreamableRegistration.RegisterAll());
        Assert.Equal(expected, Pstream.types.Count);
    }

    [Fact]
    public void InitTypesCreatesOneRegistryForAllThreads()
    {
        for (int round = 0; round < 200; round++)
        {
            Pstream.types = null!;
            InParallel(4, t =>
            {
                Pstream.InitTypes();
                _ = Descriptor("T" + t);
            });
            Assert.Equal(4, Pstream.types.Count);
        }
    }
}
