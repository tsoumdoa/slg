using Rhino.Geometry;

namespace Slg;

// Keep analytic Rhino structs intact while evaluating. All overloads lift through
// Native, so each receives one value per argument, including each individual plane.
internal static class ShapeOps
{
    public static void Register(Dictionary<string, object> lib)
    {
        var move = (Native)lib["move"];
        lib["move"] = (Native)(a => a is [Arc or Ellipse or Sphere or Box or Cylinder, ..]
            ? Translate(a[0], PlaneOps.Offset(a)) : move(a));

        var rect = (Native)lib["rec"];
        var circle = (Native)lib["circle"];
        lib["rec"] = (Native)(a => a is [Plane p, double w, double h]
            ? new Rectangle3d(p, Positive(w), Positive(h)) : rect(a));
        lib["circle"] = (Native)(a => a is [Plane p, double r] ? new Circle(p, Positive(r)) : circle(a));

        lib["interval"] = (Native)(a => a is [double start, double end] && Finite(start) && Finite(end)
            ? new Interval(start, end) : throw Expected("interval(start, end) with finite numbers"));
        lib["arc"] = (Native)(a =>
        {
            if (a is [Point3d start, Point3d via, Point3d end])
            {
                var arc = new Arc(start, via, end);
                return arc.IsValid ? arc : throw Expected("arc through three distinct, non-collinear points");
            }
            var (plane, args) = Base(a);
            if (args is not [double radius, double sweep] || !(sweep > 0 && sweep <= 2 * Math.PI))
                throw Expected("arc([point or plane,] radius, sweep) with 0 < sweep <= 360deg");
            return new Arc { Plane = plane, Radius = Positive(radius), AngleDomain = new Interval(0, sweep) };
        });
        lib["ellipse"] = (Native)(a =>
        {
            var (plane, args) = Base(a);
            return args is [double rx, double ry] ? new Ellipse(plane, Positive(rx), Positive(ry))
                : throw Expected("ellipse([point or plane,] radius_x, radius_y)");
        });
        lib["sphere"] = (Native)(a =>
        {
            var (plane, args) = Base(a);
            return args is [double radius] ? new Sphere(plane, Positive(radius))
                : throw Expected("sphere([point or plane,] radius)");
        });
        lib["cylinder"] = (Native)(a =>
        {
            if (a is [Circle basis, double h]) return new Cylinder(basis, Positive(h));
            var (plane, args) = Base(a);
            return args is [double radius, double height]
                ? new Cylinder(new Circle(plane, Positive(radius)), Positive(height))
                : throw Expected("cylinder([point or plane,] radius, height) or cylinder(circle, height)");
        });
        lib["box"] = (Native)(a =>
        {
            var (plane, args) = Base(a);
            return args switch
            {
                [double w, double d, double h] => new Box(plane, Span(w), Span(d), Span(h)),
                [Interval x, Interval y, Interval z] when x.IsIncreasing && y.IsIncreasing && z.IsIncreasing =>
                    new Box(plane, x, y, z),
                _ => throw Expected("box([point or plane,] width, depth, height) or three increasing intervals")
            };
        });

        void Member(string key, Func<object, object?> read)
        {
            var fallback = lib.GetValueOrDefault("." + key) as Native;
            lib["." + key] = (Native)(a =>
            {
                if (a is [Cylinder { IsFinite: false }] && key is "area" or "volume" or "height" or "center")
                    throw Expected($"a finite cylinder for .{key}");
                return a is [var v] && read(v) is { } value ? value
                    : fallback?.Invoke(a) ?? throw Expected($"a compatible shape for .{key}");
            });
        }

        Member("plane", v => v switch
        {
            Rectangle3d r => r.Plane, Circle c => c.Plane, Arc a => a.Plane,
            Box b => b.Plane, Ellipse e => e.Plane, Sphere s => s.EquatorialPlane,
            Cylinder c => c.BasePlane, _ => null
        });
        Member("center", v => v switch
        {
            Arc a => a.Center, Ellipse e => e.Center, Sphere s => s.Center,
            Cylinder c => c.Center + c.Axis * ((c.Height1 + c.Height2) / 2), Box b => b.Center, _ => null
        });
        Member("area", v => v switch
        {
            Ellipse e => Math.PI * e.Radius1 * e.Radius2, Box b => b.Area,
            Sphere s => 4 * Math.PI * s.Radius * s.Radius,
            Cylinder c => 2 * Math.PI * c.Radius * (c.Radius + c.TotalHeight), _ => null
        });
        Member("volume", v => v switch
        {
            Sphere s => (4 * Math.PI / 3) * s.Radius * s.Radius * s.Radius, Box b => b.Volume,
            Cylinder c => Math.PI * c.Radius * c.Radius * c.TotalHeight, _ => null
        });
        Member("corners", v => v is Box b ? Corners(b) : null);
        Member("width", v => v is Box b ? b.X.Length : null);
        Member("depth", v => v is Box b ? b.Y.Length : null);
        Member("height", v => v switch { Box b => b.Z.Length, Cylinder c => c.TotalHeight, _ => null });
        Member("axis", v => v is Cylinder c ? c.Axis : null);
        Member("radius", Radius);
        Member("diameter", v => Radius(v) is double r ? 2 * r : null);
        Member("angle", v => v is Arc a ? a.Angle : null);
        Member("radius_x", v => v is Ellipse e ? e.Radius1 : null);
        Member("radius_y", v => v is Ellipse e ? e.Radius2 : null);
        Member("start", v => v is Interval i ? i.T0 : null);
        Member("end", v => v is Interval i ? i.T1 : null);
        Member("min", v => v is Interval i ? i.Min : null);
        Member("max", v => v is Interval i ? i.Max : null);
        Member("mid", v => v is Interval i ? i.Mid : null);
        Member("length", v => v switch
        {
            Interval i => i.Length, Arc a => a.Length, Ellipse e => EllipseLength(e), _ => null
        });
    }

