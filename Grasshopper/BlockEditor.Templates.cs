namespace Slg;

internal sealed partial class BlockEditor
{
    // The selected completion already excludes the pipe receiver. Defaults
    // display as "= ..." so leave them to the callee, including in overloads.
    private static string? SignatureSnippet(string name, string displayedSignature)
    {
        if (!Identifier(name) || !displayedSignature.StartsWith(name + "(", StringComparison.Ordinal)) return null;
        int start = name.Length + 1, end = displayedSignature.IndexOf(')', start);
        if (end < start) return null;
        string parameters = displayedSignature[start..end].Trim();
        if (parameters.Length == 0) return name + "()";

        var args = new List<string>();
        foreach (string parameter in parameters.Split(',', StringSplitOptions.TrimEntries))
        {
            if (parameter == "…" || parameter.Contains('=') ||
                (parameter.StartsWith('[') && parameter.EndsWith(']'))) break;
            int colon = parameter.IndexOf(':');
            string id = colon < 0 ? parameter : parameter[..colon].TrimEnd();
            if (!Identifier(id)) return null;
            string type = colon < 0 ? "" : parameter[(colon + 1)..].TrimStart();
            args.Add(Placeholder(id, type));
        }
        return name + "(" + string.Join(", ", args) + ")";

        static bool Identifier(string id) => id.Length > 0 && !char.IsAsciiDigit(id[0]) &&
            id.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');
    }

    private static string Placeholder(string id, string type)
    {
        // Prefer a usable literal for a known type. A generic argument keeps
        // its parameter name so that selecting it exposes the intended input.
        string key = id.ToLowerInvariant();
        return type switch
        {
            "Number" => Numeric(key) ?? "2",
            "Text" => "\"text\"",
            "Boolean" => "true",
            "Vector" => key switch { "xaxis" => ":X", "yaxis" => ":Y", _ => ":Z" },
            "Point" or "Point|Plane" => key switch
            {
                "via" => "point(1, 1)", "to" or "end" or "b" => "point(2, 0)", _ => "origin"
            },
            "Plane" => "world_xy",
            "Line" => "line(origin, point(2, 0))",
            "Arc" => "arc(2, 90deg)",
            "Circle" => "circle(2)",
            "Ellipse" => "ellipse(3, 2)",
            "Curve" or "Rectangle" or "Geometry" or "Geo" => "rec(3, 2)",
            "Box" => "box(3, 2, 1)",
            "Sphere" => "sphere(2)",
            "Cylinder" => "cylinder(2, 3)",
            "Surface" => "extrude(line(origin, point(2, 0)), :Z)",
            "Brep" => "solid_extrude(rec(3, 2), :Z)",
            "Mesh" => "mesh(rec(3, 2).corners, [[0, 1, 2, 3]])",
            "Interval" => "interval(0, 1)",
            "Transform" => "translation(:Z)",
            "Color" => "rgb(120, 180, 90)",
            "Tree" => "tree([[1, 2], [3]])",
            "List" => key == "branches" ? "[[1], [2]]" : "[1, 2, 3]",
            "Point[]" => "rec(3, 2).corners",
            "Number[][]" => key == "faces" ? "[[0, 1, 2, 3]]" : "[[0], [1]]",
            "Number[]" => "[0]",
            "Function" => key == "predicate" ? "item -> true" : "item -> item",
            _ => Numeric(key) ?? key switch
            {
                "axis" or "direction" or "vector" => ":Z",
                "plane" => "world_xy",
                "predicate" => "item -> true",
                "function" => "item -> item",
                "function1" => "(n: Number) -> n",
                "function2" => "(s: Text) -> s",
                "separator" => "\", \"",
                "flags" => "[true, false]",
                "path" => "[0]",
                "condition" => "true",
                "lib" or "and" or "or" or "not" => "value",
                _ => id
            }
        };

        static string? Numeric(string key) => key switch
        {
            "factor" or "multiplier" or "scale" or "exponent" or "height" or "depth" or "size" => "2",
            "count" or "stop" or "ucount" or "vcount" => "5",
            "width" => "3",
            "index" or "low" or "dx" or "dy" => "0",
            "t" or "u" or "v" => "0.5",
            "angle" or "sweep" => "45deg",
            "distance" or "step" or "length" or "radius" or "high" or "dz" => "1",
            _ => null
        };
    }
}
