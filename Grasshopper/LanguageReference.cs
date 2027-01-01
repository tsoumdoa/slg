using System.Collections.Concurrent;

namespace Slg;

// Uses the same overloads and typed members as Ctrl+Space. Opening the
// reference never runs an example or reads the active Grasshopper document.
internal sealed class LanguageReference : Form
{
    private sealed record Entry(string Name, string Help, string Example)
    {
        public override string ToString() => Name;
    }

    private static readonly Color Paper = Color.FromArgb(37, 36, 33), Ink = Color.FromArgb(239, 234, 221),
        PanelColor = Color.FromArgb(48, 47, 43), Sage = Color.FromArgb(184, 208, 148);
    private readonly TextBox search = new() { Dock = DockStyle.Fill, BackColor = PanelColor, ForeColor = Ink,
        BorderStyle = BorderStyle.FixedSingle, PlaceholderText = "Search names, types or examples" };
    private readonly ListBox names = new() { Dock = DockStyle.Fill, BackColor = PanelColor, ForeColor = Ink,
        BorderStyle = BorderStyle.None, IntegralHeight = false, TabIndex = 1 };
    private readonly TextBox help = Reader(Ink), example = Reader(Sage);
    private readonly Button copy = new() { Text = "Copy example", AutoSize = true, FlatStyle = FlatStyle.Flat,
        ForeColor = Sage, Anchor = AnchorStyles.Left };
    private readonly Label status = new() { AutoSize = true, ForeColor = Ink, Anchor = AnchorStyles.Left };
    private static readonly Lazy<Dictionary<string, (string Help, string Raw)>> RecipeMap = new(ParseRecipes);
    private static readonly ConcurrentDictionary<string, string> FormattedExamples = new(StringComparer.Ordinal);
    private static readonly Lazy<Entry[]> Index = new(() => Entries().ToArray());

    private static Dictionary<string, (string Help, string Raw)> ParseRecipes()
    {
        var map = new Dictionary<string, (string, string)>(StringComparer.Ordinal);
        foreach (string line in Recipes.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int first = line.IndexOf('~');
            int second = line.IndexOf('~', first + 1);
            if (first > 0 && second > first)
                map[line[..first]] = (line[(first + 1)..second], line[(second + 1)..]);
        }
        foreach (var op in Catalog.Ops)
            if (char.IsAsciiLetter(op.Name[0])) map[op.Name] = (op.Help, op.Example);
        return map;
    }

    private static string FormattedRecipe(string name) =>
        FormattedExamples.GetOrAdd(name, static key =>
        {
            string raw = RecipeMap.Value[key].Raw;
            return raw.Contains(';') || raw.Contains("|>", StringComparison.Ordinal)
                ? Editing.Format(raw) : raw;
        });

    private static string MemberValue(string type) => type switch
    {
        "Rectangle" => "rec(3, 2)", "Color" => "rgb(100, 130, 20)", "Curve" => "polyline([origin, point(3, 2)])",
        "Brep" => "solid_extrude(rec(2, 3), :Z)", "Surface" => "extrude(line(origin, point(2, 0)), :Z)",
        "Mesh" => RecipeMap.Value["mesh"].Raw,
        _ => RecipeMap.Value.TryGetValue(type.ToLowerInvariant(), out var recipe) ? recipe.Raw : ""
    };

    internal static string? ExampleFor(string name, string? receiver = null)
    {
        if (!name.StartsWith('.'))
            return RecipeMap.Value.ContainsKey(name) ? FormattedRecipe(name) : null;
        string member = name[1..];
        if (!string.IsNullOrEmpty(receiver))
        {
            if (receiver is "List" or "Tree" or "Function" || !Editing.HasMember(receiver, member)) return null;
            string value = MemberValue(receiver);
            return value.Length == 0 ? null : MemberExample($"item = {value}\n", name);
        }
        // Derive member snippets from the same typed recipes used by F1.
        foreach (string type in Editing.TypeNames)
        {
            if (type is "List" or "Tree" or "Function" || !Editing.HasMember(type, member)) continue;
            string value = MemberValue(type);
            if (value.Length == 0) continue;
            return MemberExample($"item = {value}\n", name);
        }
        return null;
    }

