using Xunit;

namespace Slg;

public class FormattingTests
{
    [Fact]
    public void PipesAlignAtEachLevelOfNestedExpressions()
    {
        const string source = "out{values:[1,2] |> map(n->[n,2]|>sum()) |>reverse(),size:2}";
        const string expected = """
            out {
              values: [1, 2]
                |> map(
                  n -> [n, 2]
                    |> sum()
                )
                |> reverse(),
              size: 2
            }
            """;
        Check(source, expected);
    }

    [Fact]
    public void HangingPipesAndCommentsDoNotSwallowStages()
    {
        const string source = "// align |> tokens\r\nnums=[1,2,3] |> // sort?\r\n reverse()|>\ntake(2)\n\nnums|>sum()";
        Check(source, """
            // align |> tokens
            nums = [1, 2, 3]  // sort?
              |> reverse()
              |> take(2)

            nums
              |> sum()
            """);
    }

    [Fact]
    public void PreservesGroupingAndCallSensitiveNewlines()
    {
        Check("v=3\n(v+1)*2", "v = 3\n(v + 1) * 2");
        Check("v=3; -v", "v = 3;\n-v");
        Check("f=(a,b)->a*-b;f (2,-3)", "f = (a, b) -> a * -b;\nf(2, -3)");
        Check("x=\n[1,2]|>reverse()|>sum()\nx", "x =\n  [1, 2]\n    |> reverse()\n    |> sum()\nx");
    }

    [Fact]
    public void KeepsLiteralAndOperatorTokensIntact()
    {
        Check("v=-.3e-2m;[v>=0,v<=0,v!=1,v==v,1--2,3 / -2]",
            "v = -.3e-2m;\n[v >= 0, v <= 0, v != 1, v == v, 1 - -2, 3 / -2]");
        Assert.Equal("point(1, 2).x", Editing.Format("point (1 , 2) . x"));
        Assert.Equal("1 .x", Editing.Format("1 . x"));
    }

    [Theory]
    [InlineData("x = (1+2) // inline = |> //\n x")]
    [InlineData("[1,2] |> map(\nn ->\nn + 2\n) |> sum()")]
    [InlineData("out { a: 1, // hello\n b: 3, }")]
    [InlineData("out {a:[1,2] |> // inside\n reverse(), b: [[1], [2]] |>flatten()}")]
    [InlineData("x=1;\n// literal |>, == 10\nx |> (v -> v+1)()")]
    [InlineData("[1,2]\n// stage\n|>reverse()\n|>sum()")]
    public void FormattingIsStable(string source) => Check(source, Editing.Format(source));

    private static void Check(string source, string expected)
    {
        var result = Editing.Format(source);
        Assert.Equal(expected.ReplaceLineEndings("\n"), result);
        Assert.Equal(result, Editing.Format(result));
        Assert.Equal(Script.Compile(source).RunOutputs(), Script.Compile(result).RunOutputs());
    }
}
