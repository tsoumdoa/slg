# SLG · Slop Language for Grasshopper

Write a small function where you would otherwise wire a chain of components. SLG is an experimental C# plugin for Grasshopper 1 on Rhino 8.21+ for Windows running .NET 8.

```slg
centers = point([0, 1m, 2m, 3m], 0)
centers
  |> circle([100mm, 200mm])
  |> extrude(z * 2m)
```

This produces four uncapped surfaces. The last three radii are all 200 mm. The pipe inserts its left side as the first argument.

## Try it

1. Build below or download the Windows artifact from a successful Actions run. Unblock a downloaded ZIP in Windows Properties before extracting it.
2. Open Grasshopper's **File → Special Folders → Components Folder**. Close Rhino. Put **Slg.Grasshopper.gha** and **Slg.Core.dll** together in an SLG subfolder there, then reopen Rhino.
3. Search for **SLG Block** under **Maths → Script**. Wire R to a Panel. The starter script should return 1, 4, 9.
4. Double-click the component or choose **Edit SLG…**. Paste the example above and press **Ctrl+Enter**. The last expression becomes R. Source is saved with the definition.
5. Try the following script. Apply it first, then connect sliders to **spacing** and **elevation**. With values 200 and 50, the last point is (600, 0, 50) and the count is 4.

```slg
pts = point([0, 1, 2, 3] * spacing, 0, elevation)
out { points: pts, count: len(pts) }
```

## Editing blocks in v0.3

Start a script with a `//` comment to title the panel. Drag the lower-right corner to resize. Right-click **Fit panel to code** to restore automatic sizing. The header minus and plus collapse and expand while keeping the sockets available. Automatic previews show up to 12 rows and 96 characters per row. Resize to see more.

Double-click to type directly over the block, or right-click **Edit SLG…** for a separate dialog. The editor shows ports and syntax diagnostics without executing the draft.

| Key | Action |
| --- | --- |
| Ctrl+Space | Suggest functions, local names, existing inputs and known module exports |
| Dot after a value | Show members with result types |
| Up / Down, Tab | Select and insert a completion |
| Ctrl+Shift+F | Format a valid draft, aligning pipes two spaces inside their enclosing expression |
| Ctrl+Enter | Format, update sockets and apply as one undo event |
| Esc | Close suggestions, then cancel the draft |

Type hints use the local expression and built-in signatures. An unknown input type gets the full member list. SLG checks actual geometry types at runtime. Apply before switching documents because inline drafts are local to the open canvas.

- Free value names become inputs in first-use order. Names are case-sensitive. Locals, lambda parameters, built-ins, geometry names, properties and public module bindings do not create sockets. Direct calls such as `usable(width)` look up a function at runtime. A misspelled function reports an unknown name. A misspelled value creates a new input.
- A plain expression returns **R**. Finish with `out { name: expression, other: expression }` for separate outputs. Labels must be unique identifiers. Each expression shares the same locals and gets its own tree. Labels do not bind variables.
- Reordering preserves sockets by name. Renaming creates a new socket. A removed input with wires or stored data, or a removed output with recipients, stays visible and unused. Restore the name to reuse it, or disconnect it, clear stored data and apply again to prune it. To keep the original result wire, include `R` as one of the output labels.
- Saved v0.1 blocks keep their editable inputs until the first Apply. Check the preview before migrating. Keep a copy of the original definition if you need to open it again with v0.1.
- Connect **lib** before editing so the preview sees its last solved bindings. Reapply after changing which names a module exports. Port changes only happen on Apply. The solver never edits wiring.

For a filter, try `points |> filter(p -> p.z > cutoff) |> sort_by(p -> p.x)`.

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
- In a meter model the example returns area 24 and tip (2.4, 1.6, 1.6). Area uses squared model units.

| Receiver | Members |
| --- | --- |
| Point | `.x`, `.y`, `.z` |
| Vector | `.x`, `.y`, `.z`, `.length` |
| Line or curve | `.start`, `.end`, `.length` |
| Circle | `.center`, `.radius`, `.area`, `.length` |
| Rectangle | `.center`, `.width`, `.height`, `.area`, `.length` |

## Lists and trees

A list can hold lists of different lengths. Operators and scalar geometry calls match recursively. A scalar broadcasts. A shorter list repeats its last item. An empty list produces no pairs. Use a matching function to override one operation.

```slg
shortest([1,2,3], [10,20], (x,y) -> x+y)  // [11,22]
```

- `longest` gives [11,22,23] for the same inputs. `cycle` gives [11,22,13]. `strict` reports unequal lengths.
- A single GH branch at {0} arrives as a list, or a scalar when it has one item. Other paths stay intact. Use `tree(a)` to force a plain list into tree form.
- Two trees match by **full path**. If one has {2;4} and the other has {2;5}, the operation fails with a path diagnostic. Plain lists broadcast to every branch. Use `a + branch(b, [2,4])` to reuse a specific branch across a.
- `paths(a)` returns index lists in numeric order. `at(list, i)` uses zero-based indexing. `branch(a, [2,4])` extracts the list at {2;4}.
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
- Length literals accept mm, cm and m. The host converts them to active model units. deg and rad produce radians. Values are numbers without dimensional type checks.
- Geometry includes `point`, `vector`, `line`, `circle`, `move`, `divide`, `polyline` and `extrude`. Use `origin`, axis vectors `x`, `y`, `z`, and coordinate properties such as `p.z`. A move copies reference geometry before translation.
- Syntax colors are shown on the saved panel. Draft text is monochrome. Large operations can still occupy the Rhino UI thread.

## Build and test

With the .NET 8 SDK or later, run from the repository root.

```powershell
dotnet build Slg.sln -c Release
dotnet test Tests -c Release --no-build
```

The plugin outputs are under `Grasshopper/bin/Release/net8.0`. Core tests run without Rhino. On a machine with Rhino 8 installed, run `pwsh -NoProfile -File tools/HostSmoke.ps1` after building. It loads the local assemblies in a separate process and checks component layout, port identity, GH_IO snapshots, v0.1 migration, stored data, module conflicts, RhinoCommon points and empty branch conversion. It does not start Rhino or install the plugin.

For a live canvas check, load [stations](examples/stations.slg), wire both outputs and swap their declaration order. Check Undo and Redo, save and reopen, then remove and restore a wired name. Try [rows](examples/rows.slg) for empty branches and [columns](examples/columns.slg) for surface previews. Verify shared Panel edits update multiple blocks.

MIT licensed. See [LICENSE](LICENSE).
