using Rhino.Geometry;

namespace Slg;

/// <summary>Closed meshes of boxes, spheres and cylinders by formula. Neighboring faces share their
/// vertices and all faces point outward.</summary>
internal static class SolidMesh
{
    private const int RoundSides = 32, MaximumSteps = 100_000;

    internal static PolyMesh Box(Box box, double? size)
    {
        SolidMath.Solid(box);
        int nx = Steps(box.X.Length, size), ny = Steps(box.Y.Length, size), nz = Steps(box.Z.Length, size);
        // Full layers of vertices below and above, and a ring for each layer between them.
        long layer = (nx + 1L) * (ny + 1L), ring = 2L * (nx + (long)ny);
        long faceCount = 2 * ((long)nx * ny + (long)ny * nz + (long)nx * nz);
        ExpansionBudget.Reserve(faceCount);
        var vertices = new Point3d[2 * layer + (nz - 1) * ring];
        int top = (int)(layer + (nz - 1) * ring);

        int Index(int i, int j, int k) => k == 0 || k == nz ? (k == 0 ? 0 : top) + j * (nx + 1) + i
            : (int)(layer + (k - 1) * ring) + (j == 0 ? i : i == nx ? nx + j : j == ny ? nx + ny + nx - i : (int)ring - j);
        void Place(int i, int j, int k) => vertices[Index(i, j, k)] =
            SolidMath.At(box, At(box.X, i, nx), At(box.Y, j, ny), At(box.Z, k, nz));

        for (int j = 0; j <= ny; j++)
            for (int i = 0; i <= nx; i++) { Place(i, j, 0); Place(i, j, nz); }
        for (int k = 1; k < nz; k++)
        {
            for (int i = 0; i <= nx; i++) { Place(i, 0, k); Place(i, ny, k); }
            for (int j = 1; j < ny; j++) { Place(0, j, k); Place(nx, j, k); }
        }

        var faces = new Faces((int)faceCount);
        for (int j = 0; j < ny; j++)
            for (int i = 0; i < nx; i++)
            {
                faces.Add(Index(i, j, 0), Index(i, j + 1, 0), Index(i + 1, j + 1, 0), Index(i + 1, j, 0));
                faces.Add(Index(i, j, nz), Index(i + 1, j, nz), Index(i + 1, j + 1, nz), Index(i, j + 1, nz));
            }
        for (int k = 0; k < nz; k++)
        {
            for (int i = 0; i < nx; i++)
            {
                faces.Add(Index(i, 0, k), Index(i + 1, 0, k), Index(i + 1, 0, k + 1), Index(i, 0, k + 1));
                faces.Add(Index(i + 1, ny, k), Index(i, ny, k), Index(i, ny, k + 1), Index(i + 1, ny, k + 1));
            }
            for (int j = 0; j < ny; j++)
            {
                faces.Add(Index(0, j + 1, k), Index(0, j, k), Index(0, j, k + 1), Index(0, j + 1, k + 1));
                faces.Add(Index(nx, j, k), Index(nx, j + 1, k), Index(nx, j + 1, k + 1), Index(nx, j, k + 1));
            }
        }
        return new(vertices, faces.Indices);

        static double At(Interval span, int i, int count) => i == count ? span.T1 : span.T0 + (span.T1 - span.T0) * i / count;
    }

    internal static PolyMesh Sphere(Sphere sphere, double? size)
    {
        int around = Around(sphere.Radius, size), up = Math.Max(3, (around + 1) / 2);
        // Between two poles lie rings of equal angles.
        var rings = new (double Radius, double Height)[up - 1];
        for (int i = 0; i < rings.Length; i++)
        {
            var (sin, cos) = Math.SinCos(Math.PI * (i + 1) / up);
            rings[i] = (sphere.Radius * sin, -sphere.Radius * cos);
        }
        return Turned(sphere.EquatorialPlane, around, rings, -sphere.Radius, sphere.Radius);
    }

    internal static PolyMesh Cylinder(Cylinder cylinder, double? size)
    {
        double radius = SolidMath.Finite(cylinder).Radius;
        double low = Math.Min(cylinder.Height1, cylinder.Height2), high = Math.Max(cylinder.Height1, cylinder.Height2);
        int around = Around(radius, size), up = Steps(high - low, size), across = Steps(radius, size);
        // Out across the lower end, up the side and back in across the upper end.
        var rings = new (double Radius, double Height)[2 * across + up - 1];
        for (int i = 1; i <= across; i++)
        {
            rings[i - 1] = (radius * i / across, low);
            rings[^i] = (radius * i / across, high);
        }
        for (int i = 1; i < up; i++) rings[across - 1 + i] = (radius, low + (high - low) * i / up);
        return Turned(cylinder.BasePlane, around, rings, low, high);
    }

    // A closed surface of revolution from rings between a lower and an upper pole.
    private static PolyMesh Turned(Plane plane, int around, (double Radius, double Height)[] rings, double low, double high)
    {
        ExpansionBudget.Reserve((rings.Length + 1L) * around);
        var turns = new Vector3d[around];
        for (int i = 0; i < around; i++)
        {
            var (sin, cos) = Math.SinCos(Math.Tau * i / around);
            turns[i] = plane.XAxis * cos + plane.YAxis * sin;
        }
        var vertices = new Point3d[rings.Length * around + 2];
        vertices[^2] = plane.Origin + plane.ZAxis * low;
        vertices[^1] = plane.Origin + plane.ZAxis * high;
        for (int r = 0; r < rings.Length; r++)
        {
            var center = plane.Origin + plane.ZAxis * rings[r].Height;
            for (int i = 0; i < around; i++) vertices[r * around + i] = center + turns[i] * rings[r].Radius;
        }
        var faces = new Faces((rings.Length + 1) * around);
        int last = (rings.Length - 1) * around;
        for (int i = 0; i < around; i++)
        {
            int next = (i + 1) % around;
            faces.Add(vertices.Length - 2, next, i, i);
            for (int r = 0; r < last; r += around) faces.Add(r + i, r + next, r + around + next, r + around + i);
            faces.Add(vertices.Length - 1, last + i, last + next, last + next);
        }
        return new(vertices, faces.Indices);
    }

    private static int Steps(double length, double? size) => size is double longest ? Whole(length / longest) : 1;

    // Enough sides that no chord is longer than the size.
    private static int Around(double radius, double? size) => size is not double longest ? RoundSides
        : Math.Max(8, longest < 2 * radius ? Whole(Math.PI / Math.Asin(longest / (2 * radius))) : 0);

    private static int Whole(double steps) => steps <= MaximumSteps ? Math.Max(1, (int)Math.Ceiling(steps - 1e-9))
        : throw new ArgumentException("size is too small for this shape.");

    private struct Faces(int count)
    {
        private int used;
        internal int[] Indices { get; } = new int[4 * count];

        internal void Add(int a, int b, int c, int d)
        {
            Indices[used++] = a;
            Indices[used++] = b;
            Indices[used++] = c;
            Indices[used++] = d;
        }
    }
}
