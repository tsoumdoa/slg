using Rhino.Geometry;

namespace Slg;

/// <summary>Regions: the areas inside closed planar outlines.</summary>
internal static class RegionKit
{
    internal static readonly Op[] All =
    [
        new("union", "Join closed outlines into the outline around them. In a single list every outline is filled. With two arguments, an outline inside another one is a hole. Curved shapes become polylines.",
            "union([rec(4m, 2m), rec(point(3m, 1m), 4m, 2m)])",
            (PlanarRegion[] outlines, Units units) => Union(outlines, units),
            (OutlineSet a, OutlineSet b, Units units) => Combine(a, b, units, static (a, b) => ((a | b) & 1) != 0)),
        new("difference", "Cut closed outlines out of others. An outline inside another one is a hole. Curved shapes become polylines.",
            "difference(rec(4m, 2m), rec(point(3m, 1m), 4m, 2m))",
            (OutlineSet a, OutlineSet b, Units units) => Combine(a, b, units, static (a, b) => (a & ~b & 1) != 0)),
        new("intersection", "Keep the area that two sets of closed outlines share. An outline inside another one is a hole. Curved shapes become polylines.",
            "intersection(rec(4m, 2m), rec(point(3m, 1m), 4m, 2m))",
            (OutlineSet a, OutlineSet b, Units units) => Combine(a, b, units, static (a, b) => (a & b & 1) != 0)),
        new("offset", "Move a closed outline outward, or inward with a negative distance. An open curve moves to its side. Corners are \"miter\", \"round\" or \"bevel\".",
            "offset(rec(4m, 2m), 100mm)",
            (Profile outline, double distance, string corner = "miter", Units units = default) =>
                RegionOffset.Offset(outline, distance, corner, null, units.Tolerance),
            (Profile curve, double distance, Plane plane, double? tolerance = null, Units units = default) =>
                RegionOffset.Offset(curve, distance, "miter", plane, tolerance ?? units.Tolerance),
            (Profile curve, double distance, double tolerance) =>
                RegionOffset.Offset(curve, distance, "miter", null, tolerance))
            {
                Shows =
                [
                    "(outline: Curve, distance, [corner: Text = \"miter\"]) → Curve[]",
                    "(curve: Curve, distance, plane: Plane, [tolerance]) → Curve[]",
                    "(curve: Curve, distance, tolerance) → Curve[]"
                ]
            },
        new("offset_region", "Grow an area on all sides, or shrink it with a negative distance. Holes shrink when it grows, and outlines that meet become one. Corners are \"miter\", \"round\" or \"bevel\".",
            "offset_region([rec(4m, 2m), rec(point(1m, 500mm), 2m, 1m)], 100mm)",
            (OutlineSet outlines, double distance, string corner = "miter", Units units = default) =>
                RegionOffset.Offset(outlines, distance, corner, units.Tolerance)),
        new("area", "Measure the area inside closed outlines. An outline inside another one is a hole. Circles count as fine polygons.",
            "area([rec(4m, 2m), rec(point(1m, 500mm), 2m, 1m)])",
            (OutlineSet outlines, Units units) => outlines.Clean(units.Tolerance).Sum(o => Outline.Moments(o).Area)),
        new("contains", "Whether a point lies inside closed outlines or on their edge, seen straight onto their plane. An outline inside another one is a hole.",
            "contains(rec(4m, 2m), point(1m, 1m))",
            (OutlineSet outlines, Point3d point, Units units) => outlines.Contains(point, units.Tolerance)),
        new(".area", "The area inside a closed planar curve.", "polygon(2m, 6).area",
            (Circle circle) => Math.PI * circle.Radius * circle.Radius,
            (Ellipse ellipse) => Math.PI * ellipse.Radius1 * ellipse.Radius2,
            (Rectangle3d rectangle) => rectangle.Width * rectangle.Height,
            (PolyPath outline, Units units) => Measure(PlanarRegion.Of(outline.Points), units).Area,
            (Curve outline, Units units) => Properties(outline, units).Area),
        new(".center", "The center of the area inside a closed planar curve.", "polygon(2m, 6).center",
            (Circle circle) => circle.Center,
            (Arc arc) => arc.Center,
            (Ellipse ellipse) => ellipse.Plane.Origin,
            (Rectangle3d rectangle) => rectangle.Center,
            (PolyPath outline, Units units) => Measure(PlanarRegion.Of(outline.Points), units).Center,
            (Curve outline, Units units) => Properties(outline, units).Center),
        new("convex_hull", "Draw the tightest outline without dents around points, in the plane that fits them.",
            "convex_hull([origin, point(4m, 0), point(1m, 1m), point(0, 3m)])",
            (Point3d[] points, Units units) =>
            {
                var (plane, corners) = Hull.Around(points, units.Tolerance);
                return OutlineSet.Of(plane, corners).Path(corners);
            }),
        new("fit_rectangle", "Find the smallest rectangle around points, turned to fit them, in the plane that fits them.",
            "fit_rectangle([point(1m, 0), point(3m, 2m), point(2m, 3m), point(0, 1m)])",
            (Point3d[] points, Units units) => Hull.Rectangle(points, units.Tolerance)),
        new("hatch", "Fill closed outlines with parallel lines, in an order that is quick to plot. An outline inside another one is a hole.",
            "hatch(rec(4m, 2m), 100mm, 45deg)",
            (OutlineSet outlines, double spacing, double angle = 0, Units units = default) =>
                Hatching.Lines(outlines, spacing, angle, units.Tolerance)),
        new("split_region", "Divide the area inside closed outlines along lines and curves. Ends that stop inside do not divide anything. Each piece is followed by its holes.",
            "split_region(rec(4m, 2m), line(point(1m, 0), point(2m, 2m)))", Split)
            { Shows = ["(outlines: Curve[], cutters: Curve[]) → Curve[]"] },
    ];

