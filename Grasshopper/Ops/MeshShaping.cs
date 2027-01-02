using Rhino.Geometry;

namespace Slg;

/// <summary>Meshes made from other meshes: smoother, finer, thicker or joined.</summary>
internal static class MeshShaping
{
    internal static PolyMesh Smooth(PolyMesh mesh, int count, double strength)
    {
        if (count < 0) throw new ArgumentException("count must not be negative.");
        if (!(strength is >= 0 and <= 1)) throw new ArgumentException("strength must be from 0 to 1.");
        var mt = mesh.Topology;
        var (start, neighbors) = mt.Neighbors();
        var keep = new bool[mt.Points.Length];
        for (int e = 0; e < mt.EdgeCount; e++) if (mt.Uses[e] == 1) keep[mt.From[e]] = keep[mt.To[e]] = true;
        Point3d[] current = [.. mt.Points], next = [.. mt.Points];
        for (int step = 0; step < count; step++)
        {
            Work.For(current.Length, 25, (from, to) =>
            {
                for (int i = from; i < to; i++)
                {
                    if (keep[i]) continue;
                    double x = 0, y = 0, z = 0;
                    for (int j = start[i]; j < start[i + 1]; j++)
                    {
                        ref readonly var n = ref current[neighbors[j]];
                        x += n.X; y += n.Y; z += n.Z;
                    }
                    int valence = start[i + 1] - start[i];
                    ref readonly var p = ref current[i];
                    next[i] = new(p.X + strength * (x / valence - p.X), p.Y + strength * (y / valence - p.Y), p.Z + strength * (z / valence - p.Z));
                }
            });
            (current, next) = (next, current);
        }
        return Moved(mesh, current);
    }

    /// <summary>The same mesh with its points somewhere else. Vertices that no face uses stay.</summary>
    internal static PolyMesh Moved(PolyMesh mesh, Point3d[] points)
    {
        var pointOf = mesh.Topology.PointOf;
        var vertices = new Point3d[pointOf.Length];
        for (int i = 0; i < vertices.Length; i++) vertices[i] = pointOf[i] < 0 ? mesh.Vertices[i] : points[pointOf[i]];
        return mesh.With(vertices);
    }

    internal static PolyMesh Subdivide(PolyMesh mesh, int count)
    {
        if (count is < 0 or > 8) throw new ArgumentException("count must be from 0 to 8.");
        ExpansionBudget.Check((long)mesh.FaceCount << 2 * count);
        for (int i = 0; i < count; i++) mesh = Subdivide(mesh);
        return mesh.With();
    }

    // Catmull and Clark, 1978. The new vertices are the points, then the edges, then the faces.
    private static PolyMesh Subdivide(PolyMesh mesh)
    {
        var mt = mesh.Topology;
        int points = mt.Points.Length, edges = mt.EdgeCount, sides = 0, faces = 0;
        var faceVertex = new int[mesh.FaceCount];
        for (int i = 0; i < faceVertex.Length; i++)
        {
            if (mt.Sides(i) == 0) continue;
            faceVertex[i] = points + edges + faces++;
            sides += mt.Sides(i);
        }
        var vertices = new Point3d[points + edges + faces];
        var sums = new Vector3d[points]; // of edge middles and face centers, or of crease middles
        var valence = new int[points];
        var creases = new int[points];
        var creaseSums = new Vector3d[points];

        for (int i = 0; i < faceVertex.Length; i++)
        {
            int n = mt.Sides(i);
            if (n == 0) continue;
            var center = vertices[faceVertex[i]] = mt.Center(i);
            for (int k = 0; k < n; k++) sums[mt.Corners[4 * i + k]] += new Vector3d(center);
        }
        for (int e = 0; e < edges; e++)
        {
            int a = mt.From[e], b = mt.To[e];
            var middle = MeshTopology.Middle(mt.Points[a], mt.Points[b]);
            valence[a]++;
            valence[b]++;
            sums[a] += 2 * new Vector3d(middle);
            sums[b] += 2 * new Vector3d(middle);
            // An open border keeps its own shape, and so does an edge where more than two faces meet.
            if (mt.Uses[e] != 2)
            {
                creases[a]++;
                creases[b]++;
                creaseSums[a] += new Vector3d(middle);
                creaseSums[b] += new Vector3d(middle);
                vertices[points + e] = middle;
            }
            else
                vertices[points + e] = MeshTopology.Middle(middle,
                    MeshTopology.Middle(vertices[faceVertex[mt.First[e] / 4]], vertices[faceVertex[mt.Second[e] / 4]]));
        }
        for (int i = 0; i < points; i++)
        {
            var p = mt.Points[i];
            double n = valence[i];
            vertices[i] = creases[i] switch
            {
                < 2 => new Point3d((sums[i] / n + new Vector3d(p) * (n - 3)) / n),
                2 => new Point3d(creaseSums[i] / 4 + new Vector3d(p) / 2),
                _ => p
            };
        }

        var quads = new int[4 * sides];
        int next = 0;
        for (int i = 0; i < faceVertex.Length; i++)
            for (int k = 0; k < mt.Sides(i); k++)
            {
                int side = 4 * i + k;
                quads[next++] = mt.Corners[side];
                quads[next++] = points + mt.EdgeOf[side];
                quads[next++] = faceVertex[i];
                quads[next++] = points + mt.EdgeOf[mt.Before(side)];
            }

        int[]? colors = null;
        if (mesh.Colors is { } old)
        {
            colors = new int[vertices.Length];
            for (int i = 0; i < points; i++) colors[i] = old[mt.VertexOf[i]];
            for (int e = 0; e < edges; e++) colors[points + e] = Mix(colors[mt.From[e]], colors[mt.To[e]], 0.5);
            for (int i = 0; i < faceVertex.Length; i++)
                if (mt.Sides(i) > 0)
                    colors[faceVertex[i]] = Mix(Mix(colors[mt.Corners[4 * i]], colors[mt.Corners[4 * i + 2]], 0.5),
                        mt.Sides(i) == 3 ? colors[mt.Corners[4 * i + 1]] : Mix(colors[mt.Corners[4 * i + 1]], colors[mt.Corners[4 * i + 3]], 0.5),
                        mt.Sides(i) == 3 ? 1 / 3d : 0.5);
        }
        return new PolyMesh(vertices, quads, colors);
    }

