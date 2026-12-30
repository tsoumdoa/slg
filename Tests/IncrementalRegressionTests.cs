using System.Collections.Frozen;
using Xunit;

namespace Slg;

public sealed class IncrementalRegressionTests
{
    [Fact]
    public void IntermediateSequenceBudgetIsReplayedEvenWhenResultIsScalar()
    {
        var script = Script.Compile("range(12) |> map(i -> cache { sum(range(90000)) })");
        var cache = new SolveCache();
        Assert.Contains("Sequence budget exceeded", Assert.Throws<InvalidOperationException>(() => script.RunCached(cache: cache)).Message);
        Assert.True(cache.Hits > 0);
    }

    [Fact]
    public void ChangingPublicBranchArraysCannotCorruptLaterHits()
    {
        var script = Script.Compile("tree([1, 2, 3])");
        var cache = new SolveCache();
        for (int i = 0; i < 3; i++)
        {
            var branch = Assert.IsType<Tree>(script.RunCached(cache: cache)["R"]).Branches["0"];
            Assert.Equal(1d, branch[0]);
            branch[0] = 99d;
        }
        Assert.Equal(1, cache.Hits);
    }

    [Fact]
    public void TotalRetainedNodesAreBoundedAcrossSlotsAndReset()
    {
        var script = Script.Compile(string.Join("\n", Enumerable.Range(0, 6).Select(i => $"a{i} = range(60000)")) + "\nlen(a5)");
        var cache = new SolveCache();
        for (int i = 0; i < 2; i++)
        {
            Assert.Equal(60000d, script.RunCached(cache: cache)["R"]);
            Assert.InRange(cache.RetainedNodes, 60000, SolveCache.MaxRetainedNodes);
        }
        cache.Clear();
        Assert.Equal(0, cache.RetainedNodes);
    }

    [Fact]
    public void WarmSliderSweepsMatchFreshEvaluationWithChangingInputsAndCaptures()
    {
        var script = Script.Compile("""
            in { values: List, threshold: Number, offset: Number }
            scaled = values |> map(v -> v * 3)
            above = v -> v >= threshold
            selected = scaled |> filter(above)
            shifted = selected |> map(v -> v + cache { offset * 2 })
            out { shifted, total: sum(shifted), count: len(selected) }
            """);
        var data = new object[] { 1d, 2d, 3d, 4d };
        var inputs = new Dictionary<string, object> { ["values"] = data };
        var cache = new SolveCache();
        var random = new Random(751);
        int hits = 0;
        for (int step = 0; step < 500; step++)
        {
            if (step % 7 == 0) data[random.Next(data.Length)] = (double)random.Next(-5, 8);
            inputs["threshold"] = (double)(step / 5 % 8);
            inputs["offset"] = (double)random.Next(-10, 10);
            var wanted = script.RunOutputs(inputs);
            var actual = script.RunCached(inputs, cache: cache);
            foreach (var key in wanted.Keys) Assert.Equal(wanted[key], actual[key]);
            hits += cache.Hits;
        }
        Assert.True(hits > 500);
    }

    [Fact]
    public void FrozenLibraryCanStillContainMutableValues()
    {
        var values = new object[] { 1d, 2d };
        var library = new Dictionary<string, object> { ["data"] = values }.ToFrozenDictionary(StringComparer.Ordinal);
        var script = Script.Compile("sum(data)");
        var cache = new SolveCache();
        Assert.Equal(3d, script.RunCached(library: library, cache: cache)["R"]);
        values[1] = 20d;
        Assert.Equal(21d, script.RunCached(library: library, cache: cache)["R"]);
    }
}
