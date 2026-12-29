using Xunit;

namespace Slg;

public class InferenceTests
{
    private static readonly Dictionary<string, string> Wires = new()
    {
        ["frames"] = "Tree<Rectangle>", ["pathsIn"] = "Curve[]", ["pt"] = "Point",
        ["lines"] = "Line[]", ["distance"] = "Number"
    };

    [Theory]
    [InlineData("frames.", "width", "radius")]
    [InlineData("pathsIn.", "closed", "direction")]
    [InlineData("lines.direction.", "length", "start")]
    [InlineData("pts = frames.corners; pts.", "x", "width")]
    [InlineData("out { sample: point_at(pathsIn, 0.5).", "y", "length")]
    [InlineData("out {\n tip: line(pt, origin).end.", "z", "length")]
    [InlineData("map(lines, item -> item.", "direction", "closed")]
    [InlineData("frames |> filter(f -> f.", "area", "radius")]
    [InlineData("foo = frames |> map(f -> f.center.", "x", "area")]
    [InlineData("map(frames, f -> f.center) |> at(0).", "x", "area")]
    [InlineData("lines |> trim(0.2, 0.8).", "direction", "closed")]
    [InlineData("p = pt |> move(z * 2m); p.", "x", "length")]
    [InlineData("lines |> map(l -> l.start) |> filter(p -> p.", "x", "length")]
    [InlineData("out { tips: frames |> branches(b -> at(b, 0).", "width", "radius")]
    public void DotSuggestionsUseTheReceiver(string prefix, string include, string exclude)
    {
        var choices = Editing.Complete(prefix, types: Wires);
        Assert.Contains(choices, item => item.StartsWith(include + " →"));
        Assert.DoesNotContain(choices, item => item.StartsWith(exclude + " →"));
    }

    [Fact]
    public void SuggestionsUseThePipedArgument()
    {
        var point = Editing.Complete("pt |> ", types: Wires);
        Assert.Contains(point, entry => entry.StartsWith("rec("));
        Assert.DoesNotContain(point, entry => entry.StartsWith("trim("));
        Assert.Contains(Editing.Complete("pathsIn |> tr", types: Wires), entry => entry.StartsWith("trim("));
        Assert.Contains("frames → Tree<Rectangle>", Editing.Complete("fra", types: Wires));
        Assert.StartsWith("rec(width, height)", Editing.Signature("pt |> rec(", Wires));
        Assert.StartsWith("circle()", Editing.Signature("distance |> circle(", Wires));
        Assert.StartsWith("map(function)", Editing.Signature("lines |> map(", Wires));
        Assert.StartsWith("move(offset", Editing.Signature("pt |> move("));
        Assert.StartsWith("move(geometry", Editing.Signature("move(pt, "));
    }

    [Fact]
    public void TypeAnalysisDoesNotEvaluateValues()
    {
        var outputs = Editing.InferOutputs("""
            shift = delta -> p -> move(p, delta)
            centers = map(frames, f -> f.center)
            out {
                a: map(centers, shift(z)),
                b: line(pt, origin).direction,
                c: circle(1).diameter,
                d: point_at(pathsIn, distance),
                e: 1 / 0,
                f: [pt, 1],
                g: missing,
                h: pathsIn.closed
            }
            """, Wires);
        Assert.Equal("Point", outputs["a"]);
        Assert.Equal("Vector", outputs["b"]);
        Assert.Equal("Number", outputs["c"]);
        Assert.Equal("Point", outputs["d"]);
        Assert.Equal("Number", outputs["e"]);
        Assert.Equal("Boolean", outputs["h"]);
        Assert.False(outputs.ContainsKey("f"));
        Assert.False(outputs.ContainsKey("g"));
    }

    [Fact]
    public void MalformedMixedAndDynamicInputsDegradeGracefully()
    {
        Assert.Empty(Editing.InferOutputs("out { shape: fn("));
        Assert.Empty(Editing.InferOutputs("f = x -> x(x); f(f)"));
        Assert.Empty(Editing.Complete("// radius.", types: Wires));
        Assert.Empty(Editing.Complete("frames.area.", types: Wires));
        Assert.Contains("x → Number", Editing.Complete("external."));
        Assert.Equal("Rectangle", Editing.InferOutputs("frames", Wires)["R"]);
    }
}
