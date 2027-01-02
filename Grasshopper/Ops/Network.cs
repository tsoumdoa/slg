using Rhino.Geometry;

namespace Slg;

/// <summary>Curves that meet at their ends. As a parameter type it receives the whole list and is built once
/// per evaluation.</summary>
internal sealed class Network
{
    // A polyline is kept as points. Only other curves need Rhino, to measure and to join them.
    private sealed record Edge(Point3d Start, Point3d End, double Length, Point3d[]? Points, object Value);

    private readonly Edge[] edges;
    private Graph? graph;

    private Network(Edge[] edges) => this.edges = edges;

    internal static Network? From(object value)
    {
        if (value is not object[] list) list = [value];
        var edges = new List<Edge>(list.Length);
        foreach (object item in list)
        {
            if (item is Line line) edges.Add(new(line.From, line.To, line.Length, [line.From, line.To], item));
            else if (item is Arc arc) edges.Add(new(arc.StartPoint, arc.EndPoint, arc.Length, null, item));
            else if (item is Circle or Ellipse or Rectangle3d) continue;
            else if (Geometry.AsPath(item) is { } path) edges.Add(new(path.Points[0], path.Points[^1], path.Length, path.Points, item));
            else if (item is Curve curve) edges.Add(new(curve.PointAtStart, curve.PointAtEnd, curve.GetLength(), null, item));
            else return null;
        }
        // A closed curve is never part of the shortest way.
        return new(edges.Where(e => e.Start != e.End).ToArray());
    }

    /// <summary>The shortest way as a curve, or nothing.</summary>
    internal object ShortestPath(Point3d from, Point3d to, Units units)
    {
        if (edges.Length == 0) return Array.Empty<object>();
        if (Volatile.Read(ref graph) is not { } known)
        {
            var ends = new Point3d[2 * edges.Length];
            for (int i = 0; i < edges.Length; i++) (ends[2 * i], ends[2 * i + 1]) = (edges[i].Start, edges[i].End);
            graph = known = new(ends, edges.Select((e, i) => (2 * i, 2 * i + 1, e.Length)).ToArray(), units.Tolerance);
        }
        var route = known.Route(from, to);
        if (route.Count == 0) return Array.Empty<object>();
        if (!route.TrueForAll(step => edges[step.Edge].Points != null)) return Join(route, units);
        var points = new List<Point3d>();
        foreach (var (index, reversed) in route)
        {
            var next = edges[index].Points!;
            // Where two edges meet, the end of the first one counts.
            for (int i = points.Count == 0 ? 0 : 1; i < next.Length; i++)
            {
                var p = reversed ? next[^(i + 1)] : next[i];
                if (points.Count == 0 || points[^1] != p) points.Add(p);
            }
        }
        return new PolyPath([.. points]);
    }

    private object Join(List<(int Edge, bool Reversed)> route, Units units)
    {
        var parts = route.ConvertAll(step => Geometry.CopyCurve(edges[step.Edge].Value));
        for (int i = 0; i < parts.Count; i++) if (route[i].Reversed) parts[i].Reverse();
        if (parts.Count == 1) return parts[0];
        try
        {
            var joined = Curve.JoinCurves(parts, 2 * units.Tolerance, true);
            return joined is [var path] ? path : throw new ArgumentException("The edges along the way could not be joined.");
        }
        finally { foreach (var part in parts) part.Dispose(); }
    }

    /// <summary>The shortest way along the edges of a mesh, or nothing.</summary>
    internal static object ShortestPath(PolyMesh mesh, Point3d from, Point3d to, Units units)
    {
        var graph = Derived.Of<Graph>(mesh, _ => OfMesh(mesh, units.Tolerance))!;
        var route = graph.Route(from, to);
        if (route.Count == 0) return Array.Empty<object>();
        var points = new List<Point3d>();
        foreach (var (index, reversed) in route)
        {
            var (a, b, _) = graph.Edges[index];
            if (reversed) (a, b) = (b, a);
            if (points.Count == 0) points.Add(mesh.Vertices[a]);
            points.Add(mesh.Vertices[b]);
        }
        return new PolyPath([.. points]);
    }

    private static Graph OfMesh(PolyMesh mesh, double tolerance)
    {
        var known = new HashSet<(int, int)>();
        var edges = new List<(int, int, double)>();
        for (int f = 0; f < mesh.Faces.Length; f += 4)
        {
            int sides = mesh.Faces[f + 2] == mesh.Faces[f + 3] ? 3 : 4;
            for (int k = 0; k < sides; k++)
            {
                int a = mesh.Faces[f + k], b = mesh.Faces[f + (k + 1) % sides];
                if (known.Add((Math.Min(a, b), Math.Max(a, b)))) edges.Add((a, b, mesh.Vertices[a].DistanceTo(mesh.Vertices[b])));
            }
        }
        return new(mesh.Vertices, [.. edges], tolerance);
    }

    /// <summary>Nodes and the edges between them. Points within the tolerance are one node.</summary>
    private sealed class Graph
    {
        internal (int A, int B, double Length)[] Edges { get; }
        private readonly int[] nodes;
        // The nodes that an edge reaches. A mesh vertex without a face must not catch the start or the end.
        private readonly PointTree places;
        private readonly int[] placeNodes;
        // The edges that leave node n start at starts[n]. Twice the edge, plus one when it is walked backward.
        private readonly int[] starts, leaving;

