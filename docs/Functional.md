# Designing with lists and functions

## Start with an editable example

Type `rec` and press Enter when the two-argument rectangle is highlighted. In `rec(3m, 2m)` the first field is now selected. Replace it with `width * 1mm`, press Tab, type `depth * 1mm`, then press Tab again. Shift+Tab goes back. The example stays ordinary SLG code.

On the next line type `|> fil`, select `fillet` and press Enter. Replace the selected radius with `radius * 1mm`. Add a `solid_extrude` stage the same way. This version also permits a zero radius.

```slg
in { width: Number, depth: Number, radius: Number, height: Number }
outline = rec(width * 1mm, depth * 1mm)
profile = if(radius == 0, outline, fillet(outline, radius * 1mm))
profile
  |> solid_extrude(:Z * (height * 1mm))
```

Run with Ctrl+Enter. Wire four sliders with values 4000, 2500, 250 and 3000. Connect the result to a Geometry parameter to preview it. Ctrl+S while editing only displays a reminder. Run before saving your definition.

The popup shows what Enter will insert. If you already typed arguments, completion keeps them. Tab on a highlighted suggestion completes the name only. A function passed to `map` or `pairwise` stays a function, as in `pairwise(line)`. Press Ctrl+Shift+Enter to force a newline. Shift+Enter or Ctrl+Enter formats and runs the draft.

## Build a sequence of levels

```slg
levels = [3m, 4m, 3m, 3m]
  |> scan(0, (level, rise) -> level + rise)
landings = levels
  |> map_index((elevation, i) -> {
    setback = i * 500mm
    point(setback, 0, elevation)
  })
flights = landings
  |> pairwise(line)
out {
  levels: levels,
  flights: flights,
  total: flights.length |> fold(0, (s, n) -> s + n)
}
```

`scan` includes the initial value, giving five landings at 0, 3, 7, 10 and 13 metres. `pairwise` connects each landing to the next. `fold` keeps only the final state. The local `setback` is private to one call. See [the four-block version](../examples/landings.slg) to split this pipeline across wires.

## Keep related data together

```slg
widths = [400, 500, 400]
depths = [300, 200, 600]
profiles = widths
  |> zip(depths)
  |> map(row -> rec(first(row), last(row)))
batches = profiles
  |> group_by(p -> p.width)
out {
  counts: batches |> map(len),
  areas: batches |> map(batch -> sum(batch.area)),
  ordered: profiles |> sort_by(p -> p.area)
}
```

Groups follow the first appearance of each key. This example gives counts `[2, 1]` and areas `[360000, 100000]` in squared model units. `sort_by` uses numeric order or ordinal text order and keeps ties stable. `distinct` compares nested lists by content, which also works on lists of branch paths.

- `zip(a, b)` makes pairs and requires equal lengths. Use `shortest` or `longest` with a callback to choose another matching rule.
- `concat(a, b)` appends items while preserving nested rows.
- `flat_map([1, 2], x -> [x, -x])` gives `[1, -1, 2, -2]`. A callback must return a list. Only one level is removed.
- `fold`, `scan`, `pairwise`, `group_by` and `flat_map` restart at every branch. Empty branches survive. An empty fold returns its seed and an empty scan returns a one-item list containing the seed.
- `zip` and `concat` require identical addresses on two trees. A plain list is reused for each branch of a tree. Choose `match_parent` explicitly to look up the closest ancestor.
- `merge_branches(a, b)` joins branches with the same address and keeps the others. `flip(tree)` turns the items at each position into a branch.

## Name and order a grid of columns

```slg
columns = all_pairs(range(3), range(2))
  |> map(c -> point(first(c) * 6m, last(c) * 4m))
labels = all_pairs(range(3), range(1, 3))
  |> map(c -> letter(first(c)) + text(last(c)))
out {
  ordered: columns |> sort_by(p -> [p.y, p.x]),
  labels: labels,
  edges: zip(columns, shift(columns, 1))
}
```

The labels read A1, A2, B1 and so on. A key that is a list decides by its first value, then by the next one where items agree. `shift` starts a list later and wraps around, so zipping a list with its shifted copy pairs every item with the next and the last with the first.

- `slice(items, 1, -1)` leaves out both ends. Negative positions count from the end. It also works on text.
- `find`, `find_index` and `index_of` fail when nothing matches. `filter`, `indices` and `includes` do not.
- `fold(items, max)` and `scan(items, function)` without a seed start with the first item. An empty list stays empty.
- `shuffle` and `sample` give the same result for the same seed on every machine.
- `numbers("12 x 30.5")` reads both sizes, and `format(7, "000")` writes `007`.

## Share a function

Connect a Panel containing `scale = (value, factor: Number = 2) -> value * factor` to `lib`. Try `[1, 2, 3] |> map(scale)` or `scale(3, 4)`. Signature help includes module exports and omits private helpers that start with an underscore. Modules can use earlier definitions and built-ins. Pass slider inputs as arguments.

Use `fold` or `scan` for repeated work. Named recursive definitions are unsupported. Large lists may use several processor cores. The result never depends on it. An evaluation has finite nesting and expansion limits.
