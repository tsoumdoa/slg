using Rhino.Geometry;

namespace Slg;

/// <summary>A parameter type for anything with a surface: a Brep, surface, box, sphere or cylinder. It
/// becomes a Brep on first use and once per evaluation, so arguments are checked before the kernel runs
/// and a callback can ask about the same solid many times. Its SLG type is Brep.</summary>
internal sealed class Body
{
    private Brep? brep, solid;
    private BoundingBox? bounds;

    public object Source { get; }

    private Body(object source) => Source = source;

    public static Body? From(object shape) => shape is Rhino.Geometry.Brep or Surface or Box or Sphere or Cylinder ? new(shape) : null;

    /// <summary>Shared and possibly owned by a wire. Never change, dispose of or return it.</summary>
    public Brep Brep
    {
        get { lock (this) return brep ??= Make(); }
    }

    /// <summary>The same for a closed solid whose normals point outward.</summary>
    public Brep Solid
    {
        get { lock (this) return solid ??= Oriented(Brep); }
    }

    /// <summary>A box that may be slightly too large, for quick rejection.</summary>
    public BoundingBox Bounds
    {
        get { lock (this) return bounds ??= Brep.GetBoundingBox(false); }
    }

    private Brep Make() => Source is Cylinder { IsFinite: false } ? throw Infinite()
        : Source as Brep ?? Geometry.AsBrep(Source) ?? throw new ArgumentException("This shape has no valid surface.");

    private static Brep Oriented(Brep brep)
    {
        const string error = "This needs a closed solid. Use cap to close planar openings.";
        if (!brep.IsValid || !brep.IsSolid) throw new ArgumentException(error);
        return brep.SolidOrientation == BrepSolidOrientation.Outward ? brep : Outward(brep.DuplicateBrep(), error);
    }

    /// <summary>Turn a new solid so that its normals point outward. Anything else is disposed of and reported.</summary>
    internal static Brep Outward(Brep? made, string error)
    {
        if (made is { IsValid: true, IsSolid: true })
        {
            if (made.SolidOrientation == BrepSolidOrientation.Inward) made.Flip();
            if (made.SolidOrientation == BrepSolidOrientation.Outward) return made;
        }
        made?.Dispose();
        throw new ArgumentException(error);
    }

    internal static ArgumentException Infinite() => new("This cylinder is infinite. Give it a height.");
}

/// <summary>A parameter type for curves that go to the kernel. Like <see cref="Body"/> it waits until the
/// arguments are checked, then makes the Rhino curve once per evaluation. Its SLG type is Curve.</summary>
internal sealed class Profile
{
    private readonly object source;
    private Curve? curve;

    private Profile(object source) => this.source = source;

    public static Profile? From(object shape) =>
        shape is Rhino.Geometry.Curve or PolyPath or Line or Circle or Arc or Ellipse or Rectangle3d ? new(shape) : null;

    /// <summary>Shared and possibly owned by a wire. Never change, dispose of or return it.</summary>
    public Curve Curve
    {
        get { lock (this) return curve ??= source as Curve ?? Geometry.CopyCurve(source); }
    }

    public bool IsClosed => source switch
    {
        Line => false,
        Arc arc => arc.IsCircle,
        PolyPath path => path.IsClosed,
        Curve c => GeometrySolveCache.IsClosed(c, static curve => curve.IsClosed),
        _ => true
    };

    internal static Curve[] Curves(Profile[] profiles) => Array.ConvertAll(profiles, p => p.Curve);
}

/// <summary>Checks shared by the operations that call the kernel.</summary>
internal static class Kernel
{
    internal static double Tolerance(double? given, Units units) =>
        given is not double value ? units.Tolerance
        : value > 0 ? value : throw new ArgumentException("tolerance must be positive.");

    internal static double Positive(double value, string name) =>
        value > 0 ? value : throw new ArgumentException($"{name} must be positive.");

    internal static T Valid<T>(T? made, string error) where T : GeometryBase
    {
        if (made is { IsValid: true }) return made;
        made?.Dispose();
        throw new ArgumentException(error);
    }

    /// <summary>At least one piece, all of them valid.</summary>
    internal static T[] Valid<T>(T[]? pieces, string error) where T : GeometryBase
    {
        if (pieces is { Length: > 0 } && Array.TrueForAll(pieces, p => p is { IsValid: true })) return pieces;
        Dispose(pieces);
        throw new ArgumentException(error);
    }

    internal static void Dispose<T>(T?[]? pieces) where T : class, IDisposable
    {
        foreach (var piece in pieces ?? []) piece?.Dispose();
    }

    /// <summary>One new item for each index. If one fails, the others are disposed of.</summary>
    internal static T[] Each<T>(int count, Func<int, T?> make, string error) where T : GeometryBase
    {
        ExpansionBudget.Check(count);
        var items = new T[count];
        try
        {
            for (int i = 0; i < count; i++) items[i] = make(i) ?? throw new ArgumentException(error);
            return items;
        }
        catch
        {
            Dispose(items);
            throw;
        }
    }
}