    internal static int Mix(int a, int b, double t)
    {
        return Channel(24) | Channel(16) | Channel(8) | Channel(0);
        int Channel(int shift)
        {
            int from = a >> shift & 255, to = b >> shift & 255;
            return (int)Math.Round(from + t * (to - from)) << shift;
        }
    }

    internal static PolyMesh Thicken(PolyMesh mesh, double distance)
    {
        if (distance == 0) throw new ArgumentException("distance must not be zero.");
        mesh.Topology.RequireSimple();
        mesh = mesh.Oriented;
        var mt = mesh.Topology;
        int count = mt.Points.Length;
        var directions = new Vector3d[count];
        var normals = new Vector3d[mesh.FaceCount];
        // Weigh faces by their angle at the vertex, so that dividing a flat side differently changes nothing.
        for (int i = 0; i < normals.Length; i++)
        {
            normals[i] = PolyMesh.UnitOrZero(mesh.FaceVector(i));
            for (int k = 0; k < mt.Sides(i); k++) directions[mt.Corners[4 * i + k]] += Angle(mt, 4 * i + k) * normals[i];
        }
        // Move far enough along that direction to push each face out by the distance. Sharp tips are limited.
        var reach = new double[count];
        var angles = new double[count];
        for (int i = 0; i < count; i++) directions[i] = PolyMesh.UnitOrZero(directions[i]);
        for (int i = 0; i < normals.Length; i++)
            for (int k = 0; k < mt.Sides(i); k++)
            {
                int point = mt.Corners[4 * i + k];
                double angle = Angle(mt, 4 * i + k);
                reach[point] += angle * (normals[i] * directions[point]);
                angles[point] += angle;
            }

        var vertices = new Point3d[2 * count];
        for (int i = 0; i < count; i++)
        {
            vertices[i] = mt.Points[i];
            vertices[count + i] = mt.Points[i] + directions[i] * (distance / Math.Max(0.25, reach[i] / angles[i]));
        }
        var faces = new List<int>(2 * mt.Corners.Length + 4 * mt.OpenEdges);
        // The side that the distance points away from turns around.
        for (int i = 0; i < normals.Length; i++) if (mt.Sides(i) > 0) AddFace(i, 0, distance > 0);
        for (int i = 0; i < normals.Length; i++) if (mt.Sides(i) > 0) AddFace(i, count, distance < 0);
        for (int e = 0; e < mt.EdgeCount; e++)
        {
            if (mt.Uses[e] != 1) continue;
            int a = mt.From[e], b = mt.To[e];
            if (distance < 0) (a, b) = (b, a);
            faces.AddRange([a, b, b + count, a + count]);
        }
        int[]? colors = null;
        if (mesh.Colors is { } old)
        {
            colors = new int[2 * count];
            for (int i = 0; i < count; i++) colors[i] = colors[count + i] = old[mt.VertexOf[i]];
        }
        return new PolyMesh(vertices, [.. faces], colors);

        void AddFace(int face, int offset, bool turned)
        {
            int a = mt.Corners[4 * face], b = mt.Corners[4 * face + 1], c = mt.Corners[4 * face + 2], d = mt.Corners[4 * face + 3];
            if (turned) (b, c, d) = c == d ? (c, b, b) : (d, c, b);
            faces.AddRange([a + offset, b + offset, c + offset, d + offset]);
        }
    }

