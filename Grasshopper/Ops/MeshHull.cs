using System.Runtime.InteropServices;
using Rhino.Geometry;

namespace Slg;

/// <summary>
/// The convex hull of points by quickhull. Points are rounded to a grid of 2^38 steps, which is finer than
/// any model tolerance, and every decision about a side is exact on that grid. So rows of points in one plane
/// cannot break it, which is where a hull in plain floating point fails.
/// </summary>
internal sealed class MeshHull
{
    private const double Steps = 1L << 38;
    // Points closer than this to a face belong to it. Rounding must not turn a flat side into many facets.
    private const double Flat = 256;

    private struct Face
    {
        internal int A, B, C;
        /// <summary>The neighbors across AB, BC and CA.</summary>
        internal int Ab, Bc, Ca;
        internal double Nx, Ny, Nz, Offset, DoubleArea;
        /// <summary>The points outside of this face as a linked list, and the farthest of them.</summary>
        internal int Outside, Farthest;
        internal double Distance;
        internal bool Gone;
    }

    private readonly Vector3d[] grid;
    private readonly int[] next;
    private Face[] faces = new Face[256];
    private int count, used;

    internal static PolyMesh Of(Point3d[] points)
    {
        if (points.Length < 4) throw new ArgumentException("mesh_hull needs at least four points.");
        var hull = new MeshHull(points);
        hull.Run();
        // Points inside a flat side or along an edge are on the hull as well, give or take the rounding.
        // Without them those sides have clean triangles.
        var needed = hull.Corners();
        if (needed.Length < hull.used)
        {
            points = Array.ConvertAll(needed, i => points[i]);
            hull = new MeshHull(points);
            hull.Run();
        }
        return hull.Mesh(points);
    }

    private MeshHull(Point3d[] points)
    {
        int n = points.Length;
        grid = new Vector3d[n];
        next = new int[n];
        Point3d low = points[0], high = low;
        foreach (var p in points)
        {
            low = new(Math.Min(low.X, p.X), Math.Min(low.Y, p.Y), Math.Min(low.Z, p.Z));
            high = new(Math.Max(high.X, p.X), Math.Max(high.Y, p.Y), Math.Max(high.Z, p.Z));
        }
        double size = Math.Max(high.X - low.X, Math.Max(high.Y - low.Y, high.Z - low.Z));
        if (!(size > 0)) throw new ArgumentException("All points are at the same place.");
        double scale = Steps / size;
        for (int i = 0; i < n; i++)
        {
            var p = points[i];
            grid[i] = new(Math.Round((p.X - low.X) * scale), Math.Round((p.Y - low.Y) * scale), Math.Round((p.Z - low.Z) * scale));
        }
    }

    private void Run()
    {
        Start();
        var pending = new Stack<int>();
        for (int i = 0; i < count; i++) if (faces[i].Outside >= 0) pending.Push(i);
        var visible = new List<int>();
        var horizon = new List<(int From, int To, int Face)>();
        var walk = new Stack<(int Face, int Edge, int Left)>();
        while (pending.TryPop(out int at))
        {
            if (faces[at].Gone || faces[at].Outside < 0) continue;
            int eye = faces[at].Farthest;
            FindHorizon(at, eye, visible, horizon, walk);
            // A cone from the eye to the horizon replaces everything the eye can see.
            // It takes their places, so the faces in use stay close together in memory.
            int orphans = -1;
            foreach (int gone in visible)
                for (int p = faces[gone].Outside, after; p >= 0; p = after)
                {
                    after = next[p];
                    if (p != eye) (next[p], orphans) = (orphans, p);
                }
            while (visible.Count < horizon.Count) visible.Add(count++);
            if (count > faces.Length) Array.Resize(ref faces, 2 * count);
            var cone = CollectionsMarshal.AsSpan(visible)[..horizon.Count];
            for (int i = 0; i < horizon.Count; i++)
            {
                var (from, to, behind) = horizon[i];
                int face = cone[i];
                faces[face] = Make(from, to, eye);
                faces[face].Ab = behind;
                ref var other = ref faces[behind];
                if (other.A == to) other.Ab = face; else if (other.B == to) other.Bc = face; else other.Ca = face;
                faces[face].Bc = cone[i + 1 < cone.Length ? i + 1 : 0];
                faces[face].Ca = cone[i > 0 ? i - 1 : cone.Length - 1];
            }
            for (int p = orphans, after; p >= 0; p = after)
            {
                after = next[p];
                Assign(p, cone);
            }
            foreach (int face in cone) if (faces[face].Outside >= 0) pending.Push(face);
        }
    }

