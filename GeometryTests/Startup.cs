using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

namespace Slg;

internal static class Startup
{
    // .NET only probes for .dll files, and the plug-in is a .gha.
    [ModuleInitializer]
    internal static void Load() => AssemblyLoadContext.Default.Resolving += (context, name) =>
        name.Name == "Slg.Grasshopper" ? context.LoadFromAssemblyPath(Path.Combine(AppContext.BaseDirectory, "Slg.Grasshopper.gha")) : null;
}
