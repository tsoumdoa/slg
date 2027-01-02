using System.Collections.Frozen;
using Xunit;

namespace Slg;

public sealed class IncrementalRegressionTests
{
    [Fact]
    public void IntermediateBudgetIsReplayedEvenWhenResultIsScalar()
    {
        var script = Script.Compile("range(24) |> map(i -> cache { sum(range(90000)) })");
        var cache = new SolveCache();
        Assert.Contains("Collection expansion budget exceeded", Assert.Throws<InvalidOperationException>(() => script.RunCached(cache: cache)).Message);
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

    [Fact]
    public void ItemDependentSitesStopProbingButInvariantSitesStayHot()
    {
        var values = Enumerable.Range(0, 5000).Select(i => (object)(double)i).ToArray();
        var inputs = new Dictionary<string, object> { ["values"] = values };
        var varying = Script.Compile("values |> map(v -> cache { v + len(values) })");
        var cache = new SolveCache();
        var result = (object[])varying.RunCached(inputs, cache: cache)["R"];
        Assert.Equal(9999d, result[^1]);
        Assert.InRange(cache.Misses, 1, 5);
        var fixedSite = Script.Compile("values |> map(v -> v - cache { average(values) })");
        var centered = (object[])fixedSite.RunCached(inputs, cache: cache)["R"];
        Assert.Equal(2499.5, centered[^1]);
        // Compiled callbacks evaluate what does not depend on the item once.
        Assert.Equal((0, 2), (cache.Hits, cache.Misses));
        values[0] = 5000d;
        centered = (object[])fixedSite.RunCached(inputs, cache: cache)["R"];
        Assert.Equal(2498.5, centered[^1]);
    }

    [Fact]
    public void CheapBroadcastsDoNotStoreLargeInputs()
    {
        var script = Script.Compile("a = xs + 1; b = xs * 2; c = a + b; sum(c)");
        var inputs = new Dictionary<string, object> { ["xs"] = Enumerable.Repeat<object>(2d, 1000).ToArray() };
        var cache = new SolveCache();
        Assert.Equal(7000d, script.RunCached(inputs, cache: cache)["R"]);
        Assert.Equal(0, cache.RetainedNodes);
    }

    [Fact]
    public void ClosuresFromOtherRunsRespectTheirOwnUnits()
    {
        var script = Script.Compile("g = n -> n * 1m; out { fn: g, r: if(use, f(1), 0) }");
        var cache = new SolveCache();
        foreach (var meter in new[] { 1000d, 1d })
        {
            var fn = script.RunOutputs(new Dictionary<string, object> { ["use"] = false },
                new Dictionary<string, object> { ["meter"] = meter })["fn"];
            var input = new Dictionary<string, object> { ["use"] = true, ["f"] = fn };
            Assert.Equal(meter, script.RunCached(input, cache: cache)["r"]);
        }
    }

    [Fact]
    public void CacheReturningAListSharesWithinRunAndDetachesBetweenRuns()
    {
        var script = Script.Compile("range(4) |> map(i -> cache { reverse(values) })");
        var input = new Dictionary<string, object> { ["values"] = new object[] { 1d, 2d } };
        var cache = new SolveCache();
        var first = (object[])script.RunCached(input, cache: cache)["R"];
        Assert.Same(first[0], first[3]);
        ((object[])first[0])[0] = 99d;
        var second = (object[])script.RunCached(input, cache: cache)["R"];
        Assert.Equal(2d, ((object[])second[0])[0]);
        Assert.NotSame(first[0], second[0]);
    }

    [Fact]
    public void ReturnedFunctionDoesNotUseExpiredCacheSlots()
    {
        var cache = new SolveCache();
        var script = Script.Compile("v -> cache { v + 1 }");
        var function = (Raw)script.RunCached(cache: cache)["R"];
        cache.Clear();
        Assert.Equal(5d, function([4d]));
        Assert.Equal(0, cache.Misses);
    }
}
