using System.Drawing.Drawing2D;
using Rhino.Geometry;

namespace Slg;

/// <summary>A bounded wireframe snapshot. No Rhino objects survive the solve.</summary>
internal sealed class GeometryPreview
{
    private static readonly Color[] Ink =
        [Color.FromArgb(188, 215, 152), Color.FromArgb(243, 183, 109), Color.FromArgb(222, 216, 196)];
    private readonly List<(int Ink, PointF[] Points)> paths = [];
    private readonly float width, height;
    private readonly bool truncated;

    // Stop at either limit, including on large trees containing only data.
    private const int MaxVisits = 2048, MaxPoints = 4096;

    public static GeometryPreview? Create(IReadOnlyDictionary<string, object> outputs)
    {
        var sketch = new Sketch();
        int remaining = outputs.Count;
        foreach (var output in outputs.Values)
            sketch.AddOutput(output, remaining--);
        if (sketch.Paths.Count == 0) return null;
        var result = new GeometryPreview(sketch);
        return result.paths.Count > 0 ? result : null;
    }

    private sealed class Sketch
    {
        internal readonly List<(int Ink, Point3d[] Points)> Paths = [];
        private int visits, points, ink;
        private int visitLimit, pointLimit;
        private bool Full => visits >= visitLimit || points >= pointLimit;
        internal bool Truncated { get; private set; }

        // Share the budget across sockets. Later outputs can use unused capacity.
        internal void AddOutput(object value, int remaining)
        {
            visitLimit = visits + (MaxVisits - visits) / remaining;
            pointLimit = points + (MaxPoints - points) / remaining;
            Add(value);
            Truncated |= Full;
        }

        private void Path(params Point3d[] line)
        {
            if (Full || line.Length == 0 || !line.All(p => p.IsValid)) return;
            if (line.Length > pointLimit - points)
            {
                points = pointLimit;
                return;
            }
            points += line.Length;
            Paths.Add((ink, line));
        }

        private void Sample(Func<double, Point3d> at, int segments = 32)
        {
            if (Full) return;
            var pts = new Point3d[segments + 1];
            for (int i = 0; i <= segments; i++) pts[i] = at((double)i / segments);
            Path(pts);
        }

        private void CurvePath(Curve c)
        {
            var domain = c.Domain;
            Sample(t => c.PointAt(domain.ParameterAt(t)));
        }

        internal void Add(object item, int depth = 0)
        {
            if (Full || depth > 64) return;
            visits++;
            if (item is Tree or object[])
            {
                IEnumerable<object> values = item is Tree tree ? tree.Branches.Values : (object[])item;
                foreach (var entry in values)
                {
                    if (Full) break;
                    Add(entry, depth + 1);
                }
                return;
            }
            try { Geometry(item); }
            // A stale or unsupported input must never invalidate a successful solution.
            catch (Exception ex) when (ex is not OutOfMemoryException) { }
        }

        private void Geometry(object item)
        {
            ink = 0;
            switch (item)
            {
                case Point3d p:
                    ink = 1;
                    Path(p);
                    break;
                case Line l:
                    ink = 2;
                    Path(l.From, l.To);
                    break;
                case Vector3d v:
                    Path(Point3d.Origin, Point3d.Origin + v);
                    ink = 1;
                    Path(Point3d.Origin + v);
                    break;
                case Plane p:
                    // Mark the frame in local coordinates. Axes have unit length.
                    Path(p.Origin, p.Origin + p.XAxis);
                    ink = 1;
                    Path(p.Origin, p.Origin + p.YAxis);
                    ink = 2;
                    Path(p.Origin, p.Origin + p.ZAxis);
                    break;
                case Rectangle3d r:
                    Path(r.Corner(0), r.Corner(1), r.Corner(2), r.Corner(3), r.Corner(0));
                    break;
                case Circle c:
                    Sample(t => c.PointAt(Math.Tau * t));
                    break;
                case Ellipse e:
                    Sample(t => e.Plane.PointAt(e.Radius1 * Math.Cos(Math.Tau * t), e.Radius2 * Math.Sin(Math.Tau * t)));
                    break;
                case Arc a:
                    Sample(t => a.PointAt(a.AngleDomain.ParameterAt(t)));
                    break;
                case Box b:
                    for (int d = 0; d < 2; d++)
                    {
                        Path(b.PointAt(0,0,d), b.PointAt(1,0,d), b.PointAt(1,1,d), b.PointAt(0,1,d), b.PointAt(0,0,d));
                        for (int i = 0; i < 2; i++) Path(b.PointAt(i,d,0), b.PointAt(i,d,1));
                    }
                    break;
                case Cylinder c when c.IsFinite:
                    var low = c.CircleAt(c.Height1);
                    var high = c.CircleAt(c.Height2);
                    Sample(t => low.PointAt(Math.Tau * t));
                    Sample(t => high.PointAt(Math.Tau * t));
                    for (int i = 0; i < 4; i++) Path(low.PointAt(i * Math.PI / 2), high.PointAt(i * Math.PI / 2));
                    break;
                case Sphere s:
                    var frame = s.EquatorialPlane;
                    void Ring(Vector3d a, Vector3d b) => Sample(t => s.Center +
                        s.Radius * (a * Math.Cos(Math.Tau * t) + b * Math.Sin(Math.Tau * t)));
                    Ring(frame.XAxis, frame.YAxis);
                    Ring(frame.YAxis, frame.ZAxis);
                    Ring(frame.ZAxis, frame.XAxis);
                    break;
                case Curve curve:
                    CurvePath(curve);
                    break;
                case Slg.CurvePath curve:
                    var points = curve.Flatten(curve.Length * 1e-3).Points;
                    Path(points.Length <= MaxPoints ? points : points[..MaxPoints]);
                    break;
                case PolyMesh mesh:
                    for (int i = 0; i < mesh.Faces.Length && !Full; i += 4)
                    {
                        Point3d V(int j) => mesh.Vertices[mesh.Faces[i + j]];
                        Path(V(0), V(1), V(2), V(3), V(0));
                    }
                    break;
                case Brep brep:
                    int edgeCount = Math.Min(brep.Edges.Count, MaxPoints / 32);
                    for (int i = 0; i < edgeCount && !Full; i++) CurvePath(brep.Edges[i]);
                    break;
                case Surface surface:
                    var u = surface.Domain(0);
                    var domainV = surface.Domain(1);
                    for (int i = 0; i <= 4; i++)
                    {
                        double t = i / 4d;
                        Sample(f => surface.PointAt(u.ParameterAt(t), domainV.ParameterAt(f)), 16);
                        Sample(f => surface.PointAt(u.ParameterAt(f), domainV.ParameterAt(t)), 16);
                    }
                    break;
                case Mesh mesh:
                    int faceCount = Math.Min(mesh.Faces.Count, MaxPoints / 5 + 1);
                    for (int i = 0; i < faceCount && !Full; i++)
                    {
                        var f = mesh.Faces[i];
                        Point3d V(int j) => mesh.Vertices.Point3dAt(j);
                        Path(V(f.A), V(f.B), V(f.C), V(f.D), V(f.A));
                    }
                    break;
            }
        }
    }

