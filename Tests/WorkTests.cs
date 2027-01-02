using Xunit;

namespace Slg;

public class WorkTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100_003)]
    public void EveryIndexRunsOnce(int count)
    {
        var visits = new int[count];
        Work.For(count, 10, (from, to) => { for (int i = from; i < to; i++) Interlocked.Increment(ref visits[i]); });
        Assert.All(visits, n => Assert.Equal(1, n));
    }

    [Fact]
    public void TheFirstFailingIndexReportsItsError()
    {
        var error = Assert.Throws<ArgumentException>(() => Work.For(1_000_000, 10, (from, to) =>
        {
            for (int i = from; i < to; i++)
                if (i % 1000 == 999) throw new ArgumentException($"index {i}");
        }));
        Assert.Equal("index 999", error.Message);
    }

    [Fact]
    public void ACallbackThatNeedsTheInterpreterStaysOnItsThread()
    {
        int thread = Environment.CurrentManagedThreadId;
        Func<double, double> callback = x => x;
        Work.For(1_000_000, 10, (_, _) => Assert.Equal(thread, Environment.CurrentManagedThreadId), callback);
    }

    [Fact]
    public void ThreadsShareWhatTheEvaluationAlreadyKnows()
    {
        int made = 0;
        object Ask(object source) => Derived.Of(source, _ => { Interlocked.Increment(ref made); return new object(); })!;
        var source = new object();
        using (ExpansionBudget.Enter())
        {
            var first = Ask(source);
            Work.For(1000, 1000, (_, _) => Assert.Same(first, Ask(source)));
            Assert.Equal(1, made);
        }
        // Outside an evaluation every call makes its own, so nothing stays behind.
        Assert.NotSame(Ask(source), Ask(source));
        Assert.Equal(3, made);
    }

    [Fact]
    public async Task MakingOneTreeCanAskForOthersOnEveryThread()
    {
        // A search tree over many shapes measures the shapes in parallel, and each measure is remembered too.
        var shapes = Enumerable.Range(0, 64).Select(_ => new object()).ToArray();
        int made = 0;
        var work = Task.Run(() =>
        {
            using var evaluation = ExpansionBudget.Enter();
            return Derived.Of(shapes, _ =>
            {
                Work.For(200_000, 10, (from, to) =>
                {
                    for (int i = from; i < to; i++) Derived.Of(shapes[i % shapes.Length], _ => { Interlocked.Increment(ref made); return new object(); });
                });
                return new object();
            });
        });
        Assert.Same(work, await Task.WhenAny(work, Task.Delay(TimeSpan.FromSeconds(20))));
        Assert.NotNull(await work);
        Assert.Equal(64, made);
    }

    [Fact]
    public void RandomNumbersDependOnlyOnTheSeed()
    {
        var draw = new Rng(7);
        Assert.Equal([draw.Next(), draw.Next()], new[] { new Rng(7) }.SelectMany(r => new[] { r.Next(), r.Next() }));
        var sums = Enumerable.Range(0, 200).Select(seed => new Rng(seed).Next()).ToArray();
        Assert.Equal(200, sums.Distinct().Count());
        Assert.InRange(sums.Average(), 0.42, 0.58);
        var whole = new Rng(1);
        Assert.Equal(Enumerable.Range(0, 6), Enumerable.Range(0, 500).Select(_ => whole.Next(6)).Distinct().Order());
    }
}
