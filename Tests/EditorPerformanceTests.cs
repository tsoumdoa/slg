using Xunit;

namespace Slg;

public sealed class EditorPerformanceTests
{
    private const string HigherOrderModule =
        "_scale = (n: Number) -> n * 2\n" +
        "make_pt = (n: Number) -> point(_scale(n), 0)\n" +
        "apply_pt = (p: Point, f: Function) -> f(p)\n" +
        "pick = overload((p: Point) -> p.x, (c: Circle) -> c.radius)";

    [Fact]
    public void PreIndexedMembersMatchCompletionAcrossAllTypes()
    {
        foreach (string type in Editing.TypeNames)
        {
            if (type is "List" or "Tree" or "Function") continue;
            var indexed = Editing.MembersOf(type);
            var completed = Editing.Complete("item.", types: new Dictionary<string, string> { ["item"] = type });
            if (indexed.Count == 0)
            {
                if (type != "Geo") Assert.Empty(completed);
                continue;
            }
            Assert.Equal(indexed, completed);
            foreach (string entry in indexed)
            {
                string member = entry.Split(' ')[0];
                Assert.True(Editing.HasMember(type, member), $"Missing HasMember({type}, {member})");
            }
            Assert.False(Editing.HasMember(type, "__nonexistent__"));
        }
        Assert.False(Editing.HasMember("UnknownType", "x"));
    }

    [Fact]
    public void SignatureHandlesShadowingAndPriorCallsAccurately()
    {
        // Prior call to filter(...) must not falsely treat filter as shadowed.
        const string priorCall = "xs = [1, 2, 3]\nkept = xs |> filter(n -> n > 1)\nfilter(kept, ";
        Assert.Equal("filter(items, predicate) → List", Editing.Signature(priorCall));

        // Your own functions replace a built-in. Data with the same name does not.
        Assert.Equal("filter(items, predicate) → List", Editing.Signature("filter = 1\nfilter("));
        Assert.Equal("filter(a: Number)", Editing.Signature("filter = (a: Number) -> a\nfilter("));
        Assert.Equal("filter(items, predicate) → List", Editing.Signature("map([1, 2], filter -> filter("));
        Assert.Equal("filter(items, predicate) → List", Editing.Signature("in { filter: Number }\nfilter("));

        // Line-preserving and same-type overloads still inspect receiver type.
        Assert.Equal("trim(from, to) → Line   0 ≤ from < to ≤ 1",
            Editing.Signature("line(origin, point(1, 0)) |> trim("));
        Assert.Equal("trim(from, to) → Curve   0 ≤ from < to ≤ 1",
            Editing.Signature("circle(2) |> trim("));
        Assert.Equal("lerp(b: Point, t) → Point", Editing.Signature("origin |> lerp("));

        // Outside any call (inside out/list braces) returns null.
        Assert.Null(Editing.Signature("out { a: rec(1, 2), b: "));
        Assert.Null(Editing.Signature("[1, 2, "));
    }

    [Fact]
    public void ScopeGuardsHandleComparisonsAndInPrefixIdentifiers()
    {
        Assert.Contains("if(condition, then, else) → value", Editing.Complete("if(a == 1, i"));
        Assert.Equal("if(condition, then, else) → value", Editing.Signature("if(a <= 2 and b != 3, "));
        Assert.Equal("interval(a, b) → Interval", Editing.Signature("interval(1, "));
        Assert.Contains("width", Editing.Complete("in { width: Number }\nwid"));
        Assert.Empty(Editing.Complete("in { wid"));
        Assert.Empty(Editing.Complete("out { a: 1, wid"));
    }

    [Fact]
    public void PipeCompletionReusesSingleProbeForScopeAndReceiver()
    {
        const string prefix = "pt = origin\nshift_pt = (p: Point) -> move(p, :Z)\npt |> ";
        var items = Editing.CompleteWithReceiver(prefix, null, null, out string receiver, null, out var scope);
        Assert.Equal("Point", receiver);
        Assert.True(scope.IsCustom("shift_pt"));
        Assert.Contains("shift_pt()", items);
        Assert.Contains(items, s => s.StartsWith("move(offset:", StringComparison.Ordinal));
        Assert.DoesNotContain(items, s => s.StartsWith("trim(", StringComparison.Ordinal));
    }

    [Fact]
    public void ModuleInfoReuseIsStatelessAndSupportsCallbackProbes()
    {
        var lib = new Editing.ModuleInfo(HigherOrderModule);
        // Repeat enough times to catch any shared mutable budget/receiver leaks.
        for (int i = 0; i < 60; i++)
        {
            var outputs = Editing.InferOutputs("p = make_pt(3)\nout { a: apply_pt(p, q -> q.x), b: pick(p) }", null, lib);
            Assert.Equal("Number", outputs["a"]);
            Assert.Equal("Number", outputs["b"]);

            var members = Editing.Complete("apply_pt(origin, q -> q.", module: lib);
            Assert.Contains("x → Number", members);
            Assert.DoesNotContain("area → Number", members);

            Assert.Equal("make_pt(n: Number) → Point", Editing.Signature("make_pt(", module: lib));
        }

        // Verify local hints inside callbacks passed into module higher-order functions.
        Editing.ModuleInfo? cached = lib;
        const string draft = "p = make_pt(3)\nout { v: apply_pt(p, q -> q.x) }";
        Editing.AnalyzeDraft(draft, HigherOrderModule, null, out var hints, out var draftOutputs, ref cached);
        Assert.Same(lib, cached);
        Assert.Equal("Number", draftOutputs["v"]);
        Assert.Contains(hints, h => h.Name == "q" && h.Type == "Point");
        Assert.Contains(hints, h => h.Name == ".x" && h.Type == "Number");
        Assert.All(hints, h => Assert.Equal(h.Name.TrimStart('.'), draft.Substring(h.Start, h.Length)));
    }

    [Fact]
    public void AnalyzeDraftReusesUnchangedModuleAndInvalidatesStaleModule()
    {
        const string modA = "shape = (n: Number) -> point(n, 0)";
        const string modB = "shape = (n: Number) -> circle(n)";
        Editing.ModuleInfo? cached = null;

        Editing.AnalyzeDraft("shape(2)", modA, null, out _, out var outA1, ref cached);
        Assert.Equal("Point", outA1["R"]);
        Assert.NotNull(cached);
        var firstInstance = cached;

        // Same module string must reuse the exact ModuleInfo instance.
        Editing.AnalyzeDraft("shape(3)", modA, null, out _, out var outA2, ref cached);
        Assert.Equal("Point", outA2["R"]);
        Assert.Same(firstInstance, cached);

        // Changed module string must rebuild and never return stale types.
        Editing.AnalyzeDraft("shape(3)", modB, null, out _, out var outB, ref cached);
        Assert.Equal("Circle", outB["R"]);
        Assert.NotSame(firstInstance, cached);

        // Invalid module must still report lib diagnostic even with a cached prior ModuleInfo.
        var ex = Assert.Throws<FormatException>(() =>
            Editing.AnalyzeDraft("shape(3)", "shape = ( ->", null, out _, out _, ref cached));
        Assert.StartsWith("lib: ", ex.Message);

        // Clearing module clears the cached snapshot.
        Editing.AnalyzeDraft("1 + 2", "", null, out _, out var outEmpty, ref cached);
        Assert.Equal("Number", outEmpty["R"]);
        Assert.Null(cached);
    }
}
