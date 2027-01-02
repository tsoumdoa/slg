using Xunit;

namespace Slg;

/// <summary>The readable form of an operation, whether it comes from C# or from text.</summary>
public class OpSignatureTests
{
    private static readonly Op Wrap = new("wrap_in", "", "wrap_in(\"a\")",
        (string text, string open = "(", string close = ")", string between = "\", [", bool twice = false, double gap = 0.5, double? width = null) => open + text + close);

    [Fact]
    public void AnyTextCanBeADefault()
    {
        const string expected = """wrap_in(text: Text, [open: Text = "("], [close: Text = ")"], [between: Text = "\", ["], [twice: Boolean = false], [gap = 0.5], [width]) → Text""";
        var signature = Wrap.Signatures[0];
        Assert.Equal(expected, signature.Text);
        Assert.Equal(1, signature.Required);
        Assert.Equal(7, signature.Parameters.Length);

        // Host.txt and hand-written signatures go the other way.
        var read = OpSignature.Parse(expected);
        Assert.Equal(expected, read.Text);
        Assert.Equal(signature.PipeText, read.PipeText);
        Assert.Equal("Text", read.Result);
        Assert.Equal(signature.Parameters.Select(p => (p.Name, p.Type, p.Optional)), read.Parameters.Select(p => (p.Name, p.Type, p.Optional)));
    }

    [Theory]
    [InlineData("f(\"(\", g(1, [2, 3]), \"a\\\"b,\")", "f", new[] { "\"(\"", "g(1, [2, 3])", "\"a\\\"b,\"" }, false)]
    [InlineData("degrees(f(0.5))", "f", new[] { "0.5" }, false)]
    [InlineData("my_f(1) + f(2)", "f", new[] { "2" }, false)]
    [InlineData("[1, 2]\n|> f(\n    3,\n    x -> x)", "f", new[] { "3", "x -> x" }, true)]
    [InlineData("f() // f(1)", "f", new string[0], false)]
    [InlineData("\"f(1)\"", "f", null, false)]
    public void TheArgumentsOfAnExampleAreFoundAnywhere(string example, string name, string[]? expected, bool piped)
    {
        Assert.Equal(expected, Editing.ExampleArguments(example, name, out bool found));
        Assert.Equal(piped, found);
    }

    [Fact]
    public void ADescribedHostKeepsItsConversions()
    {
        // Without the plug-in the same types convert as with it.
        Assert.NotEmpty(Catalog.Current.Ops);
        string text = HostFile.Write([Wrap]);
        Assert.Contains("  Point: Vector\n", text);
        Assert.Equal(Wrap.Signatures[0].Text, Assert.Single(HostFile.Read(text)).Signatures[0].Text);
        // A shared name has a line of help for each thing it does.
        var shared = HostFile.Write([new("f", "One.", "f(1)", (double n) => n), new("f", "Two.", "f(\"a\")", (string s) => s)]);
        Assert.Equal("One.\nTwo.", Assert.Single(HostFile.Read(shared)).Help);
    }

    [Fact]
    public void ASharedNameDescribesEachMeaningOnALineOfItsOwn()
    {
        Op[] shared = [new("size", "The length of a text.", "size(\"ab\")", (string text) => text.Length), new("size", "The sum of a list.", "size([1])", (double[] items) => items.Sum())];
        var op = Assert.Single(Catalog.Combine(shared));
        Assert.Equal("The length of a text.\nThe sum of a list.", op.Help);
        var read = Assert.Single(HostFile.Read(HostFile.Write(shared)));
        Assert.Equal(op.Help, read.Help);
        Assert.Equal(op.Signatures.Select(s => s.Text), read.Signatures.Select(s => s.Text));
    }
}
