using Rhino.Geometry;

namespace Slg;

/// <summary>Removes the edges that matter least, one after another. Garland and Heckbert, 1997.</summary>
internal sealed class MeshDecimation
{
    // Distances to many planes at once: p·A·p + 2 b·p + c, with A symmetric.
    private struct Quadric
    {
        internal double Xx, Xy, Xz, Yy, Yz, Zz, X, Y, Z, C;

        internal void AddPlane(Vector3d n, Point3d at, double weight)
        {
            double d = -(n.X * at.X + n.Y * at.Y + n.Z * at.Z);
            Xx += weight * n.X * n.X; Xy += weight * n.X * n.Y; Xz += weight * n.X * n.Z;
            Yy += weight * n.Y * n.Y; Yz += weight * n.Y * n.Z; Zz += weight * n.Z * n.Z;
            X += weight * n.X * d; Y += weight * n.Y * d; Z += weight * n.Z * d;
            C += weight * d * d;
        }

        internal void AddPoint(Point3d p, double weight)
        {
            Xx += weight; Yy += weight; Zz += weight;
            X -= weight * p.X; Y -= weight * p.Y; Z -= weight * p.Z;
            C += weight * (p.X * p.X + p.Y * p.Y + p.Z * p.Z);
        }

        internal void Add(in Quadric q)
        {
            Xx += q.Xx; Xy += q.Xy; Xz += q.Xz; Yy += q.Yy; Yz += q.Yz; Zz += q.Zz;
            X += q.X; Y += q.Y; Z += q.Z; C += q.C;
        }

        /// <summary>The position with the smallest error. The pull to the old points makes it unique.</summary>
        internal readonly Point3d Best()
        {
            double a = Yy * Zz - Yz * Yz, b = Xz * Yz - Xy * Zz, c = Xy * Yz - Xz * Yy;
            double determinant = Xx * a + Xy * b + Xz * c;
            return new(
                -(a * X + b * Y + c * Z) / determinant,
                -(b * X + (Xx * Zz - Xz * Xz) * Y + (Xy * Xz - Xx * Yz) * Z) / determinant,
                -(c * X + (Xy * Xz - Xx * Yz) * Y + (Xx * Yy - Xy * Xy) * Z) / determinant);
        }

        internal readonly double Error(Point3d p) => Math.Max(0,
            p.X * (Xx * p.X + 2 * (Xy * p.Y + Xz * p.Z + X)) + p.Y * (Yy * p.Y + 2 * (Yz * p.Z + Y)) + p.Z * (Zz * p.Z + 2 * Z) + C);
    }

    private readonly record struct Collapse(double Cost, int U, int V, int Stamp);

    // Flat areas cost nothing to change, so a weak pull to the old points keeps their triangles in shape.
    private const double Pull = 1e-6;
    private const double BorderWeight = 10;

    private readonly Point3d[] points;
    private readonly int[] corners; // three per triangle, or -1 when it is gone
    private readonly int[] first, next; // the corners at each point as linked lists
    private readonly Quadric[] quadrics;
    private readonly int[] stamps; // raised with every change, so older entries of the queue are known
    private readonly bool[] locked, border;
    private readonly int[] seen;
    private readonly Color[]? colors;
    private readonly List<int> neighbors = [];
    private Collapse[] heap;
    private int heapCount, round;

    internal static PolyMesh Run(PolyMesh mesh, int faceCount)
    {
        if (faceCount < 1) throw new ArgumentException("face_count must be at least 1.");
        if (mesh.Topology.EdgeCount == 0) throw new ArgumentException("The mesh has no faces.");
        return new MeshDecimation(mesh).Run(faceCount);
    }

    private readonly Vector3d origin;
    private readonly double scale;

