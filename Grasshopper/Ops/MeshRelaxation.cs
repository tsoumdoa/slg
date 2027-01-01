using Rhino.Geometry;
using static Slg.SkylineCholesky;

namespace Slg;

/// <summary>
/// Finds the shape in which a net of springs carries a load. A spring pulls with its stretch beyond the
/// length it has in the mesh, and goes slack when it is shorter, like a cable. That makes the energy convex:
/// there is one lowest state, and every step that lowers the energy leads to it.
/// </summary>
internal static class MeshRelaxation
{
    private const int MaxSteps = 20_000;
    // The net is settled when no point is pulled by more than this part of the largest load.
    private const double Balance = 1e-3;

    internal static PolyMesh Relax(PolyMesh mesh, Point3d[] anchors, Vector3d load, double stiffness)
    {
        if (anchors.Length == 0) throw new ArgumentException("relax_mesh needs at least one anchor.");
        if (!(stiffness > 0)) throw new ArgumentException("stiffness must be positive.");
        var mt = mesh.Topology;
        int count = mt.Points.Length;
        if (count == 0) throw new ArgumentException("The mesh has no faces.");
        var (start, neighbors) = mt.Neighbors();

        var anchored = new bool[count];
        foreach (var anchor in anchors)
        {
            int nearest = 0;
            double best = double.MaxValue;
            for (int i = 0; i < count; i++)
            {
                var d = mt.Points[i] - anchor;
                if (d * d < best) (nearest, best) = (i, d * d);
            }
            anchored[nearest] = true;
        }
        RequireAnchors(anchored, start, neighbors);

        // Each vertex carries a third of every triangle around it.
        var forces = new Vector3d[count];
        var (triangles, _) = mesh.Triangles();
        for (int i = 0; i < triangles.Length; i += 3)
        {
            int a = mt.PointOf[triangles[i]], b = mt.PointOf[triangles[i + 1]], c = mt.PointOf[triangles[i + 2]];
            var cross = Vector3d.CrossProduct(mt.Points[b] - mt.Points[a], mt.Points[c] - mt.Points[a]);
            var share = load * (Math.Sqrt(cross * cross) / 6);
            forces[a] += share;
            forces[b] += share;
            forces[c] += share;
        }
        var rest = new double[neighbors.Length];
        for (int i = 0; i < count; i++)
            for (int j = start[i]; j < start[i + 1]; j++) rest[j] = mt.Points[i].DistanceTo(mt.Points[neighbors[j]]);

        return MeshShaping.Moved(mesh, new Net(mt.Points, start, neighbors, rest, anchored, forces, stiffness).Settle());
    }

    /// <summary>Coordinates are stored point by point, so that vectors over the whole net are plain arrays.</summary>
    private sealed class Net
    {
        private readonly int[] start, neighbors;
        private readonly double[] rest, loads;
        private readonly bool[] anchored;
        private readonly SkylineCholesky tight;
        private readonly double[] position;
        private readonly int count;

        internal Net(Point3d[] points, int[] start, int[] neighbors, double[] rest, bool[] anchored, Vector3d[] forces, double stiffness)
        {
            (this.start, this.neighbors, this.rest, this.anchored) = (start, neighbors, rest, anchored);
            count = points.Length;
            position = new double[3 * count];
            loads = new double[3 * count];
            for (int i = 0; i < count; i++)
                for (int k = 0; k < 3; k++)
                {
                    position[3 * i + k] = points[i][k];
                    if (!anchored[i]) loads[3 * i + k] = forces[i][k] / stiffness;
                }
            tight = new SkylineCholesky(start, neighbors, anchored);
        }

