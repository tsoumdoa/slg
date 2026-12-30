using System.Runtime.CompilerServices;
using Rhino.Geometry;

namespace Slg;

/// <summary>
/// Per-solve, thread-local geometry query cache scoped strictly to a single
/// <see cref="Geometry.BeginSolve"/> lifetime.
/// Keys are <see cref="GeometryBase"/> references held weakly by object identity
/// so temporary geometry can be collected mid-solve and nothing persists across solves.
/// </summary>
internal sealed class GeometrySolveCache
{
    private const int MaxPlaneBoundsPerObject = 4;
    private const int MaxCachedArrayLength = 65_536;
    private const int MaxOwnedTemporaries = 256;

    [ThreadStatic] private static GeometrySolveCache? current;
    internal static GeometrySolveCache? Current => current;

    private ConditionalWeakTable<GeometryBase, Entry>? table;
    private ConditionalWeakTable<GeometryBase, Entry> Entries => table ??= new();
    private List<IDisposable>? ownedTemporaries;
    private GeometrySolveCache? parent;
    private bool disposed;

    internal int Hits { get; private set; }
    internal int Misses { get; private set; }
    internal int OwnedTemporaryCount => ownedTemporaries?.Count ?? 0;

    private GeometrySolveCache(GeometrySolveCache? parent) => this.parent = parent;

    internal static IDisposable Begin()
    {
        var next = new GeometrySolveCache(current);
        current = next;
        return new SolveScope(next);
    }

    private void DisposeOwned()
    {
        if (disposed) return;
        disposed = true;
        if (ownedTemporaries is { } list)
        {
            ownedTemporaries = null;
            for (int i = list.Count - 1; i >= 0; i--)
                list[i].Dispose();
        }
    }

    private sealed class SolveScope(GeometrySolveCache owned) : IDisposable
    {
        private GeometrySolveCache? owned = owned;

        public void Dispose()
        {
            var cache = owned;
            if (cache == null) return;
            owned = null;
            cache.DisposeOwned();
            if (ReferenceEquals(current, cache))
            {
                var restore = cache.parent;
                while (restore is { disposed: true }) restore = restore.parent;
                current = restore;
            }
            // A live child may still need this link to find its nearest live ancestor.
            if (current == null || ReferenceEquals(current, cache.parent)) cache.parent = null;
        }
    }

    private sealed class Entry
    {
        public double? Area;
        public double? Volume;
        public double? Length;
        public Vector3d? Normal;
        public bool? IsClosed;
        public bool? IsSolid;
        public bool? IsValid;
        public BrepSolidOrientation? SolidOrientation;
        public BoundingBox? WorldBounds;
        public List<(PlaneKey Key, BoundingBox Box)>? PlaneBounds;
        public object[]? Vertices;
        public object[]? VertexNormals;
        public object[]? FaceNormals;
        // Owned by GeometrySolveCache.ownedTemporaries; never returned to callers.
        public Brep? TrimmedFacePatch;
    }

