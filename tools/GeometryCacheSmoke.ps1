# Headless verification for per-solve geometry query caching and safe native
# borrow/copy optimizations. Default mode runs managed checks only; pass -Native
# inside an initialized RhinoCore process, or -SpawnNative to run headless RhinoCore.
param(
    [string]$Rhino = 'C:/Program Files/Rhino 8',
    [string]$Bin = "$PSScriptRoot/../Grasshopper/bin/Release/net8.0",
    [switch]$Native,
    [switch]$SpawnNative
)
$ErrorActionPreference = 'Stop'

if ($SpawnNative) {
    $sys = "$Rhino/System"
    $env:PATH = "$sys;$env:PATH"
    [void][Reflection.Assembly]::LoadFrom("$sys/netcore/RhinoCommon.dll")
    $core = [Rhino.Runtime.InProcess.RhinoCore]::new(
        [string[]]@('/nosplash', '/notemplate'),
        [Rhino.Runtime.InProcess.WindowStyle]::NoWindow)
    try {
        & $PSCommandPath -Rhino $Rhino -Bin $Bin -Native
    } finally {
        $core.Dispose()
    }
    return
}

foreach ($file in "$Rhino/System/RhinoCommon.dll", "$Bin/Slg.Core.dll", "$Bin/Slg.Grasshopper.gha") {
    if ($file -like '*/RhinoCommon.dll' -and ('Rhino.RhinoApp' -as [type])) { continue }
    [void][Reflection.Assembly]::LoadFrom($file)
}

$beginSolve = [Slg.Geometry].GetMethod('BeginSolve', [Reflection.BindingFlags]'Static,NonPublic')
if ($null -eq $beginSolve) { throw 'Missing internal static IDisposable Geometry.BeginSolve()' }
if ($beginSolve.ReturnType -ne [IDisposable] -or $beginSolve.GetParameters().Length -ne 0) {
    throw "Unexpected Geometry.BeginSolve signature: $beginSolve"
}

$cacheType = [Slg.Geometry].Assembly.GetType('Slg.GeometrySolveCache', $true)
$currentProp = $cacheType.GetProperty('Current', [Reflection.BindingFlags]'Static,NonPublic')
$hitsProp = $cacheType.GetProperty('Hits', [Reflection.BindingFlags]'Instance,NonPublic')
$missesProp = $cacheType.GetProperty('Misses', [Reflection.BindingFlags]'Instance,NonPublic')
$ownedProp = $cacheType.GetProperty('OwnedTemporaryCount', [Reflection.BindingFlags]'Instance,NonPublic')

function Get-CurrentCache { $currentProp.GetValue($null) }
function Get-Hits($c) { [int]$hitsProp.GetValue($c) }
function Get-Misses($c) { [int]$missesProp.GetValue($c) }
function Get-Owned($c) { [int]$ownedProp.GetValue($c) }
function Enter-Solve { [IDisposable]$beginSolve.Invoke($null, $null) }
function Assert-True([bool]$cond, [string]$msg) { if (!$cond) { throw "Assertion failed: $msg" } }
function Assert-Close([double]$actual, [double]$expected, [double]$tol, [string]$msg) {
    if (![double]::IsFinite($actual) -or [Math]::Abs($actual - $expected) -gt $tol) {
        throw "Assertion failed ($msg): expected $expected, got $actual"
    }
}

$lib = [Slg.Geometry]::Library(1000)

# 1. Lifecycle, idempotent dispose, nesting, out-of-order dispose, thread isolation
Assert-True ($null -eq (Get-CurrentCache)) 'Cache must be null outside BeginSolve'
$s1 = Enter-Solve
$c1 = Get-CurrentCache
Assert-True ($null -ne $c1) 'Cache must be active inside BeginSolve'
$s2 = Enter-Solve
$c2 = Get-CurrentCache
Assert-True ($null -ne $c2 -and ![object]::ReferenceEquals($c1, $c2)) 'Nested BeginSolve must push isolated cache'
$s2.Dispose()
$s2.Dispose() # idempotent
Assert-True ([object]::ReferenceEquals((Get-CurrentCache), $c1)) 'Disposing nested solve must restore outer cache'
$s1.Dispose()
$s1.Dispose() # idempotent
Assert-True ($null -eq (Get-CurrentCache)) 'Disposing top-level solve must clear current cache'