    private static double Angle(MeshTopology mt, int corner)
    {
        var p = mt.Points[mt.Corners[corner]];
        Vector3d a = mt.Points[mt.Corners[mt.After(corner)]] - p, b = mt.Points[mt.Corners[mt.Before(corner)]] - p;
        var cross = Vector3d.CrossProduct(a, b);
        return Math.Atan2(Math.Sqrt(cross * cross), a * b);
    }

    internal static PolyMesh Join(PolyMesh[] meshes)
    {
        if (meshes.Length == 0) throw new ArgumentException("join_mesh needs at least one mesh.");
        var vertices = new Point3d[meshes.Sum(m => m.Vertices.Length)];
        var faces = new int[meshes.Sum(m => m.Faces.Length)];
        int[]? colors = null;
        if (meshes.Any(m => m.Colors != null))
        {
            colors = new int[vertices.Length];
            Array.Fill(colors, -1); // white
        }
        int vertex = 0, index = 0;
        foreach (var mesh in meshes)
        {
            mesh.Vertices.CopyTo(vertices, vertex);
            if (colors != null) mesh.Colors?.CopyTo(colors, vertex);
            foreach (int v in mesh.Faces) faces[index++] = v + vertex;
            vertex += mesh.Vertices.Length;
        }
        return new PolyMesh(vertices, faces, colors);
    }

    /// <summary>Merge vertices within the tolerance into the first of them.</summary>
    internal static PolyMesh Weld(PolyMesh mesh, double tolerance)
    {
        if (!(tolerance >= 0)) throw new ArgumentException("tolerance must not be negative.");
        var mt = mesh.Topology; // has already merged equal positions
        var merged = new int[mt.Points.Length];
        var kept = new List<int>(merged.Length);
        if (tolerance == 0)
            for (int i = 0; i < merged.Length; i++) { merged[i] = i; kept.Add(i); }
        else
        {
            // With cells of twice the tolerance, a point only reaches into the nearest neighbor on each axis.
            double cell = 2 * tolerance;
            var cells = new Dictionary<(long, long, long), int>(merged.Length); // the last kept point of a cell
            var earlier = new List<int>(merged.Length); // the one kept before it in the same cell
            Span<long> x = stackalloc long[2], y = stackalloc long[2], z = stackalloc long[2];
            for (int i = 0; i < merged.Length; i++)
            {
                var p = mt.Points[i];
                Cells(p.X, x);
                Cells(p.Y, y);
                Cells(p.Z, z);
                int match = int.MaxValue;
                for (int k = 0; k < 8; k++)
                {
                    if (!cells.TryGetValue((x[k & 1], y[k >> 1 & 1], z[k >> 2]), out int other)) continue;
                    for (; other >= 0; other = earlier[other])
                    {
                        var d = mt.Points[kept[other]] - p;
                        if (d * d <= tolerance * tolerance) match = Math.Min(match, other);
                    }
                }
                if (match == int.MaxValue)
                {
                    match = kept.Count;
                    kept.Add(i);
                    earlier.Add(cells.TryGetValue((x[0], y[0], z[0]), out int last) ? last : -1);
                    cells[(x[0], y[0], z[0])] = match;
                }
                merged[i] = match;
            }

            void Cells(double value, Span<long> result)
            {
                double at = value / cell;
                if (Math.Abs(at) > 1e15) throw new ArgumentException("tolerance is too small for the size of this mesh.");
                result[0] = (long)Math.Floor(at);
                result[1] = result[0] + (at - result[0] < 0.5 ? -1 : 1);
            }
        }

        var index = Array.ConvertAll(mt.PointOf, p => p < 0 ? 0 : merged[p]);
        var faces = MeshTopology.Collapse(mesh.Faces, index).Where(v => v >= 0).ToArray();
        // A merge can leave a face without an area and its corners without a face.
        return Compact(kept.Select(i => mt.Points[i]).ToArray(), faces,
            mesh.Colors is { } colors ? kept.Select(i => colors[mt.VertexOf[i]]).ToArray() : null);
    }

    /// <summary>A mesh without the vertices that no face uses.</summary>
    internal static PolyMesh Compact(Point3d[] vertices, int[] faces, int[]? colors)
    {
        var index = new int[vertices.Length];
        foreach (int v in faces) index[v] = 1;
        int count = 0;
        for (int i = 0; i < index.Length; i++)
        {
            if (index[i] == 0) continue;
            vertices[count] = vertices[i];
            if (colors != null) colors[count] = colors[i];
            index[i] = count++;
        }
        for (int i = 0; i < faces.Length; i++) faces[i] = index[faces[i]];
        return new PolyMesh(vertices[..count], faces, colors?[..count]);
    }
}
