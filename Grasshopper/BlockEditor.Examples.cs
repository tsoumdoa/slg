using System.Text.RegularExpressions;

namespace Slg;

internal sealed partial class BlockEditor
{
    private bool choiceMember, choicePipe;
    private string choiceReceiver = "";
    private string? exampleInsertion;

    private string ChoiceName() => Regex.Match(choices.SelectedItem as string ?? "", @"^\w+").Value;

    private string ChoiceQuery() => choices.SelectedItem is string item && item.StartsWith("in {") ? "Input sockets" : !choiceMember ? ChoiceName()
        : choiceReceiver == "" ? "." + ChoiceName() : choiceReceiver + " members";

    private void ShowChoiceExample()
    {
        if (choices.SelectedItem is not string item) return;
        string name = ChoiceName();
        bool call = item.StartsWith(name + "(", StringComparison.Ordinal);
        var example = item.StartsWith("in {") ? item + "\nprofile\n  |> extrude(:Z * (height * 1mm))"
            : choiceMember ? LanguageReference.ExampleFor("." + name, choiceReceiver)
            : call ? CallExample(name, item) : null;

        exampleInsertion = null;
        if (example != null)
        {
            if (choiceMember) exampleInsertion = name;
            else if (choicePipe)
            {
                // Only insert stages that already omit the piped receiver.
                exampleInsertion = PipeExample(name, item, choiceReceiver);
                if (exampleInsertion != null) example = "|> " + exampleInsertion;
            }
            else if (example.StartsWith(name + "(", StringComparison.Ordinal) || Source.Trim() == Word(Prefix))
                exampleInsertion = example;
        }
        string keys = exampleInsertion == null || choiceMember ? "" : "   ·   Enter example";
        header.Text = "↑ ↓ select   ·   Tab name" + keys + "   ·   F1 help   ·   Esc closes";
        status.ForeColor = ForeColor;
        status.Cursor = Cursors.Default;
        status.Text = example == null ? Editing.Signature(Prefix, types) ?? item
            : "Example    " + Regex.Replace(example, @"\s*\n\s*", "  ");
        UpdateChoiceLegend();
    }

    private static string? CallExample(string name, string signature)
    {
        // F1 has one recipe per function. Show the selected overload when
        // several signatures share the same name.
        bool Has(string part) => signature.Contains(part, StringComparison.Ordinal);
        return name switch
        {
            "explode" when Has("box") => "explode(box(4m, 2m, 3m))",
            "explode" when Has("mesh") => "explode(mesh(rec(2, 3).corners, [[0, 1, 2, 3]]))",
            "bounds" when Has("plane:") => "bounds(rec(2, 3), world_xy)",
            "bounds_all" when Has("plane:") => "bounds_all([origin, point(2, 3)], world_xy)",
            "rec" when Has("corner:") => "rec(origin, 3m, 2m)",
            "circle" when Has("center:") => "circle(origin, 2m)",
            "point" when Has("vector:") => "point(:X)",
            "vector" when Has("point:") => "vector(point(3, 4))",
            "vector" when Has("vector(x") => "vector(3, 4)",
            "plane" when Has("normal:") => "plane(origin, :Z)",
            "arc" when Has("base:") => "arc(world_xy, 2m, 90deg)",
            "arc" when Has("via:") => "arc(origin, point(1, 1), point(2, 0))",
            "ellipse" when Has("base:") => "ellipse(origin, 4, 2)",
            "sphere" when Has("base:") => "sphere(origin, 3)",
            "cylinder" when Has("base:") => "cylinder(world_xy, 2, 4)",
            "cylinder" when Has("circle,") => "cylinder(circle(2), 4)",
            "box" when Has("xInterval") => Has("base:")
                ? "box(world_xy, interval(0, 1), interval(0, 2), interval(0, 3))"
                : "box(interval(0, 1), interval(0, 2), interval(0, 3))",
            "box" when Has("base:") => "box(world_xy, 1, 2, 3)",
            "move" when Has("dx, dy") => "move(origin, 0, 0, 2m)",
            "move" when Has("axis:") => "move(origin, :Z, 2m)",
            "move" when Has("offset:") => "move(origin, :Z * 2m)",
            "move" => "move(world_yz, 40mm)",
            "range" when Has("(stop)") => "range(5)",
            "min" or "max" when Has("(a,") => $"{name}(3, 5)",
            _ => LanguageReference.ExampleFor(name)
        };
    }

