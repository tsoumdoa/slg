using Rhino.Geometry;

namespace Slg;

/// <summary>Random fields in space. The functions of plain numbers are in Core.</summary>
internal static class NoiseKit
{
    internal static readonly Op[] All =
    [
        new("noise", "Smooth random waves from -1 to 1, about one unit wide. Divide the point by a size for wider ones.",
            "noise(point(1m, 2m) / 5m)", (Point3d point, int seed = 0) => Noise.Smooth(point.X, point.Y, point.Z, seed)),
        new("fractal_noise", "Noise with finer and finer detail, like clouds or terrain. It stays between -1 and 1, mostly within half of that.",
            "fractal_noise(point(1m, 2m) / 5m)",
            (Point3d point, int octaves = 4, double gain = 0.5, double lacunarity = 2, int seed = 0) =>
            {
                Check(octaves, gain, lacunarity);
                return Noise.Fractal(point.X, point.Y, point.Z, octaves, gain, lacunarity, seed);
            }),
        new("ridged_noise", "Detailed noise with sharp ridges, like mountains or veins. It runs from 0 to 1, with 1 on the ridges.",
            "ridged_noise(point(1m, 2m) / 5m)",
            (Point3d point, int octaves = 4, double gain = 0.5, double lacunarity = 2, int seed = 0) =>
            {
                Check(octaves, gain, lacunarity);
                return Noise.Ridged(point.X, point.Y, point.Z, octaves, gain, lacunarity, seed);
            }),
        new("cell_noise", "The distance to the nearest of many scattered points, one in every unit cube. It looks like cells or cracked earth.",
            "cell_noise(point(1m, 2m) / 5m)", (Point3d point, int seed = 0) => Noise.Cell(point.X, point.Y, point.Z, seed)),
        new("curl_noise", "A swirling direction, at most one unit long, for flow lines that never bunch up or end.",
            "curl_noise(point(1m, 2m) / 5m)",
            (Point3d point, int seed = 0) =>
            {
                var (x, y, z) = Noise.Curl(point.X, point.Y, point.Z, seed);
                return new Vector3d(x, y, z);
            }),
        new("hash", "A random number from 0 to 1 that depends only on the point, for use inside a function.",
            "hash(point(1, 2))", (Point3d point, int seed = 0) => Noise.Hash(point.X, point.Y, point.Z, seed)),
    ];

    private static void Check(int octaves, double gain, double lacunarity)
    {
        if (octaves is < 1 or > 16) throw new ArgumentException("octaves must be between 1 and 16.");
        if (gain < 0) throw new ArgumentException("gain must not be negative.");
        if (!(lacunarity > 0)) throw new ArgumentException("lacunarity must be positive.");
    }
}
