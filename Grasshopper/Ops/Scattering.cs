using Rhino.Geometry;

namespace Slg;

/// <summary>Points spread over outlines, boxes and meshes.</summary>
internal static class Scattering
{
    internal static Point3d[] InOutline(PlanarRegion outline, int count, int seed)
    {
        var random = Start(count, seed);
        var rows = new RegionRows(outline);
        var points = new Point3d[count];
        for (int i = 0; i < count; i++)
        {
            var p = rows.Pick(ref random);
            points[i] = outline.At(p.X, p.Y);
        }
        return points;
    }

    internal static Point3d[] InBox(Box box, int count, int seed)
    {
        var random = Start(count, seed);
        var points = new Point3d[count];
        var plane = box.Plane;
        for (int i = 0; i < count; i++)
        {
            double x = random.Next(box.X.T0, box.X.T1), y = random.Next(box.Y.T0, box.Y.T1), z = random.Next(box.Z.T0, box.Z.T1);
            points[i] = plane.Origin + plane.XAxis * x + plane.YAxis * y + plane.ZAxis * z;
        }
        return points;
    }

    internal static Point3d[] OnMesh(PolyMesh mesh, int count, int seed)
    {
        var random = Start(count, seed);
        // Every quad is two triangles. Each entry is the area up to and including that triangle.
        var areas = new double[2 * mesh.FaceCount];
        double total = 0;
        for (int i = 0; i < areas.Length; i++)
        {
            var (a, b, c) = Triangle(i);
            areas[i] = total += Vector3d.CrossProduct(b - a, c - a).Length;
        }
        if (!(total > 0)) throw new ArgumentException("The mesh has no area.");
        var points = new Point3d[count];
        for (int i = 0; i < count; i++)
        {
            int at = Array.BinarySearch(areas, random.Next() * total);
            // Of several equal sums the first belongs to a triangle with an area.
            at = at < 0 ? ~at : at + 1;
            while (at > 0 && (at >= areas.Length || areas[at] == areas[at - 1])) at--;
            var (a, b, c) = Triangle(at);
            double u = random.Next(), v = random.Next();
            if (u + v > 1) (u, v) = (1 - u, 1 - v);
            points[i] = a + (b - a) * u + (c - a) * v;
        }
        return points;

        (Point3d, Point3d, Point3d) Triangle(int index)
        {
            int face = index / 2 * 4, half = index % 2;
            return (mesh.Vertices[mesh.Faces[face]], mesh.Vertices[mesh.Faces[face + 1 + half]], mesh.Vertices[mesh.Faces[face + 2 + half]]);
        }
    }

    private static Rng Start(int count, int seed)
    {
        if (count < 0) throw new ArgumentException("count must not be negative.");
        ExpansionBudget.Check(count);
        return new Rng(seed);
    }

