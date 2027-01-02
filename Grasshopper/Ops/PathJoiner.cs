using System.Runtime.InteropServices;
using Rhino.Geometry;

namespace Slg;

/// <summary>Joins segments that share numbered nodes into polylines. A path ends where only one segment
/// arrives or more than two meet, so the result never depends on a tolerance.</summary>
internal sealed class PathJoiner
{
    private readonly Dictionary<int, int> index = [];
    private readonly List<Point3d> points = [];
    private readonly List<(int From, int To)> segments = [];

    /// <summary>The node with this key. Its position is only calculated the first time.</summary>
    internal int Node<T>(int key, T source, Func<T, int, Point3d> position)
    {
        ref int node = ref CollectionsMarshal.GetValueRefOrAddDefault(index, key, out bool known);
        if (known) return node;
        node = points.Count;
        points.Add(position(source, key));
        return node;
    }

    internal void Add(int from, int to) => segments.Add((from, to));

    /// <summary>Add the joined paths to a list and start again. Closed ones repeat their first point.</summary>
    internal void Take(List<PolyPath> paths)
    {
        // Up to two segments per node. A third one only counts.
        var links = new (int A, int B, int Count)[points.Count];
        for (int i = 0; i < segments.Count; i++) { Link(segments[i].From, i); Link(segments[i].To, i); }
        var used = new bool[segments.Count];
        var run = new List<Point3d>();
        // Open paths start at an end, in the direction of their segments when these agree. Loops remain.
        for (int i = 0; i < used.Length; i++) if (links[segments[i].From].Count != 2) Walk(i, true);
        for (int i = 0; i < used.Length; i++) if (links[segments[i].To].Count != 2) Walk(i, false);
        for (int i = 0; i < used.Length; i++) Walk(i, true);
        index.Clear();
        points.Clear();
        segments.Clear();

        void Link(int node, int segment)
        {
            ref var link = ref links[node];
            if (link.Count++ == 0) link.A = segment; else link.B = segment;
        }

        void Walk(int segment, bool forward)
        {
            if (used[segment]) return;
            run.Clear();
            int node = forward ? segments[segment].From : segments[segment].To;
            run.Add(points[node]);
            while (!used[segment])
            {
                used[segment] = true;
                node = segments[segment].From == node ? segments[segment].To : segments[segment].From;
                // A cut through a corner meets several edges at the same position.
                if (points[node] != run[^1]) run.Add(points[node]);
                var link = links[node];
                if (link.Count == 2) segment = link.A == segment ? link.B : link.A;
            }
            if (!forward) run.Reverse();
            if (run.Count > 1) paths.Add(new PolyPath([.. run]));
        }
    }
}
