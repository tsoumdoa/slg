using Rhino.Geometry;

namespace Slg;

/// <summary>
/// The edges of a mesh. Vertices at the same position count as one point, since a mesh from Rhino repeats
/// them along creases and texture seams. Vertices that no face uses have no point, and a face without three
/// different corners has no sides. An edge can border any number of faces.
/// </summary>
/// <remarks>A side is a face times four plus the corner it starts from.</remarks>
internal sealed class MeshTopology
{
    /// <summary>The different positions that faces use.</summary>
    internal Point3d[] Points { get; }
    /// <summary>The point of each vertex, or -1.</summary>
    internal int[] PointOf { get; }
    /// <summary>The first vertex of each point.</summary>
    internal int[] VertexOf { get; }
    /// <summary>Four points per face. A triangle repeats its third and a collapsed face holds -1.</summary>
    internal int[] Corners { get; }
    /// <summary>The edge of each side, or -1.</summary>
    internal int[] EdgeOf { get; }
    /// <summary>The ends of each edge, in the direction of its first side.</summary>
    internal int[] From { get; }
    internal int[] To { get; }
    /// <summary>The first two sides of each edge. The second is -1 at an open border.</summary>
    internal int[] First { get; }
    internal int[] Second { get; }
    /// <summary>Number of faces at each edge.</summary>
    internal int[] Uses { get; }
    internal int EdgeCount => From.Length;
    internal int OpenEdges { get; }
    /// <summary>Edges shared by more than two faces.</summary>
    internal int CrowdedEdges { get; }
    /// <summary>Edges between two faces that point to opposite sides.</summary>
    internal int FlippedEdges { get; }

    internal MeshTopology(Point3d[] vertices, int[] faces)
    {
        (Points, PointOf, VertexOf) = Merge(vertices, faces);
        Corners = Collapse(faces, PointOf);

        EdgeOf = new int[Corners.Length];
        Array.Fill(EdgeOf, -1);
        int capacity = Corners.Length;
        int[] from = new int[capacity], to = new int[capacity], first = new int[capacity], second = new int[capacity];
        var uses = new int[capacity];
        // All edges of a point's smaller end form a short list, so no hashing is needed.
        var head = new int[Points.Length];
        Array.Fill(head, -1);
        var next = new int[capacity];
        int count = 0;
        for (int face = 0; face < Corners.Length; face += 4)
        {
            int sides = Sides(face / 4);
            for (int k = 0; k < sides; k++)
            {
                int a = Corners[face + k], b = Corners[After(face + k)];
                int low = Math.Min(a, b), high = Math.Max(a, b), edge = head[low];
                while (edge >= 0 && Math.Max(from[edge], to[edge]) != high) edge = next[edge];
                if (edge < 0)
                {
                    edge = count++;
                    (from[edge], to[edge], first[edge], second[edge]) = (a, b, face + k, -1);
                    next[edge] = head[low];
                    head[low] = edge;
                }
                else if (uses[edge] == 1) second[edge] = face + k;
                uses[edge]++;
                EdgeOf[face + k] = edge;
            }
        }
        From = from[..count];
        To = to[..count];
        First = first[..count];
        Second = second[..count];
        Uses = uses[..count];
        for (int e = 0; e < count; e++)
        {
            if (Uses[e] == 1) OpenEdges++;
            else if (Uses[e] > 2) CrowdedEdges++;
            else if (Corners[Second[e]] == From[e]) FlippedEdges++;
        }
    }

    /// <summary>3 or 4, or 0 for a collapsed face.</summary>
    internal int Sides(int face) => Corners[4 * face] < 0 ? 0 : Corners[4 * face + 3] == Corners[4 * face + 2] ? 3 : 4;

    internal bool IsClosed => OpenEdges == 0 && EdgeCount > 0;

    /// <summary>The corner after this one on the same face.</summary>
    internal int After(int side) => (side & 3) + 1 < Sides(side / 4) ? side + 1 : side & ~3;

    internal int Before(int side) => (side & 3) > 0 ? side - 1 : side + Sides(side / 4) - 1;

    /// <summary>The side of the neighbor across a side, or -1 at a border or an edge with more than two faces.</summary>
    internal int Across(int side)
    {
        int edge = EdgeOf[side];
        return Uses[edge] != 2 ? -1 : First[edge] == side ? Second[edge] : First[edge];
    }

    internal Point3d Center(int face)
    {
        Point3d a = Points[Corners[4 * face]], b = Points[Corners[4 * face + 1]], c = Points[Corners[4 * face + 2]];
        if (Sides(face) == 3) return new((a.X + b.X + c.X) / 3, (a.Y + b.Y + c.Y) / 3, (a.Z + b.Z + c.Z) / 3);
        var d = Points[Corners[4 * face + 3]];
        return new((a.X + b.X + c.X + d.X) / 4, (a.Y + b.Y + c.Y + d.Y) / 4, (a.Z + b.Z + c.Z + d.Z) / 4);
    }

    internal static Point3d Middle(Point3d a, Point3d b) => new((a.X + b.X) / 2, (a.Y + b.Y) / 2, (a.Z + b.Z) / 2);