    /// <summary>Random points that keep a distance and leave no room for another one, after Ebeida and others,
    /// "A Simple Algorithm for Maximal Poisson-Disk Sampling in High Dimensions".</summary>
    internal static Point3d[] PoissonDisc(PlanarRegion outline, double distance, int seed)
    {
        if (!(distance > 0)) throw new ArgumentException("distance must be positive.");
        // A cell this small holds one point at most.
        double size = distance / Math.Sqrt(2);
        Point2d min = outline.Min, max = outline.Max;
        double wide = Math.Ceiling((max.X - min.X) / size), high = Math.Ceiling((max.Y - min.Y) / size);
        // No point can claim less than this much area for itself.
        ExpansionBudget.Check((long)Math.Min(1e15, outline.Area / (2 * distance * distance)));
        if (!(wide * high < 50_000_000)) throw new ArgumentException("distance is too small for this outline.");
        int columns = Math.Max(1, (int)wide), rows = Math.Max(1, (int)high);
        // The point in each cell. Nothing is ever close to the NaN in an empty one, and two empty cells around the
        // grid make every neighbor safe to read.
        int stride = columns + 4;
        var taken = new Point2d[stride * (rows + 4)];
        Array.Fill(taken, new(double.NaN, double.NaN));
        var inside = new RegionRows(outline);
        var crossing = Crossing(outline, size, columns, rows);
        var open = new List<(long X, long Y)>();
        for (int y = 0; y < rows; y++)
            for (int x = 0; x < columns; x++)
                if (crossing[y * columns + x] != null || inside.Contains(min.X + (x + 0.5) * size, min.Y + (y + 0.5) * size)) open.Add((x, y));

        var random = new Rng(seed);
        var points = new List<Point2d>();
        double square = distance * distance;
        // Throw once at every open cell, then split those that still have room into four smaller ones.
        // After 20 rounds they are a millionth of the distance wide.
        for (int level = 0, parts = 1; open.Count > 0 && level < 20; level++, parts *= 2)
        {
            double part = size / parts;
            for (int i = open.Count - 1; i >= 0; i--)
            {
                int pick = random.Next(i + 1);
                (open[i], open[pick]) = (open[pick], open[i]);
                var (x, y) = open[i];
                int cell = (int)((y / parts + 2) * stride + x / parts + 2);
                if (!double.IsNaN(taken[cell].X)) continue;
                var p = new Point2d(min.X + (x + random.Next()) * part, min.Y + (y + random.Next()) * part);
                if (crossing[y / parts * columns + x / parts] != null && !inside.Contains(p.X, p.Y) || !IsFree(cell, p)) continue;
                taken[cell] = p;
                points.Add(p);
            }
            var smaller = new List<(long X, long Y)>();
            foreach (var (x, y) in open)
            {
                int cell = (int)((y / parts + 2) * stride + x / parts + 2);
                if (!double.IsNaN(taken[cell].X)) continue;
                var edges = crossing[y / parts * columns + x / parts];
                for (int k = 0; k < 4; k++)
                {
                    long subX = 2 * x + k % 2, subY = 2 * y + k / 2;
                    var middle = new Point2d(min.X + (subX + 0.5) * part / 2, min.Y + (subY + 0.5) * part / 2);
                    if (IsCovered(cell, middle, part / 4)) continue;
                    if (edges != null && !edges.Exists(e => Meets(outline, e, middle, part / 4)) && !inside.Contains(middle.X, middle.Y)) continue;
                    smaller.Add((subX, subY));
                }
            }
            open = smaller;
        }
        return points.Select(p => outline.At(p.X, p.Y)).ToArray();

        bool IsFree(int cell, Point2d p)
        {
            for (int y = -2; y <= 2; y++)
                for (int x = -2; x <= 2; x++)
                {
                    ref var q = ref taken[cell + y * stride + x];
                    if ((q.X - p.X) * (q.X - p.X) + (q.Y - p.Y) * (q.Y - p.Y) < square) return false;
                }
            return true;
        }

        // One point is close to the whole square, so nothing fits there.
        bool IsCovered(int cell, Point2d middle, double half)
        {
            for (int y = -2; y <= 2; y++)
                for (int x = -2; x <= 2; x++)
                {
                    ref var q = ref taken[cell + y * stride + x];
                    double far = Math.Abs(q.X - middle.X) + half, up = Math.Abs(q.Y - middle.Y) + half;
                    if (far * far + up * up < square) return true;
                }
            return false;
        }
    }

    // The edges of an outline by the grid cell they pass through.
    private static List<int>?[] Crossing(PlanarRegion outline, double size, int columns, int rows)
    {
        var found = new List<int>?[columns * rows];
        for (int i = 0; i < outline.Corners.Length; i++)
        {
            Point2d a = outline.Corners[i], b = outline.Corners[(i + 1) % outline.Corners.Length];
            // A little wider than the edge, for points that rounding puts on the other side of a grid line.
            int bottom = Cell(Math.Min(a.Y, b.Y) - outline.Min.Y, -1, rows), top = Cell(Math.Max(a.Y, b.Y) - outline.Min.Y, 1, rows);
            for (int y = bottom; y <= top; y++)
            {
                double left = Math.Min(a.X, b.X), right = Math.Max(a.X, b.X);
                if (a.Y != b.Y)
                {
                    double t = (outline.Min.Y + y * size - a.Y) / (b.Y - a.Y), u = (outline.Min.Y + (y + 1) * size - a.Y) / (b.Y - a.Y);
                    double from = a.X + Math.Clamp(t, 0, 1) * (b.X - a.X), to = a.X + Math.Clamp(u, 0, 1) * (b.X - a.X);
                    (left, right) = (Math.Min(from, to), Math.Max(from, to));
                }
                int last = Cell(right - outline.Min.X, 1, columns);
                for (int x = Cell(left - outline.Min.X, -1, columns); x <= last; x++) (found[y * columns + x] ??= []).Add(i);
            }
        }
        return found;

        int Cell(double offset, int side, int count) => Math.Clamp((int)Math.Floor(offset / size + side * 1e-6), 0, count - 1);
    }

