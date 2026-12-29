using Xunit;

namespace Slg;

public class ModuleTests
{
    private const string Source = "_factor = 3\nscale = x -> x * _factor";

    [Fact]
    public void ExportedFunctionsKeepTheirPrivateDependencies()
    {
        var script = Script.Compile("_factor = 10\nscale(2)", Source);
        Assert.Equal(6d, script.Run());
    }

    [Fact]
    public void PrivateBindingsAreInvisibleToCallers()
    {
        var script = Script.Compile("_factor", Source);
        Assert.Throws<InvalidOperationException>(() => script.Run());
    }

    [Fact]
    public void ModuleFunctionsCannotSeeCanvasInputs()
    {
        var script = Script.Compile("scale(2)", "scale = x -> x * width");
        var inputs = new Dictionary<string, object> { ["width"] = 3d };
        Assert.Throws<InvalidOperationException>(() => script.Run(inputs));
    }

    [Fact]
    public void ModuleExportCannotSilentlyReplaceAnInput()
    {
        var script = Script.Compile("scale", Source);
        var inputs = new Dictionary<string, object> { ["scale"] = 3d };
        Assert.Throws<InvalidOperationException>(() => script.Run(inputs));
    }
}