        internal Graph(Point3d[] points, (int A, int B, double Length)[] edges, double tolerance)
        {
            Edges = edges;
            // Most ends that meet are exactly equal, so few are left to search for close ones.
            var known = new Dictionary<Point3d, int>(points.Length);
            nodes = Array.ConvertAll(points, p => known.TryGetValue(p, out int node) ? node : known[p] = known.Count);
            var distinct = new PointTree([.. known.Keys]);
            var groups = Merge(distinct, tolerance);
            for (int i = 0; i < nodes.Length; i++) nodes[i] = groups[nodes[i]];
            starts = new int[groups.Length + 1];
            foreach (var (a, b, _) in edges) { starts[nodes[a] + 1]++; starts[nodes[b] + 1]++; }
            for (int i = 0; i < groups.Length; i++) starts[i + 1] += starts[i];
            leaving = new int[2 * edges.Length];
            var next = starts[..^1];
            for (int i = 0; i < edges.Length; i++)
            {
                leaving[next[nodes[edges[i].A]]++] = 2 * i;
                leaving[next[nodes[edges[i].B]]++] = 2 * i + 1;
            }
            placeNodes = groups.Where(g => starts[g + 1] > starts[g]).ToArray();
            places = placeNodes.Length == groups.Length ? distinct
                : new(distinct.Points.Where((_, i) => starts[groups[i] + 1] > starts[groups[i]]).ToArray());
        }

        // Each group gets the number of its first point. Groups grow as long as another point is close to any of theirs.
        private static int[] Merge(PointTree points, double tolerance)
        {
            var groups = new int[points.Count];
            Array.Fill(groups, -1);
            var close = new List<int>();
            for (int i = 0; i < groups.Length; i++)
            {
                if (groups[i] >= 0) continue;
                groups[i] = i;
                close.Clear();
                points.Within(points.Points[i], tolerance, close);
                for (int k = 0; k < close.Count; k++)
                {
                    int j = close[k];
                    if (groups[j] >= 0) continue;
                    groups[j] = i;
                    points.Within(points.Points[j], tolerance, close);
                }
            }
            return groups;
        }

        /// <summary>The edges of the shortest way between the nodes nearest to two points (Dijkstra).</summary>
        internal List<(int Edge, bool Reversed)> Route(Point3d from, Point3d to)
        {
            int start = placeNodes[places.Nearest(from)], goal = placeNodes[places.Nearest(to)];
            var best = new double[starts.Length - 1];
            Array.Fill(best, double.PositiveInfinity);
            var arrival = new int[best.Length];
            var open = new PriorityQueue<int, double>();
            best[start] = 0;
            open.Enqueue(start, 0);
            while (open.TryDequeue(out int node, out double length))
            {
                if (node == goal) break;
                if (length > best[node]) continue;
                for (int k = starts[node]; k < starts[node + 1]; k++)
                {
                    int way = leaving[k];
                    var (a, b, more) = Edges[way / 2];
                    int next = nodes[way % 2 == 0 ? b : a];
                    if (length + more >= best[next]) continue;
                    best[next] = length + more;
                    arrival[next] = way;
                    open.Enqueue(next, best[next]);
                }
            }
            var route = new List<(int, bool)>();
            if (double.IsPositiveInfinity(best[goal])) return route;
            for (int node = goal; node != start;)
            {
                int way = arrival[node];
                route.Add((way / 2, way % 2 == 1));
                node = nodes[way % 2 == 0 ? Edges[way / 2].A : Edges[way / 2].B];
            }
            route.Reverse();
            return route;
        }
    }

    /// <summary>The shortest lines that connect all points (Borůvka): every group of connected points adds the
    /// shortest line to another group until one group is left.</summary>
    internal static Line[] SpanningTree(PointTree all)
    {
        // A line between two points at the same place has no direction.
        var points = all.Distinct(0);
        if (points.Length < 2) return [];
        var tree = new PointTree(points);
        var groups = Enumerable.Range(0, points.Length).ToArray();
        var nearest = new (int Index, double Square)[points.Length];
        Array.Fill(nearest, (-1, 0));
        var found = new List<(int A, int B)>();
        while (found.Count < points.Length - 1)
        {
            var shared = tree.Groups(groups);
            Work.For(points.Length, 200, (from, to) =>
            {
                // The nearest point of another group stays that until the groups join.
                for (int i = from; i < to; i++)
                    if (nearest[i].Index < 0 || groups[nearest[i].Index] == groups[i]) nearest[i] = tree.NearestForeign(i, groups, shared);
            });
            var best = new int[points.Length];
            Array.Fill(best, -1);
            for (int i = 0; i < points.Length; i++)
                if (best[groups[i]] < 0 || Key(i).CompareTo(Key(best[groups[i]])) < 0) best[groups[i]] = i;
            for (int group = 0; group < best.Length; group++)
            {
                if (best[group] < 0) continue;
                int i = best[group], j = nearest[i].Index, a = Root(i), b = Root(j);
                // Two groups can choose the same line.
                if (a == b) continue;
                groups[Math.Max(a, b)] = Math.Min(a, b);
                found.Add((Math.Min(i, j), Math.Max(i, j)));
            }
            for (int i = 0; i < groups.Length; i++) groups[i] = Root(i);
        }
        found.Sort();
        return found.Select(e => new Line(points[e.A], points[e.B])).ToArray();

        // Breaking ties the same way everywhere keeps lines of equal length from closing a loop.
        (double, int, int) Key(int i) => (nearest[i].Square, Math.Min(i, nearest[i].Index), Math.Max(i, nearest[i].Index));

        int Root(int i)
        {
            while (groups[i] != i) i = groups[i];
            return i;
        }
    }
}
