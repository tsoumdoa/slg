using Xunit;

namespace Slg;

public class LambdaBlockTests
{
    [Fact]
    public void CompletionUnderstandsUnfinishedLocalBindings()
    {
        const string point = "f = (p: Point) -> {\n q = p.";
        Assert.Equal("Point", Editing.ReceiverType(point));
        Assert.Equal(Editing.Complete("origin."), Editing.Complete(point));
        Assert.Contains("radius", Editing.Complete("f = (radius: Number) -> {\n k = rad"));
        const string helper = "helper = n -> n\nf = n -> {\n k = ";
        Assert.Contains("helper(n)", Editing.Complete(helper + "hel"));
        Assert.Equal("helper(n)", Editing.Signature(helper + "helper("));
        Assert.DoesNotContain("k", Editing.Complete(helper + "k"));
    }

    [Fact]
    public void NestedBindingsCloseAtTheirOwnSyntheticBoundaries()
    {
        const string nested = "out { a: map([origin], (p: Point) -> {\n q = p\n r = map([1], i -> {\n v = [q.";
        Assert.Equal("Point", Editing.ReceiverType(nested));
        Assert.Contains("q", Editing.Complete(nested[..^2] + "q"));
        Assert.Contains("i", Editing.Complete(nested[..^2] + "i"));
        Assert.Throws<FormatException>(() => Parser.Parse("f = n -> { v = n }\nf(1)"));
        Assert.Equal("", Editing.ReceiverType("f = n -> { v = n }\norigin."));
    }

    [Fact]
    public void SequentialLocalsHaveTypesAndDoNotLeak()
    {
        const string source = "[4, 6] |> map(w -> { half = w / 2; area = half * half; area })";
        var script = Script.Compile(source);
        Assert.Empty(script.InputNames());
        Assert.Equal(new object[] { 4d, 9d }, Assert.IsType<object[]>(script.Run()));
        var hints = Editing.InferHints(source, null, out var outputs);
        Assert.Equal("Number", outputs["R"]);
        Assert.Equal(3, hints.Count(h => h.Name == "half" && h.Type == "Number"));
        Assert.Equal(2, hints.Count(h => h.Name == "area" && h.Type == "Number"));
        foreach (var h in hints) Assert.Equal(h.Name, source.Substring(h.Start, h.Length));
    }

    [Fact]
    public void BlocksCaptureTheirOwnValuesAndOuterInputs()
    {
        const string source = """
            make = (a: Number, b = 2) -> {
              scale = a * b
              v -> { doubled = v * 2; doubled + scale + extra }
            }
            firstFn = make(3)
            secondFn = make(5)
            [firstFn(4), secondFn(4), firstFn(4)]
            """;
        var script = Script.Compile(source);
        Assert.Equal(["extra"], script.InputNames());
        Assert.Equal(new object[] { 15d, 19d, 15d }, Assert.IsType<object[]>(
            script.Run(new Dictionary<string, object> { ["extra"] = 1d })));
    }

    [Fact]
    public void ShadowingIsLocalEvenWithAnEarlierWireOrBinding()
    {
        var script = Script.Compile("k = 1; [scale, (n -> { scale = n; k = scale * 2; k })(4), scale, k]");
        Assert.Equal(["scale"], script.InputNames());
        Assert.Equal(new object[] { 5d, 8d, 5d, 1d }, Assert.IsType<object[]>(
            script.Run(new Dictionary<string, object> { ["scale"] = 5d })));
        var invalid = Script.Compile("f = n -> { a = scale + n; scale = 2; a }; f(3)");
        Assert.Contains("before its binding", Assert.Throws<FormatException>(() => invalid.InputNames()).Message);
    }

    [Fact]
    public void TrailingCommaAndModuleLocalsPreservePortRenames()
    {
        var script = Script.Compile("in { width: Number from length, }\nout { area from old: square(width), }",
            "square = w -> { half = w / 2; half * half }");
        Assert.Equal(["width"], script.InputNames());
        Assert.Equal(["area"], script.OutputNames);
        Assert.DoesNotContain("from", script.SavedSource);
        Assert.Equal(16d, script.RunOutputs(new Dictionary<string, object> { ["width"] = 8d })["area"]);
    }

    [Fact]
    public void BlocksFormatIdempotentlyWithPipes()
    {
        const string source = "[2,4]|>map(w->{half=w/2;half|>abs()|>sqrt()})";
        var formatted = Editing.Format(source);
        Assert.Equal("""
            [2, 4]
              |> map(
                w -> {
                  half = w / 2;
                  half
                    |> abs()
                    |> sqrt()
                }
              )
            """.ReplaceLineEndings("\n"), formatted);
        Assert.Equal(formatted, Editing.Format(formatted));
        Assert.Equal(Script.Compile(source).Run(), Script.Compile(formatted).Run());
    }

    [Theory]
    [InlineData("n -> {}", "result expression")]
    [InlineData("n -> { a = 3 }", "result expression")]
    [InlineData("n -> { a = }", "value after")]
    [InlineData("n -> { n = 2; n }", "Duplicate binding")]
    [InlineData("n -> { a = 2; a = 4; a }", "Duplicate binding")]
    [InlineData("n -> { out { a: n } }", "script level")]
    [InlineData("n -> { n + 1", "Expected '}'")]
    [InlineData("n => n", "->")]
    [InlineData("a && b", "'and'")]
    [InlineData("a || b", "'or'")]
    [InlineData("n ^ 2", "pow(")]
    [InlineData("xs[0]", "at(xs, 0)")]
    public void DiagnosticsSuggestValidSyntax(string source, string message)
    {
        var error = Assert.Throws<FormatException>(() => Parser.Parse(source));
        Assert.Contains("Line 1, column", error.Message);
        Assert.Contains(message, error.Message);
    }

    [Fact]
    public void SyntaxSuggestionsIgnoreCommentsTextAndNewStatements()
    {
        var result = Script.Compile("a = \"=> && || ^ xs[0]\" // ^\n[a]").Run();
        Assert.Equal("=> && || ^ xs[0]", Assert.Single(Assert.IsType<object[]>(result)));
    }
}