    private static object? Radius(object v) => v switch
    {
        Arc a => a.Radius, Sphere s => s.Radius, Cylinder c => c.Radius, _ => null
    };

    // Exact complete elliptic integral of the second kind via Gauss's AGM
    // identity, avoiding a native NURBS conversion and numerical integration.
    private static double EllipseLength(Ellipse ellipse)
    {
        var p = ellipse.Plane;
        double r1 = ellipse.Radius1, r2 = ellipse.Radius2;
        if (!p.Origin.IsValid || !p.XAxis.IsValid || !p.YAxis.IsValid
            || !(r1 > 0 && r2 > 0 && Finite(r1) && Finite(r2)))
            throw Expected("a valid ellipse");
        double a = Math.Max(r1, r2), b = Math.Min(r1, r2);
        if (a == b) return Math.Tau * a;
        double an = 1.0, bn = b / a;
        double sum = 0.5 * (1.0 - bn * bn);
        double power = 1.0;
        for (int i = 0; i < 20; i++)
        {
            double nextA = 0.5 * (an + bn);
            double nextB = Math.Sqrt(an * bn);
            double cn = 0.5 * (an - bn);
            sum += power * cn * cn;
            an = nextA;
            bn = nextB;
            power *= 2.0;
            if (cn <= 1e-16 * an) break;
        }
        return (Math.Tau * a / an) * (1.0 - sum);
    }

    private static object[] Corners(Box b) =>
    [
        b.PointAt(0,0,0), b.PointAt(1,0,0), b.PointAt(1,1,0), b.PointAt(0,1,0),
        b.PointAt(0,0,1), b.PointAt(1,0,1), b.PointAt(1,1,1), b.PointAt(0,1,1)
    ];

    private static (Plane, object[]) Base(object[] args)
    {
        if (args is [Plane p, ..]) return (p, args[1..]);
        var xy = Plane.WorldXY;
        if (args is [Point3d origin, ..])
        {
            if (!origin.IsValid) throw Expected("a valid base point");
            xy.Origin = origin;
            return (xy, args[1..]);
        }
        return (xy, args);
    }

    private static object Translate(object shape, Vector3d offset)
    {
        Plane Shift(Plane plane) { plane.Origin += offset; return plane; }
        switch (shape)
        {
            case Arc a: a.Plane = Shift(a.Plane); return a;
            case Ellipse e: return new Ellipse(Shift(e.Plane), e.Radius1, e.Radius2);
            case Sphere s: return new Sphere(Shift(s.EquatorialPlane), s.Radius);
            case Box b: return new Box(Shift(b.Plane), b.X, b.Y, b.Z);
            case Cylinder c: c.BasePlane = Shift(c.BasePlane); return c;
            default: throw Expected("a movable shape");
        }
    }

    private static Interval Span(double length) => new(0, Positive(length));
    private static bool Finite(double value) => double.IsFinite(value) && value != Rhino.RhinoMath.UnsetValue;
    private static double Positive(double value) => value > 0 && Finite(value)
        ? value : throw Expected("a positive finite dimension");
    private static ArgumentException Expected(string message) => new($"Expected {message}.");
}
