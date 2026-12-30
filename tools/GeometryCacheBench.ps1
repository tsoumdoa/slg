# Warm headless Release microbenchmarks for per-solve geometry caching and safe
# native borrow/copy optimizations. Uses RhinoCore with WindowStyle.NoWindow (no UI).
param(
    [string]$Rhino = 'C:/Program Files/Rhino 8',
    [string]$Bin = "$PSScriptRoot/../Grasshopper/bin/Release/net8.0"
)
$ErrorActionPreference = 'Stop'
if (!$IsWindows -or ![Environment]::Is64BitProcess) { throw 'Use 64-bit PowerShell 7 on Windows.' }
$sys = "$Rhino/System"
$env:PATH = "$sys;$env:PATH"
$refs = @(
    "$sys/netcore/RhinoCommon.dll",
    "$Bin/Slg.Core.dll",
    "$Bin/Slg.Grasshopper.gha"
)
foreach ($f in $refs) { [void][Reflection.Assembly]::LoadFrom($f) }

$code = @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using Rhino.Geometry;

public static class GeometryCacheBench
{
    private static readonly Func<IDisposable> BeginSolve =
        typeof(Slg.Geometry).GetMethod("BeginSolve", BindingFlags.Static | BindingFlags.NonPublic)!
            .CreateDelegate<Func<IDisposable>>();

    private static (double Us, long Bytes) Measure(Action action, int warmup = 10, int iters = 30)
    {
        for (int i = 0; i < warmup; i++) action();
        double[] times = new double[7];
        long bytes = 0;
        for (int r = 0; r < times.Length; r++)
        {
            long a = GC.GetAllocatedBytesForCurrentThread();
            long t = Stopwatch.GetTimestamp();
            for (int i = 0; i < iters; i++) action();
            times[r] = Stopwatch.GetElapsedTime(t).TotalMicroseconds / iters;
            bytes += GC.GetAllocatedBytesForCurrentThread() - a;
        }
        Array.Sort(times);
        return (times[times.Length / 2], bytes / (times.Length * iters));
    }

    private static void Compare(string name, Action uncached, Action cached, int warmup = 8, int iters = 25)
    {
        var u = Measure(uncached, warmup, iters);
        var c = Measure(cached, warmup, iters);
        double speedup = u.Us / Math.Max(c.Us, 0.001);
        Console.WriteLine("{0,-46} | uncached: {1,9:F1} us ({2,7} B) | cached: {3,9:F1} us ({4,7} B) | {5,5:F2}x",
            name, u.Us, u.Bytes, c.Us, c.Bytes, speedup);
    }

    public static void Run(string facePickerSource)
    {
        var lib = Slg.Geometry.Library(1000);
        var facePicker = Slg.Script.Compile(facePickerSource);

        // 1. Multi-face Brep (16-sided filleted prism -> 34 faces)
        var polyPts = new List<Point3d>();
        for (int i = 0; i < 16; i++)
        {
            double ang = Math.Tau * i / 16;
            double rad = (i % 2 == 0) ? 2000 : 1400;
            polyPts.Add(new Point3d(rad * Math.Cos(ang), rad * Math.Sin(ang), 0));
        }
        polyPts.Add(polyPts[0]);
        using var starCurve = new PolylineCurve(polyPts);
        using var starWall = Surface.CreateExtrusion(starCurve, new Vector3d(0, 0, 3000));
        using var starBrep = starWall.ToBrep().CapPlanarHoles(0.01);
        starBrep.Faces.SplitKinkyFaces();

        var fpBrepInputs = new Dictionary<string, object>
        {
            ["geometry"] = starBrep,
            ["minArea"] = 1.0,
            ["minZ"] = -1.0
        };
        Compare("face-picker.slg (18-face Brep)",
            () => facePicker.RunOutputs(fpBrepInputs, lib),
            () => { using var s = BeginSolve(); facePicker.RunOutputs(fpBrepInputs, lib); },
            warmup: 5, iters: 15);

        // 2. Multi-face Mesh (10x10 grid = 100 quad faces)
        using var gridMesh = new Mesh();
        gridMesh.Vertices.UseDoublePrecisionVertices = true;
        const int n = 10;
        for (int y = 0; y <= n; y++)
            for (int x = 0; x <= n; x++)
                gridMesh.Vertices.Add(x * 1000.0, y * 1000.0, Math.Sin(x * 0.5) * 400.0);
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                int i0 = y * (n + 1) + x;
                gridMesh.Faces.AddFace(i0, i0 + 1, i0 + n + 2, i0 + n + 1);
            }
        gridMesh.RebuildNormals();

