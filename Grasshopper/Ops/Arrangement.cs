using Rhino.Geometry;

namespace Slg;

/// <summary>Cuts outlines where they meet and traces the boundary of any combination of their insides.</summary>
/// <remarks>
/// <para>Corners are rounded to a grid with at least 2^28 steps across the input, about 4e-9 of its size. On whole
/// numbers every test for a side or a crossing is exact, so the result is always a valid set of outlines.</para>
/// <para>Corners closer than a small distance become one and an edge bends through a corner that close. That
/// closes the slivers between shapes that were meant to share an edge. The distance is the model tolerance, but
/// at most a millionth of the size. Corners keep the exact coordinates they came with.</para>
/// </remarks>
internal sealed class Arrangement
{
    private const int HalfRange = 1 << 28;
    private const int MaxRounds = 200;

    // Winding numbers count how often group a and group b turn around a place.
    private struct Edge
    {
        internal int A, B, Source, WindA, WindB;
        internal bool Cut, Fresh;
    }

    private struct Bounds
    {
        internal int X0, X1, Y0, Y1, Edge, FirstStrip, LastStrip;
        internal bool Fresh;
        internal double Reach;
    }

    private readonly record struct Source(Point2d From, Point2d To);
    private sealed record Loop(int[] Ids, Point2d[] Points, double Area);

    private readonly double step, near;
    private readonly int margin, cellShift;
    private readonly Point2d center;

    private int[] vx = new int[256], vy = new int[256], sameBucket = new int[256];
    private Point2d[] position = new Point2d[256];
    private int vertexCount;
    private int[] buckets = Filled(512);

    private Edge[] edges = new Edge[256];
    private int edgeCount;
    private readonly List<Source> sources = [];

    private int[] firstHit = [], nextHit = new int[64], hitVertex = new int[64];
    private int hitCount;

    private int[] from = new int[128], to = new int[128], sourceOf = new int[128], twin = new int[128];
    private int halfCount;

    /// <summary>The number of passes the last arrangement took, for tests.</summary>
    internal int Rounds { get; private set; }

    /// <param name="cuts">Open polylines that divide the area without changing it.</param>
    internal Arrangement(Point2d[][] a, Point2d[][] b, Point2d[][] cuts, double tolerance)
    {
        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        foreach (var group in new[] { a, b, cuts })
            foreach (var outline in group)
                foreach (var p in outline)
                {
                    x0 = Math.Min(x0, p.X); x1 = Math.Max(x1, p.X);
                    y0 = Math.Min(y0, p.Y); y1 = Math.Max(y1, p.Y);
                }
        double size = Math.Max(x1 - x0, y1 - y0);
        if (!(size > 0)) { x0 = y0 = x1 = y1 = 0; size = 1; }
        center = new((x0 + x1) / 2, (y0 + y1) / 2);
        step = Math.ScaleB(1, (int)Math.Ceiling(Math.Log2(size / (2.0 * HalfRange))));
        // Far from the origin the coordinates themselves are coarser than the grid.
        double far = Math.Max(Math.Max(Math.Abs(x0), Math.Abs(x1)), Math.Max(Math.Abs(y0), Math.Abs(y1)));
        double noise = 8 * (Math.BitIncrement(far) - far);
        near = Math.Clamp(Math.Max(Math.Min(tolerance, size * 1e-6), noise) / step, 4, 1 << 20);
        margin = (int)Math.Ceiling(near);
        cellShift = 32 - int.LeadingZeroCount(4 * margin);

        foreach (var outline in a) Add(outline, true, 1, 0);
        foreach (var outline in b) Add(outline, true, 0, 1);
        foreach (var line in cuts) Add(line, false, 0, 0);
        Resolve();
    }

    /// <summary>The outlines around every place the rule accepts, given the winding numbers of a and b. Outer
    /// ones run counterclockwise and each is followed by its holes, which run clockwise.</summary>
    internal Point2d[][] Outlines(Func<int, int, bool> inside)
    {
        Sweep(inside);
        return Arrange(Trace());
    }