    // Whether an edge comes into a square.
    private static bool Meets(PlanarRegion outline, int edge, Point2d middle, double half)
    {
        half *= 1 + 1e-6;
        Point2d a = outline.Corners[edge], b = outline.Corners[(edge + 1) % outline.Corners.Length];
        if (Math.Min(a.X, b.X) > middle.X + half || Math.Max(a.X, b.X) < middle.X - half
            || Math.Min(a.Y, b.Y) > middle.Y + half || Math.Max(a.Y, b.Y) < middle.Y - half) return false;
        double x = b.X - a.X, y = b.Y - a.Y;
        return Math.Abs(x * (middle.Y - a.Y) - y * (middle.X - a.X)) <= half * (Math.Abs(x) + Math.Abs(y));
    }

    internal static Point3d[][] HexGrid(int rows, int columns, double size)
    {
        if (rows < 0 || columns < 0) throw new ArgumentException("rows and columns must not be negative.");
        if (!(size > 0)) throw new ArgumentException("size must be positive.");
        ExpansionBudget.Check((long)rows * columns);
        double high = Math.Sqrt(3) * size;
        var grid = new Point3d[rows][];
        for (int row = 0; row < rows; row++)
        {
            grid[row] = new Point3d[columns];
            for (int column = 0; column < columns; column++)
                grid[row][column] = new(1.5 * size * column, high * (row + column % 2 * 0.5), 0);
        }
        return grid;
    }

    /// <summary>Groups of points around their centers (k-means, started with k-means++).</summary>
    internal static Point3d[][] Cluster(Point3d[] points, int count, int seed)
    {
        if (count < 1 || count > points.Length)
            throw new ArgumentException(points.Length == 0 ? "points must not be empty." : $"count must be from 1 to the number of points, which is {points.Length}.");
        var centers = FirstCenters(points, count, seed);
        var group = new int[points.Length];
        for (int step = 0; step < 100; step++)
        {
            var tree = new PointTree(centers);
            int changes = 0;
            Work.For(points.Length, 100, (from, to) =>
            {
                int changed = 0;
                for (int i = from; i < to; i++)
                {
                    int nearest = tree.Nearest(points[i]);
                    if (nearest != group[i]) changed++;
                    group[i] = nearest;
                }
                Interlocked.Add(ref changes, changed);
            });
            if (step > 0 && changes == 0) break;
            var sums = new Vector3d[centers.Length];
            var sizes = new int[centers.Length];
            for (int i = 0; i < points.Length; i++)
            {
                sums[group[i]] += points[i] - centers[group[i]];
                sizes[group[i]]++;
            }
            // A center that lost all of its points starts again at the point that is worst off.
            int Farthest() => Enumerable.Range(0, points.Length).MaxBy(i => (points[i] - centers[group[i]]).SquareLength);
            centers = centers.Select((c, k) => sizes[k] > 0 ? c + sums[k] / sizes[k] : points[Farthest()]).ToArray();
        }
        // In the order in which the list first reaches them.
        return Enumerable.Range(0, points.Length).GroupBy(i => group[i], i => points[i]).Select(g => g.ToArray()).ToArray();
    }

    // Each further center is a point far from the ones before it, more likely the farther it is.
    private static Point3d[] FirstCenters(Point3d[] points, int count, int seed)
    {
        var random = new Rng(seed);
        var centers = new List<Point3d> { points[random.Next(points.Length)] };
        var squares = new double[points.Length];
        Array.Fill(squares, double.PositiveInfinity);
        while (centers.Count < count)
        {
            var last = centers[^1];
            Work.For(points.Length, 10, (from, to) =>
            {
                for (int i = from; i < to; i++) squares[i] = Math.Min(squares[i], (points[i] - last).SquareLength);
            });
            double total = 0;
            foreach (double square in squares) total += square;
            // Every point already is a center.
            if (total == 0) break;
            double target = random.Next() * total;
            int pick = -1;
            for (int i = 0; i < squares.Length; i++)
            {
                if (squares[i] == 0) continue;
                pick = i;
                if ((target -= squares[i]) < 0) break;
            }
            centers.Add(points[pick]);
        }
        return [.. centers];
    }
}
