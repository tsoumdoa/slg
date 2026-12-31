# From sliders to faces and trees

## Edit sockets on the panel

1. On an expanded block, zoom to at least 115% and hover just above **lib**. Click the **+** on the insertion line, enter `width`, choose **Number** and click **Add**. Connect a slider set to 12.
2. Hover below R and click the **+** on the right, name the result `doubleWidth`, and set its expression to `width * 2`. The original R output stays connected. The new output returns 24.
3. Double-click the **width** label, type `span`, then press Enter. Esc cancels. Shift+right-click opens Grasshopper’s standard parameter menu. SLG rewrites references to the input, keeps the slider connected and leaves local variables and comments alone.
4. To remove a socket, hover beside its label, click **…**, choose **Remove** and confirm. Disconnect wires and clear stored data first. Remove the dependent output before deleting an input it uses. Removing the last named output leaves its expression on R. Every block needs a result.

To add an input directly from a wire, drag from an output grip to **+ Input** at the upper left of an expanded SLG block. Release there to append and connect the input in one undoable edit. SLG uses the source nickname and makes it unique. For example, two sources named `Wall Height` become `Wall_Height` and `Wall_Height_2`. SLG infers the item type when it can and leaves mixed or unknown data as **Any**. Drop on an existing grip to wire it as usual.

To choose a type from the keyboard, press Tab after the name and start typing. For example, `crv` finds **Curve**. Use ↑ and ↓ to browse, Backspace to correct the search, or Esc to cancel it. Enter picks the highlighted type, then Enter again applies the edit. Tab picks the type and moves to **Tree access**.

Right-click an existing input label for **Type** and **Tree access**. Choose **Any** to clear a guard. Inserting between automatic inputs or guarding a later one writes the earlier names into the declaration to preserve order. Those names now stay on the block until you remove them.

Autocomplete reads a snapshot when you open the editor. For example, a Rectangle wired to a Geometry input suggests `.corners`, while a Circle suggests `.radius`. Reopen after changing a wire. Mixed types or more than 4096 values on a wire can leave only the declared guard available for hints. Guards still validate actual data when used.

The component menu **Sockets** (beta 3 **Inputs and outputs**) also works on folded panels. Run or cancel a draft first. For an older manual block, run the script once to enable automatic sockets. The shared **lib** socket is permanent. Use Grasshopper Undo to reverse a socket edit.

## Output pipes

After the local bindings, add `|> out(name)` wherever you want a socket in the result pipeline. The next stage receives the same value. The following block exposes two points, one halfway along the arc and one 300 mm farther along the plane’s local Y axis.

```slg
curve = arc(500mm, 180deg)
plane = world_xy |> rotate(30deg)
curve.mid
  |> out(start)
  |> plane.y
  |> 300mm
  |> out(end)
```

Type `|o` or `|> out`, then press Tab. SLG selects the suggested name. Type over it or press Tab again to keep it. You can also write `out()` after a pipe. Run fills in the names, here `mid` and `moved`, so editing the calculation later keeps the same sockets. Repeated suggestions get a suffix such as `mid_2`.

Each named output appears once, in source order. Ending with a named output replaces the default **R**. Leaving the last stage unnamed sends its result to **R**. Use `out(end from R)` once to transfer a connected **R** wire to **end**. Output labels do not create local variables.

For separate results, end each pipeline with an output. For example, with the same curve and plane, the following produces the tip point and a line reaching it.

```slg
pt = curve.mid
pt |> plane.y |> 300mm |> out(tip)
pt |> line(plane.y, 300mm) |> out(stem)
```

Use `.mid` for half the curve’s length. On a closed curve, measurement starts at the seam. `point_at(0.5)` uses half the parameter domain, which may be a different point.

## Declare and rename inputs

In an empty editor, type `in` and press Ctrl+Space. Select the input declaration and press Enter to insert the profile example below. F1 opens **Input sockets** from that suggestion.

`rec(width, depth)` creates two inputs on Run. `width = 4000` creates a local constant. For explicit sockets, start with an `in` block after any title comment. Press Ctrl+Enter and connect the wires. Declared sockets appear first in declaration order, followed by free names in first-use order. Omit a type to accept any value.

```slg
in { profile: Curve, height: Number }
profile
  |> extrude(:Z * (height * 1mm))
```

