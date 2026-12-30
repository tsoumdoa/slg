using Xunit;

namespace Slg;

public class PortEditingTests
{
    [Fact]
    public void ModuleShadowingKeepsDataArgumentsRenameable()
    {
        const string lib = "map = (a,b) -> a+b";
        var source = PortEditing.Change("map(1, mesh)", true, "mesh", "amount", module: lib);
        Assert.Equal("in { amount from mesh }\nmap(1, amount)", source);
        Assert.Equal(5d, Script.Compile(source, lib).Run(new Dictionary<string, object> { ["amount"] = 4d }));
    }

    [Fact]
    public void RenameTouchesOnlyFreeReferencesIncludingDefaults()
    {
        const string source = """
            // width at the top
            in { width: Number, other: Text, }
            f = (width = width, second = width) -> width + second
            g = n -> { width = n; width }
            out { width: width + f() + g(3), text: "width", member: box.width } // width at end
            """;
        var text = PortEditing.Change(source, true, "width", "size");
        Assert.Contains("in { size: Number from width, other: Text, }", text);
        Assert.Contains("(width = size, second = width) -> width + second", text);
        Assert.Contains("{ width = n; width }", text);
        Assert.Contains("out { width: size + f() + g(3), text: \"width\", member: box.width } // width at end", text);
        var script = Script.Compile(text);
        Assert.Equal("width", script.DeclaredInputs[0].From);
        Assert.Equal(["size", "other", "box"], script.InputNames());
        Assert.DoesNotContain("from width", script.SavedSource);
    }

    [Fact]
    public void ImplicitInputBecomesDeclaredAndPreservesOperation()
    {
        var text = PortEditing.Change("// mesh\r\nmesh(mesh, offset)\r\n", true, "mesh", "shape");
        Assert.Equal("// mesh\r\nin { shape from mesh }\r\nmesh(shape, offset)\r\n", text);
        Assert.Equal("in { d from offset }\n[offset(profile, d), map(rows, offset)]",
            PortEditing.Change("[offset(profile, offset), map(rows, offset)]", true, "offset", "d"));
        var appended = PortEditing.Change("in { gain: Number, }\nwidth * gain", true, "width", "w");
        Assert.Contains("gain: Number, w from width,", appended);
        Assert.Equal(6d, Script.Compile(appended).Run(new Dictionary<string, object> { ["w"] = 2d, ["gain"] = 3d }));
    }

    [Theory]
    [InlineData("map(items, size -> width + size)", "width", "size")]
    [InlineData("f = n -> { size = 1; width + size }; f(3)", "width", "size")]
    [InlineData("width + height", "width", "height")]
    [InlineData("width + x", "width", "x")]
    [InlineData("width + abs(-1)", "width", "abs")]
    [InlineData("width + 1", "width", "lib")]
    [InlineData("width + 1", "width", "bad name")]
    [InlineData("width + 1", "missing", "w")]
    [InlineData("width + 1", "width", "if")]
    public void UnsafeInputNamesAreRejected(string source, string old, string name) =>
        Assert.Throws<FormatException>(() => PortEditing.Change(source, true, old, name));

    [Fact]
    public void AddGuardAndRejectCollisionWithLib()
    {
        var added = Script.Compile(PortEditing.Change("a + 1", true, null, "height", "Number"));
        Assert.Equal("Number", Assert.Single(added.DeclaredInputs).Type);
        Assert.Throws<FormatException>(() => PortEditing.Change("a", true, null, "factor", module: "factor = 2"));
        Assert.Throws<FormatException>(() => PortEditing.Change("a", true, null, "height", "Number, extra"));
        Assert.Throws<FormatException>(() => PortEditing.Change("a", true, null, "a"));
    }

    [Fact]
    public void RemoveUnusedInputsOnlyEvenWithShadowing()
    {
        const string source = "in { extra, width: Number, }\nmap([width], extra -> extra)";
        var next = PortEditing.Change(source, true, "extra", null);
        Assert.Equal("width", Assert.Single(Script.Compile(next).DeclaredInputs).Id);
        var error = Assert.Throws<FormatException>(() => PortEditing.Change(next, true, "width", null));
        Assert.Contains("still referenced", error.Message);
        Assert.Throws<FormatException>(() => PortEditing.Change("width", true, "width", null));
        var removed = PortEditing.Change("in { extra // keep\n }; 3", true, "extra", null);
        Assert.Contains("// keep", removed);
        Assert.Equal(3d, Script.Compile(removed).Run());
    }

    [Fact]
    public void DefaultOutputEditRetainsResultAndWire()
    {
        const string source = "base = 1; // prefix\n(base + 2); // end";
        var renamed = PortEditing.Change(source, false, "R", "sum");
        Assert.Equal("base = 1; // prefix\nout { sum from R: (base + 2) }; // end", renamed);
        Assert.Equal("R", Assert.Single(Script.Compile(renamed).OutputRenames).From);
        var added = Script.Compile(PortEditing.Change(source, false, null, "twice", "base * 2"));
        Assert.Equal(["R", "twice"], added.OutputNames);
        Assert.Equal(3d, added.RunOutputs()["R"]);
        Assert.Equal(2d, added.RunOutputs()["twice"]);
        Assert.Throws<FormatException>(() => PortEditing.Change(source, false, "R", null));
    }

    [Fact]
    public void NestedOutputsAndPendingMigrationsArePreserved()
    {
        const string source = "out { top: map([1, 2], n -> { a = n; a * 2 }), // keep\n bottom: 3, }";
        var renamed = PortEditing.Change(source, false, "bottom", "base");
        var again = PortEditing.Change(renamed, false, "base", "low");
        Assert.Equal("bottom", Assert.Single(Script.Compile(again).OutputRenames).From);
        var removed = PortEditing.Change(again, false, "top", null);
        Assert.Contains("// keep", removed);
        Assert.Equal(["low"], Script.Compile(removed).OutputNames);
        var last = PortEditing.Change(removed, false, "low", null);
        Assert.Equal(3d, Script.Compile(last).Run());
        Assert.Equal(["R"], Script.Compile(last).OutputNames);
        var added = PortEditing.Change(source, false, null, "last", "[1, 2]");
        Assert.Equal(["top", "bottom", "last"], Script.Compile(added).OutputNames);
        Assert.Throws<FormatException>(() => PortEditing.Change(source, false, "top", "bottom"));
        Assert.Throws<FormatException>(() => PortEditing.Change(source, false, null, "third", "1, fourth: 2"));
    }
}
