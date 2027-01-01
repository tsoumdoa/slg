using System.Text.RegularExpressions;

namespace Slg;

internal sealed partial class BlockEditor
{
    private static readonly Regex OutBraceAheadRegex = new(@"^\w*\s*(?://[^\n]*\n\s*)*\{", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex CacheAheadRegex = new(@"^\w*\s*[({]", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex CollapseLinesRegex = new(@"\s*\n\s*", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private bool choiceMember, choicePipe;
    private string choiceReceiver = "";
    private string? exampleInsertion;

    private string ChoiceName() => LeadingWord(choices.SelectedItem as string ?? "");

    private string ChoiceQuery() => choicePipe && ChoiceName() == "out" ? "Output pipes"
        : choices.SelectedItem is string item && item.StartsWith("in {") ? "Input sockets" : !choiceMember ? ChoiceName()
        : choiceReceiver == "" ? "." + ChoiceName() : choiceReceiver + " members";

    private void ShowChoiceExample()
    {
        if (choices.SelectedItem is not string item)
        {
            exampleInsertion = null;
            UpdateChoiceLegend();
            return;
        }
        string name = ChoiceName();
        bool call = !choiceCallback && item.StartsWith(name + "(", StringComparison.Ordinal);
        var example = item.StartsWith("in {") ? item + "\nprofile\n  |> extrude(:Z * (height * 1mm))"
            : choiceMember ? LanguageReference.ExampleFor("." + name, choiceReceiver)
            : call && choiceScope?.IsCustom(name) != true ? CallExample(name, item) : null;

        string source = Source;
        string prefix = Prefix;
        string word = Word(prefix);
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
            else if (example.StartsWith(name + "(", StringComparison.Ordinal) || source.AsSpan().Trim().SequenceEqual(word))
                exampleInsertion = example;
        }
        if (choicePipe && name == "out" && call && choiceScope?.IsCustom(name) != true)
            exampleInsertion = example = item;
        if (item == "out" && !choicePipe && !choiceMember && !choiceCallback)
        {
            var beforeWord = prefix.AsSpan(0, prefix.Length - word.Length);
            int lineStart = beforeWord.LastIndexOf('\n') + 1;
            if (beforeWord[lineStart..].Trim().Length == 0 &&
                !OutBraceAheadRegex.IsMatch(source[code.SelectionStart..]))
                exampleInsertion = example = "out { result: 1 }";
        }
        if (item == "cache" && !choicePipe && !choiceMember && !choiceCallback &&
            !CacheAheadRegex.IsMatch(source[code.SelectionStart..]))
            exampleInsertion = example = "cache { range(10) }";
        if (call && exampleInsertion == null)
        {
            exampleInsertion = SignatureSnippet(name, item);
            if (exampleInsertion != null) example = (choicePipe ? "|> " : "") + exampleInsertion;
        }
        if (call && HasArguments())
        {
            exampleInsertion = null;
            example = null;
        }
        string keys =
            exampleInsertion == null || choiceMember ? "" : "   ·   Enter example";
        string nextHeader = "↑ ↓ select   ·   Tab name" + keys + "   ·   F1 help   ·   Esc closes";
        if (status.ForeColor != ForeColor) status.ForeColor = ForeColor;
        if (status.Cursor != Cursors.Default) status.Cursor = Cursors.Default;
        string nextStatus = example == null ? CurrentSignature() ?? item
            : "Example    " + CollapseLinesRegex.Replace(example, "  ");
        SetBarText(nextHeader, nextStatus);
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
            "explode" => "explode(solid_extrude(rec(4, 3), :Z * 2))",
            "bounds" when Has("plane:") => "bounds(rec(2, 3), world_xy)",
            "bounds_all" when Has("plane:") => "bounds_all([origin, point(2, 3)], world_xy)",
            "rec" when Has("corner:") => "rec(origin, 3m, 2m)",
            "circle" when Has("center:") => "circle(origin, 2m)",
            "point" when Has("vector:") => "point(:X)",
            "vector" when Has("point:") => "vector(point(3, 4))",
            "vector" when Has("vector(x") => "vector(3, 4)",
            "line" when Has("direction:") => "line(origin, :Y, 300mm)",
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
            _ => Editing.Snippet(signature) ?? LanguageReference.ExampleFor(name)
        };
    }

    // The same name can have several overloads. Select arguments using the
    // displayed signature and the receiver's inferred leaf type.
    private static string? PipeExample(string name, string signature, string type)
    {
        if (signature.StartsWith(name + "()", StringComparison.Ordinal)) return name + "()";
        if (Editing.Snippet(signature) is string declared) return declared;
        bool face = type is "Brep" or "Surface" or "Mesh" or "Rectangle" or "Circle";
        string? args = name switch
        {
            "line" when signature.Contains("direction:") => ":Y, 300mm",
            // Supply only the arguments remaining after the implicit receiver.
            "point" or "vector" when signature.Contains("(y,") => "2",
            "ellipse" => signature.Contains("radius_x") ? "4, 2" : "2",
            "interval" => "10",
            "box" when signature.Contains("xInterval") => "interval(0, 3), interval(0, 2), interval(0, 1)",
            "box" when signature.Contains("yInterval") => "interval(0, 2), interval(0, 1)",
            "rgb" => "180, 90",
            "lerp" when type == "Point" => "point(4, 2), 0.5",
            "lerp" when type == "Vector" => ":Z, 0.5",
            "lerp" => "10, 0.5",
            "atan2" => "1",
            "min" or "max" => "10",
            "if" => "1, 0",
            "contains" => "\"a\"",
            "intersections" => "line(point(1, -2), point(1, 3))",
            "sweep" => "circle(1)",
            "union" or "difference" or "intersection" => "sphere(point(1, 0), 2)",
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
            "tabulate" => "i -> i * i",
            "grid" => "4, (r, c) -> point(c, r)",
            "filter_map" when face => "f -> f.normal.z > 0, f -> f.area",
            "filter_map" => "item -> true, item -> item",
            "min_by" or "max_by" or "sum_by" when type == "Point" => "p -> p.z",
            "min_by" or "max_by" or "sum_by" when face => "f -> f.area",
            "min_by" or "max_by" or "sum_by" when type == "Number" => "n -> n",
            "min_by" or "max_by" or "sum_by" => "item -> 1",
            "sort_by" when face => "f -> f.area",
            "filter" or "partition" or "indices" when face => "f -> f.area > 1m * 1m",
            "map" when face => "f -> f.area",
            "sort_by" or "filter" or "map" when type == "Point" =>
                name == "filter" ? "p -> p.z > 0" : "p -> p.z",
            "filter" or "partition" or "indices" when type == "Number" => "n -> n > 0",
            "map" when type == "Number" => "n -> n * 2",
            "sort_by" when type == "Number" => "n -> -n",
            "filter" or "partition" or "indices" => "item -> true",
            "sort_by" when type is not ("Text" or "Number") => "item -> 0",
            "map" or "sort_by" => "item -> item",
            "fold" or "scan" when !signature.Contains("seed") => type == "Number" ? "(a, b) -> a + b" : "(a, b) -> b",
            "fold" or "scan" when type == "Vector" => "origin, (p, v) -> p + v",
            "fold" or "scan" when type == "Number" => "0, (total, n) -> total + n",
            "fold" or "scan" => "0, (count, item) -> count + 1",
            "pairwise" when type == "Point" => "line",
            "pairwise" when type == "Number" => "(a, b) -> b - a",
            "pairwise" => "(a, b) -> [a, b]",
            "shortest" or "longest" or "cycle" when type == "Number" => "[1, 2], (a, b) -> a + b",
            "shortest" or "longest" or "cycle" => "[1, 2], (a, b) -> [a, b]",
            "strict" when type == "Number" => "2, (a, b) -> a * b",
            "strict" => "2, (a, b) -> [a, b]",
            "zip" => "[1, 2]",
            "concat" => "[]",
            "group_by" when type == "Number" => "n -> n % 2",
            "group_by" => "item -> item",
            "flat_map" => "item -> [item, item]",
            "map_index" => "(v, i) -> i",
            "filter_index" => "(v, i) -> i % 2 == 0",
            "map_branches" => "(items, path) -> len(items)",
            "filter_branches" => "(items, path) -> len(items) > 0",
            "repath" => "path -> [last(path)]",
            "branch" or "parent_branch" => "[0]",
            "item_at" => "[0], 0",
            "match_parent" when type == "Number" => "tree([[10], [20]]), (v, p) -> v + p",
            "match_parent" => "tree([[10], [20]]), (v, p) -> [v, p]",
            "align_parent" => "tree([[10], [20]])",
            "at" => "0",
            "take" or "drop" or "chunk" => "2",
            _ => null
        };
        return args == null ? null : $"{name}({args})";
    }

    private bool HasArguments()
    {
        var suffix = Source.AsSpan(code.SelectionStart);
        int i = 0;
        while (i < suffix.Length && (char.IsAsciiLetterOrDigit(suffix[i]) || suffix[i] == '_')) i++;
        while (i < suffix.Length && suffix[i] is ' ' or '\t') i++;
        if (i >= suffix.Length || suffix[i++] != '(') return false;
        while (i < suffix.Length && suffix[i] is ' ' or '\t') i++;
        return i == suffix.Length || suffix[i] != ')';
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
        var slots = ArgumentSlots(snippet, start);
        if (snippet == "out { result: 1 }") slots = [(start + 6, 6), (start + 14, 1)];
        if (snippet == "cache { range(10) }") slots = [(start + 8, 9)];
        var first = slots.Count > 0 ? slots[0] : (Start: start + snippet.Length, Length: 0);
        Replace(start, end - start, snippet, first.Start, first.Length);
        if (slots.Count > 0) snippetSession = new Snippet(Source, slots, start + snippet.Length, snippetSession);
        ValidateCode();
        code.Focus();
    }
}