To keep the height wire, edit both the declaration and the body in one change.

```slg
in { profile: Curve, rise: Number from height }
profile
  |> extrude(:Z * (rise * 1mm))
```

Run once. SLG removes `from height` and keeps the socket identity, wires, stored values and Tree access setting. This also works for a previously automatic input. The old name must exist. An occupied target must move in the same edit. For example, `in { width from height, height from width }` swaps two wires in one Run. Changing a name without `from` leaves connected or populated old sockets unused. Disconnect and clear them before running again to remove them.

- `Curve` accepts lines, arcs, circles, ellipses, rectangles and Rhino curves. `Geometry` or `Geo` also accepts points, planes, surfaces, Breps, meshes, boxes, spheres and cylinders. Vectors are separate. Guards preserve the incoming value.
- Use `items |> filter(g -> is_type(g, "Curve"))` to keep compatible profiles from mixed data. Use `type_of(g) == "Line"` for just SLG lines. An upstream Rhino curve may already be a generic Curve.
- A typed input checks every leaf on first use. A bad value reports its branch and item index. Unread inputs can stay disconnected. `List` and `Tree` check the outer container. A declared `List` keeps a single item on `{0}` in a list. A declared `Tree` or **Tree access** preserves even a single `{0}` branch. Other addresses such as `{0;0}` remain trees. Use `branch(v, [0, 0])` to select one or `flatten(v)` to deliberately drop addresses. Use an unguarded or Tree input for those operations.
- Declare `in { code: Text }` for identifiers such as `"007"`. Ordinary Panel strings that parse as finite numbers otherwise become numbers. Direct SLG wires preserve explicit text, so use `number(code)` for an intentional conversion. Null items report the socket, path and index on first use.
- The block never draws in Rhino. Choose **SLG tools → Show output in Rhino** to add a separate Geometry parameter, or connect **Custom Preview** yourself. **SLG tools → Wireframe in panel** only affects the canvas.

## Rename an output

If `R` is already wired, use `out { area from R: width * height }` to give the result a name. For a named output, use `out { footprint from area: width * height }`. Only the label changes. The expression still refers to your input names and locals. After `from ` the editor suggests current sockets on that side. Run consumes the rename and keeps downstream recipients. Undo restores the previous name and wire.

If you omit `from`, a connected old output stays visible in amber. Restore its name or disconnect it and run again. A missing old name, a repeated rename or a collision stops the edit before wiring changes.

## Four sliders and a profile

Open **slider-faces.gh** or paste [slider-profile.slg](../examples/slider-profile.slg) into a new SLG block. Press Ctrl+Enter. Every free value becomes a socket. An assignment such as `width = 4000` would instead make width local. Leave **lib** empty unless you want to share functions.

Connect Number Sliders for width 4000, depth 2500, radius 250 and height 3000. This script takes numbers in millimeters even in a meter document. If your input wires already carry model lengths, remove the `* 1mm` conversions.

```slg
in { width: Number, depth: Number, radius: Number, height: Number }
outline = rec(width * 1mm, depth * 1mm)
r = radius * 1mm
profile = if(r == 0, outline, fillet(outline, r))
profile
  |> solid_extrude(:Z * (height * 1mm))
```

Radius zero keeps the corners square. A positive radius must be less than half the shorter side. `extrude` makes uncapped walls. `solid_extrude` also closes the ends. The file returns both profile and solid so you can wire them separately.

Type `|> fi` after a rectangle. Click **fillet** or select it and press Enter to insert `fillet(100mm)` with editable arguments. Tab inserts just the completion. F1 opens the reference for the selected entry. When a safe example is unavailable the editor keeps ordinary completion.

## One selector for Breps and meshes

Connect the solid, an existing Brep or a mesh to **geometry** in [face-picker.slg](../examples/face-picker.slg). For mesh inputs open **mesh-faces.gh**. Its flat face is 6 m². The adjacent sloping face has a normal with Z near 0.894 at the supplied rise. Set minArea to 5 and change minZ from 0.90 to 0.80 to include both.

```slg
ordered = geometry
  |> explode()
  |> tree()
  |> sort_by(f -> f.area)
kept = ordered
  |> filter(f -> f.area >= minArea * 1m * 1m)
  |> filter(f -> f.normal.z >= minZ)
out {
  smallest: first(ordered),
  largest: last(ordered),
  kept: kept,
  each: bounds(kept),
  together: bounds_all(kept)
}
```