        var fpMeshInputs = new Dictionary<string, object>
        {
            ["geometry"] = gridMesh,
            ["minArea"] = 0.5,
            ["minZ"] = 0.5
        };
        Compare("face-picker.slg (100-face Mesh)",
            () => facePicker.RunOutputs(fpMeshInputs, lib),
            () => { using var s = BeginSolve(); facePicker.RunOutputs(fpMeshInputs, lib); },
            warmup: 4, iters: 10);

        // 3. Repeated queries on a single Brep (area/volume/bounds/bounds_all)
        var brepQuery = Slg.Script.Compile(@"
p = rotate(world_xy, 30deg)
a = b.area + b.area + b.area
v = b.volume + b.volume + b.volume
w = bounds(b).width + bounds_all([b]).width + bounds(b, p).width + bounds_all([b], p).width
a + v + w
");
        var bIn = new Dictionary<string, object> { ["b"] = starBrep };
        Compare("Repeated Brep area+vol+bounds (3-4x each)",
            () => brepQuery.Run(bIn, lib),
            () => { using var s = BeginSolve(); brepQuery.Run(bIn, lib); },
            warmup: 10, iters: 40);

        // 4. Trimmed BrepFace closest_point x50 + area x3 + normal x3
        using var cOuter = new ArcCurve(new Circle(5.0));
        using var cInner = new ArcCurve(new Circle(2.0));
        using var ring = Brep.CreatePlanarBreps(new Curve[] { cOuter, cInner }, 0.001)[0];
        var pts = new object[50];
        for (int i = 0; i < pts.Length; i++)
            pts[i] = new Point3d(Math.Cos(i * 0.2) * 3.5, Math.Sin(i * 0.2) * 3.5, 1.0);
        var trimmedQuery = Slg.Script.Compile(@"
hits = closest_point(rf, pts)
rf.area + rf.area + rf.area + rf.normal.z + rf.normal.z + len(hits)
");
        var rfIn = new Dictionary<string, object> { ["rf"] = ring.Faces[0], ["pts"] = pts };
        Compare("Trimmed BrepFace closest_point(50)+area+nrm",
            () => trimmedQuery.Run(rfIn, lib),
            () => { using var s = BeginSolve(); trimmedQuery.Run(rfIn, lib); },
            warmup: 5, iters: 20);

        // 5. Mesh missing precomputed normals: .normals + .face_normals repeated
        using var noNormalMesh = gridMesh.DuplicateMesh();
        noNormalMesh.Normals.Clear();
        noNormalMesh.FaceNormals.Clear();
        var meshNrmQuery = Slg.Script.Compile("len(m.normals) + len(m.normals) + len(m.face_normals) + len(m.face_normals)");
        var mnIn = new Dictionary<string, object> { ["m"] = noNormalMesh };
        Compare("Mesh missing normals (.normals/.face_normals)",
            () => meshNrmQuery.Run(mnIn, lib),
            () => { using var s = BeginSolve(); meshNrmQuery.Run(mnIn, lib); },
            warmup: 8, iters: 40);

        // 6. Curve length + closed + divide_length repeated
        var curveQuery = Slg.Script.Compile("step = c.length / 20; [c.length, c.length, c.closed, len(divide_length(c, step))]");
        var cIn = new Dictionary<string, object> { ["c"] = starCurve };
        Compare("Curve length(3x)+closed+divide_length",
            () => curveQuery.Run(cIn, lib),
            () => { using var s = BeginSolve(); curveQuery.Run(cIn, lib); },
            warmup: 10, iters: 40);

        // 7. Pure-managed Ellipse.length & Arc closest_point (100 calls)
        var analyticScript = Slg.Script.Compile("a = arc(5, 120deg); pts = map(range(50), i -> point(i - 25, 10, 2)); sum(closest_point(a, pts).x) + ellipse(10, 3).length");
        var anRes = Measure(() => analyticScript.Run(null, lib), 20, 100);
        Console.WriteLine("{0,-46} | {1,9:F1} us ({2,7} B/op) [zero native alloc]",
            "Analytic Arc closest_point(50)+Ellipse.length", anRes.Us, anRes.Bytes);
    }
}
'@

Add-Type -TypeDefinition $code -CompilerOptions @('/optimize+','/nowarn:1701,1702') -ReferencedAssemblies ($refs + (Get-ChildItem "$PSHOME/ref/*.dll").FullName)

$core = [Rhino.Runtime.InProcess.RhinoCore]::new(
    [string[]]@('/nosplash', '/notemplate'),
    [Rhino.Runtime.InProcess.WindowStyle]::NoWindow)
try {
    [GeometryCacheBench]::Run([IO.File]::ReadAllText("$PSScriptRoot/../examples/face-picker.slg"))
} finally {
    $core.Dispose()
}
