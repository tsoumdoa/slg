using Rhino.Geometry;

namespace Slg;

/// <summary>Curves: construction, sampling and planar regions.</summary>
internal static class CurveKit
{
    internal static readonly Op[] All =
    [
        new("polygon", "Draw a regular polygon inside a circle of the given radius.", "polygon(2m, 6)",
            (double radius, int sides) => Polygon(Plane.WorldXY, radius, sides),
            (Plane plane, double radius, int sides) => Polygon(plane, radius, sides)),
    ];

    private static PolyPath Polygon(Plane plane, double radius, int sides)
    {
        if (!(radius > 0)) throw new ArgumentException("radius must be positive.");
        if (sides < 3) throw new ArgumentException("A polygon needs at least 3 sides.");
        ExpansionBudget.Reserve(sides);
        var points = new Point3d[sides + 1];
        for (int i = 0; i < sides; i++)
        {
            var (sin, cos) = Math.SinCos(Math.Tau * i / sides);
            points[i] = plane.Origin + plane.XAxis * (radius * cos) + plane.YAxis * (radius * sin);
        }
        points[sides] = points[0];
        return new PolyPath(points);
    }
}