- `explode` keeps trimmed Brep faces as single-face Breps, mesh faces as individual meshes, and box faces as rectangles. `brep.faces` also splits a Brep. `mesh.faces` returns vertex indices for mesh editing.
- Sort order is ascending. The extremes above refer to the original faces. Use `take(kept, 1)` and `take(reverse(kept), 1)` for empty-safe filtered extremes. To keep the smaller faces, change `>=` to `<=`.
- A normal is a unit vector. Compare `f.normal.z` to 0.9 for upward-facing surfaces, `abs(f.normal.z)` to 0.1 with `<` for near-vertical walls, or `dot(f.normal, unit(direction)) >= cos(15deg)` for a 15-degree cone around a vector input. Mesh winding determines the sign. A curved face is sampled at one representative interior location. Use `normal_at(f, u, v)` for a specific normalized UV on a trimmed surface.
- `kept |> bounds()` returns one world box per face. `kept |> bounds_all()` combines the group, independently per tree branch. Both accept a plane, e.g. `bounds_all(kept, world_yz)`. A flat face can have a zero-thickness box. No matches produce an empty selection.
- The `tree()` step after `explode()` gives each source its own branch of faces. Keep it even for a single mesh or Brep on a path such as `{0;0}`. Use `flatten()` instead for one global ranking.

When a tree contains list-valued items, `paths`, `branch`, `item_at`, `branches` and `map_branches` use the same addresses. For example, `zip(tree([1, 2]), [3, 4])` stores two pairs on `{0}`. Use `tree()` explicitly to turn each pair into a separate branch. This expansion also happens when sending nested lists to Grasshopper outputs.

## Preserve the address

Open **parent-match.gh** or paste [parent-match.slg](../examples/parent-match.slg). The first two blocks build sparse trees. Replace them with real wires if you already have your own data. Right-click a block and check **Tree access → input name** to keep even one value at {0} as a tree.

```slg
kids = with_paths(
  [[0, 2, 1], [0, 2, 7], [0, 9, 3]],
  [[10, 20], [30, 40], [50]]
)
rates = with_paths(
  [[0], [0, 2], [0, 2, 7]],
  [[2], [3], [5]]
)
kids
  |> match_parent(rates, (v, k) -> v * k)
```

| Target | Lookup | Output |
| --- | --- | --- |
| {0;2;1} | {0;2} | 30, 60 |
| {0;2;7} | {0;2;7} | 150, 200 |
| {0;9;3} | {0} | 100 |

Search begins at the full target path and removes one trailing component at a time. A sibling such as {0;20} never matches {0;2;7}. A missing ancestor raises an error with the target path. An explicitly empty match stays empty. Extra lookup branches are ignored. Ordinary arithmetic and other matching operators still require exact full path equality between trees.

`match_parent(kids, rates, (v, k) -> v * k, "cycle")` cycles the shorter list after the branch match. Other modes are `"longest"` (default repeat-last), `"shortest"` and `"strict"` (equal lengths required). Use `kids * align_parent(kids, rates)` for the same default multiplication, or align once and reuse across several operations.

| Task | Expression |
| --- | --- |
| List addresses | `paths(kids)` |
| Read an exact branch | `branch(kids, [0, 2, 7])` |
| Read its second item | `item_at(kids, [0, 2, 7], 1)` |
| Look up an ancestor | `parent_branch(rates, [0, 2, 1])` |
| Label items, restarting at zero in each branch | `map_index(kids, (v, i) -> text(i) + " / " + text(v))` |
| Keep even positions | `filter_index(kids, (v, i) -> i % 2 == 0)` |
| Use a path in a branch calculation | `map_branches(kids, (items, path) -> sum(items) + last(path))` |
| Keep branches below {0;2} in this sample | `filter_branches(kids, (items, path) -> at(path, 1) == 2)` |
| Swap bay and item path components | `repath(kids, p -> [at(p, 0), at(p, 2), at(p, 1)])` |
| Remove shared leading indices | `simplify(kids)` |

`repath` rejects duplicate output addresses. `simplify` leaves at least one index on each path. Filtered items are reindexed. Use `indices(items, predicate)` first if you need their original positions.
