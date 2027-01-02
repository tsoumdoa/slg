using System.Collections.Frozen;
using Xunit;

namespace Slg;

public sealed class SolveCacheTests
{
    private readonly record struct PurePoint(double X, double Y, double Z);

    // Intentionally does not override Equals/GetHashCode, like Rhino's Box/Circle/Cylinder structs.
    private struct PureBox
    {
        public PurePoint Min;
        public PurePoint Max;
    }

    private struct MutableFieldStruct
    {
        public List<int> Items;
    }

    private struct NativeHandleStruct
    {
        public IntPtr Handle;
    }

    private sealed class MutableGeometry
    {
        public double Area { get; set; }
    }

    private static Dictionary<string, object> CountingLibrary(out Func<int> count, Func<object[], object>? body = null)
    {
        int calls = 0;
        count = () => calls;
        return new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["expensive"] = (Native)(args =>
            {
                calls++;
                return body != null ? body(args) : Convert.ToDouble(args[0]) * 10d;
            })
        };
    }

    [Fact]
    public void IncrementalBindingReuseAndSelectiveInvalidation()
    {
        int aCalls = 0, bCalls = 0;
        var lib = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["fa"] = (Native)(a => { aCalls++; return (double)a[0] * 2d; }),
            ["fb"] = (Native)(a => { bCalls++; return (double)a[0] * 3d; })
        };
        var script = Script.Compile("""
            in { x: Number, y: Number }
            a = fa(x)
            b = fb(y)
            c = a + b
            c
            """);
        var cache = new SolveCache();

        var r1 = script.RunCached(new Dictionary<string, object> { ["x"] = 2d, ["y"] = 5d }, lib, cache);
        Assert.Equal(19d, r1["R"]);
        Assert.Equal((1, 1), (aCalls, bCalls));
        Assert.Equal((0, 3), (cache.Hits, cache.Misses));

        // Unchanged inputs: full reuse.
        var r2 = script.RunCached(new Dictionary<string, object> { ["x"] = 2d, ["y"] = 5d }, lib, cache);
        Assert.Equal(19d, r2["R"]);
        Assert.Equal((1, 1), (aCalls, bCalls));
        Assert.Equal((3, 0), (cache.Hits, cache.Misses));

        // Only y changes: a hits, b and c miss.
        var r3 = script.RunCached(new Dictionary<string, object> { ["x"] = 2d, ["y"] = 7d }, lib, cache);
        Assert.Equal(25d, r3["R"]);
        Assert.Equal((1, 2), (aCalls, bCalls));
        Assert.Equal((1, 2), (cache.Hits, cache.Misses));

        // RunOutputs remains uncached.
        var uncached = script.RunOutputs(new Dictionary<string, object> { ["x"] = 2d, ["y"] = 7d }, lib);
        Assert.Equal(25d, uncached["R"]);
        Assert.Equal((2, 3), (aCalls, bCalls));

        // Clear drops all entries and resets latest counters.
        cache.Clear();
        Assert.Equal((0, 0), (cache.Hits, cache.Misses));
        var r4 = script.RunCached(new Dictionary<string, object> { ["x"] = 2d, ["y"] = 7d }, lib, cache);
        Assert.Equal(25d, r4["R"]);
        Assert.Equal((3, 4), (aCalls, bCalls));
        Assert.Equal((0, 3), (cache.Hits, cache.Misses));
    }

    [Fact]
    public void EarlyCutoffReusesDownstreamWhenIntermediateValueIsUnchanged()
    {
        var lib = CountingLibrary(out var calls);
        var script = Script.Compile("""
            in { x: Number }
            bucket = floor(x)
            scaled = expensive(bucket)
            scaled
            """);
        var cache = new SolveCache();

        Assert.Equal(10d, script.RunCached(new Dictionary<string, object> { ["x"] = 1.2d }, lib, cache)["R"]);
        Assert.Equal(1, calls());
        Assert.Equal((0, 2), (cache.Hits, cache.Misses));

        // x changed, so bucket misses, but bucket still evaluates to 1 -> scaled hits.
        Assert.Equal(10d, script.RunCached(new Dictionary<string, object> { ["x"] = 1.9d }, lib, cache)["R"]);
        Assert.Equal(1, calls());
        Assert.Equal((1, 1), (cache.Hits, cache.Misses));
    }

    [Fact]
    public void NamedOutputsCacheIndependentlyWithoutDoubleCountingBareAliases()
    {
        int aCalls = 0, bCalls = 0;
        var lib = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["fa"] = (Native)(a => { aCalls++; return (double)a[0] + 1d; }),
            ["fb"] = (Native)(a => { bCalls++; return (double)a[0] + 2d; })
        };
        var script = Script.Compile("""
            in { x: Number, y: Number }
            out { a: fa(x), b: fb(y) }
            """);
        var cache = new SolveCache();

        var r1 = script.RunCached(new Dictionary<string, object> { ["x"] = 10d, ["y"] = 20d }, lib, cache);
        Assert.Equal(11d, r1["a"]);
        Assert.Equal(22d, r1["b"]);
        Assert.Equal((0, 2), (cache.Hits, cache.Misses));

        var r2 = script.RunCached(new Dictionary<string, object> { ["x"] = 10d, ["y"] = 30d }, lib, cache);
        Assert.Equal(11d, r2["a"]);
        Assert.Equal(32d, r2["b"]);
        Assert.Equal((1, 2), (aCalls, bCalls));
        Assert.Equal((1, 1), (cache.Hits, cache.Misses));

        // Bare output fields do not allocate redundant slots.
        var bare = Script.Compile("a = fa(x)\nb = fb(y)\nout { a, b }");
        var bareCache = new SolveCache();
        bare.RunCached(new Dictionary<string, object> { ["x"] = 1d, ["y"] = 2d }, lib, bareCache);
        Assert.Equal((0, 2), (bareCache.Hits, bareCache.Misses));
        bare.RunCached(new Dictionary<string, object> { ["x"] = 1d, ["y"] = 2d }, lib, bareCache);
        Assert.Equal((2, 0), (bareCache.Hits, bareCache.Misses));
    }

    [Fact]
    public void ExplicitCacheExpressionReusesSubexpressionAndSupportsLocalBindings()
    {
        var lib = CountingLibrary(out var calls);
        var script = Script.Compile("""
            in { x: Number, y: Number }
            tmp = 99
            out {
              direct: cache { expensive(x) } + y,
              block: cache {
                tmp = expensive(x)
                tmp + 1
              } + y,
              outerTmp: tmp
            }
            """);
        var cache = new SolveCache();

        var r1 = script.RunCached(new Dictionary<string, object> { ["x"] = 3d, ["y"] = 1d }, lib, cache);
        Assert.Equal(31d, r1["direct"]);
        Assert.Equal(32d, r1["block"]);
        Assert.Equal(99d, r1["outerTmp"]);
        Assert.Equal(2, calls());

        // Changing y invalidates the two output expressions, while both inner cache blocks hit.
        var r2 = script.RunCached(new Dictionary<string, object> { ["x"] = 3d, ["y"] = 5d }, lib, cache);
        Assert.Equal(35d, r2["direct"]);
        Assert.Equal(36d, r2["block"]);
        Assert.Equal(99d, r2["outerTmp"]);
        Assert.Equal(2, calls());
        Assert.Equal((2, 2), (cache.Hits, cache.Misses));
    }

    [Fact]
    public void ExplicitCacheInLoopIsWithinRunReusableAndStrictlyBoundedToOneEntry()
    {
        var invariantLib = CountingLibrary(out var invariantCalls);
        var invariantScript = Script.Compile("""
            in { baseVal: Number, n: Number }
            range(n) |> map(i -> cache { expensive(baseVal) } + i)
            """);
        var cache = new SolveCache();

        var r1 = Assert.IsType<object[]>(invariantScript.RunCached(
            new Dictionary<string, object> { ["baseVal"] = 4d, ["n"] = 5d }, invariantLib, cache)["R"]);
        Assert.Equal(new object[] { 40d, 41d, 42d, 43d, 44d }, r1);
        Assert.Equal(1, invariantCalls());
        Assert.Equal((4, 2), (cache.Hits, cache.Misses));

        // Changing n recomputes the outer map, but every iteration hits the inner cache block.
        var r2 = Assert.IsType<object[]>(invariantScript.RunCached(
            new Dictionary<string, object> { ["baseVal"] = 4d, ["n"] = 3d }, invariantLib, cache)["R"]);
        Assert.Equal(new object[] { 40d, 41d, 42d }, r2);
        Assert.Equal(1, invariantCalls());
        Assert.Equal((3, 1), (cache.Hits, cache.Misses));

        // Loop-varying key retains only the latest entry (one entry per site).
        var varyingLib = CountingLibrary(out var varyingCalls);
        var varyingScript = Script.Compile("""
            in { items: List }
            items |> map(v -> cache { expensive(v) })
            """);
        var vCache = new SolveCache();
        varyingScript.RunCached(new Dictionary<string, object> { ["items"] = new object[] { 1d, 2d, 1d } }, varyingLib, vCache);
        // 1 misses (stored), 2 misses (evicts 1), 1 misses (evicts 2): proves bounded 1-entry slot.
        Assert.Equal(3, varyingCalls());
        // Repeating the last key [1] hits immediately.
        varyingScript.RunCached(new Dictionary<string, object> { ["items"] = new object[] { 1d } }, varyingLib, vCache);
        Assert.Equal(3, varyingCalls());
    }

    [Fact]
    public void CacheKeywordIsContextualAndBackwardsCompatible()
    {
        Assert.Equal(20d, Script.Compile("cache = 10\ncache * 2").Run());
        Assert.Equal(11d, Script.Compile("in { cache: Number }\ncache + 1")
            .Run(new Dictionary<string, object> { ["cache"] = 10d }));
        var lib = new Dictionary<string, object> { ["cache"] = (Native)(a => (double)a[0] + 7d) };
        Assert.Equal(12d, Script.Compile("cache(5)").Run(library: lib));
        Assert.Equal(["cache"], Script.Compile("cache + 1").InputNames());

        Assert.Throws<FormatException>(() => Script.Compile("cache { }"));
        Assert.Throws<FormatException>(() => Script.Compile("cache { in { x } }"));
        Assert.Throws<FormatException>(() => Script.Compile("cache { out { a: 1 } }"));
        Assert.Throws<FormatException>(() => Script.Compile("cache { 1 + 2"));
    }

    [Fact]
    public void CacheSyntaxIsTransparentToHintsInferenceCompletionNameChecksPortsAndFormatting()
    {
        const string source = "p = cache { a = point(1, 2)\na }\nout { x: p.x }";

        var script = Script.Compile(source);
        script.CheckNames();
        Assert.Empty(script.InputNames(Editing.KnownOperations));

        var outputs = Editing.InferOutputs(source);
        Assert.Equal("Number", outputs["x"]);

        var hints = Editing.InferHints(source, null, out var hintOutputs);
        Assert.Equal("Number", hintOutputs["x"]);
        Assert.DoesNotContain(hints, h => h.Name == "cache");
        Assert.Contains(hints, h => h.Name == "p" && h.Type == "Point");
        Assert.Contains(hints, h => h.Name == "a" && h.Type == "Point");
        Assert.Contains(hints, h => h.Name == ".x" && h.Type == "Number");

        Assert.Contains("x → Number", Editing.Complete("cache { point(1, 2)."));
        Assert.Contains("x → Number", Editing.Complete("cache { a = point(1, 2)\na."));
        Assert.Contains("x → Number", Editing.Complete("p = cache { point(1, 2) }\np."));

        Assert.Contains("Unknown name 'nope'", Assert.Throws<FormatException>(
            () => Script.Compile("cache { nope(1) }").CheckNames()).Message);

        var renamed = PortEditing.Change("x = cache { a * 2 }\nx", input: true, "a", "width");
        Assert.Contains("cache { width * 2 }", renamed);
        Assert.Equal(["width"], Script.Compile(renamed).InputNames());

        const string compact = "x=cache{a*2}\nx";
        var formattedCompact = Editing.Format(compact);
        Assert.Equal("x = cache { a * 2 }\nx", formattedCompact);
        Assert.Equal(formattedCompact, Editing.Format(formattedCompact));

        const string semicolon = "x = cache { a = 1; a + 2 }\nx";
        var formattedBlock = Editing.Format(semicolon);
        Assert.Equal("x = cache {\n  a = 1;\n  a + 2\n}\nx", formattedBlock);
        Assert.Equal(formattedBlock, Editing.Format(formattedBlock));
        Assert.Equal(3d, Script.Compile(formattedBlock).Run());

        const string piped = "x = cache { [1, 2] |> sum() }\nx";
        var formattedPipe = Editing.Format(piped);
        Assert.Equal(formattedPipe, Editing.Format(formattedPipe));
        Assert.Equal(3d, Script.Compile(formattedPipe).Run());
    }

    [Fact]
    public void ConservativeInvalidationAcrossScriptsLibrariesUnitsAndInputMutation()
    {
        var cache = new SolveCache();
        var lib1 = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["meter"] = 1000d,
            ["k"] = 5d
        };
        var s1 = Script.Compile("a = 12mm + k\na");
        var s2 = Script.Compile("a = 12mm + k\na");

        Assert.Equal(17d, s1.RunCached(null, lib1, cache)["R"]);
        Assert.Equal((0, 1), (cache.Hits, cache.Misses));
        Assert.Equal(17d, s1.RunCached(null, lib1, cache)["R"]);
        Assert.Equal((1, 0), (cache.Hits, cache.Misses));

        // Different Script instance invalidates.
        Assert.Equal(17d, s2.RunCached(null, lib1, cache)["R"]);
        Assert.Equal((0, 1), (cache.Hits, cache.Misses));

        // Mutating mutable library invalidates.
        lib1["k"] = 6d;
        Assert.Equal(18d, s2.RunCached(null, lib1, cache)["R"]);
        Assert.Equal((0, 1), (cache.Hits, cache.Misses));

        // Switching FrozenDictionary scale invalidates.
        var frozenMeters = new Dictionary<string, object> { ["meter"] = 1d }.ToFrozenDictionary(StringComparer.Ordinal);
        var frozenMm = new Dictionary<string, object> { ["meter"] = 1000d }.ToFrozenDictionary(StringComparer.Ordinal);
        var unitScript = Script.Compile("a = 2m + 1\na");
        Assert.Equal(3d, unitScript.RunCached(null, frozenMeters, cache)["R"]);
        Assert.Equal(3d, unitScript.RunCached(null, frozenMeters, cache)["R"]);
        Assert.Equal((1, 0), (cache.Hits, cache.Misses));
        Assert.Equal(2001d, unitScript.RunCached(null, frozenMm, cache)["R"]);
        Assert.Equal((0, 1), (cache.Hits, cache.Misses));

        // Mutating an input array in place is detected via snapshot.
        var arrScript = Script.Compile("s = sum(xs)\ns");
        var arrCache = new SolveCache();
        var xs = new object[] { 1d, 2d, 3d };
        var inputs = new Dictionary<string, object> { ["xs"] = xs };
        Assert.Equal(6d, arrScript.RunCached(inputs, null, arrCache)["R"]);
        Assert.Equal(6d, arrScript.RunCached(inputs, null, arrCache)["R"]);
        Assert.Equal((1, 0), (arrCache.Hits, arrCache.Misses));
        xs[0] = 10d;
        Assert.Equal(15d, arrScript.RunCached(inputs, null, arrCache)["R"]);
        Assert.Equal((0, 1), (arrCache.Hits, arrCache.Misses));

        // Mutating a returned list does not corrupt the cache.
        var listScript = Script.Compile("ys = [x, x + 1]\nys");
        var listCache = new SolveCache();
        var out1 = Assert.IsType<object[]>(listScript.RunCached(new Dictionary<string, object> { ["x"] = 5d }, null, listCache)["R"]);
        out1[0] = 999d;
        var out2 = Assert.IsType<object[]>(listScript.RunCached(new Dictionary<string, object> { ["x"] = 5d }, null, listCache)["R"]);
        Assert.Equal(new object[] { 5d, 6d }, out2);
        Assert.Equal((1, 0), (listCache.Hits, listCache.Misses));
    }

    [Fact]
    public void NegativeZeroAndNumericTypeDistinctionsDoNotFalseHit()
    {
        var script = Script.Compile("s = text(x)\ns");
        var cache = new SolveCache();
        Assert.Equal("0", script.RunCached(new Dictionary<string, object> { ["x"] = 0d }, null, cache)["R"]);
        Assert.Equal("-0", script.RunCached(new Dictionary<string, object> { ["x"] = -0d }, null, cache)["R"]);
        Assert.Equal((0, 1), (cache.Hits, cache.Misses));

        // Distinct CLR numeric types do not collide.
        var typeScript = Script.Compile("a = x + 1\na");
        var typeCache = new SolveCache();
        Assert.Equal(2d, typeScript.RunCached(new Dictionary<string, object> { ["x"] = 1d }, null, typeCache)["R"]);
        Assert.Equal(2d, typeScript.RunCached(new Dictionary<string, object> { ["x"] = 1 }, null, typeCache)["R"]);
        Assert.Equal((0, 1), (typeCache.Hits, typeCache.Misses));
    }

    [Fact]
    public void PureValueTypesCacheSafelyWhileMutableObjectsAndUnsafeStructsNeverCache()
    {
        // Pure structs (including ones without custom Equals, like Rhino Box/Cylinder) cache safely.
        int boxCalls = 0;
        var pureLib = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["make_box"] = (Native)(a =>
            {
                boxCalls++;
                double d = (double)a[0];
                return new PureBox { Min = new PurePoint(0, 0, 0), Max = new PurePoint(d, d, d) };
            }),
            ["box_x"] = (Native)(a => ((PureBox)a[0]).Max.X)
        };
        var pureScript = Script.Compile("b = make_box(size)\nw = box_x(b)\nout { b, w }");
        var cache = new SolveCache();

        var r1 = pureScript.RunCached(new Dictionary<string, object> { ["size"] = 5d }, pureLib, cache);
        Assert.Equal(5d, r1["w"]);
        Assert.Equal(1, boxCalls);
        var r2 = pureScript.RunCached(new Dictionary<string, object> { ["size"] = 5d }, pureLib, cache);
        Assert.Equal(5d, r2["w"]);
        Assert.Equal(1, boxCalls);
        Assert.Equal((2, 0), (cache.Hits, cache.Misses));

        // Struct key passed directly as input also hits on equal copies and misses on different values.
        int keyCalls = 0;
        var keyLib = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["measure"] = (Native)(a => { keyCalls++; return ((PureBox)a[0]).Max.X; })
        };
        var keyScript = Script.Compile("m = measure(b)\nm");
        var keyCache = new SolveCache();
        object b1 = new PureBox { Min = new PurePoint(0, 0, 0), Max = new PurePoint(3, 4, 5) };
        object b2 = new PureBox { Min = new PurePoint(0, 0, 0), Max = new PurePoint(3, 4, 5) };
        object b3 = new PureBox { Min = new PurePoint(0, 0, 0), Max = new PurePoint(9, 4, 5) };
        Assert.Equal(3d, keyScript.RunCached(new Dictionary<string, object> { ["b"] = b1 }, keyLib, keyCache)["R"]);
        Assert.Equal(3d, keyScript.RunCached(new Dictionary<string, object> { ["b"] = b2 }, keyLib, keyCache)["R"]);
        Assert.Equal(1, keyCalls);
        Assert.Equal((1, 0), (keyCache.Hits, keyCache.Misses));
        Assert.Equal(9d, keyScript.RunCached(new Dictionary<string, object> { ["b"] = b3 }, keyLib, keyCache)["R"]);
        Assert.Equal(2, keyCalls);
        Assert.Equal((0, 1), (keyCache.Hits, keyCache.Misses));

        // Mutable reference geometry is NEVER keyed by identity and NEVER cached as a result.
        int geoCalls = 0;
        var geoLib = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["area_of"] = (Native)(a => { geoCalls++; return ((MutableGeometry)a[0]).Area; }),
            ["make_geo"] = (Native)(a => { geoCalls++; return new MutableGeometry { Area = (double)a[0] }; }),
            ["make_bad_struct"] = (Native)(_ => { geoCalls++; return new MutableFieldStruct { Items = [1, 2] }; }),
            ["make_handle"] = (Native)(_ => { geoCalls++; return new NativeHandleStruct { Handle = (IntPtr)42 }; })
        };
        var geo = new MutableGeometry { Area = 10d };
        var geoKeyScript = Script.Compile("a = area_of(g)\na");
        var geoCache = new SolveCache();
        Assert.Equal(10d, geoKeyScript.RunCached(new Dictionary<string, object> { ["g"] = geo }, geoLib, geoCache)["R"]);
        geo.Area = 25d;
        // Same reference, mutated in place: must NOT cache-hit.
        Assert.Equal(25d, geoKeyScript.RunCached(new Dictionary<string, object> { ["g"] = geo }, geoLib, geoCache)["R"]);
        Assert.Equal(2, geoCalls);
        Assert.Equal((0, 1), (geoCache.Hits, geoCache.Misses));

        // Mutable result, struct with reference field, and IntPtr struct must never be cached.
        var badResults = Script.Compile("""
            g = make_geo(1)
            s = make_bad_struct(1)
            h = make_handle(1)
            out { g, s, h }
            """);
        var badCache = new SolveCache();
        badResults.RunCached(null, geoLib, badCache);
        int afterFirst = geoCalls;
        badResults.RunCached(null, geoLib, badCache);
        Assert.Equal(afterFirst + 3, geoCalls);
        Assert.Equal((0, 3), (badCache.Hits, badCache.Misses));
    }

    [Fact]
    public void HigherOrderClosuresCacheDownstreamDataWithoutRetainingClosures()
    {
        int calls = 0;
        var lib = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["work"] = (Native)(a => { calls++; return (double)a[0] + (double)a[1]; })
        };
        var script = Script.Compile("""
            in { layers: Number, twist: Number, waist: Number }
            make = k -> (i -> work(i * k, waist))
            fn = make(twist)
            fins = range(layers) |> map(fn)
            base = work(layers, 100)
            out { fins, base }
            """);
        var cache = new SolveCache();

        var r1 = script.RunCached(new Dictionary<string, object> { ["layers"] = 3d, ["twist"] = 2d, ["waist"] = 5d }, lib, cache);
        Assert.Equal(new object[] { 5d, 7d, 9d }, Assert.IsType<object[]>(r1["fins"]));
        Assert.Equal(103d, r1["base"]);
        Assert.Equal(4, calls);

        // Unchanged inputs: fins and base both hit (fn/make are closures and never stored as results).
        var r2 = script.RunCached(new Dictionary<string, object> { ["layers"] = 3d, ["twist"] = 2d, ["waist"] = 5d }, lib, cache);
        Assert.Equal(new object[] { 5d, 7d, 9d }, Assert.IsType<object[]>(r2["fins"]));
        Assert.Equal(4, calls);

        // Changing twist invalidates fins (via captured k inside fn's closure key) while base hits!
        var r3 = script.RunCached(new Dictionary<string, object> { ["layers"] = 3d, ["twist"] = 10d, ["waist"] = 5d }, lib, cache);
        Assert.Equal(new object[] { 5d, 15d, 25d }, Assert.IsType<object[]>(r3["fins"]));
        Assert.Equal(103d, r3["base"]);
        Assert.Equal(7, calls);

        // Switching selected lambda branch via if(...) invalidates by LambdaId.
        var branchScript = Script.Compile("""
            in { flag: Boolean, xs: List }
            f = if(flag, x -> x + 1, x -> x + 100)
            ys = map(xs, f)
            ys
            """);
        var bCache = new SolveCache();
        Assert.Equal(new object[] { 2d, 3d }, Assert.IsType<object[]>(
            branchScript.RunCached(new Dictionary<string, object> { ["flag"] = true, ["xs"] = new object[] { 1d, 2d } }, null, bCache)["R"]));
        Assert.Equal(new object[] { 101d, 102d }, Assert.IsType<object[]>(
            branchScript.RunCached(new Dictionary<string, object> { ["flag"] = false, ["xs"] = new object[] { 1d, 2d } }, null, bCache)["R"]));
    }

    [Fact]
    public void ExternalInputDelegatesAreConservativelyUncached()
    {
        int calls = 0;
        var script = Script.Compile("y = fn(x)\ny");
        var cache = new SolveCache();
        Native fn = a => { calls++; return (double)a[0] + 1d; };

        Assert.Equal(2d, script.RunCached(new Dictionary<string, object> { ["fn"] = fn, ["x"] = 1d }, null, cache)["R"]);
        Assert.Equal(2d, script.RunCached(new Dictionary<string, object> { ["fn"] = fn, ["x"] = 1d }, null, cache)["R"]);
        Assert.Equal(2, calls);
        Assert.Equal((0, 1), (cache.Hits, cache.Misses));
    }

    [Fact]
    public void LazyGuardsAndConditionalBranchesAreProtected()
    {
        var lib = CountingLibrary(out var calls);
        var script = Script.Compile("""
            in { flag: Boolean, bad: Number, x: Number }
            picked = if(flag, bad + 1, cache { expensive(x) })
            picked
            """);
        var cache = new SolveCache();

        // Untaken branch has wrong type ("oops") for Number guard: must NOT throw on miss or hit.
        var r1 = script.RunCached(new Dictionary<string, object> { ["flag"] = false, ["bad"] = "oops", ["x"] = 3d }, lib, cache);
        Assert.Equal(30d, r1["R"]);
        Assert.Equal(1, calls());

        var r2 = script.RunCached(new Dictionary<string, object> { ["flag"] = false, ["bad"] = "oops", ["x"] = 3d }, lib, cache);
        Assert.Equal(30d, r2["R"]);
        Assert.Equal(1, calls());
        Assert.Equal((1, 0), (cache.Hits, cache.Misses));

        // Flipping flag forces the bad guard and throws.
        var ex = Assert.Throws<InvalidOperationException>(() =>
            script.RunCached(new Dictionary<string, object> { ["flag"] = true, ["bad"] = "oops", ["x"] = 3d }, lib, cache));
        Assert.Contains("expects Number, received Text", ex.Message);

        // MissingInput on untaken branch is also safe until taken.
        var r3 = script.RunCached(new Dictionary<string, object> { ["flag"] = false, ["x"] = 3d }, lib, cache);
        Assert.Equal(30d, r3["R"]);
        Assert.Equal(1, calls()); // inner cache { expensive(x) } still hits!
        Assert.Throws<InvalidOperationException>(() =>
            script.RunCached(new Dictionary<string, object> { ["flag"] = true, ["x"] = 3d }, lib, cache));
    }

    [Fact]
    public void ExpansionAndTickBudgetsRemainEnforcedAcrossCacheHits()
    {
        // Repeated hits on a cached list of 50,000 items must still reach the limit of the evaluation
        // without re-running range() past its first call.
        var expansionScript = Script.Compile("range(450) |> map(i -> cache { reverse(items) })");
        var cache = new SolveCache();
        Assert.Contains("more than 20 million list items",
            Assert.Throws<InvalidOperationException>(() => expansionScript.RunCached(new Dictionary<string, object> { ["items"] = Enumerable.Repeat<object>(1d, 50_000).ToArray() }, null, cache)).Message);
        Assert.True(cache.Hits >= 390);

        // Returning a cached collection after reserving most of the budget must still fail.
        var reserveLib = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["reserve"] = (Native)(a => { ExpansionBudget.Reserve((long)(double)a[0]); return 0d; })
        };
        var guardedExpansion = Script.Compile("""
            in { r: Number }
            start = reserve(r)
            data = cache { reverse([1, 2, 3]) }
            data
            """);
        var eCache = new SolveCache();
        Assert.Equal(new object[] { 3d, 2d, 1d }, Assert.IsType<object[]>(
            guardedExpansion.RunCached(new Dictionary<string, object> { ["r"] = 0d }, reserveLib, eCache)["R"]));
        Assert.Contains("more than 20 million list items",
            Assert.Throws<LimitException>(() =>
                guardedExpansion.RunCached(new Dictionary<string, object> { ["r"] = ExpansionBudget.Limit - 2d }, reserveLib, eCache)).Message);

        // Tick budget must still be charged on cache hits inside loops.
        var tickScript = Script.Compile("""
            xs = range(2000)
            range(10000) |> map(i -> cache { sum_by(xs, x -> x * 2 + 1) })
            """);
        // A library that can change keeps callbacks in the interpreter, which looks the block up for every item.
        var mutable = new Dictionary<string, object>();
        var tCache = new SolveCache();
        Assert.Contains("more than 100 million steps",
            Assert.Throws<InvalidOperationException>(() => tickScript.RunCached(null, mutable, tCache)).Message);
    }

    [Fact]
    public void ReentrantCachedCallAndDeepFlatScopesWorkSafely()
    {
        var cache = new SolveCache();
        var inner = Script.Compile("a = x * 2\na");
        var lib = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["nested"] = (Native)(a => inner.RunCached(new Dictionary<string, object> { ["x"] = a[0] }, null, cache)["R"])
        };
        var outer = Script.Compile("y = nested(v)\ny + 1");
        Assert.Equal(11d, outer.RunCached(new Dictionary<string, object> { ["v"] = 5d }, lib, cache)["R"]);
        Assert.Equal(11d, outer.RunCached(new Dictionary<string, object> { ["v"] = 5d }, lib, cache)["R"]);
        Assert.Equal((2, 0), (cache.Hits, cache.Misses));

        // > 20 flat bindings exercise Scope chain collapse to dictionary.
        var lines = Enumerable.Range(1, 30).Select(i => $"v{i} = {(i == 1 ? "x" : $"v{i - 1} + 1")}");
        var deepScript = Script.Compile(string.Join("\n", lines) + "\nv30");
        var deepCache = new SolveCache();
        Assert.Equal(30d, deepScript.RunCached(new Dictionary<string, object> { ["x"] = 1d }, null, deepCache)["R"]);
        Assert.Equal(30d, deepScript.RunCached(new Dictionary<string, object> { ["x"] = 1d }, null, deepCache)["R"]);
        Assert.Equal(30d, deepScript.Run(new Dictionary<string, object> { ["x"] = 1d }));
        Assert.True(deepCache.Hits >= 28);
        Assert.Equal(0, deepCache.Misses);
    }

    [Fact]
    public void ModuleBindingsAndTreesCacheCleanly()
    {
        int calls = 0;
        var lib = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["slow"] = (Native)(a => { calls++; return (double)a[0] * 3d; })
        };
        var script = Script.Compile("a = helper(x)\nout { a, shared }", "shared = slow(7)\nhelper = v -> v + shared");
        var cache = new SolveCache();

        var r1 = script.RunCached(new Dictionary<string, object> { ["x"] = 1d }, lib, cache);
        Assert.Equal(22d, r1["a"]);
        Assert.Equal(21d, r1["shared"]);
        Assert.Equal(1, calls);

        var r2 = script.RunCached(new Dictionary<string, object> { ["x"] = 2d }, lib, cache);
        Assert.Equal(23d, r2["a"]);
        Assert.Equal(21d, r2["shared"]);
        Assert.Equal(1, calls); // module binding `shared` was reused!

        // Tree keys and Tree results cache properly.
        var treeScript = Script.Compile("doubled = map(t, v -> v * 2)\ndoubled");
        var tCache = new SolveCache();
        var t1 = new Tree(new Dictionary<string, object[]> { ["0;1"] = [1d, 2d], ["0;2"] = [3d] });
        var t2 = new Tree(new Dictionary<string, object[]> { ["0;1"] = [1d, 2d], ["0;2"] = [3d] });
        var t3 = new Tree(new Dictionary<string, object[]> { ["0;1"] = [1d, 2d], ["0;2"] = [9d] });
        var out1 = Assert.IsType<Tree>(treeScript.RunCached(new Dictionary<string, object> { ["t"] = t1 }, null, tCache)["R"]);
        Assert.Equal(new object[] { 6d }, out1.Branches["0;2"]);
        var out2 = Assert.IsType<Tree>(treeScript.RunCached(new Dictionary<string, object> { ["t"] = t2 }, null, tCache)["R"]);
        Assert.Equal(new object[] { 6d }, out2.Branches["0;2"]);
        Assert.Equal((1, 0), (tCache.Hits, tCache.Misses));
        var out3 = Assert.IsType<Tree>(treeScript.RunCached(new Dictionary<string, object> { ["t"] = t3 }, null, tCache)["R"]);
        Assert.Equal(new object[] { 18d }, out3.Branches["0;2"]);
        Assert.Equal((0, 1), (tCache.Hits, tCache.Misses));
    }

    [Fact]
    public void GlobalShadowingByInputsInvalidatesCache()
    {
        var script = Script.Compile("v = pi * 2\nv");
        var cache = new SolveCache();
        Assert.Equal(Math.PI * 2, script.RunCached(null, null, cache)["R"]);
        Assert.Equal(6d, script.RunCached(new Dictionary<string, object> { ["pi"] = 3d }, null, cache)["R"]);
        Assert.Equal((0, 1), (cache.Hits, cache.Misses));
        Assert.Equal(Math.PI * 2, script.RunCached(null, null, cache)["R"]);
        Assert.Equal((0, 1), (cache.Hits, cache.Misses));
    }

    [Fact]
    public void ClosuresAndOverloadsAreNeverRetainedAcrossRuns()
    {
        var cache = new SolveCache();
        WeakReference<object>? capturedClosure = null;
        var script = Script.Compile("""
            in { k: Number, xs: List }
            f = overload((v: Number) -> v + k, (v: Text) -> v)
            spy = inspect(f)
            ys = map(xs, f)
            out { ys, spy }
            """);

        void RunOnce()
        {
            var lib = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["inspect"] = (Raw)(args =>
                {
                    capturedClosure = new WeakReference<object>(args[0]);
                    return 1d;
                })
            };
            var res = script.RunCached(new Dictionary<string, object>
            {
                ["k"] = 5d,
                ["xs"] = new object[] { 1d, 2d }
            }, lib, cache);
            Assert.Equal(new object[] { 6d, 7d }, Assert.IsType<object[]>(res["ys"]));
        }

        RunOnce();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.NotNull(capturedClosure);
        Assert.False(capturedClosure!.TryGetTarget(out _), "SolveCache must not retain closures across runs.");
    }

    [Fact]
    public void OptimizedDispatchPreservesDefaultsShadowingAndErrors()
    {
        var script = Script.Compile("""
            f = (x: Number, scale = 10) -> x * scale
            a = f(3)
            b = map([1, 2, 3], f)
            c = filter([1, 2, 3, 4], v -> v % 2 == 0)
            d = sort_by([3, 1, 2], v -> -v)
            out { a, b, c, d, s: sum(b), avg: average(b), rev: reverse(c), n: len(d), first: at(d, 0) }
            """);
        var cache = new SolveCache();
        var r1 = script.RunCached(null, null, cache);
        var r2 = script.RunOutputs();
        Assert.Equal(30d, r1["a"]);
        Assert.Equal(new object[] { 10d, 20d, 30d }, Assert.IsType<object[]>(r1["b"]));
        Assert.Equal(new object[] { 2d, 4d }, Assert.IsType<object[]>(r1["c"]));
        Assert.Equal(new object[] { 3d, 2d, 1d }, Assert.IsType<object[]>(r1["d"]));
        Assert.Equal(60d, r1["s"]);
        Assert.Equal(20d, r1["avg"]);
        Assert.Equal(new object[] { 4d, 2d }, Assert.IsType<object[]>(r1["rev"]));
        Assert.Equal(3d, r1["n"]);
        Assert.Equal(3d, r1["first"]);
        Assert.Equal(r2["s"], r1["s"]);

        // Division by zero retains exact line/column diagnostic and never poisons cache.
        var errScript = Script.Compile("a = 10 / x\na");
        var errCache = new SolveCache();
        var ex = Assert.Throws<InvalidOperationException>(() =>
            errScript.RunCached(new Dictionary<string, object> { ["x"] = 0d }, null, errCache));
        Assert.Contains("Division by zero", ex.Message);
        Assert.Contains("Line 1", ex.Message);
        Assert.Equal(5d, errScript.RunCached(new Dictionary<string, object> { ["x"] = 2d }, null, errCache)["R"]);
        Assert.Equal(5d, errScript.RunCached(new Dictionary<string, object> { ["x"] = 2d }, null, errCache)["R"]);
        Assert.Equal((1, 0), (errCache.Hits, errCache.Misses));
    }
}
