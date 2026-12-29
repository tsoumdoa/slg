using Rhino.Geometry;

namespace Slg;

internal static class TransformOps
{
    public static void Register(Dictionary<string, object> lib)
    {
        lib["translation"] = (Native)(a => a is [Vector3d delta] && delta.IsValid
            ? Transform.Translation(delta)
            : throw new ArgumentException("Expected translation(vector) with a finite offset."));
        lib["scaling"] = (Native)(a => a is [Point3d center, double factor] &&
            center.IsValid && double.IsFinite(factor) && factor > 0
            ? Scale(center, factor)
            : throw new ArgumentException("Expected scaling(center, factor) with a positive finite factor."));
        // Rhino uses column vectors. The first operation goes on the right.
        lib["compose"] = (Native)(a => a is [Transform first, Transform second] && first.IsValid && second.IsValid
            ? Checked(second * first)
            : throw new ArgumentException("Expected compose(first, second) with two valid transforms."));
        lib["transform"] = (Native)(a => a is [var shape, Transform xform] && xform.IsValid
            ? Apply(shape, xform)
            : throw new ArgumentException("Expected transform(geometry, transform)."));

        lib["rgb"] = (Native)(a => a switch
        {
            [double r, double g, double b] => Color.FromArgb(Channel(r), Channel(g), Channel(b)),
            [double r, double g, double b, double alpha] => Color.FromArgb(Channel(alpha), Channel(r), Channel(g), Channel(b)),
            _ => throw new ArgumentException("Expected rgb(red, green, blue [, alpha]).")
        });
        lib[".red"] = Component(c => c.R);
        lib[".green"] = Component(c => c.G);
        lib[".blue"] = Component(c => c.B);
        lib[".alpha"] = Component(c => c.A);
    }

    private static int Channel(double value) => value is >= 0 and <= 255 && value == Math.Truncate(value)
        ? (int)value : throw new ArgumentException("RGB and alpha channels must be integers from 0 to 255.");

    private static Native Component(Func<Color, byte> read) => a => a is [Color color]
        ? (double)read(color) : throw new ArgumentException("Expected a color for this channel.");

    private static Transform Checked(Transform value) => value.IsValid ? value :
        throw new ArgumentException("Transform contains invalid coordinates.");

    private static Transform Scale(Point3d center, double factor)
    {
        // x' = factor * x + (1 - factor) * center.
        var change = Transform.Identity;
        change.M00 = change.M11 = change.M22 = factor;
        change.M03 = (1 - factor) * center.X;
        change.M13 = (1 - factor) * center.Y;
        change.M23 = (1 - factor) * center.Z;
        return Checked(change);
    }

    // Translations and positive uniform scales leave the plane axes intact.
    private static bool IsPositiveUniform(Transform m) =>
        m.M00 > 0 && m.M00 == m.M11 && m.M00 == m.M22 && m.M33 == 1 &&
        m.M01 == 0 && m.M02 == 0 && m.M10 == 0 && m.M12 == 0 && m.M20 == 0 && m.M21 == 0 &&
        m.M30 == 0 && m.M31 == 0 && m.M32 == 0;

    private static object Apply(object shape, Transform xform)
    {
        // Value type patterns unbox copies. Never modify geometry owned by a wire.
        switch (shape)
        {
            case Point3d p when (xform * p).IsValid: return xform * p;
            case Vector3d v when (xform * v).IsValid: return xform * v;
            case Line l:
                var line = new Line(xform * l.From, xform * l.To);
                if (line.IsValid) return line;
                break;
            case Plane plane when IsPositiveUniform(xform):
                plane.Origin = xform * plane.Origin;
                if (plane.Origin.IsValid) return plane;
                break;
            case Plane plane when plane.Transform(xform): return plane;
            case Circle circle when circle.Transform(xform): return circle;
            case Arc arc when arc.Transform(xform): return arc;
            case Sphere sphere when sphere.Transform(xform): return sphere;
            case Cylinder cylinder when cylinder.Transform(xform): return cylinder;
            case Box box when box.Transform(xform): return box;
            case Rectangle3d rectangle when rectangle.Transform(xform): return rectangle;
            case Ellipse ellipse:
                var frame = ellipse.Plane;
                var x = xform * frame.XAxis;
                var y = xform * frame.YAxis;
                if (x.Length > 0 && y.Length > 0 && Math.Abs((x / x.Length) * (y / y.Length)) < 1e-10
                    && frame.Transform(xform))
                    return new Ellipse(frame, ellipse.Radius1 * x.Length, ellipse.Radius2 * y.Length);
                break;
            case GeometryBase geometry:
                var copy = geometry.Duplicate();
                if (copy == null) break;
                try
                {
                    if (copy.Transform(xform)) return copy;
                }
                catch
                {
                    copy.Dispose();
                    throw;
                }
                copy.Dispose();
                break;
        }
        throw new ArgumentException($"Cannot apply this transform to {shape.GetType().Name} while preserving its type.");
    }
}