    /// <summary>The points that stick out by more than the rounding beyond their neighbors.</summary>
    private int[] Corners()
    {
        // The sum of the normals around a corner is a direction in which it is the farthest point.
        var directions = new Vector3d[grid.Length];
        var least = new double[grid.Length];
        Array.Fill(least, double.MaxValue);
        for (int i = 0; i < count; i++)
        {
            ref readonly var f = ref faces[i];
            if (f.Gone) continue;
            double longest = Math.Max(Length(f.A, f.B), Math.Max(Length(f.B, f.C), Length(f.C, f.A)));
            // The normal of a sliver means nothing.
            if (f.DoubleArea <= Flat * longest) continue;
            var normal = new Vector3d(f.Nx, f.Ny, f.Nz);
            directions[f.A] += normal;
            directions[f.B] += normal;
            directions[f.C] += normal;
        }
        var onHull = new bool[grid.Length];
        for (int i = 0; i < count; i++)
        {
            ref readonly var f = ref faces[i];
            if (f.Gone) continue;
            Compare(f.A, f.B);
            Compare(f.B, f.C);
            Compare(f.C, f.A);
        }
        var corners = new List<int>();
        for (int i = 0; i < onHull.Length; i++)
        {
            if (!onHull[i]) continue;
            used++;
            if (least[i] > Flat) corners.Add(i);
        }
        return [.. corners];

        double Length(int a, int b) => Math.Sqrt((grid[a].X - grid[b].X) * (grid[a].X - grid[b].X) + (grid[a].Y - grid[b].Y) * (grid[a].Y - grid[b].Y) + (grid[a].Z - grid[b].Z) * (grid[a].Z - grid[b].Z));
        // Every edge occurs in both directions, once in each of its faces.
        void Compare(int from, int to)
        {
            onHull[from] = true;
            var d = PolyMesh.UnitOrZero(directions[from]);
            least[from] = Math.Min(least[from], d.X * (grid[from].X - grid[to].X) + d.Y * (grid[from].Y - grid[to].Y) + d.Z * (grid[from].Z - grid[to].Z));
        }
    }

    private PolyMesh Mesh(Point3d[] points)
    {
        var result = new List<int>(4 * count);
        for (int i = 0; i < count; i++)
            if (!faces[i].Gone) result.AddRange([faces[i].A, faces[i].B, faces[i].C, faces[i].C]);
        return MeshShaping.Compact((Point3d[])points.Clone(), [.. result], null);
    }

    // A large first tetrahedron leaves few points outside.
    private void Start()
    {
        int n = grid.Length, a = 0, b = 0, c = 0, d = 0;
        for (int i = 1; i < n; i++)
        {
            if (grid[i].X < grid[a].X || grid[i].X == grid[a].X && (grid[i].Y < grid[a].Y || grid[i].Y == grid[a].Y && grid[i].Z < grid[a].Z)) a = i;
        }
        double best = 0;
        for (int i = 0; i < n; i++)
        {
            double dx = grid[i].X - grid[a].X, dy = grid[i].Y - grid[a].Y, dz = grid[i].Z - grid[a].Z, distance = dx * dx + dy * dy + dz * dz;
            if (distance > best) (b, best) = (i, distance);
        }
        double ux = grid[b].X - grid[a].X, uy = grid[b].Y - grid[a].Y, uz = grid[b].Z - grid[a].Z, length = Math.Sqrt(best);
        best = 0;
        for (int i = 0; i < n; i++)
        {
            double dx = grid[i].X - grid[a].X, dy = grid[i].Y - grid[a].Y, dz = grid[i].Z - grid[a].Z;
            double cx = uy * dz - uz * dy, cy = uz * dx - ux * dz, cz = ux * dy - uy * dx, distance = cx * cx + cy * cy + cz * cz;
            if (distance > best) (c, best) = (i, distance);
        }
        if (Math.Sqrt(best) <= Flat * length) throw new ArgumentException("The points lie on one line, so they enclose nothing.");
        int face = Add(a, b, c);
        best = 0;
        for (int i = 0; i < n; i++)
            if (Math.Abs(Height(faces[face], i)) is var distance && distance > best) (d, best) = (i, distance);
        if (best <= Flat) throw new ArgumentException("The points lie in one plane, so they enclose no volume.");
        count = 0;
        if (Side(a, b, c, d) > 0) (b, c) = (c, b);
        Add(a, b, c);
        Add(a, d, b);
        Add(b, d, c);
        Add(c, d, a);
        (faces[0].Ab, faces[0].Bc, faces[0].Ca) = (1, 2, 3);
        (faces[1].Ab, faces[1].Bc, faces[1].Ca) = (3, 2, 0);
        (faces[2].Ab, faces[2].Bc, faces[2].Ca) = (1, 3, 0);
        (faces[3].Ab, faces[3].Bc, faces[3].Ca) = (2, 1, 0);
        for (int i = 0; i < n; i++) if (i != a && i != b && i != c && i != d) Assign(i, [0, 1, 2, 3]);
    }

