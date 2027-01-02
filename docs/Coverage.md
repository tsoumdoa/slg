# What SLG covers in Rhino 8 and Grasshopper 1

SLG supports [address matching and face queries](Inputs.md) alongside [profile, surface, solid and mesh modeling](Modeling.md). The matrix describes the registered API. Managed checks cover analytical geometry and data handling. Use the native Rhino checks to verify operations that require the geometry kernel.

## Measuring coverage

The local audit used RhinoCommon and Grasshopper **8.36.26296.17001**. The counts describe three different interfaces.

| Scope | Measured inventory | Interpretation |
| --- | --- | --- |
| RhinoCommon | 275 exported types under Rhino.Geometry, 213 declared public constructors, 1,227 declared public properties, 2,438 declared public methods | Includes subnamespaces, enums, nested types, options and helpers. Overloads count separately. Inherited members and special-name methods such as property accessors and operators are excluded from member totals. |
| Grasshopper.dll | 93 public concrete, closed implementations of IGH_Goo. Of these, 50 belong to Grasshopper.Kernel.Types and 43 to Rhino integration namespaces. | Goo is the wrapper used on GH wires. This measures data types, excluding installed component libraries, user objects and third-party plug-ins. |
| SLG | 144 registered function names and 36 distinct dot names. 19 GH wrapper classes have explicit editor type mappings. | A name is counted once across all receiver types and overloads. Constants, operators and special forms such as if are separate. A type hint is no guarantee of construction, conversion or editing support. |

Dividing 144 by 2,438 would give a misleading result. For example, one SLG move operation can translate several value types or duplicate and transform a GeometryBase object. Many data operations have no direct RhinoCommon equivalent. Neither the entire Rhino document API nor every component ever shipped for Grasshopper is part of the inventory.

### Reproduce the audit

Run from the repository root in a fresh PowerShell 7 process with Rhino 8 installed.

```powershell
dotnet build Slg.sln -c Release
pwsh -NoProfile -File tools/Coverage.ps1
```

The default output is `artifacts/Coverage.json`. Use `-Rhino` for a different Rhino 8 installation or `-OutputPath` for a different report path. The report contains assembly versions, full type names, reflected signatures, GH wrapper mappings, the running SLG symbol table and per-value probe results. The script opens no Rhino window and does not install the plug-in.

In the headless audit, all 17 construction probes produced a value. **13 retained their CLR type** through the component's actual output conversion and input unwrapping. These were number, boolean, text, color, interval, point, vector, plane, transform, line, rectangle, circle and arc. The four remaining output conversions (ellipse, box, sphere and cylinder) needed the native Rhino runtime. They remain unverified here. This measures type identity for one sample of each kind in memory. It does not test geometry equality, a live solution, file persistence or arbitrary casts.

## Geometry capability matrix

“From wire” means SLG can consume an appropriate Rhino value. A constructor or property in this table describes a runtime operation. It does not imply a successful headless preview for that value.

| Value | How to get it | Useful properties and operations | Limits to plan around |
| --- | --- | --- | --- |
| Point | point, origin, local_point, point_at, surface_at | x, y, z, distance, lerp, near, move, rotate, scale, mirror, orient, project, transform, abs, round, snap, min, max | No point-cloud editing |
| Vector | vector, :X, :Y, :Z, plane axes, line.direction | length, unit, amplitude, angle, dot, cross, project_vector, reflect, refract, slerp | Angles in radians. The angle between vectors is unsigned unless a normal is given. |
| Plane | plane, world_xy, world_yz, world_zx, shape.plane, fit_plane | origin, x, y, z, decompose_plane, local_point, local_coordinates, move, rotate, orient | Roll from a normal is implicit. Supply two axes to control it. |
| Line | line by endpoints or by start, direction and length, trim of a line | start, mid, end, direction, length, closed, reverse_curve, point_at, divide | Distinct endpoints or a nonzero direction and signed length required |
| Rectangle | rec with an optional point or plane | corners, center, mid, width, height, area, length, plane | Four corners, no repeated endpoint |
| Circle, arc, ellipse | circle, arc, ellipse | plane, center, start, mid, end, length, closed, point_at, trim, divide, extrude | Circle and arc expose radius and diameter. Arc exposes angle. Ellipse exposes radius_x and radius_y. |
| General curve | From wire, polyline, polygon, star, bezier, nurbs, interpolate, helix, catenary, turtle, trim, split_curve, offset, join_curves, fillet, tween, rebuild, smooth_curve, simplify_curve | start, mid, end, length, closed, vertices, explode, reverse_curve, extend_curve, point_at, point_at_length, tangent_at, curvature_at, frame_at, frames, trim, divide, divide_length, extrude, closest_point, closest_parameter, distance, intersections | Planar offsets, corner fillets. NURBS curves have even knots and no weights |
| Closed outlines | Any closed planar curve, or a list of them with holes | union, difference, intersection, offset, offset_region, split_region, contains, hatch, area, center, convex_hull and fit_rectangle from points | Results are polylines. Circles and freeform curves are divided finely |
| Box | box with dimensions or three increasing intervals, bounds | width, depth, height, area, volume, center, plane, corners, faces, edges, vertices, contains, closest_point, distance, to_mesh | bounds computes a world-aligned box per item |
| Sphere, cylinder | sphere, cylinder, pipe along a line | plane, center, radius, diameter, area, volume. Cylinder adds axis and height. contains, closest_point, distance, to_mesh | Cylinder area includes the two caps. Boolean operations return Breps. |
| Surface | From wire, surface, extrude, ruled, revolve, subdivide_uv | area, center, normal, surface_at, normal_at, surface_frame, surface_uv, divide_surface, isocurve, closest_point, distance, bounds, cap, thicken | subdivide_uv requires an untrimmed surface or untrimmed single-face Brep |
| Brep | From wire, loft, sweep, planar, patch, pipe, cone, torus, cap, thicken, solid_extrude, fillet_edges, union, difference, intersection, split_brep, to_brep | area, center, vertices, edges, faces, explode, section, contours, contains, distance, to_mesh, normal on individual faces, solid, bounds, bounds_all, closest_point, volume for closed solids. Single-face sampling | Booleans need closed solids. fillet_edges rounds all sharp edges with one radius |
| Mesh | From wire or mesh | vertices, faces, normals, face_normals, set_vertex, triangulate, flip_mesh, closest_point, area, closed, solid, bounds | Triangles and quads. No remeshing or welding |
| Transform | translation, rotation, scaling, mirroring, orientation, compose or from wire | transform applies the result. compose(a, b) applies a then b. inverse undoes one. | Scaling constructor uses a positive uniform factor. A shape that no longer fits its type becomes an ellipse, polyline, curve, mesh or Brep. |

