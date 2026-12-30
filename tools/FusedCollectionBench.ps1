# Headless Release microbenchmarks for fused SLG collection primitives (Core only, no Rhino/UI).
$ErrorActionPreference = 'Stop'
$root = "$PSScriptRoot/.."
$coreDll = "$root/Core/bin/Release/net8.0/Slg.Core.dll"
if (-not (Test-Path $coreDll)) {
    throw "Build Slg.Core in Release first: dotnet build Core/Slg.Core.csproj -c Release"
}
[void][Reflection.Assembly]::LoadFrom($coreDll)

$code = @"
using System;
using System.Collections.Generic;
using System.Diagnostics;
using Slg;

public static class FusedBench
{
    static (double us, long bytes) Measure(Action action, int n = 80)
    {
        for (int i = 0; i < 40; i++) action();
        double[] times = new double[9];
        long bytes = 0;
        for (int r = 0; r < 9; r++)
        {
            long a = GC.GetAllocatedBytesForCurrentThread();
            long t = Stopwatch.GetTimestamp();
            for (int i = 0; i < n; i++) action();
            times[r] = Stopwatch.GetElapsedTime(t).TotalMicroseconds / n;
            bytes += GC.GetAllocatedBytesForCurrentThread() - a;
        }
        Array.Sort(times);
        return (times[4], bytes / (9L * n));
    }

    static void Compare(string label, Script unfused, Script fused, IReadOnlyDictionary<string, object> inputs, int n = 80)
    {
        var baseResult = Measure(() => unfused.Run(inputs), n);
        var fusedResult = Measure(() => fused.Run(inputs), n);
        double speedup = baseResult.us / fusedResult.us;
        double allocPct = baseResult.bytes == 0 ? 0 : (1.0 - (double)fusedResult.bytes / baseResult.bytes) * 100.0;
        Console.WriteLine("{0,-34} | unfused: {1,7:F1} us, {2,8} B | fused: {3,7:F1} us, {4,8} B | {5,5:F2}x | {6,6:+0.0;-0.0;0.0}% alloc",
            label, baseResult.us, baseResult.bytes, fusedResult.us, fusedResult.bytes, speedup, -allocPct);
    }

    public static void Run()
    {
        var nums = new object[1000];
        var texts = new object[1000];
        for (int i = 0; i < 1000; i++)
        {
            nums[i] = (double)((i * 73 + 17) % 1000 - 500);
            texts[i] = "item_" + ((i * 73 + 17) % 1000).ToString("D4");
        }
        var numInput = new Dictionary<string, object> { ["xs"] = nums };
        var textInput = new Dictionary<string, object> { ["xs"] = texts };

        var branches = new List<KeyValuePair<string, object[]>>(20);
        for (int b = 0; b < 20; b++)
        {
            var row = new object[50];
            for (int i = 0; i < 50; i++) row[i] = (double)((b * 31 + i * 19) % 100 - 50);
            branches.Add(KeyValuePair.Create("0;" + b, row));
        }
        var treeInput = new Dictionary<string, object> { ["t"] = new Tree(branches) };

        Compare("min_by vs sort_by|>first (1k num)",
            Script.Compile("xs |> sort_by(n -> n * n) |> first()"),
            Script.Compile("xs |> min_by(n -> n * n)"),
            numInput, 40);

        Compare("max_by vs sort_by|>last (1k num)",
            Script.Compile("xs |> sort_by(n -> n * n) |> last()"),
            Script.Compile("xs |> max_by(n -> n * n)"),
            numInput, 40);

        Compare("min_by vs sort_by|>first (1k txt)",
            Script.Compile("xs |> sort_by(s -> s) |> first()"),
            Script.Compile("xs |> min_by(s -> s)"),
            textInput, 40);

        Compare("sum_by vs map|>sum (1k num)",
            Script.Compile("xs |> map(n -> n * 2 + 1) |> sum()"),
            Script.Compile("xs |> sum_by(n -> n * 2 + 1)"),
            numInput, 80);

        Compare("tabulate vs range|>map (1k)",
            Script.Compile("range(1000) |> map(i -> i * 2 + 1)"),
            Script.Compile("tabulate(1000, i -> i * 2 + 1)"),
            null, 80);

        Compare("grid vs nested range|>map (40x25)",
            Script.Compile("range(40) |> map(i -> range(25) |> map(j -> i * 100 + j))"),
            Script.Compile("grid(40, 25, (i, j) -> i * 100 + j)"),
            null, 40);

        Compare("grid native vs nested (40x25)",
            Script.Compile("range(40) |> map(i -> range(25) |> map(j -> max(i, j)))"),
            Script.Compile("grid(40, 25, max)"),
            null, 40);

        Compare("filter_map vs filter|>map (50%)",
            Script.Compile("xs |> filter(n -> n > 0) |> map(n -> n * 2 + 1)"),
            Script.Compile("xs |> filter_map(n -> n > 0, n -> n * 2 + 1)"),
            numInput, 60);

        Compare("filter_map vs filter|>map (10%)",
            Script.Compile("xs |> filter(n -> n > 400) |> map(n -> n * 2 + 1)"),
            Script.Compile("xs |> filter_map(n -> n > 400, n -> n * 2 + 1)"),
            numInput, 60);

        var nums5k = new object[5000];
        for (int i = 0; i < 5000; i++) nums5k[i] = (double)((i * 73 + 17) % 1000 - 500);
        var numInput5k = new Dictionary<string, object> { ["xs"] = nums5k };

        Compare("sum_by vs map|>sum (5k num)",
            Script.Compile("xs |> map(n -> n * 2 + 1) |> sum()"),
            Script.Compile("xs |> sum_by(n -> n * 2 + 1)"),
            numInput5k, 30);

        Compare("tabulate vs range|>map (5k)",
            Script.Compile("range(5000) |> map(i -> i * 2 + 1)"),
            Script.Compile("tabulate(5000, i -> i * 2 + 1)"),
            null, 30);

        Compare("filter_map vs filter|>map (5k 50%)",
            Script.Compile("xs |> filter(n -> n > 0) |> map(n -> n * 2 + 1)"),
            Script.Compile("xs |> filter_map(n -> n > 0, n -> n * 2 + 1)"),
            numInput5k, 25);

        Compare("filter_map vs filter|>map (5k 10%)",
            Script.Compile("xs |> filter(n -> n > 400) |> map(n -> n * 2 + 1)"),
            Script.Compile("xs |> filter_map(n -> n > 400, n -> n * 2 + 1)"),
            numInput5k, 25);

        Compare("tree min_by (20x50)",
            Script.Compile("t |> sort_by(n -> n * n) |> first()"),
            Script.Compile("t |> min_by(n -> n * n)"),
            treeInput, 40);

        Compare("tree filter_map (20x50)",
            Script.Compile("t |> filter(n -> n > 0) |> map(n -> n * 2 + 1)"),
            Script.Compile("t |> filter_map(n -> n > 0, n -> n * 2 + 1)"),
            treeInput, 60);
    }
}
"@

Add-Type -TypeDefinition $code -CompilerOptions @('/optimize+','/nowarn:1701,1702') -ReferencedAssemblies (@($coreDll) + (Get-ChildItem "$PSHOME/ref/*.dll").FullName)
[FusedBench]::Run()