    private MeshDecimation(PolyMesh mesh)
    {
        // Triangulated on the merged points. Small numbers keep the sums of squares precise.
        var mt = mesh.Topology;
        origin = new Vector3d(mt.Points[0]);
        scale = mesh.Size;
        var (triangles, _) = mesh.Triangles();
        corners = new int[triangles.Length];
        int count = 0;
        for (int i = 0; i < triangles.Length; i += 3)
        {
            int a = mt.PointOf[triangles[i]], b = mt.PointOf[triangles[i + 1]], c = mt.PointOf[triangles[i + 2]];
            if (a == b || b == c || c == a) continue;
            (corners[count], corners[count + 1], corners[count + 2]) = (a, b, c);
            count += 3;
        }
        Array.Resize(ref corners, count);
        points = Array.ConvertAll(mt.Points, p => new Point3d((p.X - origin.X) / scale, (p.Y - origin.Y) / scale, (p.Z - origin.Z) / scale));
        if (mesh.Colors is { } old) colors = Array.ConvertAll(mt.VertexOf, v => old[v]);
        first = new int[points.Length];
        next = new int[count];
        quadrics = new Quadric[points.Length];
        stamps = new int[points.Length];
        locked = new bool[points.Length];
        border = new bool[points.Length];
        seen = new int[points.Length];
        Array.Fill(first, -1);
        for (int c = count - 1; c >= 0; c--)
        {
            next[c] = first[corners[c]];
            first[corners[c]] = c;
        }
        for (int i = 0; i < count; i += 3)
        {
            var at = points[corners[i]];
            var normal = Normal(at, points[corners[i + 1]], points[corners[i + 2]]);
            double area = Math.Sqrt(normal * normal) / 2;
            normal = PolyMesh.UnitOrZero(normal);
            for (int k = 0; k < 3; k++)
            {
                ref var q = ref quadrics[corners[i + k]];
                q.AddPlane(normal, at, area);
                q.AddPoint(points[corners[i + k]], Pull * area + 1e-30);
            }
        }
        for (int e = 0; e < mt.EdgeCount; e++)
        {
            int a = mt.From[e], b = mt.To[e];
            if (mt.Uses[e] > 2) locked[a] = locked[b] = true;
            if (mt.Uses[e] != 1) continue;
            border[a] = border[b] = true;
            // A plane upright on the border holds its line.
            var along = points[b] - points[a];
            int face = mt.First[e] / 4;
            var side = PolyMesh.UnitOrZero(Vector3d.CrossProduct(along, mesh.FaceVector(face)));
            quadrics[a].AddPlane(side, points[a], BorderWeight * (along * along));
            quadrics[b].AddPlane(side, points[a], BorderWeight * (along * along));
        }
        heap = new Collapse[Math.Max(16, 3 * count)];
    }

    private static Vector3d Normal(Point3d a, Point3d b, Point3d c) => Vector3d.CrossProduct(b - a, c - a);

    private PolyMesh Run(int target)
    {
        int alive = corners.Length / 3;
        // Each edge once, from its smaller end.
        for (int u = 0; u < points.Length; u++)
        {
            Collect(u);
            foreach (int v in neighbors) if (v > u) heap[heapCount++] = Propose(u, v);
        }
        for (int i = heapCount / 2 - 1; i >= 0; i--) Sink(i);

        while (alive > target && heapCount > 0)
        {
            var (_, u, v, stamp) = heap[0];
            heap[0] = heap[--heapCount];
            Sink(0);
            if (stamps[u] < 0 || stamps[v] < 0 || stamp != stamps[u] + stamps[v]) continue;
            var sum = quadrics[u];
            sum.Add(quadrics[v]);
            var position = sum.Best();
            if (!position.IsValid || !Allowed(u, v, position)) continue;

            if (colors != null)
            {
                var along = points[v] - points[u];
                double t = (position - points[u]) * along / Math.Max(along * along, 1e-300);
                colors[u] = MeshShaping.Mix(colors[u], colors[v], Math.Clamp(t, 0, 1));
            }
            points[u] = position;
            quadrics[u] = sum;
            border[u] |= border[v];
            stamps[u]++;
            stamps[v] = -1;
            // Move the faces of v to u. The ones they share are gone.
            int last = -1;
            for (int c = first[v]; c >= 0;)
            {
                int after = next[c], face = c - c % 3;
                if (corners[face] >= 0)
                {
                    if (corners[face] == u || corners[face + 1] == u || corners[face + 2] == u)
                    {
                        corners[face] = -1;
                        alive--;
                    }
                    else
                    {
                        corners[c] = u;
                        next[c] = last;
                        last = c;
                    }
                }
                c = after;
            }
            // Put them in front of what is left at u.
            ref int link = ref first[u];
            while (link >= 0) if (corners[link - link % 3] < 0) link = next[link]; else link = ref next[link];
            link = last;
            Collect(u);
            foreach (int w in neighbors) Push(Propose(u, w));
        }

        var result = new int[4 * alive];
        int at = 0;
        for (int i = 0; i < corners.Length; i += 3)
        {
            if (corners[i] < 0) continue;
            (result[at], result[at + 1], result[at + 2], result[at + 3]) = (corners[i], corners[i + 1], corners[i + 2], corners[i + 2]);
            at += 4;
        }
        for (int i = 0; i < points.Length; i++) points[i] = new Point3d(points[i].X * scale, points[i].Y * scale, points[i].Z * scale) + origin;
        return MeshShaping.Compact(points, result, colors);
    }

