# SLG · Slop Language for Grasshopper

Write a small function where you would otherwise wire a chain of components. SLG is an experimental C# plugin for Grasshopper 1 on Rhino 8.21+ for Windows running .NET 8.

```slg
centers = point([0, 1m, 2m, 3m], 0)
centers
  |> circle([100mm, 200mm])
  |> extrude(z * 2m)
```

This produces four uncapped surfaces. The last three radii are all 200 mm. The pipe inserts its left side as the first argument. [Syntax by example](docs/Syntax.md) shows every form on one page.

Use `|> out(name)` in a result pipeline to expose an intermediate value on a Grasshopper output and keep using the same value. Type `|o` and press Tab to insert a suggested name. See [output pipes](docs/Inputs.md#output-pipes).

## Try it

For 0.0.1-beta.5, open Rhino’s **PackageManager**, enable pre-releases and install **slg**. Restart Rhino. Download the [Windows ZIP](https://github.com/tsoumdoa/slg/releases/download/v0.0.1-beta.5/SLG-0.0.1-beta.5-win.zip) for all 16 Grasshopper examples, including Helix. If you used PackageManager, skip steps 1 and 2 to avoid duplicate plug-ins.

1. Build below or download the Windows artifact from a successful Actions run. Unblock a downloaded ZIP in Windows Properties before extracting it.
2. Open Grasshopper's **File → Special Folders → Components Folder**. Close Rhino. Put **Slg.Grasshopper.gha** and **Slg.Core.dll** together in an SLG subfolder there, then reopen Rhino.
3. Search for **SLG Block** under **Maths → Script**. Wire R to a Panel. The starter script should return 1, 4, 9.
4. Double-click the component or choose **Edit SLG…**. Paste the example above and press **Ctrl+Enter**. The last expression becomes R. Source is saved with the definition.
5. Try the following script. Run it first, then connect sliders to **spacing** and **elevation**. With values 200 and 50, the last point is (600, 0, 50) and the count is 4.

```slg
pts = point([0, 1, 2, 3] * spacing, 0, elevation)
out { points: pts, count: len(pts) }
```

## Offscreen syntax gallery

After a Release build on Windows with Rhino 8 installed, run the following command in a fresh process.

```powershell
pwsh -NoProfile -File tools/BuildGallery.ps1
```

Open `artifacts/SyntaxGallery/index.html` offline. Choose **Syntax tour** for the guided examples. Use the arrow keys to browse, press / to search and choose **Code** to read or copy the source. Each panel also has its own `.slg` file. The shared library example includes a separate `.lib.slg` for the multiline Panel connected to **lib**.

The generator renders real Grasshopper components offscreen and checks the catalog against registered functions and member names. Evaluated examples use a millimeter model. Results summarize geometry by type and round numbers to six decimals. Examples needing the native Rhino kernel show their code and signatures with a compile-only label. No live Grasshopper document is opened.

## Working with real inputs

Start with [sliders, faces and tree addresses](docs/Inputs.md). Type `rec(width, depth)`, run with Ctrl+Enter, then connect two Number Sliders to the new inputs. Use `explode()` on Breps, meshes or boxes to get sortable faces. Right-click **Sockets → Tree access** to preserve a singleton tree on a specific socket.

## Wired examples

The local Windows package includes fifteen Grasshopper definitions, including the single-block [Lifted frame](examples/frame.slg). Open a modeling example with SLG installed and use Zoom Extents in Rhino. The separate Geometry parameters control viewport preview. The parent-match example displays numeric results in a Panel. The [rail workshop](docs/Workshop.md) includes three blocks and a shared Panel. Each other linked example also runs as a single block.

| Example | What to check |
| --- | --- |
| [Workshop](docs/Workshop.md) | Change the shared end gap from 5 to 10 mm. Five rails totaling 3690 mm become four totaling 3350 mm. |
| [Slider profile](examples/slider-profile.slg) | Open slider-faces.gh for a filleted extrusion and a downstream area and normal filter. |
| [Helix lamp](examples/helix.gh) · [source](examples/helix.slg) | Drag twist from 155° to 43° to relax the spiral. Layers controls height and waist narrows the middle. The fins intersect the diffuser in this concept model. |
| [Mesh selector](examples/slider-mesh.slg) | Open mesh-faces.gh and lower minZ to 0.8 to include the sloping face. |
| [Nearest parent](examples/parent-match.slg) | Sparse branches inherit factors by address, with one exact override. |
| [Attractor](examples/attractor.slg) | Project seven anchors onto a sloping rail. The ties total about 13.333 m. |
| [Splice](examples/splice.slg) | Split six fins at staggered heights and leave a 30 mm joint in each. |
| [Pedestals](examples/pedestals.slg) | A single function raises points vertically by 900 mm and planes along their normal by 300 mm. |
| [Local axes](examples/local-axes.slg) | Compare 60 mm along local X, world Z and the plane normal. |
| [Conditional grid](examples/conditional-grid.slg) | Five stations become three bays labeled short, tall, short. Total area is 7 m². |
| [Mixed filter](examples/mixed-filter.slg) | One of four items is a circle with radius greater than 1 m. |
| [Canopies](examples/canopies.slg) | Four rectangular pads feed three height values. The last height repeats, giving 3, 4, 5 and 5 meters. |
| [Terraces](examples/terraces.slg) | The middle tree branch stays empty. The schedule reports 3, 0 and 2 beds. |
| [Braces](examples/braces.slg) | Trimming 10% off both ends leaves four 4-meter braces with 16 meters total length. |

In Canopies, edit the middle block and type `pads.` to see rectangle members. Try `pads.center.` to switch to point members. Press Esc to dismiss suggestions and Esc again to review unsaved changes.

## Functional workflows

Try [landings.slg](examples/landings.slg) for a four-block example that turns floor heights into geometry. The [functional guide](docs/Functional.md) walks through local bindings, accumulators, list pairing and grouping.

## Editing blocks in v0.0.1-beta.5

SLG blocks never draw in Rhino viewports, even with Preview enabled. Right-click **SLG tools → Show output in Rhino** and choose an output to add a separate wired Geometry parameter. You can undo this in Grasshopper. For styling, wire Custom Preview yourself. The optional wireframe inside the canvas panel is independent.

Zoom to 115% or higher and hover between two socket labels. Click the **+** on the insertion line to add an input on the left or an output on the right. Hover beside a name and click **…** to edit that socket. Right-click a label for the same inspector. See [socket editing](docs/Inputs.md#edit-sockets-on-the-panel). The component menu also offers **Sockets**. Changes update the source and can be undone. Finish editing the script first.

Use `in { profile: Curve, height: Number }` on the first code line to declare sockets. Run with Ctrl+Enter and connect the wires. To rename a connected input, change its declaration to `rise: Number from height` and update its uses to `rise`. Run once to transfer the socket and remove the rename clause. See [input guards and renames](docs/Inputs.md#declare-and-rename-inputs).

**Alt+drag a number** horizontally on an expanded saved panel. Eight DPI-adjusted pixels change the last written digit by one. For example, at 100% scaling drag `1.20m` right 16 pixels for `1.22m`. The header shows the pending value. Release to apply once, or press Esc to cancel. Units, precision and exponent spelling survive. Strings and comments are excluded.

Right-click **SLG tools → Wireframe in panel** for a wireframe beneath the code. The setting persists with the block. It starts off for existing definitions. The snapshot is generated on solve, leaves incoming geometry alone and disappears on failure. The view fits the output and shows planar work straight on. Large results are sampled with a shared budget of 2048 visits and 4096 points. An ellipsis marks a truncated preview. Curves, surfaces and meshes are approximations.

Hover a name or move the caret onto it for its inferred type. **F1** opens the searchable offline language reference for the current token. You can also right-click **SLG tools → SLG reference…**. Search names, types or examples, then use Ctrl+Enter to copy an example.

Start a script with a `//` comment to title the panel. Drag the lower-right corner to resize. Right-click **SLG tools → Fit panel to code** to restore automatic sizing. The header minus and plus collapse and expand while keeping the sockets available. Automatic previews show up to 12 rows and 96 characters per row. Resize to see more.

Double-click a line to edit it in place. Look for the green Run button and the EDIT indicator in the header. A dot marks unsaved changes. Small panels use a green dot that turns amber when edited. Opening a panel keeps its frame and text in place. Auto-sized panels grow from their top-left corner when you type more code. Manually sized and collapsed panels scroll instead. Drag the SLG logo to move the block. Hover over the line numbers or header for details. Below about 42% zoom the overview skips tiny text until the draft changes.

**Format**, **Cancel** and **▶ Run** share the existing header. Clicking outside or pressing Esc closes a clean editor. For changed drafts, choose **Keep editing**, **Discard** or **Run**. A document switch keeps the draft in memory for the next edit of that unchanged block. Run commits the script draft. Use the normal Grasshopper Save command to save the definition. Right-click **Edit SLG…** for the separate dialog, including the leading title comment.

On a fresh, unwired starter block, **SLG tools → Insert example** offers slider inputs, rounded extrusion, filtering and parent matching. Amber sockets flag connected or populated parameters no longer referenced. Use `out { area from R: width * height }` to rename an existing result without breaking its wire. Type `from ` to see available names.

| Key | Action |
| --- | --- |
| F2 on the selected block | Open the inline editor when the canvas forwards the key |
| Enter, click or Ctrl+Tab | Insert the highlighted example and select its first argument. An empty pipe with no highlight keeps Enter as a newline. |
| Ctrl+Shift+Enter | Insert an indented newline even when suggestions are open |
| Ctrl+/ | Toggle line comments. A first-line `/// ` comment stays in the text so it can be uncommented inline |
| Ctrl+S | Show a draft warning. Run first, then save the definition in Grasshopper |
| Tab and Shift+Tab inside a snippet | Move through argument placeholders. Tab after the final field or Enter with the list closed moves past the call |
| `\|o` or `\|> out`, then Tab | Insert a named output and select the suggested socket name |
| Tab and Shift+Tab on selected lines | Indent or outdent |
| Ctrl+Space | Suggest functions, local names, existing inputs and known module exports |
| Dot after a value | Show members with result types |
| Up / Down or Page Up / Page Down, then Tab | Complete the name, with empty parentheses for calls. A callback slot inserts the bare function |
| F8 or click an error | Select the underlined token. Shared module errors belong to the connected Panel |
| Ctrl+Shift+F | Format a valid draft, aligning pipes two spaces inside their enclosing expression |
| Shift+Enter or Ctrl+Enter | Format, update sockets and run as one undo event |
| Esc | Close suggestions, then review or cancel the draft |

A coral wave marks the offending token in the editor and the last runtime failure on the saved panel. Try `circel(origin, 1m)` to see the suggested correction. Syntax errors appear while typing. Runtime checks run on solve. Editing clears stale runtime messages.

Opening the editor takes a snapshot of connected data, stored values and declared Grasshopper parameter types. For unsolved SLG outputs it follows upstream scripts without evaluating them. Output hints describe the item type. Unknown or mixed types get a broader list of suggestions. Large generic inputs over 4,096 items skip inspection. Reopen after rewiring to refresh the snapshot.

After a pipe, signature help leaves out the argument supplied by the pipe. For example, `origin |> rec(` prompts for width and height. Hints also follow local functions and lambda parameters in operations such as `map` and `filter`. SLG checks actual geometry types at runtime. Reopening a failed block shows its latest runtime error. Errors marked `lib` refer to the connected module. Run before switching documents because inline drafts are local to the open canvas.

- Free value names become inputs in first-use order. Names are case-sensitive. Locals, lambda parameters, properties and public module bindings do not create sockets. Calls such as `usable(width)` and callbacks such as `map(usable)` look up a function at runtime. A misspelled function reports an unknown name. A misspelled value creates a new input.
- An input or a local can share its name with a built-in. `sum * 2` reads a value, while `sum(items)` and `rows |> map(sum)` call the function.
- A plain expression returns **R**. Finish with `out { pts, count: len(pts) }` for separate outputs. A bare `pts` means `pts: pts`. An unbound name follows the usual automatic input rules. Labels must be unique. With `dga = 21`, `out { dga: 2, original: dga }` sends 2 and 21 respectively. Output labels never reassign locals.
- Reordering preserves sockets by name. Changing a name without `from` creates a new socket. A removed input with wires or stored data, or a removed output with recipients, stays visible and unused. Restore the name to reuse it, or disconnect it, clear stored data and apply again to prune it. To keep the original result wire, include `R` as one of the output labels.
- Saved v0.1 blocks keep their editable inputs until the first Run. Check the preview before migrating. Keep a copy of the original definition if you need to open it again with v0.1.
- Connect **lib** before editing so the preview sees its last solved bindings. Reapply after changing which names a module exports. Port changes only happen on Run. The solver never edits wiring.

For a filter, try `points |> filter(p -> p.z > cutoff) |> sort_by(p -> p.x)`.

### Reusing work while dragging sliders

Grasshopper automatically reuses eligible top-level bindings and output expressions when their dependencies stay equal. Keep the expensive part on its own line. Here only the last step depends on the height slider.

```slg
in { count: Number, height: Number }
basePoints = tabulate(count, i -> point(i * 10mm, sin(i) * 1m))
basePoints |> move(:Z * (height * 1mm))
```

When every item needs the same calculation, move it above the loop.

```slg
center = average(values)
values |> map(v -> v - center)
```

For a repeated subexpression inside a function, `cache { average(values) }` reuses the result while the inputs stay the same. Avoid wrapping calculations that depend on the current item. SLG stops probing an explicit site after four changing or unsuccessful probes in one solve. It also skips automatic snapshots for cheap operations on large lists when copying the data would outweigh the work saved.

Each block keeps one result per eligible site, with a shared limit of 250,000 value nodes. Numbers, strings, analytic geometry such as points and planes, and eligible lists and trees can be reused. Mutable curves, Breps, surfaces and meshes are excluded from reuse across solves. Repeated geometry queries such as face area can still share work within one solve. Editing the script, changing the module or changing units invalidates results. Cache entries are never saved in the definition.

For C# integrations, call `Script.RunCached(inputs, library, cache)` with a separate `SolveCache` per block and pure host functions. Clear the cache if external state changes. `Run` and `RunOutputs` evaluate normally. See [headless benchmarks](docs/Benchmarks.md).

### Fast collection operations

```slg
pts = tabulate(100, i -> point(i, i * i))
highest = pts |> max_by(p -> p.y)
nearest = pts |> min_by(p -> p.x)
total = pts |> sum_by(p -> p.y)
heights = pts |> filter_map(p -> p.x > 50, p -> p.y)
rows = grid(4, 8, (r, c) -> point(c * 1m, r * 1m))
out { highest, nearest, total, heights, rows }
```

`min_by` and `max_by` scan once and return the first item on a tie. Empty branches stay empty. Use `sort_by` when you need the full order. `filter_map` tests each item and immediately maps each match. `tabulate` and `grid` start indexing at zero. A grid returns nested rows.

Right-click **SLG tools → Show solve time** for the latest block time in the header. This includes output conversion and optional panel preview generation. Downstream components and viewport drawing are outside that measurement. Editing hints and diagnostics take priority.

## Reading geometry and piping operations

Dots read properties. A pipe passes its left side as the first argument, so `frame.center |> move(z)` means `move(frame.center, z)`. Both work on lists and trees. Operations return new geometry for preview without baking. Try [Lifted frame](examples/frame.slg).

```slg
frame = origin
  |> rec(6m, 4m)
  |> move(z * 2m)
axis = line(origin, frame.center)
  |> trim(0.2, 0.8)
out { outline: frame, axis: axis, tip: axis.end, area: frame.area }
```

- `rec(width, height)` starts at the origin. `rec(corner, width, height)` extends in positive world X and Y from a point. Both dimensions must be positive.
- `trim(curve, from, to)` keeps an increasing interval of the normalized parameter domain, with endpoints between 0 and 1. These fractions need not correspond to distance along a nonlinear curve. Lines stay lines. Rectangles and circles produce trimmed curves.
- `point_at(profile, t)` evaluates a normalized parameter from 0 to 1. A rectangle uses one quarter per edge. For a list of sample points, try `frame |> point_at([0, 0.25, 0.5])`.
- In a meter model the example returns area 24 and tip (2.4, 1.6, 1.6). Area uses squared model units.

## Planes, overloads and conditions

[Geometry and data coverage](docs/Coverage.md) lists construction, properties, operations, wire conversions and gaps by type. It includes the Rhino 8 and Grasshopper inventory and instructions to reproduce it.

```slg
plane = plane(origin, :Y, :Z)
local = plane
  |> plane.x
  |> 60mm
global = plane
  |> :Z
  |> 60mm
out { a: local.origin, b: global.origin }
```

Here local X points along world Y. In millimeters the two origins are (0, 60, 0) and (0, 0, 60). Bare 60 means 60 model units. The direction shortcut accepts a named frame's .x, .y or .z, or an absolute axis `:X`, `:Y`, `:Z`, followed by a distance stage. Use `move` for arbitrary vectors. An unbound `plane` in `plane.x` or at the start of a pipe creates an input. In `plane(origin)` it names the constructor. The data names `mesh` and `offset` also work alongside calls such as `offset(profile, offset)`.

The editor narrows built-in signatures using the piped value. The runtime chooses by argument count and actual types for each matched item.

| Expression | Result |
| --- | --- |
| `p |> move(60mm)` | Move a plane along its local Z. Other geometry requires a direction or vector. |
| `g |> move(v)` | Translate by the full vector, including its magnitude. |
| `g |> move(v, 60mm)` | Normalize a nonzero vector and travel 60 mm. Negative distance reverses direction. |
| `g |> move(1m, 0, 2m)` | Supply three world offsets. |
| `plane(origin, normal)` | Choose a frame from its normal. Supply X and Y axes instead to control roll. |
| `p |> rotate(30deg)` | Rotate the frame around its normal through the origin of the frame. An optional axis overrides the normal. |
| `g |> rotate(30deg, axis)` | Turn any geometry around a vertical axis through a point, a plane normal, a line or a direction. Without an axis it turns around world Z. |
| `g |> scale(2, center)` | Scale evenly from a point. Use `scale(x, y, z, plane)` to stretch along the axes of a plane. |
| `g |> mirror(world_yz)` | Mirror to the other side of a plane. |
| `g |> orient(from, to)` | Carry geometry from one plane to another. With one plane it starts from world XY. |
| `g |> project(world_xy)` | Flatten onto a plane, straight down or along a direction. |
| `p |> decompose_plane()` | Return [origin, x axis, y axis, z axis]. Use `out { o: p.origin, u: p.x, v: p.y, n: p.z }` for four sockets. |
| `p |> local_point(1m, 2m, 3m)` | Evaluate local coordinates. The third coordinate defaults to zero. |
| `p |> rec(1m, 2m)` | Place the rectangle on a plane. A point uses world axes. Omit the receiver for world XY at the origin. |

### Choosing, filtering and splitting

```slg
parts = [circle(1m), rec(1m, 3m), circle(2m), origin]
large = parts
  |> filter(g -> is_type(g, "Circle") and g.radius > 1m)
labels = large
  |> map(g -> if g.radius >= 2m then "large" else "small")
out { items: large, labels: labels, kinds: type_of(parts) }
```

Comparisons bind before `not`, then `and`, then `or`. The type check above prevents a radius lookup on a rectangle or point. `if` evaluates only the selected branch. Both branches can introduce sockets, but an unwired input is required only when read. A list of conditions chooses per item and calculates both branches. Use `all` and `any` to reduce flags to one.

- `partition(items, predicate)` returns two lists in order, passing then failing. Write `[yes, no] = partition(items, predicate)` to name both.
- `indices(items, predicate)` returns zero-based matching positions. With an existing boolean list use `mask(items, flags)` to keep matches or `dispatch(items, flags)` for both groups. Shorter nonempty lists repeat their final item.
## Defining your own overloads

The [Pedestals](examples/pedestals.slg) example uses a single name for two mounting details.

```slg
lift = overload(
  (p: Point, d: Number = 900mm) -> move(p, :Z, d),
  (p: Plane, d: Number = 300mm) -> move(p, d)
)
mounts = [origin, plane(point(2m, 0, 1m), :Y)]
out {
  standard: map(mounts, lift),
  custom: map(mounts, p -> lift(p, 450mm))
}
```

Use a parenthesized parameter list for annotations and defaults. Omit the type for a generic parameter. Defaults must trail required arguments and can refer to earlier parameters. A default runs only when omitted. As elsewhere, units convert to the current model.

- Dispatch checks arity and scores each supplied argument. Exact types score 3, Curve family matches 2, Geometry family matches 1 and untyped parameters 0. The highest total wins, then the fewest omitted defaults. A tie or a missing match reports candidate signatures. A failing body propagates its error.
- Use SLG names such as `Number`, `Text`, `Point`, `Plane` and `Brep`. User functions receive whole values including `List`, `Tree` and `Function`. Use `map` for item-by-item dispatch. A pipe supplies the first argument.
- Define the overload once in a shared Panel connected to **lib** to reuse it across blocks. Wrap built-ins in lambdas when making an overload.

## Modeling in 0.6

The [modeling guide](docs/Modeling.md) covers closest points, intersections, splitting and joining, fillets and offsets, lofts, sweeps, planar regions, UV subdivision, solid extrusion, capping, Booleans and mesh creation and editing. Operations with several possible results return lists. A fixed default tolerance of 0.01 mm keeps results independent of document tolerance. Supply a positive tolerance where needed.

Native geometry creation needs Rhino. The new headless examples exercise managed code and Grasshopper wire conversion. The native checks are separate.

## Lists and trees

A list can hold lists of different lengths. Operators and scalar geometry calls match recursively. A scalar broadcasts. A shorter list repeats its last item. An empty list produces no pairs. Use a matching function to override one operation.

```slg
shortest([1,2,3], [10,20], (x,y) -> x+y)  // [11,22]
```

- `longest` gives [11,22,23] for the same inputs. `cycle` gives [11,22,13]. `strict` reports unequal lengths.
- By default a single GH branch at {0} arrives as a list, or a scalar when it has one item. Other paths stay intact. Use `tree(a)` to force a plain list into tree form.
- `match_parent(children, parents, (v, k) -> v * k)` checks each full child path, then its closest ancestor. `map_index`, `item_at`, `map_branches` and `repath` expose item positions and branch addresses. See the [tree guide](docs/Inputs.md#preserve-the-address).
- Two trees match by **full path**. If one has {2;4} and the other has {2;5}, the operation fails with a path diagnostic. Plain lists broadcast to every branch. Use `a + branch(b, [2,4])` to reuse a specific branch across a.
- `paths(a)` returns index lists in numeric order. `list[i]` counts from zero, and `list[-1]` is the last item. `branch(a, [2,4])` extracts the list at {2;4}.
- `map`, `filter`, `sort_by`, `reverse`, `take`, `chunk`, `len`, `sum` and `average` operate on one list or independently per tree branch. Use `branches(a, row -> sum(row))` to run an entire pipeline per branch.
- At output, `[[1,2], [], [3]]` becomes {0} with 1 and 2, empty {1}, and {2} with 3. Nested results under an existing branch extend its path. Path collisions are errors. `graft()` adds a level per item. `flatten()` discards paths.

## Shared code

Connect one Panel in multiline mode to the **lib** input of multiple blocks. Supply one text item containing bindings only.

```slg
_clearance = 50mm
usable = width -> width - 2 * _clearance
```

With a width wired to a, write `a |> usable()` in each block. Names starting with an underscore stay private to the module. Functions close over earlier bindings and cannot see caller inputs. Module exports must not collide with input names. Every evaluation starts fresh. SLG has no mutable globals, bake commands or file I/O.

## Language notes

- Bind once with `=`. Separate statements with newlines or semicolons. Use `//` for comments. Lambdas accept one or more parameters, e.g. `(a,b) -> a + b`.
- Lengths accept mm, cm, m, km, in, ft and yd. The host converts them to active model units. deg, rad and turn produce radians. Values are numbers without dimensional type checks.
- Geometry includes `point`, `vector`, `line`, `circle`, `move`, `divide`, `polyline` and `extrude`. Use `origin`, axis vectors `x`, `y`, `z`, and coordinate properties such as `p.z`. A move copies reference geometry before translation.
- Syntax colors are shown on the saved panel. Draft text is monochrome. Large operations can still occupy the Rhino UI thread.

## Working outside Grasshopper

The runtime limits aggregate collection expansion to 2,000,000 slots per synchronous evaluation. Intermediate collections count too. Filters reserve the maximum result size and repeated parent rows count at each destination. The separate 1,000,000-item sequence limit still applies. Native geometry memory is outside this accounting. Press Esc to stop a long evaluation. See [performance measurements](docs/Performance.md).

The [portable command line tool](docs/Cli.md) checks syntax, formats scripts and runs Core expressions with JSON inputs, including sparse trees. Geometry evaluation requires the plug-in. In the Windows ZIP, keep the CLI folder separate from the two plug-in files.

## Build and test

With the .NET 8 SDK or later, run from the repository root.

```powershell
dotnet build Slg.sln -c Release
dotnet test Tests -c Release --no-build
dotnet test GeometryTests -c Release --no-build
```

The plugin outputs are under `Grasshopper/bin/Release/net8.0`. Both test projects run without Rhino. [Adding an operation](docs/Operations.md) explains how functions are declared and tested. With Rhino 8 installed, run these additional checks in PowerShell 7 after the Release build.

```powershell
pwsh -NoProfile -File tools/PanelSmoke.ps1
pwsh -NoProfile -File tools/GeometrySmoke.ps1
pwsh -NoProfile -File tools/EditorSmoke.ps1
foreach ($name in 'Vector','Plane','Shape','Curve','Transform','Query','Profile','Surface','Solid','Mesh','Topology') {
    pwsh -NoProfile -File "tools/${name}Smoke.ps1"
}
foreach ($name in 'Diagnostic','TypeHint','Scrub','Preview','Reference','Workshop','Cli','Completion','TreeWire','Bounds','Face','MeshFaces') {
    pwsh -NoProfile -File "tools/${name}Smoke.ps1"
}
pwsh -NoProfile -File tools/BuildExamples.ps1
pwsh -NoProfile -File tools/Coverage.ps1
```

PanelSmoke includes the host and v0.1 migration checks. EditorSmoke runs SolverSmoke using real components and trees with a test implementation of Grasshopper data access. BuildExamples creates and reads back sixteen definitions in `artifacts/Examples`. Helix checks three twist angles. The Brep and mesh examples need Rhino for native operations. None of these starts Rhino or installs SLG.

Run `pwsh -NoProfile -File tools/Performance.ps1` after a Release build to compare compilation, repeated evaluation and changing the Helix twist. The warm measurements report median batch time per operation and managed allocations on the calling thread. The Helix timings exclude Grasshopper scheduling, data conversion and Rhino viewport drawing.

To run the optional kernel checks, use `pwsh -NoProfile -File tools/NativeSmoke.ps1` with licensed Rhino 8. This starts an isolated, time-limited RhinoCore worker. A startup timeout leaves those operations unverified.

For a live canvas check, load [stations](examples/stations.slg), wire both outputs and swap their declaration order. Check Undo and Redo, save and reopen, then remove and restore a wired name. Try [rows](examples/rows.slg) for empty branches and [columns](examples/columns.slg) for surface previews. Verify shared Panel edits update multiple blocks.

MIT licensed. See [LICENSE](LICENSE).