    private GeometryPreview(Sketch sketch)
    {
        truncated = sketch.Truncated;
        var min = sketch.Paths[0].Points[0];
        var max = min;
        foreach (var (_, points) in sketch.Paths)
            foreach (var p in points)
            {
                min = new(Math.Min(min.X, p.X), Math.Min(min.Y, p.Y), Math.Min(min.Z, p.Z));
                max = new(Math.Max(max.X, p.X), Math.Max(max.Y, p.Y), Math.Max(max.Z, p.Z));
            }
        var size = max - min;
        double span = Math.Max(size.X, Math.Max(size.Y, size.Z));
        if (!double.IsFinite(span)) return;
        if (span == 0) span = 1;
        // Normalize in double precision before the GDI+ conversion, including
        // survey coordinates far from the world origin.
        PointF Project(Point3d pt)
        {
            var p = (pt - min) / span;
            double flat = span * 1e-9;
            if (size.Z <= flat) return new((float)p.X, (float)-p.Y);
            if (size.Y <= flat) return new((float)p.X, (float)-p.Z);
            if (size.X <= flat) return new((float)p.Y, (float)-p.Z);
            return new((float)(.8 * p.X + .6 * p.Y), (float)(.3 * p.X - .4 * p.Y - .8660254 * p.Z));
        }
        float left = float.MaxValue, top = float.MaxValue, right = float.MinValue, bottom = float.MinValue;
        foreach (var (ink, line) in sketch.Paths)
        {
            var projected = new PointF[line.Length];
            for (int i = 0; i < line.Length; i++)
            {
                var p = projected[i] = Project(line[i]);
                left = Math.Min(left, p.X);
                right = Math.Max(right, p.X);
                top = Math.Min(top, p.Y);
                bottom = Math.Max(bottom, p.Y);
            }
            paths.Add((ink, projected));
        }
        width = right - left;
        height = bottom - top;
        foreach (var (_, line) in paths)
            for (int i = 0; i < line.Length; i++)
                line[i] = new(line[i].X - left - width / 2, line[i].Y - top - height / 2);
    }

    public void Draw(Graphics g, RectangleF bounds)
    {
        if (bounds.Width < 20 || bounds.Height < 20) return;
        var state = g.Save();
        try
        {
            g.SetClip(bounds, CombineMode.Intersect);
            using var paper = new SolidBrush(Color.FromArgb(29, 28, 25));
            using var dots = new SolidBrush(Ink[1]);
            g.FillRectangle(paper, bounds);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (truncated)
                for (int i = 0; i < 3; i++) g.FillEllipse(dots, bounds.Right - 15 + i * 4, bounds.Bottom - 5, 2, 2);

            float scale = width == 0 && height == 0 ? 1 : Math.Min((bounds.Width - 14) / Math.Max(width, .001f),
                (bounds.Height - 14) / Math.Max(height, .001f));
            g.TranslateTransform(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
            g.ScaleTransform(scale, scale);
            using var pen = new Pen(Ink[0], 1.05f / scale) { LineJoin = LineJoin.Round };
            int previous = 0;
            foreach (var (ink, line) in paths)
            {
                if (line.Length < 2) continue;
                if (previous != ink) pen.Color = Ink[previous = ink];
                g.DrawLines(pen, line);
            }
            float r = 1.9f / scale;
            foreach (var (_, line) in paths)
                if (line.Length == 1) g.FillEllipse(dots, line[0].X - r, line[0].Y - r, 2 * r, 2 * r);
        }
        finally { g.Restore(state); }
    }
}