    private Collapse Propose(int u, int v)
    {
        var sum = quadrics[u];
        sum.Add(quadrics[v]);
        return new(sum.Error(sum.Best()), u, v, stamps[u] + stamps[v]);
    }

    // List the different points that share a face with u, and count those that the previous call listed too.
    private int Collect(int u)
    {
        int previous = round++, common = 0;
        neighbors.Clear();
        seen[u] = round;
        for (int c = first[u]; c >= 0; c = next[c])
        {
            int face = c - c % 3;
            if (corners[face] < 0) continue;
            for (int k = face; k < face + 3; k++)
            {
                int w = corners[k];
                if (seen[w] == round) continue;
                if (seen[w] == previous) common++;
                seen[w] = round;
                neighbors.Add(w);
            }
        }
        return common;
    }

    // A collapse must not fold a face over, close a hole or connect two sheets.
    private bool Allowed(int u, int v, Point3d position)
    {
        if (locked[u] || locked[v]) return false;
        int shared = 0;
        for (int c = first[u]; c >= 0; c = next[c])
        {
            int face = c - c % 3;
            if (corners[face] >= 0 && (corners[face] == v || corners[face + 1] == v || corners[face + 2] == v)) shared++;
        }
        if (shared == 2 && border[u] && border[v]) return false;
        Collect(v);
        int around = neighbors.Count - 1;
        int common = Collect(u) - 1; // v itself was marked as well
        around += neighbors.Count - 1 - common;
        return common == shared && around > shared && Keeps(u, v, position) && Keeps(v, u, position);
    }

    private bool Keeps(int moved, int other, Point3d position)
    {
        for (int c = first[moved]; c >= 0; c = next[c])
        {
            int face = c - c % 3;
            if (corners[face] < 0) continue;
            int a = corners[c], b = corners[c % 3 == 2 ? face : c + 1], d = corners[c == face ? face + 2 : c - 1];
            if (b == other || d == other) continue;
            Vector3d before = Normal(points[a], points[b], points[d]), after = Normal(position, points[b], points[d]);
            double length = Math.Sqrt(before * before);
            if (length > 0 && before * after <= 0.2 * length * Math.Sqrt(after * after)) return false;
        }
        return true;
    }

    private void Push(Collapse entry)
    {
        if (heapCount == heap.Length) Array.Resize(ref heap, 2 * heapCount);
        int at = heapCount++;
        for (int parent; at > 0 && entry.Cost < heap[parent = (at - 1) / 2].Cost; at = parent) heap[at] = heap[parent];
        heap[at] = entry;
    }

    private void Sink(int at)
    {
        var entry = heap[at];
        for (int child; (child = 2 * at + 1) < heapCount; at = child)
        {
            if (child + 1 < heapCount && heap[child + 1].Cost < heap[child].Cost) child++;
            if (entry.Cost <= heap[child].Cost) break;
            heap[at] = heap[child];
        }
        heap[at] = entry;
    }
}