    private static int[] Filled(int count)
    {
        var items = new int[count];
        Array.Fill(items, -1);
        return items;
    }

    // ---- Corners

    private void Add(Point2d[] outline, bool closed, int windA, int windB)
    {
        if (outline.Length == 0) return;
        int first = Vertex(outline[0]), previous = first;
        int last = closed ? outline.Length : outline.Length - 1;
        for (int i = 1; i <= last; i++)
        {
            int next = i == outline.Length ? first : Vertex(outline[i]);
            if (next != previous)
            {
                AddEdge(new() { A = previous, B = next, Source = sources.Count, WindA = windA, WindB = windB, Cut = !closed, Fresh = true });
                sources.Add(new(outline[i - 1], outline[i % outline.Length]));
            }
            previous = next;
        }
    }

    private void AddEdge(in Edge edge)
    {
        if (edgeCount == edges.Length) Array.Resize(ref edges, 2 * edgeCount);
        edges[edgeCount++] = edge;
    }

    private int Vertex(Point2d p)
    {
        var (x, y) = Round(p);
        int known = Find(x, y, near);
        return known >= 0 ? known : Create(x, y, p);
    }

    private (int X, int Y) Round(Point2d p) =>
        ((int)Math.Round((p.X - center.X) / step), (int)Math.Round((p.Y - center.Y) / step));

    private int Create(int x, int y, Point2d p)
    {
        if (vertexCount == vx.Length)
        {
            int size = 2 * vertexCount;
            Array.Resize(ref vx, size);
            Array.Resize(ref vy, size);
            Array.Resize(ref sameBucket, size);
            Array.Resize(ref position, size);
            buckets = Filled(2 * size);
            for (int i = 0; i < vertexCount; i++) Link(i);
        }
        vx[vertexCount] = x;
        vy[vertexCount] = y;
        position[vertexCount] = p;
        Link(vertexCount);
        return vertexCount++;
    }

    private void Link(int vertex)
    {
        ref int head = ref buckets[Bucket(vx[vertex] >> cellShift, vy[vertex] >> cellShift)];
        sameBucket[vertex] = head;
        head = vertex;
    }

    private int Bucket(int cellX, int cellY)
    {
        uint hash = (uint)cellX * 0x9E3779B1u ^ (uint)cellY * 0x85EBCA77u;
        return (int)((hash ^ hash >> 15) & (uint)(buckets.Length - 1));
    }

    // The nearest corner within a radius, or -1.
    private int Find(int x, int y, double radius)
    {
        int reach = (int)Math.Ceiling(radius), found = -1;
        double best = radius * radius;
        for (int cx = x - reach >> cellShift; cx <= x + reach >> cellShift; cx++)
            for (int cy = y - reach >> cellShift; cy <= y + reach >> cellShift; cy++)
                for (int v = buckets[Bucket(cx, cy)]; v >= 0; v = sameBucket[v])
                {
                    double dx = (double)vx[v] - x, dy = (double)vy[v] - y, squared = dx * dx + dy * dy;
                    if (squared > best || squared == best && found >= 0) continue;
                    best = squared;
                    found = v;
                }
        return found;
    }

    // Twice the signed area of a triangle. Differences stay below 2^30, so this is exact.
    private long Cross(int a, int b, int c) =>
        ((long)vx[b] - vx[a]) * ((long)vy[c] - vy[a]) - ((long)vy[b] - vy[a]) * ((long)vx[c] - vx[a]);

    // Inside the circle over ab, where both halves are shorter than the whole. So cutting always ends.
    private bool Between(int a, int b, int x, int y) =>
        ((long)vx[a] - x) * ((long)vx[b] - x) + ((long)vy[a] - y) * ((long)vy[b] - y) < 0;