Use `point_at` and `trim` with fractions of the parameter domain. These do not generally represent arc-length fractions. Rectangle edges each span one quarter. Ellipse sampling uses a fraction of a turn. Native curve conversions, trims and mass properties need Rhino.

### Values on wires

A typed GH wrapper, the Rhino object returned by its ScriptVariable and the original analytic SLG value can differ. SLG associates the original ellipse, sphere, cylinder or text with its outgoing wrapper while that wrapper survives. A direct connection can therefore retain the analytic value. Another component may duplicate or recast the wrapper. A new curve or Brep then exposes the properties of the converted type. For a radius or axis that must survive a cast, send it on a separate named output before conversion.

## Data capability matrix

| Data | Available now | Boundary |
| --- | --- | --- |
| Numbers and units | Arithmetic, comparisons, abs, sign, floor, ceil, round, trunc, fract, mod, snap, sqrt, pow, exp, log, min, max, clamp, trigonometry, radians and degrees, remap, rescale, smoothstep, ping_pong, ease, lerp, ramp, linspace, random, random_normal, hash, noise, find_root, find_minimum | Numeric values are doubles. Length literals convert to model units. No dimensional type checking. |
| Booleans and conditions | Comparisons, and, or, not, if, all, any, type_of, is_type | if evaluates one branch. Use map for per-item choices and filter for selection. |
| Color | rgb, hsl, hsv, oklch, with_alpha, lerp, ramp, colormap, palette, red, green, blue, alpha, hue, saturation, lightness, hex | rgb and its channels count from 0 to 255, everything else from 0 to 1. Results have 8 bits per channel. |
| Text | Quoted strings, concatenation, contains, starts_with, ends_with, replace, slice, upper, lower, strip, pad_left, split, chars, join, rewrite, text, format, letter, number, numbers, length | Declare Text to preserve numeric-looking Panel labels. Untyped finite numeric strings convert to numbers. |
| Interval | interval, start, end, length, min, max, mid | A directed one-dimensional interval. No Interval2D toolkit. |
| Lists | range, series, repeat, map, filter, sort, sort_by, shuffle, shift, partition, mask, dispatch, chunk, chunk_by, window, find, find_index, index_of, includes, count, indices, distinct, distinct_by, without, common, first, last, at, take, take_while, take_every, drop, drop_while, slice, sample, insert_at, remove_at, replace_at, concat, zip, weave, transpose, all_pairs, combinations, iterate, iterate_until, sum, average, product, running_sum, extent, median, percentile, deviation, histogram | range excludes its stop. An empty list produces no scalar pairs. |
| Trees | tree, paths, branch, branches, flatten, graft, with_paths, map_branches, filter_branches, merge_branches, flip, repath, simplify, item_at, map_index, filter_index | Exact full paths across trees. Lists broadcast across branches. Nested output lists extend the path. |
| Matching | Recursive repeat-last by default, longest, shortest, cycle, strict | The explicit match_parent, align_parent and parent_branch operations can use ancestor paths. Other matching stays exact. |

Unless Tree access is enabled, a single GH branch at {0} becomes a scalar for one item or a list otherwise. Other paths remain trees. Empty branches matter. A generic input can carry values for which there are no dedicated SLG members. Pass-through, a successful wrapper conversion and full language support are distinct capabilities.

## Where to extend next

1. Verify native, preview and save/reopen behavior for analytic geometry, trimmed surfaces and heterogeneous trees in live Rhino.
2. Exercise the native modeling suite on several model scales, checking orientation, tolerances, seams and one-to-many paths.
3. Further gaps include SubD, general topology editing, annotations, model attributes, fields, complex numbers, arbitrary matrices and document mutation.
