# Modeling with SLG 0.6

Each example below fits in one block. Paste a snippet, apply it with **Ctrl+Enter**, then connect outputs to Panels or geometry parameters. Construction and editing return new values. They leave upstream geometry unchanged. Native geometry operations require Rhino's geometry runtime.

## Pick a distance, a parameter or a closest point

```slg
beam = line(origin, point(5m, 0))
stations = beam
  |> divide_length(2m)
pieces = beam
  |> split_curve(0.25)
foot = beam
  |> closest_point(point(3m, 1m))
out { marks: stations, spans: pieces.length, nearest: foot }
```

The marks lie at 0, 2, 4 and 5 meters. The two spans measure 1.25 and 3.75 meters. The nearest point lies 3 meters from the start. Numeric outputs use model units.

| Call | What comes back |
| --- | --- |
| `divide_length(profile, step)` | Points spaced by arc length. Includes the start and the open end, even when the last span is shorter. A closed curve has one seam point. Limit of 100,000 spans. |
| `split_curve(profile, t)` | Two lines for a line, otherwise two curves. Use a normalized parameter strictly between 0 and 1. A closed profile splits at its seam and at `t`. A list of parameters produces independent pairs. |
| `closest_point(geometry, point)` | One point on a profile, plane, sphere, mesh, surface or Brep. Rectangles use their boundary, lines use the finite segment and spheres use their surface. |
| `intersections(a, b[, tolerance])` | Points on the first profile, including both ends of an overlap. Separate events may share a point. No hits gives an empty list. |

A **profile** can be a line, rectangle, circle, arc, ellipse or curve. Parameter fractions follow the profile domain, so a quarter of the parameter range can cover more or less than a quarter of its length.

## Round and offset a footprint

```slg
outline = rec(6m, 4m)
  |> fillet(300mm)
edges = outline
  |> offset(100mm, world_xy, 0.01mm)
crossing = line(point(-1m, 2m), point(7m, 2m))
out { profile: outline, curves: edges, hits: intersections(crossing, outline) }
```

- `fillet(profile, radius[, tolerance])` rounds corners with a positive radius and a one-degree angular tolerance. Try a smaller radius if adjacent corners compete for space.
- `offset(profile, distance[, plane][, tolerance])` returns a list of curves with sharp offset corners. The sign depends on curve direction and plane orientation. Reverse the sign to change sides. The distance must be nonzero. Lines default to world XY, so pass a parallel plane for tilted lines. Supplying a plane sets orientation and preserves the profile's elevation.
- `join_curves(profiles[, tolerance])` joins adjacent segments in each innermost list or branch. Disconnected groups can yield several curves. For example, `join_curves(split_curve(line(origin, point(2m, 0)), 0.5))` returns a list containing one joined curve.

In signatures, square brackets mark optional arguments. Omit the brackets when calling the function. For calls that accept a fitting tolerance, the default is **0.01 mm** converted to model units. An explicit tolerance must be a positive finite length. It can differ from Rhino's document tolerance.

## Loft, sweep and fill

```slg
base = circle(1m)
top = circle(point(0, 0, 3m), 600mm)
rail = line(origin, point(0, 0, 3m))
out {
  taper: loft([base, top]),
  tube: sweep(rail, [circle(200mm)]),
  ring: planar([base, circle(200mm)])
}
```

Each output is a list of Breps. These calls consume a group of profiles as a unit. For two separate lofts, use `loft([[a, b], [c, d]])` or place the section pairs on separate branches. Check the order, direction and seams of sections if a loft twists.

| Call | Required geometry |
| --- | --- |
| `loft(profiles[, closed])` | Two or more ordered sections for a normal loft. With `true`, the loft connects back to the first section and requires at least three. This option does not cap the ends. |
| `sweep(rail, sections[, tolerance])` | One rail and one or more cross sections placed in order along it. The sweep runs in open mode. |
| `planar(boundaries[, tolerance])` | A closed planar loop or a group of closed coplanar loops. Nested loops can define holes. Join open segments first. |

## Subdivide a surface

```slg
wall = line(origin, point(6m, 0))
  |> extrude(:Z * 3m)
panels = wall
  |> subdivide_uv(3, 2)
out { panels: panels, centers: surface_at(panels, 0.5, 0.5) }
```

`subdivide_uv(surface, uCount, vCount)` returns U rows of V surfaces. Here each output has three branches of two items. The cells use equal parameter steps, so physical sizes can vary on curved surfaces. Use positive integers with at most 10,000 cells per surface. A single untrimmed Brep face also works. Trimmed faces are rejected because subdividing their underlying surface could fill holes or restore removed material.

## Cut a hole through a solid

