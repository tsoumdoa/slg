# Adding an operation

Every operation is declared once, as ordinary typed C# functions. Argument conversion, list and tree matching, completion, signature help, type inference, the F1 reference, insertion templates and callbacks all come from that declaration.

```csharp
new("polygon", "Draw a regular polygon inside a circle of the given radius.", "polygon(2m, 6)",
    (double radius, int sides) => Polygon(Plane.WorldXY, radius, sides),
    (Plane plane, double radius, int sides) => Polygon(plane, radius, sides)),
```

The arguments are the name, one sentence of help, a complete example script and one function per overload. The example calls the first overload, since the editor inserts it as a template. Put the operation in the kit for its subject:

| Project | Kits |
| --- | --- |
| `Core/Ops` (no Rhino) | `Numbers`, `Colors`, `Lists`, `Texts` |
| `Grasshopper/Ops` | `Vectors`, `Planes`, `Transforms`, `Coordinates`, `Curves`, `Regions`, `Surfaces`, `Solids`, `Meshes`, `Fields`, `Noises`, `Spatial` |

Several kits can declare the same name. Their overloads combine, so `distance` can measure points in one kit and meshes in another. A name that starts with a dot is a property: `new(".edges", …, (PolyMesh mesh) => …)`.

## Parameters

| C# type | Consumes |
| --- | --- |
| `T` such as `double`, `Point3d` or `Curve` | One item. Lists and trees are matched around it. |
| `int` | One whole number. Anything else is an error. |
| `T[]`, `T[][]` | A list, or a list of rows. Deeper lists and tree branches are matched around it. |
| `object` | One item of any type. Lists and trees are matched around it. |
| `object[]` | A whole list of anything. |
| `Shape` | Any geometry. Return a `Shape` to promise the same type back. |
| `Func<Point3d, double>` | A function of the language. |
| `Tree` | A whole tree. |
| `Value` | Anything as it is: an item, a list or a tree. For the state of a loop or an item to insert. |
| `Units` | Nothing. SLG supplies the model scale and a tolerance, and hides the parameter. |

Optional parameters use ordinary C# defaults. Names appear in snake_case, so `toLow` reads `to_low`. A Point also works as a Plane or a Vector, and a Line, Circle, Arc, Ellipse or Rectangle as a Curve. Register a new type or conversion in `HostTypes.cs`. Write a conversion between two value types as `Conversions.Convert<Point3d, Vector3d>(p => new(p))`. Compiled callbacks call it directly.

When the derived signature says too little, describe the result with type variables. `Item` stands for one item of any type and `Value` for anything, and both carry through to the result. Write one text for all functions, or one for each in their order:

```csharp
new("window", "Slide a window over a list, one item at a time.", "window([1, 2, 3, 4], 2)", Window)
    { Shows = ["(items: Item[], size) → Item[][]"] },
```

## Which overload runs

1. One that takes the arguments as they are.
2. One that converts them. A single value also works as a list of one.
3. The one with the fewest levels of lists and trees to match around it.
4. One that takes a list as a tree, with its rows as branches.

The first declared wins a tie, so put the overload for single items before a faster one for lists when both should give the same result. The editor follows the same rules for its type hints. A tree is matched branch by branch, and a branch with one value supplies it to a parameter for one item: `window(rows, sizes)` can use another size for every branch.

## Results and errors

Return the plain value or an array. Results that are not finite are rejected for you. Throw `ArgumentException` with a short sentence that names the parameter and says what it needs, such as `radius must be positive.` The location in the script is added later.

Never modify or return an argument. Lists and geometry still belong to the wire they came from. An operation that may find nothing returns an empty list. Results count toward the evaluation budget on their own: the items of an array, the corners of a `PolyPath`, the vertices and faces of a `PolyMesh`. Call `ExpansionBudget.Check(count)` before allocating from a count that the script controls, so that a slip is an error and not a frozen canvas.

## Conventions

- The value that flows through a pipe comes first. For shapes that is the base: a Point or a Plane.
- Names are whole English words in snake_case. Each idea has one name and no aliases.
- Angles are radians, since `45deg` already converts. Positions along something are `t` from 0 to 1.
- A random operation takes `seed = 0` last and gives the same result on every machine.
- Lengths are model units. Take a tolerance from `Units`, not from a constant.

## Speed