# Out-of-order disposal safety
$outer = Enter-Solve
$inner = Enter-Solve
$innerCache = Get-CurrentCache
$outer.Dispose()
Assert-True ([object]::ReferenceEquals((Get-CurrentCache), $innerCache)) 'Disposing outer early must not clobber inner'
$inner.Dispose()
Assert-True ($null -eq (Get-CurrentCache)) 'Disposing inner must not restore already-disposed outer'

$rootScope = Enter-Solve
$rootCache = Get-CurrentCache
$middle = Enter-Solve
$leaf = Enter-Solve
$middle.Dispose()
$leaf.Dispose()
Assert-True ([object]::ReferenceEquals((Get-CurrentCache), $rootCache)) 'Restore nearest active ancestor'
$rootScope.Dispose()

# Thread isolation and weak-key GC helper in compiled C# (no PS runspace/frame pinning)
if (-not ('SlgGeometryCacheTestHelper' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

public static class SlgGeometryCacheTestHelper
{
    public static bool VerifyThreadIsolation(MethodInfo beginSolve, PropertyInfo currentProp)
    {
        return Task.Run(() =>
        {
            if (currentProp.GetValue(null) != null) return false;
            using var scope = (IDisposable)beginSolve.Invoke(null, null)!;
            return currentProp.GetValue(null) != null;
        }).GetAwaiter().GetResult();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static WeakReference CreateAndQueryTemp(Func<object> makeTemp, Func<object, double> queryArea)
    {
        var temp = makeTemp();
        var area = queryArea(temp);
        if (Math.Abs(area - 6.0) > 1e-6) throw new Exception("Unexpected temp area " + area);
        return new WeakReference(temp);
    }
}
'@
}

# Thread isolation
$outerThread = Enter-Solve
try {
    Assert-True ([SlgGeometryCacheTestHelper]::VerifyThreadIsolation($beginSolve, $currentProp)) 'Other thread must have independent ThreadStatic cache'
    Assert-True ($null -ne (Get-CurrentCache)) 'Main thread cache must remain active'
} finally {
    $outerThread.Dispose()
}

# 2. Pure-managed Ellipse.length (AGM) and Arc closest_point
$eCircle = [Slg.Script]::Compile('ellipse(5, 5).length').Run($null, $lib)
Assert-Close $eCircle (10 * [Math]::PI) 1e-12 'Ellipse(5,5) length'
$e32 = [Slg.Script]::Compile('ellipse(3, 2).length').Run($null, $lib)
Assert-Close $e32 15.86543958929059 1e-11 'Ellipse(3,2) length'
$arcHit = [Slg.Script]::Compile('a = arc(5, 90deg); [closest_point(a, point(10, 10, 4)).x, closest_point(a, point(-5, 1, 0)).y, closest_point(a, point(1, -5, 0)).x, closest_point(a, point(0, 0, 3)).x]').Run($null, $lib)
Assert-Close $arcHit[0] (5 / [Math]::Sqrt(2)) 1e-11 'Arc interior closest_point'
Assert-Close $arcHit[1] 5 1e-11 'Arc end closest_point'
Assert-Close $arcHit[2] 5 1e-11 'Arc start closest_point'
Assert-Close $arcHit[3] 5 1e-11 'Arc center closest_point'

Write-Output 'Managed BeginSolve lifecycle, thread isolation, AGM ellipse length and analytic arc closest_point passed'
if (!$Native) { return }

# 3. Native parity for Arc closest_point and Ellipse length
foreach ($pair in @(@(3,2), @(10,1), @(25,4))) {
    $e = [Rhino.Geometry.Ellipse]::new([Rhino.Geometry.Plane]::WorldXY, [double]$pair[0], [double]$pair[1])
    $nc = $e.ToNurbsCurve()
    try {
        $refLen = $nc.GetLength()
        $slgLen = [Slg.Script]::Compile("ellipse($($pair[0]), $($pair[1])).length").Run($null, $lib)
        Assert-True ([Math]::Abs($slgLen - $refLen) / $refLen -lt 1e-8) "Ellipse($($pair[0]),$($pair[1])) parity"
    } finally { $nc.Dispose() }
}
$rotPlane = [Rhino.Geometry.Plane]::new([Rhino.Geometry.Point3d]::new(3, -2, 4), [Rhino.Geometry.Vector3d]::new(1, 1, 0), [Rhino.Geometry.Vector3d]::new(0, 0, 1))
$testArc = [Rhino.Geometry.Arc]::new($rotPlane, 4.5, 2.1)
$testArcCurve = [Rhino.Geometry.ArcCurve]::new($testArc)
try {
    $inputs = [Collections.Generic.Dictionary[string,object]]::new()
    $inputs['a'] = $testArc
    $cpScript = [Slg.Script]::Compile('closest_point(a, p)')
    foreach ($pt in @(
        [Rhino.Geometry.Point3d]::new(10, 10, 10),
        [Rhino.Geometry.Point3d]::new(-10, -10, 10),
        [Rhino.Geometry.Point3d]::new(3, -2, 4),
        [Rhino.Geometry.Point3d]::new(0, 0, 0),
        [Rhino.Geometry.Point3d]::new(3, 5, -7)
    )) {
        $inputs['p'] = $pt
        $actualPt = $cpScript.Run($inputs, $lib)
        $t = 0.0
        [void]$testArcCurve.ClosestPoint($pt, [ref]$t)
        $expectedPt = $testArcCurve.PointAt($t)
        Assert-True ($actualPt.DistanceTo($expectedPt) -lt 1e-11) "Arc closest_point parity at $pt"
    }
} finally { $testArcCurve.Dispose() }

# 4. Cache hits on Brep, Surface, Curve, Mesh and face-picker parity
$brep = [Rhino.Geometry.Brep]::CreateFromBox([Rhino.Geometry.Box]::new(
    [Rhino.Geometry.Plane]::WorldXY,
    [Rhino.Geometry.Interval]::new(0, 2),
    [Rhino.Geometry.Interval]::new(0, 3),
    [Rhino.Geometry.Interval]::new(0, 4)))
$mesh = [Rhino.Geometry.Mesh]::new()
$mesh.Vertices.UseDoublePrecisionVertices = $true
[void]$mesh.Vertices.Add(0, 0, 0); [void]$mesh.Vertices.Add(3, 0, 0)
[void]$mesh.Vertices.Add(3, 2, 0); [void]$mesh.Vertices.Add(0, 2, 0)
[void]$mesh.Faces.AddFace(0, 1, 2, 3) # deliberately no normals computed
$polyCurve = [Rhino.Geometry.PolylineCurve]::new([Rhino.Geometry.Point3d[]]@(
    [Rhino.Geometry.Point3d]::new(0, 0, 0),
    [Rhino.Geometry.Point3d]::new(4, 0, 0),
    [Rhino.Geometry.Point3d]::new(4, 3, 0),
    [Rhino.Geometry.Point3d]::new(0, 3, 0),
    [Rhino.Geometry.Point3d]::new(0, 0, 0)))
$cOuter = [Rhino.Geometry.ArcCurve]::new([Rhino.Geometry.Circle]::new(5.0))
$cInner = [Rhino.Geometry.ArcCurve]::new([Rhino.Geometry.Circle]::new(2.0))
$ringBrep = [Rhino.Geometry.Brep]::CreatePlanarBreps([Rhino.Geometry.Curve[]]@($cOuter, $cInner), 0.001)[0]

try {
    $inputs = [Collections.Generic.Dictionary[string,object]]::new()
    $inputs['b'] = $brep
    # Use the same borrowed Brep twice and read it again after subtraction.
    foreach ($operation in 'union','intersection') {
        $copy = [Slg.Script]::Compile("first($operation(b,b))").Run($inputs, $lib)
        Assert-True (![object]::ReferenceEquals($copy, $brep)) 'Independent result'
        try { Assert-Close ($copy.GetVolume()) 24 1e-6 "Same-object $operation" } finally { $copy.Dispose() }
    }
    Assert-Close ([Slg.Script]::Compile('len(difference(b,b))').Run($inputs, $lib)) 0 0 'Empty self-difference'
    $reuse = [Slg.Script]::Compile('cut = difference(b, box(point(1,1,1),3,3,4)); [sum(cut.volume), b.volume]').Run($inputs, $lib)
    Assert-Close $reuse[0] 18 1e-6 'Subtraction'
    Assert-Close $reuse[1] 24 1e-6 'Original Brep after subtraction'
    Assert-True ($brep.IsValid -and $brep.IsSolid) 'Borrowed Brep remains valid'
    $inputs['m'] = $mesh
    $inputs['c'] = $polyCurve
    $inputs['rf'] = $ringBrep.Faces[0]
    $inputs['uf'] = $brep.Faces[0]

    # Cache hit verification for all cached query types
    $scope = Enter-Solve
    try {
        $cache = Get-CurrentCache
        $q = [Slg.Script]::Compile(@'
p = rotate(world_xy, 30deg)
[
  b.area, b.area,
  b.volume, b.volume,
  b.solid, b.solid,
  bounds(b).width, bounds_all([b]).width,
  bounds(b, p).width, bounds_all([b], p).width,
  len(b.vertices), len(b.vertices),
  c.length, c.length, c.closed, c.closed, len(divide_length(c, 2)),
  m.area, m.area, m.normal.z, m.normal.z,
  len(m.normals), len(m.normals),
  len(m.face_normals), len(m.face_normals),
  bounds(m).width, bounds_all([m]).width,
  rf.area, rf.area, rf.normal.z, rf.normal.z,
  closest_point(rf, point(0, 0, 0)).x, closest_point(rf, point(6, 0, 0)).x,
  uf.area, uf.area, closest_point(uf, point(1, 1, 10)).z
]
'@).Run($inputs, $lib)
        Assert-Close $q[0] 52 1e-6 'Brep area'
        Assert-Close $q[0] $q[1] 0 'Brep cached area'
        Assert-Close $q[2] 24 1e-6 'Brep volume'
        Assert-Close $q[2] $q[3] 0 'Brep cached volume'
        Assert-True ($q[4] -eq $true -and $q[5] -eq $true) 'Brep solid'
        Assert-Close $q[6] 2 1e-9 'Brep world bounds'
        Assert-Close $q[6] $q[7] 0 'Brep world bounds cached'
        Assert-Close $q[8] $q[9] 0 'Brep rotated bounds cached'
        Assert-Close $q[12] 14 1e-9 'Curve length'
        Assert-Close $q[12] $q[13] 0 'Curve length cached'
        Assert-Close $q[17] 6 1e-6 'Mesh area'
        Assert-Close $q[19] 1 1e-9 'Mesh normal'
        Assert-Close $q[27] (21 * [Math]::PI) 1e-4 'Trimmed BrepFace area'
        Assert-True ((Get-Hits $cache) -ge 15) "Expected >= 15 cache hits, got $(Get-Hits $cache)"
        Assert-True ((Get-Owned $cache) -eq 1) "Expected 1 cache-owned trimmed face patch, got $(Get-Owned $cache)"
        Assert-True ($mesh.Normals.Count -eq 0 -and $mesh.FaceNormals.Count -eq 0) 'Mesh without normals must not be mutated'

        # Mutating returned cached array in C# must not poison cache
        $n1 = $lib['.face_normals'].Invoke([object[]]@($mesh))
        $n1[0] = [Rhino.Geometry.Vector3d]::new(99, 99, 99)
        $n2 = $lib['.face_normals'].Invoke([object[]]@($mesh))
        Assert-Close $n2[0].Z 1 1e-9 'Cached .face_normals must be isolated from caller array mutation'

        # Derived/copied geometry within the SAME solve must never hit original's cache
        $derived = [Slg.Script]::Compile(@'
m2 = set_vertex(m, 1, point(6, 0, 0))
m3 = flip_mesh(m)
b2 = move(b, :Z * 10)
b3 = transform(b, scaling(origin, 2))
[m.area, m2.area, m.normal.z, m3.normal.z, bounds(b).center.z, bounds(b2).center.z, b.volume, b3.volume]
'@).Run($inputs, $lib)
        Assert-Close $derived[0] 6 1e-6 'Original mesh area'
        Assert-Close $derived[1] 9 1e-6 'Modified mesh area must not be stale'
        Assert-Close $derived[2] 1 1e-9 'Original mesh normal'
        Assert-Close $derived[3] -1 1e-9 'Flipped mesh normal must not be stale'
        Assert-Close $derived[4] 2 1e-9 'Original brep center'
        Assert-Close $derived[5] 12 1e-9 'Moved brep bounds must not be stale'
        Assert-Close $derived[6] 24 1e-6 'Original brep volume'
        Assert-Close $derived[7] 192 1e-4 'Scaled brep volume must not be stale'
    } finally {
        $scope.Dispose()
    }
    Assert-True ((Get-Owned $cache) -eq 0) 'Cache-owned temporaries must be disposed on BeginSolve.Dispose()'
    Assert-True ($ringBrep.IsValid -and $ringBrep.Faces[0].IsValid) 'Trimmed BrepFace source must stay valid after cache disposal'

    # 5. No stale results across solves when host mutates geometry between solves
    $areaScript = [Slg.Script]::Compile('[m.area, bounds(m).width]')
    $sA = Enter-Solve
    try { $rA = $areaScript.Run($inputs, $lib) } finally { $sA.Dispose() }
    Assert-Close $rA[0] 6 1e-6 'Solve 1 mesh area'
    Assert-Close $rA[1] 3 1e-6 'Solve 1 mesh width'

    # Host mutates mesh in-place between solves
    [void]$mesh.Vertices.SetVertex(1, [Rhino.Geometry.Point3d]::new(6, 0, 0))
    [void]$mesh.Vertices.SetVertex(2, [Rhino.Geometry.Point3d]::new(6, 2, 0))
    $sB = Enter-Solve
    try { $rB = $areaScript.Run($inputs, $lib) } finally { $sB.Dispose() }
    Assert-Close $rB[0] 12 1e-6 'Solve 2 mesh area must reflect mutation'
    Assert-Close $rB[1] 6 1e-6 'Solve 2 mesh width must reflect mutation'

    # Without BeginSolve, mutation is also immediately visible
    [void]$mesh.Vertices.SetVertex(1, [Rhino.Geometry.Point3d]::new(8, 0, 0))
    [void]$mesh.Vertices.SetVertex(2, [Rhino.Geometry.Point3d]::new(8, 2, 0))
    $rC = $areaScript.Run($inputs, $lib)
    Assert-Close $rC[0] 16 1e-6 'Uncached mesh area must reflect mutation'

    # 6. Safe borrow/copy: inputs must never be disposed, aliased or mutated
    $inCurve1 = [Rhino.Geometry.PolylineCurve]::new([Rhino.Geometry.Point3d[]]@(
        [Rhino.Geometry.Point3d]::new(0, 0, 0),
        [Rhino.Geometry.Point3d]::new(10, 0, 0),
        [Rhino.Geometry.Point3d]::new(10, 10, 0),
        [Rhino.Geometry.Point3d]::new(0, 10, 0),
        [Rhino.Geometry.Point3d]::new(0, 0, 0)))
    $inCurve2 = [Rhino.Geometry.LineCurve]::new([Rhino.Geometry.Point3d]::new(0, 0, 0), [Rhino.Geometry.Point3d]::new(5, 0, 0))
    $inCurve3 = [Rhino.Geometry.LineCurve]::new([Rhino.Geometry.Point3d]::new(5, 0, 0), [Rhino.Geometry.Point3d]::new(5, 5, 0))
    $inwardBrep = $brep.DuplicateBrep()
    $inwardBrep.Flip()
    $openCyl = [Rhino.Geometry.Surface]::CreateExtrusion(
        [Rhino.Geometry.ArcCurve]::new([Rhino.Geometry.Circle]::new(2.0)),
        [Rhino.Geometry.Vector3d]::new(0, 0, 4)).ToBrep()
    $rail = [Rhino.Geometry.LineCurve]::new([Rhino.Geometry.Point3d]::new(0, 0, 0), [Rhino.Geometry.Point3d]::new(0, 0, 5))
    try {
        $bInputs = [Collections.Generic.Dictionary[string,object]]::new()
        $bInputs['c1'] = $inCurve1
        $bInputs['c2'] = $inCurve2
        $bInputs['c3'] = $inCurve3
        $bInputs['bOut'] = $brep
        $bInputs['bIn'] = $inwardBrep
        $bInputs['open'] = $openCyl
        $bInputs['rail'] = $rail

        $sBorrow = Enter-Solve
        try {
            $res = [Slg.Script]::Compile(@'
out {
  fil: fillet(c1, 1),
  off: offset(c1, 1),
  jn: join_curves([c2, c3]),
  ext: solid_extrude(c1, :Z * 3),
  pl: planar([c1]),
  lf: loft([c2, move(c2, :Z * 4)]),
  sw: sweep(rail, [c2]),
  capOpen: cap(open),
  capSolid: cap(bOut),
  u: union(bOut, move(bOut, :X * 1)),
  d: difference(bIn, move(bOut, :X * 1))
}
'@).RunOutputs($bInputs, $lib)
            Assert-True (![object]::ReferenceEquals($res['capSolid'], $brep)) 'cap(solidBrep) must not alias input'
            Assert-True (![object]::ReferenceEquals($res['fil'], $inCurve1)) 'fillet must not alias input'
            foreach ($v in $res.Values) {
                if ($v -is [IDisposable]) { $v.Dispose() }
                elseif ($v -is [object[]]) { foreach ($item in $v) { if ($item -is [IDisposable]) { $item.Dispose() } } }
            }
        } finally { $sBorrow.Dispose() }

        Assert-True ($inCurve1.IsValid -and [Math]::Abs($inCurve1.GetLength() - 40) -lt 1e-9) 'Input curve c1 must survive fillet/offset/solid_extrude/planar'
        Assert-True ($inCurve2.IsValid -and $inCurve3.IsValid) 'Input curves c2/c3 must survive join_curves/loft/sweep'
        Assert-True ($rail.IsValid) 'Input rail must survive sweep'
        Assert-True ($brep.IsValid -and $brep.IsSolid) 'Outward input Brep must survive cap/union/difference'
        Assert-True ($inwardBrep.IsValid -and $inwardBrep.SolidOrientation -eq [Rhino.Geometry.BrepSolidOrientation]::Inward) 'Inward input Brep must not be flipped in place'
        Assert-True ($openCyl.IsValid -and !$openCyl.IsSolid) 'Open input Brep must not be mutated or disposed by cap'
    } finally {
        $inCurve1.Dispose(); $inCurve2.Dispose(); $inCurve3.Dispose()
        $inwardBrep.Dispose(); $openCyl.Dispose(); $rail.Dispose()
    }

    # 7. face-picker.slg exact parity (uncached vs BeginSolve cached)
    $facePicker = [Slg.Script]::Compile([IO.File]::ReadAllText("$PSScriptRoot/../examples/face-picker.slg"))
    $fpInputs = [Collections.Generic.Dictionary[string,object]]::new()
    $fpInputs['geometry'] = $brep
    $fpInputs['minArea'] = 0.000005
    $fpInputs['minZ'] = -0.5
    $uncachedOut = $facePicker.RunOutputs($fpInputs, $lib)
    $sFp = Enter-Solve
    try {
        $fpCache = Get-CurrentCache
        $cachedOut = $facePicker.RunOutputs($fpInputs, $lib)
        Assert-True ((Get-Hits $fpCache) -gt 0) "face-picker.slg must record cache hits, got $(Get-Hits $fpCache)"
    } finally { $sFp.Dispose() }
    $uAreas = $uncachedOut['areas'].Branches['0']
    $cAreas = $cachedOut['areas'].Branches['0']
    Assert-True ($uAreas.Length -eq $cAreas.Length -and $uAreas.Length -gt 0) 'face-picker kept count parity'
    for ($i = 0; $i -lt $uAreas.Length; $i++) {
        Assert-Close ([double]$cAreas[$i]) ([double]$uAreas[$i]) 0 "face-picker area[$i] exact parity"
    }
    $uComb = $uncachedOut['combined'].Branches['0'][0]
    $cComb = $cachedOut['combined'].Branches['0'][0]
    Assert-Close $cComb.Volume $uComb.Volume 0 'face-picker combined bounds exact parity'

    # 8. Weak-key GC collectability mid-solve (temporary geometry must not be pinned)
    $sGc = Enter-Solve
    try {
        $areaFn = $lib['.area']
        $weak = [SlgGeometryCacheTestHelper]::CreateAndQueryTemp(
            [Func[object]]{
                [Rhino.Geometry.Brep]::CreateFromBox([Rhino.Geometry.Box]::new(
                    [Rhino.Geometry.Plane]::WorldXY,
                    [Rhino.Geometry.Interval]::new(0, 1),
                    [Rhino.Geometry.Interval]::new(0, 1),
                    [Rhino.Geometry.Interval]::new(0, 1)))
            },
            [Func[object, double]]{ param($x) [double]$areaFn.Invoke([object[]]@($x)) })
        [GC]::Collect(); [GC]::WaitForPendingFinalizers(); [GC]::Collect()
        Assert-True (!$weak.IsAlive) 'Temporary GeometryBase key must remain GC-collectible during BeginSolve'
    } finally { $sGc.Dispose() }
} finally {
    $brep.Dispose(); $mesh.Dispose(); $polyCurve.Dispose()
    $cOuter.Dispose(); $cInner.Dispose(); $ringBrep.Dispose()
}

Write-Output 'Native per-solve geometry caching, isolation, weak-key GC, and safe borrow/copy checks passed'
