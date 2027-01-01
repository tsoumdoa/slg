using System.Runtime.CompilerServices;
using Xunit;

namespace Slg;

public class HostFileTests
{
    [Fact]
    public void TheDescriptionForOtherToolsIsCurrent()
    {
        string path = Path.Combine(Path.GetDirectoryName(Here())!, "..", "Core", "Ops", "Host.txt");
        Geometry.Library(1); // loads the plug-in, which declares its operations
        string current = HostFile.Write(Catalog.Host);
        string saved = File.Exists(path) ? File.ReadAllText(path).ReplaceLineEndings("\n") : "";
        if (current == saved) return;
        File.WriteAllText(path, current);
        Assert.Fail("Core/Ops/Host.txt was out of date. It has been written again, so build and run the tests once more.");

        static string Here([CallerFilePath] string path = "") => path;
    }
}