    private bool Between(int a, int b, int v) => Between(a, b, vx[v], vy[v]);

    private long Squared(int a, int b)
    {
        long dx = (long)vx[a] - vx[b], dy = (long)vy[a] - vy[b];
        return dx * dx + dy * dy;
    }

    // ---- Cutting edges until they only meet at corners

    private void Resolve()
    {
        for (Rounds = 1; ; Rounds++)
        {
            if (Rounds > MaxRounds) throw new ArgumentException("These outlines are too tangled to combine. Check for very short edges.");
            hitCount = 0;
            if (firstHit.Length < edgeCount) firstHit = new int[edges.Length];
            Array.Fill(firstHit, -1, 0, edgeCount);
            FindMeetings();
            if (hitCount == 0) return;
            Cut();
        }
    }

    // Compare the edges whose bounds overlap. Level strips over the height separate most of them. Within a strip
    // the edges are in order of their left ends, so each one only looks ahead as far as it reaches.
    private void FindMeetings()
    {
        int count = edgeCount, low = int.MaxValue, high = int.MinValue;
        var keys = new int[count];
        var order = new int[count];
        double climb = 1;
        for (int i = 0; i < count; i++)
        {
            ref var edge = ref edges[i];
            int ay = vy[edge.A], by = vy[edge.B];
            keys[i] = Math.Min(vx[edge.A], vx[edge.B]);
            order[i] = i;
            low = Math.Min(low, Math.Min(ay, by));
            high = Math.Max(high, Math.Max(ay, by));
            climb += Math.Abs((double)ay - by);
        }
        if (count == 0) return;
        Array.Sort(keys, order);
        // With more strips, tall edges would appear in too many of them.
        double height = (double)high - low + margin + 1;
        int strips = (int)Math.Clamp(8 * count * height / climb, 1, Math.Max(1, count / 4));
        double scale = strips / height;

        var bounds = new Bounds[count];
        var start = new int[strips + 1];
        for (int i = 0; i < count; i++)
        {
            ref var edge = ref edges[order[i]];
            ref var e = ref bounds[i];
            int ay = vy[edge.A], by = vy[edge.B];
            e.X0 = keys[i];
            e.X1 = Math.Max(vx[edge.A], vx[edge.B]) + margin;
            e.Y0 = Math.Min(ay, by);
            e.Y1 = Math.Max(ay, by) + margin;
            e.Edge = order[i];
            e.Fresh = edge.Fresh;
            e.Reach = near * Math.Sqrt(Squared(edge.A, edge.B));
            e.FirstStrip = Math.Min(strips - 1, (int)(((double)e.Y0 - low) * scale));
            e.LastStrip = Math.Min(strips - 1, (int)(((double)e.Y1 - low) * scale));
            for (int s = e.FirstStrip; s <= e.LastStrip; s++) start[s + 1]++;
        }
        for (int s = 0; s < strips; s++) start[s + 1] += start[s];
        var members = new int[start[strips]];
        var filled = start.AsSpan(0, strips).ToArray();
        for (int i = 0; i < count; i++)
            for (int s = bounds[i].FirstStrip; s <= bounds[i].LastStrip; s++) members[filled[s]++] = i;
        for (int s = 0; s < strips; s++)
        {
            var strip = members.AsSpan(start[s], start[s + 1] - start[s]);
            for (int i = 0; i < strip.Length; i++)
            {
                ref var e = ref bounds[strip[i]];
                for (int j = i + 1; j < strip.Length; j++)
                {
                    ref var f = ref bounds[strip[j]];
                    if (f.X0 > e.X1) break;
                    if (f.Y1 < e.Y0 || e.Y1 < f.Y0 || !(e.Fresh || f.Fresh)) continue;
                    // Two tall edges share several strips. Compare them in the first.
                    if (Math.Max(e.FirstStrip, f.FirstStrip) == s) Meet(e, f);
                }
            }
        }
    }