    private int Add(int a, int b, int c)
    {
        faces[count] = Make(a, b, c);
        return count++;
    }

    private Face Make(int a, int b, int c)
    {
        double ux = grid[b].X - grid[a].X, uy = grid[b].Y - grid[a].Y, uz = grid[b].Z - grid[a].Z, vx = grid[c].X - grid[a].X, vy = grid[c].Y - grid[a].Y, vz = grid[c].Z - grid[a].Z;
        double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
        double length = Math.Sqrt(nx * nx + ny * ny + nz * nz);
        if (length > 0) { nx /= length; ny /= length; nz /= length; }
        return new Face { A = a, B = b, C = c, Nx = nx, Ny = ny, Nz = nz, Offset = nx * grid[a].X + ny * grid[a].Y + nz * grid[a].Z, DoubleArea = length, Outside = -1, Farthest = -1 };
    }

    private double Height(in Face face, int p) => face.Nx * grid[p].X + face.Ny * grid[p].Y + face.Nz * grid[p].Z - face.Offset;

    // Give a point to the first face it lies outside of. A point inside of all is done.
    private void Assign(int p, ReadOnlySpan<int> around)
    {
        foreach (int i in around)
        {
            ref var face = ref faces[i];
            double height = Height(face, p);
            if (height <= Flat) continue;
            next[p] = face.Outside;
            face.Outside = p;
            if (height > face.Distance) (face.Farthest, face.Distance) = (p, height);
            return;
        }
    }

    // Walk over the faces the eye can see. Going around each of them in order yields the horizon in order.
    private void FindHorizon(int at, int eye, List<int> visible, List<(int, int, int)> horizon, Stack<(int Face, int Edge, int Left)> walk)
    {
        visible.Clear();
        horizon.Clear();
        faces[at].Gone = true;
        visible.Add(at);
        walk.Push((at, 0, 3));
        while (walk.TryPop(out var step))
        {
            if (step.Left == 0) continue;
            walk.Push((step.Face, (step.Edge + 1) % 3, step.Left - 1));
            ref var face = ref faces[step.Face];
            var (from, to, other) = step.Edge == 0 ? (face.A, face.B, face.Ab) : step.Edge == 1 ? (face.B, face.C, face.Bc) : (face.C, face.A, face.Ca);
            ref var neighbor = ref faces[other];
            if (neighbor.Gone) continue;
            if (Side(neighbor.A, neighbor.B, neighbor.C, eye) <= 0)
            {
                horizon.Add((from, to, other));
                continue;
            }
            neighbor.Gone = true;
            visible.Add(other);
            // Continue after the edge that led here.
            int entered = neighbor.A == to ? 0 : neighbor.B == to ? 1 : 2;
            walk.Push((other, (entered + 1) % 3, 2));
        }
    }

    /// <summary>Positive when p lies outside of the face a, b, c. Exact for coordinates on the grid.</summary>
    private int Side(int a, int b, int c, int p)
    {
        double ux = grid[b].X - grid[a].X, uy = grid[b].Y - grid[a].Y, uz = grid[b].Z - grid[a].Z;
        double vx = grid[c].X - grid[a].X, vy = grid[c].Y - grid[a].Y, vz = grid[c].Z - grid[a].Z;
        double wx = grid[p].X - grid[a].X, wy = grid[p].Y - grid[a].Y, wz = grid[p].Z - grid[a].Z;
        double yz = uy * vz, zy = uz * vy, zx = uz * vx, xz = ux * vz, xy = ux * vy, yx = uy * vx;
        double value = (yz - zy) * wx + (zx - xz) * wy + (xy - yx) * wz;
        double bound = 1e-15 * ((Math.Abs(yz) + Math.Abs(zy)) * Math.Abs(wx) + (Math.Abs(zx) + Math.Abs(xz)) * Math.Abs(wy) + (Math.Abs(xy) + Math.Abs(yx)) * Math.Abs(wz));
        if (Math.Abs(value) > bound) return Math.Sign(value);
        Int128 X(double u, double v) => (Int128)(long)u * (long)v;
        var exact = (X(uy, vz) - X(uz, vy)) * (long)wx + (X(uz, vx) - X(ux, vz)) * (long)wy + (X(ux, vy) - X(uy, vx)) * (long)wz;
        return Int128.Sign(exact);
    }
}
