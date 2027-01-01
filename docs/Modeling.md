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

## Draw and edit freeform curves

```slg
rail = interpolate([origin, point(3m, 2m, 1m), point(6m, 0, 2m)])
out {
  rail: rail,
  ribs: frames(rail, 12) |> map(f -> circle(f, 200mm)),
  between: tween(circle(1m), rec(4m, 3m), 0.5)
}
```

| Call | What comes back |
| --- | --- |
| `polyline(points[, closed])` | Straight lines. Points that repeat the one before are left out. |
| `bezier(points)`, `nurbs(points[, degree][, closed])` | Smooth curves pulled towards their points. |
| `interpolate(points[, closed])` | A smooth curve through all points. |
| `helix(radius, pitch, turns)`, `catenary(start, end, length)` | A spiral, and a hanging chain of a given length. |
| `turtle(commands, angle, step)` | Lines drawn by text commands such as `F[+F]F`. |
| `tangent_at(curve, t)`, `curvature_at(curve, t)`, `frame_at(curve, t)` | The direction, the bend and an upright plane across the curve. |
| `frames(curve, count)` | Planes at the points of `divide` that turn as little as possible. |
| `closest_parameter(curve, point)` | The `t` of the closest place, for `point_at` or `split_curve`. |
| `extend_curve(curve, start, end)` | A longer curve. Arcs keep their radius, other curves continue straight. |
| `rebuild(curve, count)`, `simplify_curve(curve, tolerance)`, `smooth_curve(polyline[, count])` | A smooth curve with fewer points, a polyline with fewer points, and a polyline with its corners cut. |
| `explode(curve)`, `curve.vertices` | The parts between corners, and the corners or control points. |

`t` is the curve's own parameter from 0 to 1. Every side of a polyline or a rectangle takes an equal share of it. `divide`, `divide_length`, `point_at_length` and `.mid` measure along the curve instead.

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

## Keep multiple results together

Ordinary calls match lists recursively and repeat the last item of the shorter nonempty list. For example, `difference(slab, [a, b])` computes two independent cuts of the original slab. To cut both in sequence, use `slab |> difference(a) |> difference(b) |> flatten()`. Flatten only when you want to discard grouping.

Two trees match by full path. Plain lists can be reused across branches. At a Grasshopper output, nested lists extend the path. A single item on the sole path `{0}` becomes a scalar when another SLG block reads it. Count or group pieces inside the producing block when the distinction matters. See [Lists and trees](../README.md#lists-and-trees).
