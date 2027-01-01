namespace Slg;

public static partial class Editing
{
    // Built-in pipe candidates only. Most operations lift over collections,
    // but some consume a list or require one scalar as their first argument.
    private static bool SupportsReceiver(Overload candidate, string type, string kind, int rank)
    {
        if (kind.Length == 0) return true;
        if (rank < candidate.Rank) return false;
        return candidate.Name switch
        {
            "mesh" or "polyline" or "loft" => rank > 0,
            "planar" => type != "Line",
            "join" => type is "" or "Number" or "Boolean" or "Text",
            "if" => rank == 0,
            "overload" => kind == "Function",
            // with_paths accepts a flat list of numeric indices or a list of paths.
            "with_paths" => kind == "List" && rank <= 2 && type is "" or "Number",
            _ => true
        };
    }
}