    private static string MemberExample(string example, string name)
    {
        // A multi-face solid has no single normal. Use a trimmed face instead.
        string expression = name == ".normal" && example.StartsWith("item = solid_extrude", StringComparison.Ordinal)
            ? "first(item.faces).normal" : "item" + name;
        return example[..(example.LastIndexOf('\n') + 1)] + expression;
    }

    private static TextBox Reader(Color color) => new() { Dock = DockStyle.Fill, Multiline = true,
        BorderStyle = BorderStyle.None, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
        BackColor = Paper, ForeColor = color };

    internal static void ShowFor(IWin32Window owner, string search = "")
    {
        using var window = new LanguageReference(search);
        window.ShowDialog(owner);
    }

    internal LanguageReference(string query)
    {
        Text = "SLG  ·  Language reference";
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        BackColor = Paper;
        ForeColor = Ink;
        Font = new Font("Segoe UI", 10);
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(790, 490);
        MinimumSize = new Size(550, 360);
        Padding = new Padding(14);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 4 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 29));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 71));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(new Label { Text = "SLG  /  Search", AutoSize = true, ForeColor = Sage,
            Anchor = AnchorStyles.Left, Margin = new Padding(4, 4, 4, 12) }, 0, 0);
        search.AccessibleName = "Search the SLG language reference";
        search.Margin = new Padding(16, 0, 0, 12);
        layout.Controls.Add(search, 1, 0);
        names.DrawMode = DrawMode.OwnerDrawFixed;
        names.ItemHeight = Font.Height + 9;
        names.DrawItem += (_, e) =>
        {
            if (e.Index < 0 || e.Index >= names.Items.Count) return;
            bool selected = e.State.HasFlag(DrawItemState.Selected);
            using var fill = new SolidBrush(selected ? Sage : PanelColor);
            e.Graphics.FillRectangle(fill, e.Bounds);
            var box = Rectangle.Inflate(e.Bounds, -5, 0);
            TextRenderer.DrawText(e.Graphics, names.Items[e.Index].ToString(), names.Font, box,
                selected ? Paper : Ink, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        };
        layout.Controls.Add(names, 0, 1);
        layout.SetRowSpan(names, 2);
        help.Margin = example.Margin = new Padding(16, 8, 0, 6);
        example.Font = new Font("Consolas", 11);
        layout.Controls.Add(help, 1, 1);
        layout.Controls.Add(example, 1, 2);
        layout.Controls.Add(copy, 0, 3);
        layout.Controls.Add(status, 1, 3);
        Controls.Add(layout);
        search.TextChanged += (_, _) => Filter();
        names.SelectedIndexChanged += (_, _) =>
        {
            if (names.SelectedItem is Entry item)
            {
                help.Text = item.Help.ReplaceLineEndings();
                example.Text = item.Example.ReplaceLineEndings();
                copy.Enabled = item.Example.Length > 0;
                status.Text = $"{names.Items.Count} results   ·   Ctrl+F search   ·   Ctrl+Enter copy   ·   Esc close";
            }
        };
        copy.Click += (_, _) => CopyExample();
        search.Text = query;
        if (query.Length == 0) Filter();
        Shown += (_, _) => { search.Focus(); search.SelectAll(); };
    }

    private void Filter()
    {
        var term = search.Text.Trim();
        bool Has(string s) => s.Contains(term, StringComparison.OrdinalIgnoreCase);
        names.BeginUpdate();
        try
        {
            names.Items.Clear();
            var hits = Index.Value.Where(e => Has(e.Name) || Has(e.Help) || Has(e.Example))
                .OrderByDescending(e => e.Name.Equals(term, StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(e => e.Name.StartsWith(term, StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(e => Has(e.Name)).ToArray();
            names.Items.AddRange(hits);
            copy.Enabled = hits.Length > 0;
            if (copy.Enabled) names.SelectedIndex = 0;
            else
            {
                status.Text = "No results   ·   Ctrl+F to search again";
                example.Clear();
                help.Text = "Try a function, type, property or keyword. Clear the search to see all entries.";
            }
        }
        finally { names.EndUpdate(); }
    }

    private void CopyExample()
    {
        if (!copy.Enabled) return;
        try { Clipboard.SetText(example.Text); status.Text = "Example copied. Paste into an SLG block."; }
        catch (System.Runtime.InteropServices.ExternalException) { status.Text = "Clipboard busy. Try again."; }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys key)
    {
        if (key == Keys.Escape) { Close(); return true; }
        if (key == (Keys.Control | Keys.F)) { search.Focus(); search.SelectAll(); return true; }
        if (key == (Keys.Control | Keys.Enter)) { CopyExample(); return true; }
        if (search.Focused && key is Keys.Up or Keys.Down && names.Items.Count > 0)
        {
            names.SelectedIndex = Math.Clamp(names.SelectedIndex + (key == Keys.Down ? 1 : -1), 0, names.Items.Count - 1);
            return true;
        }
        return base.ProcessCmdKey(ref msg, key);
    }

    private static IEnumerable<Entry> Entries()
    {
        yield return new("Start here", "SLG  /  Quick start\n\nCopy an example into a block. Ctrl+Enter applies it. Unbound values become sockets. Assign once per name and use // for comments. A final expression returns R. Use out for named outputs. A bare field like top means top: top. An explicit value changes only that output. To keep a connected result wire, write out { area from R: value } once. To view the result use Show output in Rhino.\n\nIn signatures, [ ] marks optional arguments and Point[] means a list of points.",
            "pads = point(range(5) * 2m, 0)\n  |> circle(400mm)\nout { geometry: pads, total: sum(pads.area) }");
        yield return new("Sliders and profiles", "Apply the example as written to try fixed values. Remove the first four assignments and apply again to create slider sockets. Wire Number Sliders to width, depth, radius and height in model units. Use extrude for walls or solid_extrude for a capped solid.",
            "width = 4000\ndepth = 2500\nradius = 250\nheight = 3000\nrec(width, depth)\n  |> fillet(radius)\n  |> solid_extrude(:Z * height)");
        yield return new("Box face selection", "Sort the six rectangles by area. Keep the upward face and read the bounds of the full set.",
            "ordered = box(4m, 2m, 3m)\n  |> explode()\n  |> sort_by(f -> f.area)\ntop = ordered\n  |> filter(f -> f.normal.z > 0.9)\nout { top, areas: ordered.area / (1m * 1m), size: bounds_all(ordered).height }");
        yield return new("Mesh face boxes", "Explode a mesh into single-face meshes. For one box around the group, replace bounds() with bounds_all().",
            "net = mesh(rec(2, 3).corners, [[0, 1, 2], [0, 2, 3]])\nnet\n  |> explode()\n  |> filter(f -> f.normal.z > 0.9)\n  |> bounds()");
        yield return new("Sort and filter faces", "Explode keeps trims. Sort from smallest to largest, then keep upward-facing surfaces at or above the area cutoff. A curved face has a representative normal. Use normal_at for a specific UV sample.",
            "solid = solid_extrude(rec(4m, 2m), :Z * 3m)\ncutoff = 5m * 1m\nordered = solid.faces\n  |> sort_by(f -> f.area)\nkept = ordered\n  |> filter(f -> f.area >= cutoff and f.normal.z > 0.9)\nout { smallest: first(ordered), largest: last(ordered), kept: kept }");
        yield return new("Pipes and axes", "A pipe |> supplies the first argument. Frame axes .x .y .z follow the plane. :X :Y :Z are fixed world vectors. A direction stage and a distance translate geometry.",
            "p = plane(origin, :Y, :Z)\np\n  |> p.x\n  |> 60mm\n  |> rec(30mm, 20mm)");
        yield return new("Units and constants", "Plain numbers use model units. Lengths take mm, cm or m. Angles take deg or rad. Use pi, origin, world_xy, world_yz and world_zx. Bare x, y and z are axis aliases.",
            "world_xy\n  |> rotate(45deg)\n  |> rec(1m, 40cm)");
        yield return new("Input sockets", "Start with in { profile: Curve, height: Number } on its own line. Run to create sockets. Rename height by writing rise: Number from height and updating its uses. Run to keep the existing wire. Connect a profile and a numeric height to extrude.",
            "in { profile: Curve, height: Number }\nprofile\n  |> extrude(:Z * (height * 1mm))");
        yield return new("Output pipes", "Use |> out(name) in a result pipeline to expose the current value and pass it on. Type |o then Tab to edit a suggested socket name. A final out(name) replaces R. Use out(tip from R) once to transfer a wire. Curve .mid is halfway along its length.",
            "curve = arc(500mm, 180deg)\nplane = world_xy |> rotate(30deg)\ncurve.mid\n  |> out(start)\n  |> plane.y\n  |> 300mm\n  |> out(end)");
        yield return new("Logic and operators", "Arithmetic uses + - * / %. Comparisons use == != < <= > >=. Combine booleans with not, and, or. Use true and false. Short-circuiting avoids reading invalid properties.",
            "items = [origin, circle(2m)]\nitems\n  |> filter(g -> is_type(g, \"Circle\") and g.radius > 1m)");
        yield return new("Functions and lib", "Use -> to define a function. Optional defaults follow required arguments. For shared functions connect definitions in a Panel to lib. Names starting with _ stay private in that module.",
            "rise = (p: Point, h: Number = 2m) -> move(p, :Z, h)\nrise(origin)");
        yield return new("Cache and sliders", "Keep expensive steps independent of the slider. SLG automatically reuses eligible top-level results. Inside a function, cache { ... } keeps the most recent result for matching dependencies. Move a constant calculation outside a loop when possible.",
            "values = [1, 2, 4, 9]\nvalues |> map(v -> v - cache { average(values) })");
        yield return new("Lists and trees", "Scalars repeat over lists. Short lists repeat their last value. Trees match by full paths. Override one operation with shortest, longest, strict or cycle.",
            "t = tree([[1, 2], [3, 4]])\nout { keys: paths(t), totals: branches(t, sum) }");
        var recipes = RecipeMap.Value;
        foreach (var group in Editing.Complete("").Where(s => s.Contains('(')).GroupBy(s => s.Split('(')[0]).OrderBy(g => g.Key))
        {
            var sig = string.Join("\n", group);
            if (recipes.TryGetValue(group.Key, out var parts))
                yield return new(group.Key, sig + "\n\n" + parts.Help, FormattedRecipe(group.Key));
            else
                yield return new(group.Key, sig, "");
        }
        foreach (string type in Editing.TypeNames)
        {
            if (type is "List" or "Tree" or "Function") continue;
            var members = Editing.MembersOf(type);
            if (members.Count == 0) continue;
            string value = MemberValue(type);
            if (value.Length == 0) continue;
            yield return new(type + " members", "Read a property with a dot. Properties also map across lists and trees.\n\n" +
                string.Join("\n", members.Select(m => "." + m)), $"item = {value}\nitem.{members[0].Split(' ')[0]}");
        }
    }

    private const string Recipes = """
abs~Return the magnitude of a number.~abs(-4)
sqrt~Find the nonnegative square root.~sqrt(25)
floor~Round toward negative infinity.~floor(-1.2)
ceil~Round toward positive infinity.~ceil(1.2)
sin~Return the sine of an angle in radians.~sin(30deg)
cos~Return the cosine of an angle in radians.~cos(60deg)
tan~Return the tangent of an angle in radians.~tan(45deg)
asin~Return the inverse sine in radians.~asin(0.5)
acos~Return the inverse cosine in radians.~acos(0.5)
atan~Return the inverse tangent in radians.~atan(1)
degrees~Convert a radian value to degrees.~degrees(pi)
radians~Convert a degree value to radians.~radians(180)
point~Create a point in world coordinates. Z defaults to zero.~point(3m, 4m)
vector~Build a displacement from components or two points.~vector(origin, point(1, 2))
line~Connect two distinct points or use a start point, direction and signed length.~line(origin, point(2, 3))
plane~Create a frame. Specify X and Y to control roll.~plane(origin, :Y, :Z)
decompose_plane~Return the origin followed by local X, Y and Z vectors.~decompose_plane(world_yz)
local_point~Convert local plane coordinates to a world point.~local_point(world_yz, 1, 2)
move~Use a vector directly or a normalized axis and distance. A plane with distance alone moves along its normal.~world_yz |> move(40mm)
rotate~Rotate a frame around an axis through its origin. The default is local Z.~rotate(world_xy, 30deg)
rec~Draw a rectangle in positive X and Y from its corner.~rec(3m, 2m)
circle~Draw a circle on a frame or parallel to world XY.~circle(2m)
arc~Supply a sweep angle or three ordered points.~arc(2m, 90deg)
ellipse~Set two positive radii.~ellipse(4, 2)
sphere~Set a positive radius.~sphere(3)
cylinder~Define radius and height on a frame.~cylinder(2, 4)
box~Use dimensions or increasing intervals.~box(2, 3, 4)
interval~A directed pair of numeric bounds.~interval(1, 4)
trim~Keep the span between two normalized parameters.~trim(line(origin, point(4, 0)), 0.2, 0.8)
point_at~Sample by normalized parameter. This can differ from fractional length.~point_at(circle(2), 0.25)
polyline~Join consecutive points. Repeat the first point to close.~polyline([origin, point(2, 0), point(0, 4)])
divide~Divide by segment count.~divide(circle(3), 8)
extrude~Sweep an open or closed profile along a vector without caps.~extrude(circle(1), :Z * 4)
reverse_curve~Reverse parameter direction.~reverse_curve(line(origin, point(1, 0)))
bounds~One box per object. Supply a plane to orient the box. The default is world XY.~bounds(rec(3, 2))
bounds_all~Combine the entire group into one box per branch. Empty selections stay empty. A plane is optional.~bounds_all([origin, point(3, 2, 4)])
offset~Shift a planar profile sideways. Sign depends on orientation. Multiple curves can result.~offset(circle(3m), 100mm)
join_curves~Join connected curves within each group.~join_curves(split_curve(line(origin, point(4, 0)), 0.5))
split_curve~Cut at one normalized parameter and return both pieces.~split_curve(line(origin, point(4, 0)), 0.3)
fillet~Round all suitable corners of a profile.~fillet(rec(3m, 2m), 100mm)
closest_point~Find the nearest point on a boundary or surface.~closest_point(line(origin, point(2, 0)), point(1, 2))
intersections~Return intersection points and overlap endpoints.~intersections(line(origin, point(2, 2)), line(point(0, 2), point(2, 0)))
divide_length~Step by arc length and keep the open end.~divide_length(line(origin, point(5, 0)), 2)
loft~Build Breps through ordered profiles.~loft([circle(2), circle(point(0, 0, 4), 1)])
sweep~Sweep one or more sections along a rail.~sweep(line(origin, point(0, 0, 4)), circle(1))
planar~Fill closed coplanar loops. Nested loops form holes.~planar([circle(3), circle(1)])
subdivide_uv~Divide an untrimmed surface into rows of panels.~subdivide_uv(extrude(line(origin, point(4, 0)), :Z), 4, 2)
surface_at~Sample normalized U and V coordinates.~surface_at(extrude(circle(2), :Z), 0.5, 0.5)
normal_at~Find a surface normal at normalized U and V.~normal_at(extrude(circle(2), :Z), 0.5, 0.5)
explode~Split a Brep, mesh or box into independent faces. Boxes produce rectangles. Breps keep trims. On meshes, .faces reads vertex indices. For a tree of geometry, use tree() after explode() to group the faces by source before filtering.~solid_extrude(rec(4, 3), :Z * 2) |> explode()
solid_extrude~Extrude and cap a closed planar profile.~solid_extrude(circle(2), :Z * 3)
cap~Seal planar boundary loops into a solid.~cap(extrude(circle(2), :Z))
union~Combine two closed solids.~union(sphere(2), sphere(point(1, 0), 2))
difference~Subtract the second solid from the first.~difference(sphere(2), sphere(point(1, 0), 2))
intersection~Keep the common volume of two solids.~intersection(sphere(2), sphere(point(1, 0), 2))
mesh~Use zero-based triangle or quad vertex indices.~mesh([origin, point(2, 0), point(0, 2)], [[0, 1, 2]])
set_vertex~Copy the mesh and change one indexed point.~set_vertex(mesh(rec(2, 3).corners, [[0, 1, 2, 3]]), 2, point(2, 3, 1))
triangulate~Split mesh quads into triangles.~triangulate(mesh(rec(2, 3).corners, [[0, 1, 2, 3]]))
flip_mesh~Reverse face winding and normals.~flip_mesh(mesh(rec(2, 3).corners, [[0, 1, 2, 3]]))
unit~Normalize a nonzero vector.~unit(vector(3, 4))
amplitude~Scale a vector to a given length.~amplitude(:X, 3m)
dot~Compute a scalar product.~dot(:X, :Y)
cross~Compute a perpendicular vector by the right-hand rule.~cross(:X, :Y)
angle~Unsigned angle in radians.~angle(:X, :Y)
distance~Measure Euclidean distance.~distance(origin, point(3, 4))
project_vector~Project onto an axis.~project_vector(vector(3, 4), :X)
lerp~Interpolate at a fraction between endpoints.~lerp(origin, point(4, 0), 0.5)
translation~Create a translation transform.~translation(:Y * 3m)
scaling~Create a positive uniform scale around a point.~scaling(origin, 2)
transform~Apply a transformation to a copy.~transform(origin, translation(:X))
compose~Apply the first transformation, then the second.~compose(translation(:X), scaling(origin, 2))
rgb~Integer channels run from 0 to 255.~rgb(120, 80, 30)
if~Evaluate only the selected branch. Use map to choose per item.~if(3 > 2, "yes", "no")
overload~Choose by arity and type. More typed matches win, then fewer defaults.~f = overload((p: Point) -> p.z, (p: Plane) -> p.origin.z); map([origin, world_xy], f)
type_of~Inspect an item’s SLG type.~type_of(origin)
is_type~Curve accepts lines, arcs, circles, ellipses, rectangles and curves. Geo accepts geometry. Use type_of for exact checks.~is_type(line(origin, point(2, 0)), "Curve")
map~Apply a function to each item.~map(range(4), n -> n * n)
filter~Keep items that satisfy a predicate.~filter(range(6), n -> n % 2 == 0)
sort_by~Order by a numeric or text key. Equal keys keep their original order.~sort_by([2, 4, 1], n -> -n)
min_by~Pick the item with the smallest key in one pass.~min_by([2, 4, 1], n -> n)
max_by~Pick the item with the largest key in one pass.~max_by([2, 4, 1], n -> n)
sum_by~Sum the numeric result of each callback without building a mapped list.~sum_by([2, 4, 1], n -> n * n)
filter_map~Test each item and transform only the matches.~filter_map([1, 2, 3], n -> n > 1, n -> n * 2)
tabulate~Generate a list directly from zero-based indices.~tabulate(8, i -> i * i)
grid~Generate nested rows using zero-based row and column indices.~grid(3, 4, (r, c) -> point(c, r))
len~Count items per branch.~len(range(6))
at~Read a zero-based index.~at([5, 6], 1)
take~Keep the first items.~take(range(8), 3)
chunk~Group items in batches.~chunk(range(8), 3)
reverse~Reverse item order.~reverse(range(6))
sum~Add items per branch.~sum(range(6))
average~Compute the arithmetic mean.~average(range(6))
zip~Make pairs from equal-length lists. Two trees need matching paths. Use shortest or longest to choose a different policy.~zip([1, 2], ["a", "b"])
concat~Append one list to another without flattening nested items. Trees pair by exact path.~concat([1, 2], [3, 4])
group_by~Collect items with equal keys. Groups follow the first appearance of each key. Order inside groups is preserved.~group_by([1, 2, 3, 4], n -> n % 2)
fold~Combine values left to right. The seed is the result on an empty branch. Each tree branch starts fresh.~fold([2, 3, 4], 1, (product, n) -> product * n)
scan~Return the seed followed by each updated state. Use running heights to place floor levels.~scan([3m, 4m, 3m], 0, (level, height) -> level + height)
pairwise~Apply a function to adjacent pairs in each branch. No wrap or cross-branch joins.~pairwise([origin, point(2, 0), point(2, 3)], line)
flat_map~Return a list from each callback, then concatenate one level within each branch. Use map to retain nesting.~flat_map([1, 2], n -> [n, -n])
map_index~Use each item and its zero-based position. Indices restart in every branch.~map_index([10, 20, 30], (v, i) -> v + i)
filter_index~Keep items by value and position. The index restarts on each branch.~filter_index([10, 20, 30], (v, i) -> i % 2 == 0)
map_branches~Transform a whole branch using its numeric path. Keep the original address.~map_branches(tree([[5], [10]]), (items, path) -> sum(items) + last(path))
filter_branches~Keep branches by path or contents, without renumbering.~filter_branches(tree([[1], [], [5]]), (items, path) -> len(items) > 0)
item_at~Read an exact branch and a zero-based item index.~item_at(tree([[10, 20], [30]]), [0], 1)
with_paths~Build a sparse tree from corresponding path and item lists.~with_paths([[0, 2], [3, 8]], [[1, 2], [3]])
repath~Compute a new address per branch. Two branches cannot take the same address.~repath(tree([[5], [8]]), path -> [9, last(path)])
simplify~Remove shared leading indices while retaining a nonempty path.~simplify(with_paths([[0, 2], [0, 3]], [[10], [20]]))
align_parent~Copy the closest matching ancestor onto each target address. Exact matches take priority. An empty match stays empty.~align_parent(with_paths([[0, 2, 4]], [[1]]), with_paths([[0, 2]], [[50]]))
parent_branch~Return the exact branch or its nearest ancestor. Missing ancestors are errors.~parent_branch(with_paths([[0], [0, 2]], [[10], [20]]), [0, 2, 7])
match_parent~Pair each target item with items from the closest matching ancestor. Short lists repeat the last item. Optional modes include shortest, cycle and strict.~match_parent(with_paths([[0, 2, 4]], [[1, 2]]), with_paths([[0, 2]], [[10]]), (a, b) -> a + b)
tree~Convert nested lists into branches.~tree([[1, 2], [3]])
graft~Place each item on its own path.~graft(range(4))
flatten~Combine all branches into one list.~flatten([[1, 2], [3]])
paths~List the numeric path components.~paths(tree([[1], [2]]))
branch~Read an exact path.~branch(tree([[1], [2]]), [1])
branches~Apply a function to each branch as a whole.~branches(tree([[1, 2], [3]]), sum)
shortest~Stop at the shorter list.~shortest([1, 2], [4], (a, b) -> a + b)
longest~Repeat the final item of the shorter list.~longest([1, 2], [4], (a, b) -> a + b)
cycle~Cycle the shorter list.~cycle(range(5), [4, 5], (a, b) -> a + b)
strict~Require equal list lengths.~strict([1, 2], [3, 4], (a, b) -> a + b)
atan2~Signed angle from the positive X axis, in radians.~atan2(1, 2)
pow~Raise a base to an exponent.~pow(2, 3)
round~Round midpoint values away from zero.~round(pi, 2)
clamp~Limit a value to a range.~clamp(10, 2, 8)
min~Return the smallest item or pairwise minimum.~min([4, 2, 3])
max~Return the largest item or pairwise maximum.~max([4, 2, 3])
range~Generate values up to an exclusive stop.~range(2, 10, 2)
series~Generate a fixed count using a step.~series(2, 3, 4)
first~Read the first item.~first(range(5))
last~Read the last item.~last(range(5))
drop~Skip the first items.~drop(range(5), 2)
distinct~Keep the first occurrence of each value.~distinct([1, 1, 2])
indices~Find zero-based positions matching a predicate.~indices(range(8), n -> n > 3)
partition~Return passing and failing groups.~partition(range(8), n -> n > 3)
mask~Keep items flagged true.~mask([1, 2], [true, false])
dispatch~Return true and false groups.~dispatch([1, 2], [true, false])
all~Check that every flag is true.~all([true, false])
any~Check that at least one flag is true.~any([true, false])
text~Format a number or boolean as text.~text(42)
number~Parse numeric text.~number("3.14")
upper~Convert to uppercase.~upper("slg")
lower~Convert to lowercase.~lower("SLG")
contains~Test for a substring.~contains("panel", "pan")
split~Split text at a separator.~split("x,y", ",")
join~Combine items with a separator.~join(["A", "B"], "-")
""";
}