    /// <summary>The points connected to each point by an edge, as ranges of one array.</summary>
    internal (int[] Start, int[] Neighbors) Neighbors()
    {
        var start = new int[Points.Length + 1];
        for (int e = 0; e < EdgeCount; e++) { start[From[e] + 1]++; start[To[e] + 1]++; }
        for (int i = 0; i < Points.Length; i++) start[i + 1] += start[i];
        var fill = start[..^1];
        var neighbors = new int[2 * EdgeCount];
        for (int e = 0; e < EdgeCount; e++)
        {
            neighbors[fill[From[e]]++] = To[e];
            neighbors[fill[To[e]]++] = From[e];
        }
        return (start, neighbors);
    }

    internal void RequireClosed()
    {
        if (EdgeCount == 0) throw new ArgumentException("The mesh has no faces.");
        if (OpenEdges > 0) throw new ArgumentException($"The mesh is not closed. {Edges(OpenEdges, "has", "have")} a face on one side only. See .boundary.");
    }

    internal void RequireSimple()
    {
        if (EdgeCount == 0) throw new ArgumentException("The mesh has no faces.");
        if (CrowdedEdges > 0) throw new ArgumentException($"More than two faces meet at {Edges(CrowdedEdges, "", "").TrimEnd()} of the mesh.");
    }

    private static string Edges(int count, string one, string many) => count == 1 ? $"1 edge {one}" : $"{count} edges {many}";

    /// <summary>The faces with neighbors turned to the side of the first face of each connected part.</summary>
    internal int[] Orient(int[] faces)
    {
        var turned = new sbyte[faces.Length / 4]; // 1 as it is, -1 turned, 0 not reached
        var queue = new Stack<int>();
        for (int seed = 0; seed < turned.Length; seed++)
        {
            if (turned[seed] != 0) continue;
            turned[seed] = 1;
            queue.Push(seed);
            while (queue.TryPop(out int face))
                for (int k = 0; k < Sides(face); k++)
                {
                    int other = Across(4 * face + k);
                    if (other < 0) continue;
                    bool same = Corners[other] != Corners[4 * face + k];
                    var turn = same ? turned[face] : (sbyte)-turned[face];
                    if (turned[other / 4] == 0) { turned[other / 4] = turn; queue.Push(other / 4); }
                    else if (turned[other / 4] != turn)
                        throw new ArgumentException("The mesh is twisted like a Möbius strip, so it has no inside or outside.");
                }
        }
        var result = (int[])faces.Clone();
        for (int i = 0; i < turned.Length; i++) if (turned[i] < 0) Turn(result, i);
        return result;
    }

    /// <summary>Reverse the order of a face's corners, starting from the same one.</summary>
    internal static void Turn(int[] faces, int face)
    {
        int b = 4 * face + 1, c = b + 1, d = c + 1;
        if (faces[d] == faces[c]) (faces[b], faces[c], faces[d]) = (faces[c], faces[b], faces[b]);
        else (faces[b], faces[d]) = (faces[d], faces[b]);
    }

    private static (Point3d[], int[], int[]) Merge(Point3d[] vertices, int[] faces)
    {
        var pointOf = new int[vertices.Length];
        Array.Fill(pointOf, -1);
        foreach (int v in faces) pointOf[v] = -2;
        var vertexOf = new int[vertices.Length];
        int mask = (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)Math.Max(4, 2 * vertices.Length)) - 1;
        var slots = new int[mask + 1]; // point + 1, or 0 when free
        int count = 0;
        for (int v = 0; v < vertices.Length; v++)
        {
            if (pointOf[v] == -1) continue;
            var p = vertices[v];
            int slot = Hash(p) & mask;
            while (slots[slot] != 0 && vertices[vertexOf[slots[slot] - 1]] != p) slot = slot + 1 & mask;
            if (slots[slot] == 0)
            {
                vertexOf[count] = v;
                slots[slot] = ++count;
            }
            pointOf[v] = slots[slot] - 1;
        }
        Array.Resize(ref vertexOf, count);
        var points = new Point3d[count];
        for (int i = 0; i < count; i++) points[i] = vertices[vertexOf[i]];
        return (points, pointOf, vertexOf);

        static int Hash(Point3d p)
        {
            // Adding zero turns -0 into 0, which compare as equal.
            ulong h = (ulong)BitConverter.DoubleToInt64Bits(p.X + 0.0) * 0x9E3779B97F4A7C15;
            h = (h ^ h >> 32 ^ (ulong)BitConverter.DoubleToInt64Bits(p.Y + 0.0)) * 0xC2B2AE3D27D4EB4F;
            h = (h ^ h >> 32 ^ (ulong)BitConverter.DoubleToInt64Bits(p.Z + 0.0)) * 0x9E3779B97F4A7C15;
            return (int)(h >> 33);
        }
    }

    /// <summary>Faces in other indices. A quad with two equal neighbors becomes a triangle, and a face
    /// without three different corners becomes -1.</summary>
    internal static int[] Collapse(int[] faces, int[] index)
    {
        var result = new int[faces.Length];
        for (int i = 0; i < faces.Length; i += 4)
        {
            int a = index[faces[i]], b = index[faces[i + 1]], c = index[faces[i + 2]], d = index[faces[i + 3]];
            if (a == b) (b, c) = (c, d);
            else if (b == c) c = d;
            else if (d == a) d = c;
            if (a == b || b == c || a == c || d != c && (d == a || d == b)) a = b = c = d = -1;
            (result[i], result[i + 1], result[i + 2], result[i + 3]) = (a, b, c, d);
        }
        return result;
    }
}
