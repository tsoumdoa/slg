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
5. For a wired example, connect points to a and a number slider to b. Try the following expression. Rename the three optional inputs a, b, c using valid identifiers as needed.

```slg
a |> filter(p -> p.z > b) |> sort_by(p -> p.x)
```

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
- The MVP has three editable data inputs, one module input and one result. No automatic ports, document-wide module discovery or live syntax highlighting yet. Large operations can still occupy the Rhino UI thread.

## Build and test

With the .NET 8 SDK or later, run from the repository root.

```powershell
dotnet build Slg.sln -c Release
dotnet test Tests -c Release --no-build
```

The plugin outputs are under `Grasshopper/bin/Release/net8.0`. Core tests run without Rhino. To check the host, try both scripts in [examples](examples), confirm that the empty branch survives, change a shared module, undo an edit, then save and reopen the definition.

MIT licensed. See [LICENSE](LICENSE).