- Prefer a managed algorithm on `Point3d[]` to a call into Rhino for every item. Kernel calls are for what only the kernel can do, such as Booleans on solids.
- Return `PolyPath` for polylines and `PolyMesh` for meshes. They are immutable plain arrays, can be kept by the solve cache and become Rhino geometry only on a wire. An overload for `PolyPath` next to one for `Curve` gives polylines a fast path.
- Use a spatial index when the work grows with the square of the input.
- Ask for a callback as a typed delegate such as `Func<Point3d, double>`. Most lambdas then arrive as compiled code, where a short formula takes about 20 ns a call. See below.
- Spread independent items over the cores with `Work.For(count, cost, (from, to) => …, callbacks)`. `cost` is about the nanoseconds one item takes. It uses threads from about 0.2 ms of work, keeps results independent of their number and stays on one thread when a callback needs the interpreter.
- Avoid LINQ and allocations inside the innermost loop.

### Compiled callbacks

A lambda such as `p -> sin(p.x * 3) + p.z` is compiled for the types of its arguments and of the values around it. `map`, `filter`, `fold` and the like compile once a loop has enough work to earn back the 0.3 ms that compiling takes. An operation that asks for a typed delegate gets compiled code at once. The code stays with the script, so a moving slider reuses it.

Compiled code gives the same values and errors as the interpreter. Where it cannot be sure, for example at a division by zero or an item of another type, it hands that one item to the interpreter.

- Declare an operation with typed parameters, and a lambda that calls it compiles. A lambda that calls a `Native` or `Raw` function for every item is interpreted.
- A list from outside the lambda is converted once: `p -> nearest(points, p)` builds its search tree a single time.
- Callbacks with more than two parameters, callbacks that return functions or trees, and functions that call themselves are interpreted.
- Callbacks that take or return Rhino objects such as `Curve` stay on one thread.

`CompiledLambdaTests` runs random scripts both ways and compares the results. Set `SLG_FUZZ=20000` for a longer run and `SLG_FUZZ_SEED` for other scripts.

These are shared, so an operation does not need its own version:

| Helper | For |
| --- | --- |
| `VectorMath` | Unit vectors, frames and rotation without calls into Rhino |
| `Affine` | Applying one transform to any shape, or to a whole list of points and shapes |
| `CurvePath` | A parameter type for any curve or outline: points, tangents, lengths, closest places and bounds, without calls into Rhino for everything SLG can draw |
| `PlanarRegion` | A parameter type for a closed planar curve: corners in its plane, area, center, inside test |
| `PointTree` | A parameter type for a list of points: nearest ones and all within a distance |
| `Triangulation`, `Exact` | Delaunay triangles and neighbors of points in a plane, and exact signs for your own predicates |
| `OutlineSet` | A parameter type for a list of closed outlines that describe one area, with a fast inside test |
| `RegionRows` | Random points in the area of an `OutlineSet`, and the room around a point |
| `Arrangement` | Booleans of outlines and their division along lines |
| `Body`, `Profile` | Parameter types for a Brep and a curve that go to the kernel. They convert on first use and once per evaluation, so check the other arguments first |
| `Kernel` | Checks of kernel results that dispose of what failed |
| `Rng` | Random numbers that depend only on the seed |
| `Noise` | Smooth, layered, cell and curl noise, and a random number from a value |
| `Oklab` | Blending colors and choosing them by lightness |
| `NumberList` | A list of numbers that stays converted while a callback passes it again and again |
| `Derived` | One search tree or similar per list and evaluation, however often a callback asks |

A class registered as `Conversions.Register<PointTree>("Point[]", shared: true, from: …)` is a parameter that receives a whole list. It is built once per evaluation.

## Tests

Add short scripts to `Tests/Idioms/*.txt`, or to `GeometryTests/Idioms/*.txt` when they need points or geometry. They document how the operation is meant to be used. The last line holds the printed result, part of an error message or the type of a result that needs Rhino:

```text
window([1, 2, 3, 4], 2) |> map(sum)
=> [3, 5, 7]

window([1, 2], 1.5)
=> error: size must be a whole number

extrude(circle(1), :Z)
=> native: Surface
```

Both test projects run without Rhino. Geometry tests load the real RhinoCommon from NuGet, where points, vectors, planes, lines and transforms work but anything that calls the kernel throws `DllNotFoundException`. The examples of all operations run too. Set `NeedsRhino = true` when one calls the kernel.

```powershell
dotnet build Slg.sln -c Release
dotnet test Tests -c Release --no-build
dotnet test GeometryTests -c Release --no-build
```