    // The same name can have several overloads. Select arguments using the
    // displayed signature and the receiver's inferred leaf type.
    private static string? PipeExample(string name, string signature, string type)
    {
        if (signature.StartsWith(name + "()", StringComparison.Ordinal)) return name + "()";
        bool face = type is "Brep" or "Surface" or "Mesh" or "Rectangle" or "Circle";
        string? args = name switch
        {
            "rec" => signature.StartsWith("rec(height)", StringComparison.Ordinal) ? "2m" : "3m, 2m",
            "circle" or "sphere" => "1m",
            "bounds" or "bounds_all" => "world_xy",
            "fillet" => "100mm",
            "offset" or "divide_length" => "50mm",
            "extrude" or "solid_extrude" => ":Z * 3m",
            "trim" => "0.2, 0.8",
            "split_curve" or "point_at" => "0.5",
            "divide" => "8",
            "surface_at" or "normal_at" => "0.5, 0.5",
            "subdivide_uv" => "4, 3",
            "cap" or "planar" or "loft" or "join_curves" => "",
            "rotate" => "45deg",
            "move" when signature.Contains("dx, dy") => "0, 0, 2m",
            "move" when signature.Contains("axis:") => ":Z, 2m",
            "move" when signature.Contains("offset:") => ":Z * 2m",
            "move" => "2m",
            "dot" or "angle" or "project_vector" => ":Z",
            "cross" => ":Y",
            "local_point" => "1m, 2m",
            "sort_by" when face => "f -> f.area",
            "filter" or "partition" or "indices" when face => "f -> f.area > 1m * 1m",
            "map" when face => "f -> f.area",
            "sort_by" or "filter" or "map" when type == "Point" =>
                name == "filter" ? "p -> p.z > 0" : "p -> p.z",
            "filter" or "partition" or "indices" when type == "Number" => "n -> n > 0",
            "map" when type == "Number" => "n -> n * 2",
            "sort_by" when type == "Number" => "n -> -n",
            "filter" or "partition" or "indices" => "item -> true",
            "map" or "sort_by" => "item -> item",
            "map_index" => "(v, i) -> i",
            "filter_index" => "(v, i) -> i % 2 == 0",
            "map_branches" => "(items, path) -> len(items)",
            "filter_branches" => "(items, path) -> len(items) > 0",
            "repath" => "path -> [last(path)]",
            "parent_branch" => "[0, 2, 7]",
            "item_at" => "[0, 2], 0",
            "match_parent" => "parents, (v, p) -> v + p",
            "align_parent" => "parents",
            "at" => "0",
            "take" or "drop" or "chunk" => "2",
            _ => null
        };
        return args == null ? null : $"{name}({args})";
    }

    private void InsertExample()
    {
        if (exampleInsertion is not string snippet || choiceMember) { AcceptChoice(); return; }
        string text = Source;
        int start = code.SelectionStart - Word(Prefix).Length;
        int end = code.SelectionStart;
        while (end < text.Length && (char.IsAsciiLetterOrDigit(text[end]) || text[end] == '_')) end++;
        int next = end;
        while (next < text.Length && text[next] is ' ' or '\t') next++;
        // Never replace user arguments. An empty pair is safe to fill.
        if (next < text.Length && text[next] == '(')
        {
            int close = next + 1;
            while (close < text.Length && text[close] is ' ' or '\t') close++;
            if (close >= text.Length || text[close] != ')') { AcceptChoice(); return; }
            end = close + 1;
        }
        choices.Hide();
        int open = snippet.IndexOf('(');
        bool selectArgs = open >= 0 && snippet.EndsWith(')') && snippet.StartsWith(ChoiceName() + "(", StringComparison.Ordinal);
        int length = selectArgs ? snippet.Length - open - 2 : 0;
        Replace(start, end - start, snippet, start + (length > 0 ? open + 1 : snippet.Length), length);
        argumentSelection = length > 0 ? (code.SelectionStart, length) : null;
        ValidateCode();
        code.Focus();
    }
}