    private void Meet(in Bounds e, in Bounds f)
    {
        var p = edges[e.Edge];
        var q = edges[f.Edge];
        long c = Cross(p.A, p.B, q.A), d = Cross(p.A, p.B, q.B);
        if (c > e.Reach && d > e.Reach || c < -e.Reach && d < -e.Reach) return;
        long a = Cross(q.A, q.B, p.A), b = Cross(q.A, q.B, p.B);
        if (a > f.Reach && b > f.Reach || a < -f.Reach && b < -f.Reach) return;

        bool sharesA = p.A == q.A || p.A == q.B, sharesB = p.B == q.A || p.B == q.B, touches = false;
        if (q.A != p.A && q.A != p.B && Math.Abs(c) <= e.Reach && Between(p.A, p.B, q.A)) { Hit(e.Edge, q.A); touches = true; }
        if (q.B != p.A && q.B != p.B && Math.Abs(d) <= e.Reach && Between(p.A, p.B, q.B)) { Hit(e.Edge, q.B); touches = true; }
        if (!sharesA && Math.Abs(a) <= f.Reach && Between(q.A, q.B, p.A)) { Hit(f.Edge, p.A); touches = true; }
        if (!sharesB && Math.Abs(b) <= f.Reach && Between(q.A, q.B, p.B)) { Hit(f.Edge, p.B); touches = true; }
        // A remaining crossing shows up in the next pass.
        if (touches || sharesA || sharesB || c == 0 || d == 0 || a == 0 || b == 0 || c > 0 == d > 0 || a > 0 == b > 0) return;

        double t = a / ((double)a - b);
        double gx = vx[p.A] + t * ((double)vx[p.B] - vx[p.A]), gy = vy[p.A] + t * ((double)vy[p.B] - vy[p.A]);
        // The exact crossing can be a corner that is already there. In narrow places only the one on the grid is safe.
        var exact = CrossingOf(p.Source, q.Source, new(center.X + gx * step, center.Y + gy * step));
        var (x, y) = Round(exact);
        int v = Find(x, y, near);
        if (v >= 0 && !(Between(p.A, p.B, v) && Between(q.A, q.B, v))) v = -1;
        else if (v < 0 && Between(p.A, p.B, x, y) && Between(q.A, q.B, x, y)) v = Create(x, y, exact);
        if (v < 0)
        {
            (x, y) = ((int)Math.Round(gx), (int)Math.Round(gy));
            v = Find(x, y, 0);
            if (v < 0) v = Create(x, y, new(center.X + gx * step, center.Y + gy * step));
        }
        if (v != p.A && v != p.B) Hit(e.Edge, v);
        if (v != q.A && v != q.B) Hit(f.Edge, v);
    }

    // The grid decides how edges connect. The coordinates come from the edges as they were given.
    private Point2d CrossingOf(int first, int second, Point2d onGrid)
    {
        var (a, b) = sources[first];
        var (c, d) = sources[second];
        double ux = b.X - a.X, uy = b.Y - a.Y, vx = d.X - c.X, vy = d.Y - c.Y;
        double t = ((c.X - a.X) * vy - (c.Y - a.Y) * vx) / (ux * vy - uy * vx);
        var exact = new Point2d(a.X + t * ux, a.Y + t * uy);
        // An upright line decides x and a level one y, so neat coordinates stay neat.
        if (vx == 0) exact.X = c.X;
        if (vy == 0) exact.Y = c.Y;
        return Math.Abs(exact.X - onGrid.X) + Math.Abs(exact.Y - onGrid.Y) <= 2 * near * step ? exact : onGrid;
    }

    private void Hit(int edge, int vertex)
    {
        if (hitCount == hitVertex.Length)
        {
            Array.Resize(ref hitVertex, 2 * hitCount);
            Array.Resize(ref nextHit, 2 * hitCount);
        }
        hitVertex[hitCount] = vertex;
        nextHit[hitCount] = firstHit[edge];
        firstHit[edge] = hitCount++;
    }