        /// <summary>Limited-memory quasi-Newton steps, which begin from the net as if every spring were tight.
        /// Liu, Bouaziz and Kavan, 2017.</summary>
        internal Point3d[] Settle()
        {
            double limit = 0;
            for (int i = 0; i < count; i++) limit = Math.Max(limit, Squared(loads, i));
            limit *= Balance * Balance;
            double[] x = position, force = new double[x.Length], direction = new double[x.Length], trial = new double[x.Length], changed = new double[x.Length];
            var history = new Queue<(double[] Step, double[] Change, double Scale)>();
            Forces(x, force);
            for (int steps = 0; ; steps++)
            {
                double largest = 0;
                for (int i = 0; i < count; i++) largest = Math.Max(largest, Squared(force, i));
                if (largest <= limit) break;
                if (steps == MaxSteps) throw new ArgumentException("The mesh did not come to rest. Use a lower stiffness or a coarser mesh.");
                // The two loops of L-BFGS turn the forces into a direction, with the tight net in the middle.
                force.CopyTo(direction, 0);
                var past = history.ToArray();
                var factors = new double[past.Length];
                for (int i = past.Length - 1; i >= 0; i--)
                    Add(direction, past[i].Change, -(factors[i] = past[i].Scale * Dot(past[i].Step, direction)));
                Solve(direction);
                for (int i = 0; i < past.Length; i++)
                    Add(direction, past[i].Step, factors[i] - past[i].Scale * Dot(past[i].Change, direction));

                // The energy is convex, so its slope along the line tells on which side of the lowest point we are.
                double slope = Dot(force, direction), size = 1, low = 0, high = double.PositiveInfinity;
                for (int tries = 0; tries < 30; tries++)
                {
                    for (int i = 0; i < x.Length; i++) trial[i] = x[i] + size * direction[i];
                    Forces(trial, changed);
                    double ahead = Dot(changed, direction);
                    if (ahead < -0.5 * slope) high = size;
                    else if (ahead > 0.9 * slope) low = size;
                    else break;
                    size = double.IsInfinity(high) ? 4 * size : (low + high) / 2;
                }
                double[] step = new double[x.Length], change = new double[x.Length];
                for (int i = 0; i < x.Length; i++)
                {
                    step[i] = trial[i] - x[i];
                    change[i] = force[i] - changed[i];
                }
                double product = Dot(step, change);
                if (product > 0) history.Enqueue((step, change, 1 / product));
                if (history.Count > 8) history.Dequeue();
                (x, trial) = (trial, x);
                (force, changed) = (changed, force);
            }
            var points = new Point3d[count];
            for (int i = 0; i < count; i++) points[i] = new(x[3 * i], x[3 * i + 1], x[3 * i + 2]);
            return points;
        }

        private static double Squared(double[] v, int i) => v[3 * i] * v[3 * i] + v[3 * i + 1] * v[3 * i + 1] + v[3 * i + 2] * v[3 * i + 2];

        private void Solve(double[] v) => Work.For(3, 40 * count, (from, to) =>
        {
            var one = new double[count];
            for (int k = from; k < to; k++)
            {
                for (int i = 0; i < count; i++) one[i] = v[3 * i + k];
                tight.Solve(one);
                for (int i = 0; i < count; i++) v[3 * i + k] = one[i];
            }
        });

        // What pulls at each point, divided by the stiffness.
        private void Forces(double[] x, double[] force) => Work.For(count, 60, (from, to) =>
        {
            for (int i = from; i < to; i++)
            {
                if (anchored[i]) continue;
                double px = x[3 * i], py = x[3 * i + 1], pz = x[3 * i + 2], fx = loads[3 * i], fy = loads[3 * i + 1], fz = loads[3 * i + 2];
                for (int j = start[i]; j < start[i + 1]; j++)
                {
                    int q = 3 * neighbors[j];
                    double dx = x[q] - px, dy = x[q + 1] - py, dz = x[q + 2] - pz, squared = dx * dx + dy * dy + dz * dz;
                    if (squared <= rest[j] * rest[j]) continue;
                    double pull = 1 - rest[j] / Math.Sqrt(squared);
                    fx += pull * dx;
                    fy += pull * dy;
                    fz += pull * dz;
                }
                (force[3 * i], force[3 * i + 1], force[3 * i + 2]) = (fx, fy, fz);
            }
        });
    }

    private static void RequireAnchors(bool[] anchored, int[] start, int[] neighbors)
    {
        var held = (bool[])anchored.Clone();
        var queue = new Stack<int>();
        for (int i = 0; i < held.Length; i++) if (held[i]) queue.Push(i);
        while (queue.TryPop(out int i))
            for (int j = start[i]; j < start[i + 1]; j++)
                if (!held[neighbors[j]]) { held[neighbors[j]] = true; queue.Push(neighbors[j]); }
        if (Array.IndexOf(held, false) >= 0)
            throw new ArgumentException("A part of the mesh has no anchor, so it would fall. Add a point near it, or weld the mesh.");
    }
}
