using Xunit;

namespace Slg;

public sealed class TypeHintTests
{
    [Fact]
    public void CapturesDeclarationsWiresCallsAndOutputsWithoutExecution()
    {
        const string source = "pads = frame.corners |> map(p -> circle(p, 1 / 0))\r\nout { centers: pads.center }";
        var hints = Editing.InferHints(source, new Dictionary<string, string> { ["frame"] = "Rectangle" }, out var outputs);
        Assert.Equal("Point", outputs["centers"]);
        Assert.Equal(["pads", "frame", ".corners", "map", "p", "circle", "p", "centers", "pads", ".center"],
            hints.Select(h => h.Name));
        Assert.Equal(["List<Circle>", "Rectangle", "List<Point>", "List<Circle>", "Point", "Circle",
            "Point", "List<Point>", "List<Circle>", "List<Point>"], hints.Select(h => h.Type));
        foreach (var hint in hints)
            Assert.Equal(hint.Name.TrimStart('.'), source.Substring(hint.Start, hint.Length));
    }

    [Fact]
    public void OmitsConflictingGenericParameterHints()
    {
        const string source = "id = item -> item; [id(origin), id(2)]";
        var hints = Editing.InferHints(source, null, out _);
        Assert.DoesNotContain(hints, h => h.Name == "item");
        Assert.Equal(["Function", "Point", "Number"], hints.Where(h => h.Name == "id").Select(h => h.Type));
    }

    [Fact]
    public void DistinguishesShadowingAndIgnoredText()
    {
        const string source = "// p\rp = origin; f = (p: Number) -> p + 1; out { a: p, b: f(2), c: \"p\" }";
        var hints = Editing.InferHints(source, null, out _);
        Assert.Equal(["Point", "Number", "Number", "Point"], hints.Where(h => h.Name == "p").Select(h => h.Type));
    }

    [Fact]
    public void PreservesAxisHintsInLoweredDirectionPipes()
    {
        var hints = Editing.InferHints("world_xy |> :Z |> 12mm", null, out _);
        Assert.Equal(["Plane", "Vector"], hints.Select(h => h.Type));
        var named = Editing.InferHints("movement = world_xy; origin |> movement.x |> 12mm", null, out _);
        Assert.Equal(2, named.Count(h => h.Name == "movement" && h.Type == "Plane"));
    }
}