    private void Cut()
    {
        var along = new double[16];
        var chain = new int[16];
        int known = edgeCount;
        for (int i = 0; i < known; i++)
        {
            edges[i].Fresh = firstHit[i] >= 0;
            if (firstHit[i] < 0) continue;
            var edge = edges[i];
            double dx = (double)vx[edge.B] - vx[edge.A], dy = (double)vy[edge.B] - vy[edge.A];
            int count = 0;
            for (int h = firstHit[i]; h >= 0; h = nextHit[h])
            {
                if (count == chain.Length)
                {
                    Array.Resize(ref chain, 2 * count);
                    Array.Resize(ref along, 2 * count);
                }
                int v = hitVertex[h];
                chain[count] = v;
                along[count++] = ((double)vx[v] - vx[edge.A]) * dx + ((double)vy[v] - vy[edge.A]) * dy;
            }
            if (count > 1) Array.Sort(along, chain, 0, count);
            // Every piece has to be shorter than the edge. On a very short one, go through one corner at a time.
            long length = Squared(edge.A, edge.B);
            int previous = edge.A;
            for (int k = 0; k <= count; k++)
            {
                int next = k == count ? edge.B : chain[k];
                if (Squared(previous, next) >= length) { count = 1; break; }
                previous = next;
            }
            previous = edge.A;
            bool placed = false;
            for (int k = 0; k <= count; k++)
            {
                int next = k == count ? edge.B : chain[k];
                if (next == previous) continue;
                var piece = edge;
                piece.A = previous;
                piece.B = next;
                piece.Fresh = true;
                if (placed) AddEdge(piece); else edges[i] = piece;
                placed = true;
                previous = next;
            }
        }
    }

    // ---- Winding numbers from left to right