    private static PolyPath[] Combine(OutlineSet a, OutlineSet b, Units units, Func<int, int, bool> inside)
    {
        var frame = a.IsEmpty ? b : a;
        return frame.Paths(new Arrangement(a.In(frame), b.In(frame), [], units.Tolerance).Outlines(inside));
    }

    // Every outline counts on its own here. One that crosses itself first becomes outlines that turn once.
    private static PolyPath[] Union(PlanarRegion[] outlines, Units units)
    {
        if (outlines.Length == 0) return [];
        var region = (OutlineSet)OutlineSet.From(outlines)!;
        var clean = new Point2d[outlines.Length][][];
        Work.For(outlines.Length, 200, (from, to) =>
        {
            for (int i = from; i < to; i++) clean[i] = OutlineSet.Of(region.Plane, region.Outlines[i]).Clean(units.Tolerance);
        });
        return region.Paths(new Arrangement([.. clean.SelectMany(c => c)], [], [], units.Tolerance).Outlines(static (a, _) => a > 0));
    }

    private static PolyPath[] Split(OutlineSet outlines, Profile[] cutters, Units units)
    {
        if (outlines.IsEmpty) return [];
        double tolerance = 1e-6 * outlines.Outlines.Max(Outline.Size);
        var cuts = Array.ConvertAll(cutters, c => Array.ConvertAll(PlanarRegion.Divide(c.Source)!, p => OutlineSet.Drop(p, outlines.Plane, tolerance)));
        return outlines.Paths(new Arrangement(outlines.Outlines, [], cuts, units.Tolerance).Outlines(static (a, _) => (a & 1) != 0));
    }

    private static (double Area, Point3d Center) Measure(PlanarRegion region, Units units)
    {
        if (!Outline.IsConvex(region.Corners))
        {
            double area = 0, x = 0, y = 0;
            foreach (var loop in OutlineSet.Of(region.Plane, region.Corners).Clean(units.Tolerance))
            {
                var part = Outline.Moments(loop);
                area += part.Area;
                x += part.X;
                y += part.Y;
            }
            // Without crossings the corners as given are more precise.
            if (Math.Abs(area - region.Area) > 1e-5 * area) return (area, region.At(x / area, y / area));
        }
        return (region.Area, region.At(region.Center.X, region.Center.Y));
    }

    private static (double Area, Point3d Center) Properties(Curve curve, Units units)
    {
        if (Geometry.AsPath(curve) is { } path) return Measure(PlanarRegion.Of(path.Points), units);
        if (!curve.IsClosed) throw new ArgumentException("The outline must be a closed curve.");
        using var mass = AreaMassProperties.Compute(curve) ?? throw new ArgumentException("The outline must be planar.");
        return (mass.Area, mass.Centroid);
    }
}
