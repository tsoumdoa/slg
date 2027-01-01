using Rhino.Geometry;

namespace Slg;

/// <summary>Draws the text of an L-system, as in The Algorithmic Beauty of Plants.</summary>
internal static class Turtle
{
    private record struct State(Point3d Place, Vector3d Ahead, Vector3d Left, Vector3d Up, List<Point3d>? Stroke);

    internal static PolyPath[] Draw(string commands, double angle, double step)
    {
        if (!(step > 0)) throw new ArgumentException("step must be positive.");
        var (sin, cos) = Math.SinCos(angle);
        // Quarter turns come back to exactly the same place.
        if (Math.Abs(sin) < 1e-15) sin = 0;
        if (Math.Abs(cos) < 1e-15) cos = 0;
        var strokes = new List<List<Point3d>>();
        var saved = new Stack<State>();
        var now = new State(Point3d.Origin, Vector3d.YAxis, -Vector3d.XAxis, Vector3d.ZAxis, null);
        foreach (char c in commands)
        {
            var (_, ahead, left, up, stroke) = now;
            switch (c)
            {
                case 'F':
                    ExpansionBudget.Reserve(1);
                    if (stroke == null) strokes.Add(now.Stroke = stroke = [now.Place]);
                    stroke.Add(now.Place += ahead * step);
                    break;
                case 'f': now.Place += ahead * step; now.Stroke = null; break;
                case '+': now.Ahead = ahead * cos + left * sin; now.Left = left * cos - ahead * sin; break;
                case '-': now.Ahead = ahead * cos - left * sin; now.Left = left * cos + ahead * sin; break;
                case '&': now.Ahead = ahead * cos - up * sin; now.Up = up * cos + ahead * sin; break;
                case '^': now.Ahead = ahead * cos + up * sin; now.Up = up * cos - ahead * sin; break;
                // Rolling left lowers the left side.
                case '\\': now.Left = left * cos - up * sin; now.Up = up * cos + left * sin; break;
                case '/': now.Left = left * cos + up * sin; now.Up = up * cos - left * sin; break;
                case '|': now.Ahead = -ahead; now.Left = -left; break;
                // A branch is its own stroke, and the stem goes on where it was.
                case '[': saved.Push(now); now.Stroke = null; break;
                case ']': now = saved.Count > 0 ? saved.Pop() : throw new ArgumentException("commands has a ] without a [ before it."); break;
                // Other letters only steer the growth of the text.
            }
        }
        return strokes.Select(points =>
        {
            // Rounding must not leave a closed outline open.
            if (points.Count > 3 && points[0].DistanceTo(points[^1]) < 1e-9 * step) points[^1] = points[0];
            return new PolyPath([.. points]);
        }).ToArray();
    }
}