    private void Sweep(Func<int, int, bool> inside)
    {
        halfCount = 0;
        var keys = new long[vertexCount];
        var order = new int[vertexCount];
        for (int i = 0; i < vertexCount; i++)
        {
            keys[i] = (long)vx[i] << 32 | (uint)(vy[i] ^ int.MinValue);
            order[i] = i;
        }
        // Point every edge to the right, or up when it is vertical. Then its left side is above it.
        var start = new int[vertexCount + 1];
        for (int i = 0; i < edgeCount; i++)
        {
            ref var e = ref edges[i];
            if (keys[e.A] > keys[e.B]) (e.A, e.B, e.WindA, e.WindB) = (e.B, e.A, -e.WindA, -e.WindB);
            start[e.A + 1]++;
        }
        for (int i = 0; i < vertexCount; i++) start[i + 1] += start[i];
        var starting = new int[edgeCount];
        var filled = new int[vertexCount];
        for (int i = 0; i < edgeCount; i++) starting[start[edges[i].A] + filled[edges[i].A]++] = i;
        Array.Sort(keys, order);

        // The edges the sweep line crosses, from bottom to top, with the winding numbers above each.
        var status = new int[edgeCount];
        var aboveA = new int[edgeCount];
        var aboveB = new int[edgeCount];
        int open = 0;
        foreach (int v in order)
        {
            int low = 0, high = open;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (Cross(edges[status[middle]].A, edges[status[middle]].B, v) > 0) low = middle + 1; else high = middle;
            }
            int ending = low;
            while (ending < open && edges[status[ending]].B == v) ending++;
            var fan = starting.AsSpan(start[v], start[v + 1] - start[v]);
            for (int i = 1; i < fan.Length; i++)
            {
                int e = fan[i], j = i;
                while (j > 0 && Cross(v, edges[e].B, edges[fan[j - 1]].B) > 0) { fan[j] = fan[j - 1]; j--; }
                fan[j] = e;
            }
            int a = low > 0 ? aboveA[status[low - 1]] : 0, b = low > 0 ? aboveB[status[low - 1]] : 0, kept = 0;
            for (int i = 0; i < fan.Length; i++)
            {
                // Edges that lie on each other act as one.
                var edge = edges[fan[i]];
                while (i + 1 < fan.Length && edges[fan[i + 1]].B == edge.B)
                {
                    var same = edges[fan[++i]];
                    edge.WindA += same.WindA;
                    edge.WindB += same.WindB;
                    edge.Cut |= same.Cut;
                }
                bool below = inside(a, b);
                a += edge.WindA;
                b += edge.WindB;
                bool above = inside(a, b);
                if (above != below) AddHalf(above ? edge.A : edge.B, above ? edge.B : edge.A, edge.Source, -1);
                else if (edge.Cut && above)
                {
                    AddHalf(edge.A, edge.B, edge.Source, halfCount + 1);
                    AddHalf(edge.B, edge.A, edge.Source, halfCount - 1);
                }
                if (edge.WindA == 0 && edge.WindB == 0) continue;
                aboveA[fan[i]] = a;
                aboveB[fan[i]] = b;
                fan[kept++] = fan[i];
            }
            int shift = kept - (ending - low);
            if (shift != 0) Array.Copy(status, ending, status, ending + shift, open - ending);
            fan[..kept].CopyTo(status.AsSpan(low));
            open += shift;
        }
    }

    private void AddHalf(int a, int b, int source, int other)
    {
        if (halfCount == from.Length)
        {
            int size = 2 * halfCount;
            Array.Resize(ref from, size);
            Array.Resize(ref to, size);
            Array.Resize(ref sourceOf, size);
            Array.Resize(ref twin, size);
        }
        from[halfCount] = a;
        to[halfCount] = b;
        sourceOf[halfCount] = source;
        twin[halfCount++] = other;
    }

    // ---- Following the inside around every corner

    private List<Loop> Trace()
    {
        var next = Successors();
        // A cut with the same area on both sides divides nothing.
        if (Array.Exists(twin[..halfCount], t => t >= 0))
        {
            var face = Filled(halfCount);
            for (int i = 0; i < halfCount; i++)
                for (int h = i; face[h] < 0; h = next[h]) face[h] = i;
            var renamed = new int[halfCount];
            int kept = 0;
            for (int i = 0; i < halfCount; i++)
                renamed[i] = twin[i] >= 0 && face[i] == face[twin[i]] ? -1 : kept++;
            for (int i = 0; i < halfCount; i++)
            {
                int k = renamed[i];
                if (k < 0) continue;
                (from[k], to[k], sourceOf[k], twin[k]) = (from[i], to[i], sourceOf[i], twin[i] < 0 ? -1 : renamed[twin[i]]);
            }
            halfCount = kept;
            next = Successors();
        }

        var loops = new List<Loop>();
        var used = new bool[halfCount];
        var place = Filled(vertexCount);
        var path = new int[halfCount];
        for (int first = 0; first < halfCount; first++)
        {
            if (used[first]) continue;
            int count = 0, h = first;
            do
            {
                used[h] = true;
                place[from[h]] = count;
                path[count++] = h;
                // Outlines that touch themselves at a corner become separate ones.
                if (place[to[h]] is >= 0 and var back)
                {
                    for (int i = back; i < count; i++) place[from[path[i]]] = -1;
                    if (Close(path.AsSpan(back, count - back)) is { } loop) loops.Add(loop);
                    count = back;
                }
                h = next[h];
            }
            while (h != first);
        }
        return loops;
    }

    // The edge that continues around the same inside: the first one clockwise from where the last came from.
    private int[] Successors()
    {
        var start = new int[vertexCount + 1];
        for (int i = 0; i < halfCount; i++) start[from[i] + 1]++;
        for (int i = 0; i < vertexCount; i++) start[i + 1] += start[i];
        var leaving = new int[halfCount];
        var filled = new int[vertexCount];
        for (int i = 0; i < halfCount; i++) leaving[start[from[i]] + filled[from[i]]++] = i;
        var next = new int[halfCount];
        for (int i = 0; i < halfCount; i++)
        {
            int v = to[i], best = leaving[start[v]];
            for (int k = start[v] + 1; k < start[v + 1]; k++)
                if (Earlier(v, from[i], to[leaving[k]], to[best])) best = leaving[k];
            next[i] = best;
        }
        return next;
    }

    // Turning clockwise around v from a, whether b comes before c.
    private bool Earlier(int v, int a, int b, int c)
    {
        int quarterB = Quarter(b), quarterC = Quarter(c);
        return quarterB != quarterC ? quarterB < quarterC : Cross(v, b, c) < 0;

        int Quarter(int p)
        {
            long side = Cross(v, a, p);
            return side < 0 ? 0 : side > 0 ? 2 : Between(a, p, v) ? 1 : 3;
        }
    }

    private Loop? Close(ReadOnlySpan<int> path)
    {
        if (path.Length < 3) return null;
        var ids = new int[path.Length];
        var corners = new List<Point2d>(path.Length);
        double area = 0, length = 0;
        for (int i = 0; i < ids.Length; i++)
        {
            int h = path[i], before = path[i == 0 ? ^1 : i - 1];
            ids[i] = from[h];
            area += Cross(ids[0], from[h], to[h]);
            length += Math.Sqrt(Squared(from[h], to[h]));
            // Another shape cut this straight edge here.
            if (sourceOf[h] != sourceOf[before] || !Between(from[before], to[h], from[h])) corners.Add(position[from[h]]);
        }
        // Thinner than the distance at which corners meet.
        if (Math.Abs(area) <= near * length) return null;
        var points = Outline.Simplify(corners, 4 * step);
        return points.Length < 3 ? null : new(ids, points, area);
    }

    private Point2d[][] Arrange(List<Loop> loops)
    {
        int outer = loops.Count(l => l.Area > 0);
        if (outer == loops.Count) return loops.Select(l => l.Points).ToArray();
        var holes = new Dictionary<Loop, List<Loop>>();
        var outers = loops.Where(l => l.Area > 0).OrderBy(l => l.Area).ToArray();
        foreach (var hole in loops)
        {
            if (hole.Area > 0) continue;
            var owner = outer == 1 ? outers[0] : Array.Find(outers, o => o.Area > -hole.Area && Surrounds(o.Ids, hole.Ids));
            if (owner == null) continue;
            if (!holes.TryGetValue(owner, out var list)) holes.Add(owner, list = []);
            list.Add(hole);
        }
        var result = new List<Point2d[]>(loops.Count);
        foreach (var loop in loops)
        {
            if (loop.Area < 0) continue;
            result.Add(loop.Points);
            if (holes.TryGetValue(loop, out var inner)) foreach (var hole in inner) result.Add(hole.Points);
        }
        return [.. result];
    }

    // The middle of an edge of the hole never lies on the outline that owns the hole. Doubled, it is a whole number.
    private bool Surrounds(int[] outline, int[] hole)
    {
        long x = (long)vx[hole[0]] + vx[hole[1]], y = (long)vy[hole[0]] + vy[hole[1]];
        bool inside = false;
        for (int i = 0, j = outline.Length - 1; i < outline.Length; j = i++)
        {
            long ax = 2L * vx[outline[j]], ay = 2L * vy[outline[j]], bx = 2L * vx[outline[i]], by = 2L * vy[outline[i]];
            if (Math.Max(ay, by) < y || Math.Min(ay, by) > y) continue;
            long side = (bx - ax) * (y - ay) - (by - ay) * (x - ax);
            if (side == 0 && Math.Min(ax, bx) <= x && x <= Math.Max(ax, bx)) return false;
            if (ay > y != by > y && side > 0 == by > ay) inside = !inside;
        }
        return inside;
    }
}