    private readonly struct PlaneKey : IEquatable<PlaneKey>
    {
        private readonly long ox, oy, oz, xx, xy, xz, yx, yy, yz, zx, zy, zz;

        private PlaneKey(in Plane p)
        {
            ox = Bits(p.Origin.X); oy = Bits(p.Origin.Y); oz = Bits(p.Origin.Z);
            xx = Bits(p.XAxis.X);  xy = Bits(p.XAxis.Y);  xz = Bits(p.XAxis.Z);
            yx = Bits(p.YAxis.X);  yy = Bits(p.YAxis.Y);  yz = Bits(p.YAxis.Z);
            zx = Bits(p.ZAxis.X);  zy = Bits(p.ZAxis.Y);  zz = Bits(p.ZAxis.Z);
        }

        public static PlaneKey From(in Plane p) => new(in p);

        private static long Bits(double value) =>
            value == 0 ? 0L : BitConverter.DoubleToInt64Bits(value);

        public bool Equals(PlaneKey other) =>
            ox == other.ox && oy == other.oy && oz == other.oz &&
            xx == other.xx && xy == other.xy && xz == other.xz &&
            yx == other.yx && yy == other.yy && yz == other.yz &&
            zx == other.zx && zy == other.zy && zz == other.zz;

        public override bool Equals(object? obj) => obj is PlaneKey other && Equals(other);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(ox); hash.Add(oy); hash.Add(oz);
            hash.Add(xx); hash.Add(xy); hash.Add(xz);
            hash.Add(yx); hash.Add(yy); hash.Add(yz);
            hash.Add(zx); hash.Add(zy); hash.Add(zz);
            return hash.ToHashCode();
        }
    }

    private static bool IsWorldXY(in Plane p) =>
        p.Origin.X == 0 && p.Origin.Y == 0 && p.Origin.Z == 0 &&
        p.XAxis.X == 1 && p.XAxis.Y == 0 && p.XAxis.Z == 0 &&
        p.YAxis.X == 0 && p.YAxis.Y == 1 && p.YAxis.Z == 0 &&
        p.ZAxis.X == 0 && p.ZAxis.Y == 0 && p.ZAxis.Z == 1;

    private static object[] CloneArray(object[] source) =>
        source.Length == 0 ? Array.Empty<object>() : (object[])source.Clone();

    internal static double Area<T>(T geometry, Func<T, double> compute) where T : GeometryBase
    {
        if (current is not { disposed: false } cache) return compute(geometry);
        var entry = cache.Entries.GetOrCreateValue(geometry);
        if (entry.Area is double cached)
        {
            cache.Hits++;
            return cached;
        }
        cache.Misses++;
        double value = compute(geometry);
        if (double.IsFinite(value)) entry.Area = value;
        return value;
    }

    internal static double Volume(Brep brep, Func<Brep, double> compute)
    {
        if (current is not { disposed: false } cache) return compute(brep);
        var entry = cache.Entries.GetOrCreateValue(brep);
        if (entry.Volume is double cached)
        {
            cache.Hits++;
            return cached;
        }
        cache.Misses++;
        double value = compute(brep);
        if (double.IsFinite(value)) entry.Volume = value;
        return value;
    }

    internal static double Length(Curve curve, Func<Curve, double> compute)
    {
        if (current is not { disposed: false } cache) return compute(curve);
        var entry = cache.Entries.GetOrCreateValue(curve);
        if (entry.Length is double cached)
        {
            cache.Hits++;
            return cached;
        }
        cache.Misses++;
        double value = compute(curve);
        if (double.IsFinite(value)) entry.Length = value;
        return value;
    }

    internal static Vector3d Normal<T>(T geometry, Func<T, Vector3d> compute) where T : GeometryBase
    {
        if (current is not { disposed: false } cache) return compute(geometry);
        var entry = cache.Entries.GetOrCreateValue(geometry);
        if (entry.Normal is Vector3d cached)
        {
            cache.Hits++;
            return cached;
        }
        cache.Misses++;
        var value = compute(geometry);
        if (value.IsValid) entry.Normal = value;
        return value;
    }

    internal static bool IsClosed<T>(T geometry, Func<T, bool> compute) where T : GeometryBase
    {
        if (current is not { disposed: false } cache) return compute(geometry);
        var entry = cache.Entries.GetOrCreateValue(geometry);
        if (entry.IsClosed is bool cached)
        {
            cache.Hits++;
            return cached;
        }
        cache.Misses++;
        bool value = compute(geometry);
        entry.IsClosed = value;
        return value;
    }

    internal static bool IsSolid<T>(T geometry, Func<T, bool> compute) where T : GeometryBase
    {
        if (current is not { disposed: false } cache) return compute(geometry);
        var entry = cache.Entries.GetOrCreateValue(geometry);
        if (entry.IsSolid is bool cached)
        {
            cache.Hits++;
            return cached;
        }
        cache.Misses++;
        bool value = compute(geometry);
        entry.IsSolid = value;
        return value;
    }

    internal static bool IsValid(Brep brep)
    {
        if (current is not { disposed: false } cache) return brep.IsValid;
        var entry = cache.Entries.GetOrCreateValue(brep);
        if (entry.IsValid is bool cached)
        {
            cache.Hits++;
            return cached;
        }
        cache.Misses++;
        bool value = brep.IsValid;
        entry.IsValid = value;
        return value;
    }

    internal static BrepSolidOrientation SolidOrientation(Brep brep)
    {
        if (current is not { disposed: false } cache) return brep.SolidOrientation;
        var entry = cache.Entries.GetOrCreateValue(brep);
        if (entry.SolidOrientation is BrepSolidOrientation cached)
        {
            cache.Hits++;
            return cached;
        }
        cache.Misses++;
        var value = brep.SolidOrientation;
        entry.SolidOrientation = value;
        return value;
    }

    internal static BoundingBox Bounds(GeometryBase geometry, in Plane frame)
    {
        if (current is not { disposed: false } cache) return geometry.GetBoundingBox(frame);
        var entry = cache.Entries.GetOrCreateValue(geometry);
        if (IsWorldXY(in frame))
        {
            if (entry.WorldBounds is BoundingBox world)
            {
                cache.Hits++;
                return world;
            }
            cache.Misses++;
            var computed = geometry.GetBoundingBox(frame);
            if (computed.IsValid) entry.WorldBounds = computed;
            return computed;
        }

        var key = PlaneKey.From(in frame);
        if (entry.PlaneBounds is { } planes)
        {
            for (int i = 0; i < planes.Count; i++)
            {
                if (planes[i].Key.Equals(key))
                {
                    cache.Hits++;
                    return planes[i].Box;
                }
            }
        }

        cache.Misses++;
        var box = geometry.GetBoundingBox(frame);
        if (box.IsValid)
        {
            var list = entry.PlaneBounds ??= new List<(PlaneKey, BoundingBox)>(2);
            if (list.Count < MaxPlaneBoundsPerObject) list.Add((key, box));
        }
        return box;
    }

    internal static object[] Vertices<T>(T geometry, Func<T, object[]> compute) where T : GeometryBase
    {
        if (current is not { disposed: false } cache) return compute(geometry);
        var entry = cache.Entries.GetOrCreateValue(geometry);
        if (entry.Vertices is { } cached)
        {
            cache.Hits++;
            return CloneArray(cached);
        }
        cache.Misses++;
        var computed = compute(geometry);
        if (computed.Length <= MaxCachedArrayLength)
        {
            entry.Vertices = computed;
            return CloneArray(computed);
        }
        return computed;
    }

    internal static object[] MeshNormals(Mesh mesh, bool faces, Func<Mesh, bool, object[]> compute)
    {
        if (current is not { disposed: false } cache) return compute(mesh, faces);
        var entry = cache.Entries.GetOrCreateValue(mesh);
        var cached = faces ? entry.FaceNormals : entry.VertexNormals;
        if (cached != null)
        {
            cache.Hits++;
            return CloneArray(cached);
        }
        cache.Misses++;
        var computed = compute(mesh, faces);
        if (computed.Length <= MaxCachedArrayLength)
        {
            if (faces) entry.FaceNormals = computed;
            else entry.VertexNormals = computed;
            return CloneArray(computed);
        }
        return computed;
    }

    internal static Brep? TryGetTrimmedFacePatch(BrepFace face)
    {
        if (current is not { disposed: false } cache) return null;
        if (cache.Entries.TryGetValue(face, out var entry) && entry.TrimmedFacePatch is { } patch)
        {
            cache.Hits++;
            return patch;
        }
        return null;
    }

    internal static bool TryGetOrCreateTrimmedFacePatch(BrepFace face, out Brep? patch)
    {
        if (current is not { disposed: false } cache)
        {
            patch = null;
            return false;
        }
        var entry = cache.Entries.GetOrCreateValue(face);
        if (entry.TrimmedFacePatch is { } existing)
        {
            cache.Hits++;
            patch = existing;
            return true;
        }
        if ((cache.ownedTemporaries?.Count ?? 0) >= MaxOwnedTemporaries)
        {
            patch = null;
            return false;
        }
        cache.Misses++;
        var created = face.DuplicateFace(false);
        if (created == null)
        {
            patch = null;
            return true;
        }
        (cache.ownedTemporaries ??= new List<IDisposable>()).Add(created);
        entry.TrimmedFacePatch = created;
        patch = created;
        return true;
    }
}
