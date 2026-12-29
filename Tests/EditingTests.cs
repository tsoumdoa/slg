using Xunit;

namespace Slg;

public class EditingTests
{
    [Fact]
    public void FormatAlignsPipesAndPreservesComments()
    {
        var result = Editing.Format("a=[1,2] |>reverse()|>take(1) // |> comment\na |>sum()");
        Assert.Equal("a = [1, 2]\n  |> reverse()\n  |> take(1)  // |> comment\na\n  |> sum()", result);
        Assert.Equal(result, Editing.Format(result));
        Assert.Equal(2d, Script.Compile(result).Run());
    }

    [Theory]
    [InlineData("out {\n first: [1,2] |> sum(),\n other: 2 >= 1\n}")]
    [InlineData("[1,2] |> map(x-> [x] |> sum()) |> filter(x->x!=0)")]
    [InlineData("a=1; a==1")]
    [InlineData("1.2e-3<=2")]
    public void FormatIsStable(string script)
    {
        var result = Editing.Format(script);
        Assert.Equal(result, Editing.Format(result));
        Assert.Equal(Script.Compile(script).RunOutputs(), Script.Compile(result).RunOutputs());
    }

    [Theory]
    [InlineData("r = rec(2,3)\nr.", "width", "radius")]
    [InlineData("r = rec(2,3) |> move(z)\nout { pt: r.", "center", "radius")]
    [InlineData("r = rec(2,3)\nr.center.", "x", "area")]
    [InlineData("line(origin, point(1,2)) |> trim(0,1).", "end", "width")]
    public void SuggestReceiverMembers(string prefix, string include, string exclude)
    {
        var choices = Editing.Complete(prefix);
        Assert.Contains(choices, c => c.StartsWith(include));
        Assert.DoesNotContain(choices, c => c.StartsWith(exclude));
    }

    [Fact]
    public void NestedSignatureAndNames()
    {
        Assert.StartsWith("move(", Editing.Signature("move(point(1,2), "));
        Assert.StartsWith("vector(", Editing.Signature("move(origin, vector("));
        Assert.Contains("spacing", Editing.Complete("sp", ["spacing"]));
        Assert.Contains("width", Editing.Complete("width = 2\nwi"));
    }

    [Fact]
    public void MissingMembersIdentifyTheLocation()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Script.Compile("p = 1\np.centerr").Run());
        Assert.Contains("Line 2, column 3", error.Message);
        Assert.Contains("centerr", error.Message);
    }
}