```slg
slab = rec(6m, 4m)
  |> solid_extrude(:Z * 300mm)
cutter = circle(point(3m, 2m, -100mm), 500mm)
  |> solid_extrude(:Z * 500mm)
pieces = slab
  |> difference(cutter)
out { solids: pieces, count: len(pieces), volume: sum(pieces.volume) }
```

The cutter extends beyond both faces to avoid coincident caps. The expected remaining volume is about 6.9644 cubic meters. Volume is reported in **cubic model units**.

- `solid_extrude(profile, vector[, tolerance])` returns one closed Brep. Use a closed planar profile and a vector whose component normal to the profile exceeds the tolerance in magnitude.
- `cap(surfaceOrBrep[, tolerance])` closes planar openings and requires a solid result. For example, `circle(1m) |> extrude(:Z * 2m) |> cap()` produces a capped cylinder as a Brep.
- `union(a, b[, tolerance])`, `difference(a, b[, tolerance])` and `intersection(a, b[, tolerance])` accept closed Breps, boxes, spheres and finite cylinders. Each pair returns a **list of Breps**. Intersection or subtraction can leave zero pieces. Failed geometry calculations raise an error.
- Use `.solid` to check a Brep before reading `.volume`. Use singular `intersection` for solid pieces and plural `intersections` for profile hits.

## Build and edit a mesh

```slg
vertices = rec(2m, 2m).corners
panel = mesh(vertices, [[0, 1, 2, 3]])
folded = panel
  |> triangulate()
  |> set_vertex(2, point(2m, 2m, 500mm))
out {
  original: panel,
  edited: folded,
  faces: folded.faces,
  directions: folded.face_normals
}
```

`mesh(vertices, faces)` takes a point list and a list of triangles or quads. Use three or four distinct **zero-based** indices in winding order for each face. One flat face such as `[0, 1, 2]` also works. Check indices and point positions when a face is degenerate.

`triangulate(mesh)` splits quads. `set_vertex(mesh, index, point)` moves a vertex. `flip_mesh(mesh)` reverses orientation. Each edit rebuilds normals on a copy. Read `.normals` for one vector per vertex and `.face_normals` for one per face.

When rebuilding from Grasshopper wires, pair each vertex branch with its face data at the same path. A tree of numeric face indices can also have one child branch per face. For instance, vertices at `{2;4}` can use triangles at `{2;4;0}` and `{2;4;1}`. SLG groups those triangles under `{2;4}` before matching.

If another mesh has vertices at `{2;4;0}` and its own faces at `{2;4;0;0}`, SLG assigns those faces first. The face at `{2;4;0}` still belongs to the mesh at `{2;4}`. Otherwise SLG prefers an exact path match. Use only one face layout per mesh.

## Blend shapes with distance fields

```slg
body = p -> smooth_min(sd_sphere(p, 2m), sd_box(p - point(2m, 0), 1m, 1m, 1m), 50cm)
isosurface(body, box(point(-3m, -3m, -3m), 8m, 6m, 6m), 50cm)
```

A field is a function of a point. The `sd_` functions return the distance to a shape, negative inside. `isosurface(field, bounds, size)` builds a closed mesh around everything below zero, or below another `level`. `size` is the cell size. Sharp edges stay sharp, and a shape that leaves the bounds gets a cap. Start with large cells and reduce the size at the end, since half the size takes eight times the work.

Shapes are centered on the origin. Subtract a center from the point to move one. `box(w, d, h)` starts at its corner, so bounds usually start at a negative point.

| To get | Write |
| --- | --- |
| Union, intersection | `min(a, b)`, `max(a, b)` |
| Cut b out of a | `max(a, -b)` |
| The same with a fillet | `smooth_min(a, b, radius)`, `smooth_max(a, -b, radius)` |
| A shell | `abs(a) - thickness / 2` |
| A thicker, rounder shape | `a - radius` |
| A copy every 3m along x | use `p.x - round(p.x / 3m) * 3m` instead of `p.x` |
| A gyroid wall with 30cm cells | `abs(gyroid(p / 30cm) * 30cm) - thickness / 2` |

`isolines(field, rectangle, size, levels)` draws curves through equal values. `streamline(field, start, step, count)` follows a field of vectors, such as `p -> gradient(body, p)`.

## Keep multiple results together

Ordinary calls match lists recursively and repeat the last item of the shorter nonempty list. For example, `difference(slab, [a, b])` computes two independent cuts of the original slab. To cut both in sequence, use `slab |> difference(a) |> difference(b) |> flatten()`. Flatten only when you want to discard grouping.

Two trees match by full path. Plain lists can be reused across branches. At a Grasshopper output, nested lists extend the path. A single item on the sole path `{0}` becomes a scalar when another SLG block reads it. Count or group pieces inside the producing block when the distinction matters. See [Lists and trees](../README.md#lists-and-trees).
