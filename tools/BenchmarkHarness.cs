// Reproducible headless benchmark harness for SLG.
// Compiled by tools/Performance.ps1 against staged copies of Slg.Core.dll and
// Slg.Grasshopper.gha so shared build outputs are never locked during runs.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Data;
using Grasshopper.Kernel.Special;
using Grasshopper.Kernel.Types;
using Rhino.Geometry;

public sealed class BenchResult
{
    public string Category { get; set; } = "";
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Status { get; set; } = "ok";
    public string MetricKind { get; set; } = "timing";
    public double MedianUs { get; set; }
    public double MinUs { get; set; }
    public double Q1Us { get; set; }
    public double Q3Us { get; set; }
    public double IqrUs { get; set; }
    public double P90Us { get; set; }
    public double MaxUs { get; set; }
    public long AllocBytesPerOp { get; set; }
    public long RetainedBytesPerItem { get; set; }
    public int Iterations { get; set; }
    public int Batches { get; set; }
    public int Warmup { get; set; }
    public string? Note { get; set; }
}

public sealed class BenchDataAccess : IGH_DataAccess
{
    private readonly GH_Component block;
    private readonly string module;
    private readonly GH_Structure<IGH_Goo>?[]? overrides;
    public readonly Dictionary<int, GH_Structure<IGH_Goo>> Published = new Dictionary<int, GH_Structure<IGH_Goo>>();

    public BenchDataAccess(GH_Component block, string module = "", GH_Structure<IGH_Goo>?[]? overrides = null)
    {
        this.block = block;
        this.module = module;
        this.overrides = overrides;
        foreach (var output in block.Params.Output) output.ClearData();
    }

    public bool GetData<T>(int i, ref T value)
    {
        if (block.Params.Input[i].NickName != "lib") throw new NotSupportedException();
        value = (T)(object)module;
        return module.Length > 0;
    }

    public bool GetDataTree<T>(int i, out GH_Structure<T> tree) where T : IGH_Goo
    {
        if (overrides != null && i < overrides.Length && overrides[i] != null)
        {
            tree = (GH_Structure<T>)(object)overrides[i]!;
            return tree.PathCount > 0;
        }
        var input = block.Params.Input[i];
        if (input.VolatileData is GH_Structure<T> local && local.PathCount > 0)
        {
            tree = local;
            return true;
        }
        var source = input.SourceCount == 0 ? input : input.Sources[0];
        if (source.VolatileData is GH_Structure<T> direct)
        {
            tree = direct;
            return tree.PathCount > 0;
        }
        var converted = new GH_Structure<T>();
        var raw = source.VolatileData;
        for (int b = 0; b < raw.PathCount; b++)
        {
            var path = raw.get_Path(b);
            var branch = raw.get_Branch(b);
            if (branch.Count == 0) { converted.EnsurePath(path); continue; }
            foreach (var item in branch) converted.Append((T)item!, path);
        }
        tree = converted;
        return tree.PathCount > 0;
    }

    public bool SetDataTree(int i, IGH_Structure value)
    {
        Published[i] = (GH_Structure<IGH_Goo>)value;
        return block.Params.Output[i].AddVolatileDataTree(value);
    }

    public int Iteration => 0;
    public void IncrementIteration() => throw new NotSupportedException();
    public void DisableGapLogic() => throw new NotSupportedException();
    public void DisableGapLogic(int i) => throw new NotSupportedException();
    public GH_Path ParameterTargetPath(int i) => throw new NotSupportedException();
    public int ParameterTargetIndex(int i) => throw new NotSupportedException();
    public void AbortComponentSolution() => throw new NotSupportedException();
    public List<T> Util_RemoveNullRefs<T>(List<T> x) => throw new NotSupportedException();
    public int Util_CountNullRefs<T>(List<T> x) => throw new NotSupportedException();
    public int Util_CountNonNullRefs<T>(List<T> x) => throw new NotSupportedException();
    public bool Util_EnsureNonNullCount<T>(List<T> x, int n) => throw new NotSupportedException();
    public int Util_FirstNonNullItem<T>(List<T> x) => throw new NotSupportedException();
    public bool SetData(int i, object x) => throw new NotSupportedException();
    public bool SetData(int i, object x, int j) => throw new NotSupportedException();
    public bool SetData(string s, object x) => throw new NotSupportedException();
    public bool SetDataList(int i, IEnumerable x) => throw new NotSupportedException();
    public bool SetDataList(int i, IEnumerable x, int j) => throw new NotSupportedException();
    public bool SetDataList(string s, IEnumerable x) => throw new NotSupportedException();
    public bool SetDataTree(int i, IGH_DataTree x) => throw new NotSupportedException();
    public bool BlitData<Q>(int i, GH_Structure<Q> x, bool b) where Q : IGH_Goo => throw new NotSupportedException();
    public bool GetData<T>(string s, ref T x) => throw new NotSupportedException();
    public bool GetDataList<T>(int i, List<T> x) => throw new NotSupportedException();
    public bool GetDataList<T>(string s, List<T> x) => throw new NotSupportedException();
    public bool GetDataTree<T>(string s, out GH_Structure<T> x) where T : IGH_Goo => throw new NotSupportedException();
}

public static class SlgBenchmarkRunner
{
    private const BindingFlags NonPublicInstance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    private static readonly MethodInfo? ApplySourceMethod =
        typeof(Slg.BlockComponent).GetMethod("ApplySource", NonPublicInstance);
    private static readonly MethodInfo? SolveAtScaleMethod =
        typeof(Slg.BlockComponent).GetMethod("SolveAtScale", NonPublicInstance);
    private static readonly MethodInfo? EditorTypesMethod =
        typeof(Slg.BlockComponent).GetMethod("EditorTypes", NonPublicInstance);

    private static Slg.BlockComponent MakeBlock(string src, bool withLayout = false)
    {
        if (ApplySourceMethod == null) throw new MissingMethodException("Slg.BlockComponent.ApplySource");
        var b = new Slg.BlockComponent();
        b.CreateAttributes();
        ApplySourceMethod.Invoke(b, new object[] { src });
        if (withLayout)
        {
            b.Attributes.Pivot = new PointF(200, 150);
            b.Attributes.PerformLayout();
        }
        return b;
    }

    private static Action<IGH_DataAccess, double> BindSolve(Slg.BlockComponent block)
    {
        if (SolveAtScaleMethod == null) throw new MissingMethodException("Slg.BlockComponent.SolveAtScale");
        return (Action<IGH_DataAccess, double>)SolveAtScaleMethod.CreateDelegate(typeof(Action<IGH_DataAccess, double>), block);
    }

    private static void AssertNoErrors(Slg.BlockComponent block, string context)
    {
        var errors = block.RuntimeMessages(GH_RuntimeMessageLevel.Error);
        if (errors != null && errors.Count > 0)
            throw new InvalidOperationException(context + " produced runtime error: " + string.Join(" | ", errors));
    }

    private static void AttachInputTree(Slg.BlockComponent block, int index, GH_Structure<IGH_Goo> tree)
    {
        var param = block.Params.Input[index];
        param.ClearData();
        param.AddVolatileDataTree(tree);
    }

    private static GH_Structure<IGH_Goo> MakeScalarTree(IGH_Goo item)
    {
        var tree = new GH_Structure<IGH_Goo>();
        tree.Append(item, new GH_Path(0));
        return tree;
    }

    private static GH_Structure<IGH_Goo> MakeFlatListTree(IEnumerable<IGH_Goo> items)
    {
        var tree = new GH_Structure<IGH_Goo>();
        var path = new GH_Path(0);
        foreach (var item in items) tree.Append(item, path);
        return tree;
    }

    private static GH_Structure<IGH_Goo> MakeBranchTree(int branchCount, int itemsPerBranch, Func<int, int, IGH_Goo> make)
    {
        var tree = new GH_Structure<IGH_Goo>();
        for (int b = 0; b < branchCount; b++)
        {
            var path = new GH_Path(0, b);
            for (int i = 0; i < itemsPerBranch; i++)
                tree.Append(make(b, i), path);
        }
        return tree;
    }

    private static GH_NumberSlider MakeSlider(string name, decimal low, decimal high, decimal value, int digits = 0)
    {
        var s = new GH_NumberSlider();
        s.CreateAttributes();
        s.NickName = name;
        s.Slider.DecimalPlaces = digits;
        s.Slider.Minimum = low;
        s.Slider.Maximum = high;
        s.SetSliderValue(value);
        s.ClearData();
        s.CollectData();
        s.ComputeData();
        return s;
    }

    private static Slg.Tree MakeFlatNumericTree(int branchCount, int itemsPerBranch, double scale = 1.0)
    {
        var branches = new List<KeyValuePair<string, object[]>>(branchCount);
        for (int b = 0; b < branchCount; b++)
        {
            var items = new object[itemsPerBranch];
            for (int i = 0; i < itemsPerBranch; i++)
                items[i] = (b * itemsPerBranch + i + 1) * scale;
            branches.Add(new KeyValuePair<string, object[]>("0;" + b.ToString(CultureInfo.InvariantCulture), items));
        }
        return new Slg.Tree(branches);
    }

    private static string FlattenWhitespace(string source)
    {
        var lines = source.Replace("\r\n", "\n").Split('\n');
        var sb = new StringBuilder(source.Length);
        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0) continue;
            sb.Append(trimmed);
            sb.Append('\n');
        }
        return sb.ToString();
    }

    public static string RunAll(
        string rootDir,
        string categoriesCsv,
        int defaultWarmup,
        int defaultBatches,
        bool includeOffscreenCanvas)
    {
        var selected = new HashSet<string>(
            categoriesCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            StringComparer.OrdinalIgnoreCase);
        bool all = selected.Count == 0 || selected.Contains("all");
        bool Want(string cat) => all || selected.Contains(cat);

        var results = new List<BenchResult>();

        void Measure(
            string category,
            string id,
            string title,
            Action action,
            int iterations,
            int warmup = -1,
            int batches = -1,
            Action? validate = null,
            string? note = null)
        {
            if (!Want(category)) return;
            int w = warmup > 0 ? warmup : Math.Min(defaultWarmup, Math.Max(5, iterations * 2));
            int bCount = batches > 0 ? batches : defaultBatches;
            if (bCount < 3) bCount = 3;
            if (bCount % 2 == 0) bCount++;

            try
            {
                if (validate != null) validate();
                for (int i = 0; i < w; i++) action();

                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();

                var times = new double[bCount];
                var allocs = new double[bCount];
                for (int r = 0; r < bCount; r++)
                {
                    long allocBefore = GC.GetAllocatedBytesForCurrentThread();
                    long t0 = Stopwatch.GetTimestamp();
                    for (int i = 0; i < iterations; i++) action();
                    double us = Stopwatch.GetElapsedTime(t0).TotalMicroseconds / iterations;
                    long allocDelta = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
                    times[r] = us;
                    allocs[r] = (double)allocDelta / iterations;
                }

                Array.Sort(times);
                Array.Sort(allocs);
                int mid = bCount / 2;
                double q1 = times[bCount / 4];
                double q3 = times[(bCount * 3) / 4];
                double p90 = times[Math.Min(bCount - 1, (int)Math.Ceiling(bCount * 0.9) - 1)];

                var res = new BenchResult
                {
                    Category = category,
                    Id = id,
                    Title = title,
                    Status = "ok",
                    MetricKind = "timing",
                    MedianUs = Math.Round(times[mid], 3),
                    MinUs = Math.Round(times[0], 3),
                    Q1Us = Math.Round(q1, 3),
                    Q3Us = Math.Round(q3, 3),
                    IqrUs = Math.Round(q3 - q1, 3),
                    P90Us = Math.Round(p90, 3),
                    MaxUs = Math.Round(times[bCount - 1], 3),
                    AllocBytesPerOp = (long)Math.Round(allocs[mid]),
                    Iterations = iterations,
                    Batches = bCount,
                    Warmup = w,
                    Note = note
                };
                results.Add(res);
                Console.WriteLine(
                    "[{0,-8}] {1,-42} {2,10:F2} us (IQR {3,7:F2}) | {4,10:N0} B/op",
                    category, id, res.MedianUs, res.IqrUs, res.AllocBytesPerOp);
            }
            catch (Exception ex)
            {
                var root = ex.GetBaseException();
                bool isSkip = root is DllNotFoundException or MissingMethodException or MissingMemberException or NotSupportedException;
                var res = new BenchResult
                {
                    Category = category,
                    Id = id,
                    Title = title,
                    Status = isSkip ? "skipped" : "error",
                    MetricKind = "timing",
                    Note = root.GetType().Name + ": " + root.Message
                };
                results.Add(res);
                Console.WriteLine(
                    "[{0,-8}] {1,-42} {2,-10} ({3})",
                    category, id, res.Status.ToUpperInvariant(), res.Note);
            }
        }

        string ReadExample(string relPath) => File.ReadAllText(Path.Combine(rootDir, "examples", relPath));

        string faceSrc = ReadExample("face-picker.slg");
        string helixSrc = ReadExample("helix.slg");
        string railsLibSrc = ReadExample(Path.Combine("workshop", "rails.lib.slg"));
        string rackSrc = ReadExample(Path.Combine("workshop", "03-rack.slg"));

        var lib = Slg.Geometry.Library(1000);

        // Optional SolveCache support (present in newer builds; falls back cleanly to uncached RunOutputs on 5944cff baseline).
        var solveCacheType = typeof(Slg.Script).Assembly.GetType("Slg.SolveCache");
        MethodInfo? runOutputsCachedMethod = null;
        if (solveCacheType != null)
        {
            runOutputsCachedMethod = typeof(Slg.Script)
                .GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(m =>
                {
                    if (m.Name != "RunCached" && m.Name != "RunOutputsCached" && m.Name != "RunOutputs") return false;
                    var ps = m.GetParameters();
                    return ps.Length == 3 && ps[2].ParameterType == solveCacheType;
                });
        }
        bool hasSolveCache = solveCacheType != null && runOutputsCachedMethod != null;
        if (solveCacheType != null && !hasSolveCache) throw new MissingMethodException("No supported SolveCache entry point.");
        Func<Slg.Script, Func<IReadOnlyDictionary<string, object>?, IReadOnlyDictionary<string, object>>> MakeCachedRunner = script =>
        {
            if (!hasSolveCache) return inp => script.RunOutputs(inp, lib);
            var cache = Activator.CreateInstance(solveCacheType!)!;
            var argsBuf = new object?[] { null, lib, cache };
            return inp =>
            {
                argsBuf[0] = inp;
                return (IReadOnlyDictionary<string, object>)runOutputsCachedMethod!.Invoke(script, argsBuf)!;
            };
        };
        string cacheNote = hasSolveCache ? "Using Slg.SolveCache" : "SolveCache absent; measured uncached RunOutputs";

        // =====================================================================
        // 1. CORE
        // =====================================================================
        if (Want("core"))
        {
            var scalarScript = Slg.Script.Compile("width * 2");
            var typedScalarScript = Slg.Script.Compile("in { width: Number }; width * 2");
            var scalarInputs = new Dictionary<string, object> { { "width", 42d } };

            Measure("core", "core.library.lookup", "Geometry.Library(1000) cached lookup",
                () => { var _ = Slg.Geometry.Library(1000); }, iterations: 50000);

            Measure("core", "core.compile.scalar", "Compile scalar script",
                () => { var _ = Slg.Script.Compile("width * 2"); }, iterations: 1500);

            Measure("core", "core.compile.face_picker", "Compile face-picker.slg",
                () => { var _ = Slg.Script.Compile(faceSrc); }, iterations: 150);

            Measure("core", "core.compile.rack_module", "Compile 03-rack.slg with rails.lib.slg",
                () => { var _ = Slg.Script.Compile(rackSrc, railsLibSrc); }, iterations: 100);

            Measure("core", "core.eval.scalar_reused_lib", "Eval scalar (reused library)",
                () => { var _ = scalarScript.Run(scalarInputs, lib); }, iterations: 2000,
                validate: () => { if ((double)scalarScript.Run(scalarInputs, lib) != 84d) throw new Exception("Scalar mismatch"); });

            Measure("core", "core.eval.scalar_request_lib", "Eval scalar (request library each run)",
                () => { var _ = scalarScript.Run(scalarInputs, Slg.Geometry.Library(1000)); }, iterations: 2000);

            Measure("core", "core.eval.typed_scalar", "Eval typed scalar (reused library)",
                () => { var _ = typedScalarScript.Run(scalarInputs, lib); }, iterations: 2000);

            var list1000 = new Dictionary<string, object>
            {
                { "width", Enumerable.Range(0, 1000).Select(i => (object)(double)i).ToArray() }
            };
            var list10000 = new Dictionary<string, object>
            {
                { "width", Enumerable.Range(0, 10000).Select(i => (object)(double)i).ToArray() }
            };

            Measure("core", "core.eval.typed_list_1000", "Typed list multiply (1,000 numbers)",
                () => { var _ = typedScalarScript.Run(list1000, lib); }, iterations: 30,
                validate: () => { if (((object[])typedScalarScript.Run(list1000, lib)).Length != 1000) throw new Exception("List1000 mismatch"); });

            Measure("core", "core.eval.untyped_list_1000", "Untyped list multiply (1,000 numbers)",
                () => { var _ = scalarScript.Run(list1000, lib); }, iterations: 30);

            Measure("core", "core.eval.typed_list_10000", "Typed list multiply (10,000 numbers)",
                () => { var _ = typedScalarScript.Run(list10000, lib); }, iterations: 8);

            var pipeScript = Slg.Script.Compile(
                "range(1000) |> map(x -> x * 1.37 + sin(x * 0.1)) |> filter(v -> v > 250) |> sort_by(v -> v % 17)");
            Measure("core", "core.eval.pipeline_map_filter_sort_1000", "Pipeline: range/map/filter/sort_by (1,000)",
                () => { var _ = pipeScript.Run(null, lib); }, iterations: 12,
                validate: () => { if (((object[])pipeScript.Run(null, lib)).Length <= 0) throw new Exception("Empty pipeline"); });

            var numCbScript = Slg.Script.Compile(
                "in { xs: Number }; out { mapped: map(xs, x -> x * 2 + 1), filtered: filter(xs, x -> x > 250), total: fold(xs, 0, (a, b) -> a + b) }");
            var numCbInputs = new Dictionary<string, object>
            {
                { "xs", Enumerable.Range(0, 1000).Select(i => (object)(double)i).ToArray() }
            };
            Measure("core", "core.eval.numeric_callbacks_1000", "Numeric callbacks: map + filter + fold (1,000)",
                () => { var _ = numCbScript.RunOutputs(numCbInputs, lib); }, iterations: 15,
                validate: () => {
                    var o = numCbScript.RunOutputs(numCbInputs, lib);
                    if (Math.Abs((double)o["total"] - 499500d) > 1e-6) throw new Exception("Fold mismatch");
                });

            var accumScript = Slg.Script.Compile(
                "xs = range(1000); out { total: fold(xs, 0, (a, b) -> a + b), running: scan(xs, 0, (a, b) -> a + b), diffs: pairwise(xs, (a, b) -> b - a) }");
            Measure("core", "core.eval.fold_scan_pairwise_1000", "Accumulators: fold + scan + pairwise (1,000)",
                () => { var _ = accumScript.RunOutputs(null, lib); }, iterations: 12);

            var groupScript = Slg.Script.Compile(
                "xs = range(1000) |> map(i -> i % 40); out { uniq: distinct(xs), groups: group_by(xs, v -> v % 10) }");
            Measure("core", "core.eval.distinct_group_by_1000", "Collections: distinct + group_by (1,000)",
                () => { var _ = groupScript.RunOutputs(null, lib); }, iterations: 15);

            var rackScript = Slg.Script.Compile(rackSrc, railsLibSrc);
            var rackBranches = new List<KeyValuePair<string, object[]>>();
            var levelBranches = new List<KeyValuePair<string, object[]>>();
            for (int b = 0; b < 20; b++)
            {
                var wArr = new object[10];
                for (int i = 0; i < 10; i++) wArr[i] = (double)(280 + i * 75);
                rackBranches.Add(new KeyValuePair<string, object[]>("0;" + b.ToString(CultureInfo.InvariantCulture), wArr));
                levelBranches.Add(new KeyValuePair<string, object[]>("0;" + b.ToString(CultureInfo.InvariantCulture), new object[] { b * 400d }));
            }
            var rackInputs = new Dictionary<string, object>
            {
                { "widths", new Slg.Tree(rackBranches) },
                { "levels", new Slg.Tree(levelBranches) }
            };
            Measure("core", "core.eval.rack_module_200_rails", "Module + overload: 03-rack over 20x10 bays",
                () => { var _ = rackScript.RunOutputs(rackInputs, lib); }, iterations: 12,
                validate: () => {
                    var o = rackScript.RunOutputs(rackInputs, lib);
                    if (((Slg.Tree)o["rails"]).Branches.Count != 20) throw new Exception("Rack branch count mismatch");
                });

            var faceCompiled = Slg.Script.Compile(faceSrc);
            Measure("core", "core.input_names.face_picker", "Script.InputNames(lib.Keys) on face-picker",
                () => { var _ = faceCompiled.InputNames(lib.Keys); }, iterations: 250);
        }

        // =====================================================================
        // 2. EDITOR (Pure headless language service, zero GUI)
        // =====================================================================
        if (Want("editor"))
        {
            var faceTypes = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "geometry", "Brep" }, { "minArea", "Number" }, { "minZ", "Number" }
            };
            var helixTypes = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "layers", "Number" }, { "twist", "Number" }, { "waist", "Number" }
            };
            var rackTypes = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "widths", "Tree<Number>" }, { "levels", "Tree<Number>" }
            };
            var railsModuleInfo = new Slg.Editing.ModuleInfo(railsLibSrc);
            string unformattedFace = FlattenWhitespace(faceSrc);
            string unformattedHelix = FlattenWhitespace(helixSrc);
            var faceInputList = new[] { "geometry", "minArea", "minZ" };

            Measure("editor", "editor.analyze_draft.face_picker", "Editing.AnalyzeDraft on face-picker.slg",
                () => { Slg.Editing.AnalyzeDraft(faceSrc, null, faceTypes, out _, out _); }, iterations: 40,
                validate: () => {
                    Slg.Editing.AnalyzeDraft(faceSrc, null, faceTypes, out var hints, out var outputs);
                    if (hints.Length == 0 || outputs.Count == 0) throw new Exception("AnalyzeDraft face-picker empty");
                });

            Measure("editor", "editor.analyze_draft.helix", "Editing.AnalyzeDraft on helix.slg",
                () => { Slg.Editing.AnalyzeDraft(helixSrc, null, helixTypes, out _, out _); }, iterations: 40);

            Measure("editor", "editor.analyze_draft.rack_module", "Editing.AnalyzeDraft on 03-rack + rails.lib",
                () => { Slg.Editing.AnalyzeDraft(rackSrc, railsLibSrc, rackTypes, out _, out _); }, iterations: 30);

            string memberPrefix = faceSrc + "\nordered.";
            Measure("editor", "editor.complete.member_face", "Editing.Complete member suggestions (face-picker)",
                () => { var _ = Slg.Editing.Complete(memberPrefix, null, faceTypes); }, iterations: 40,
                validate: () => {
                    var c = Slg.Editing.Complete(memberPrefix, null, faceTypes);
                    if (c.Length == 0) throw new Exception("No member suggestions");
                });

            string pipePrefix = faceSrc + "\nkept |> ";
            Measure("editor", "editor.complete.pipe_face", "Editing.CompleteWithReceiver pipe (face-picker)",
                () => { Slg.Editing.CompleteWithReceiver(pipePrefix, null, faceTypes, out _, null, out _, out _); }, iterations: 40);

            string topPrefix = helixSrc + "\nf";
            Measure("editor", "editor.complete.top_level_helix", "Editing.Complete identifier prefix (helix)",
                () => { var _ = Slg.Editing.Complete(topPrefix, null, helixTypes); }, iterations: 40);

            string modPrefix = rackSrc + "\nc";
            Measure("editor", "editor.complete.module_overload", "Editing.Complete with ModuleInfo (03-rack)",
                () => { var _ = Slg.Editing.Complete(modPrefix, null, rackTypes, railsModuleInfo); }, iterations: 40,
                validate: () => {
                    var c = Slg.Editing.Complete(modPrefix, null, rackTypes, railsModuleInfo);
                    if (!c.Any(x => x.StartsWith("cut(", StringComparison.Ordinal))) throw new Exception("Missing cut overload");
                });

            Measure("editor", "editor.module_info.build", "Editing.ModuleInfo(rails.lib.slg)",
                () => { var _ = new Slg.Editing.ModuleInfo(railsLibSrc); }, iterations: 50);

            Measure("editor", "editor.signature.pipe_move", "Editing.Signature at move(:Z, ",
                () => { var _ = Slg.Editing.Signature("world_xy |> move(:Z, ", helixTypes); }, iterations: 400,
                validate: () => {
                    var s = Slg.Editing.Signature("world_xy |> move(:Z, ", helixTypes);
                    if (string.IsNullOrEmpty(s)) throw new Exception("Empty signature");
                });

            Measure("editor", "editor.infer_outputs.helix", "Editing.InferOutputs on helix.slg",
                () => { var _ = Slg.Editing.InferOutputs(helixSrc, helixTypes); }, iterations: 50);

            Measure("editor", "editor.format.face_picker", "Editing.Format unformatted face-picker.slg",
                () => { var _ = Slg.Editing.Format(unformattedFace); }, iterations: 80);

            Measure("editor", "editor.format.helix", "Editing.Format unformatted helix.slg",
                () => { var _ = Slg.Editing.Format(unformattedHelix); }, iterations: 80);

            Measure("editor", "editor.port_rename.face_picker", "PortEditing.Change rename input socket",
                () => { var _ = Slg.PortEditing.Change(faceSrc, true, "minArea", "minFaceArea", "0", "", -1, faceInputList); }, iterations: 60,
                validate: () => {
                    var updated = Slg.PortEditing.Change(faceSrc, true, "minArea", "minFaceArea", "0", "", -1, faceInputList);
                    if (!updated.Contains("minFaceArea")) throw new Exception("Port rename failed");
                });

            if (EditorTypesMethod != null)
            {
                var up = MakeBlock("out { a: rec(4, 2), b: circle(2) }");
                var mid = MakeBlock("profile |> move(z)");
                var down = MakeBlock("shape.center");
                mid.Params.Input[0].AddSource(up.Params.Output[0]);
                down.Params.Input[0].AddSource(mid.Params.Output[0]);
                var readTypes = (Func<IReadOnlyDictionary<string, string>>)EditorTypesMethod.CreateDelegate(
                    typeof(Func<IReadOnlyDictionary<string, string>>), down);

                Measure("editor", "editor.wire_hints.chain_3_blocks", "BlockComponent.EditorTypes across 3-block chain",
                    () => { var _ = readTypes(); }, iterations: 300,
                    validate: () => {
                        var h = readTypes();
                        if (!h.TryGetValue("shape", out var t) || t != "Rectangle") throw new Exception("Expected Rectangle wire hint");
                    });
            }
        }

        // =====================================================================
        // 3. GH CONVERSION (Headless BlockComponent.SolveAtScale + GH_Structure)
        // =====================================================================
        if (Want("gh"))
        {
            var litBlock = MakeBlock("42 * 2");
            var litSolve = BindSolve(litBlock);
            Measure("gh", "gh.solve.scalar_literal", "GH SolveAtScale literal (42 * 2)",
                () => litSolve(new BenchDataAccess(litBlock), 1000), iterations: 1200,
                validate: () => {
                    var da = new BenchDataAccess(litBlock);
                    litSolve(da, 1000);
                    AssertNoErrors(litBlock, "scalar_literal");
                });

            var scBlock = MakeBlock("in { width: Number }; width * 2");
            var scSolve = BindSolve(scBlock);
            var scTree = MakeScalarTree(new GH_Number(42));
            AttachInputTree(scBlock, 0, scTree);
            Measure("gh", "gh.solve.scalar_input", "GH SolveAtScale scalar GH_Number input -> output",
                () => scSolve(new BenchDataAccess(scBlock), 1000), iterations: 1200,
                validate: () => {
                    var da = new BenchDataAccess(scBlock);
                    scSolve(da, 1000);
                    AssertNoErrors(scBlock, "scalar_input");
                    if (((GH_Number)da.Published[0].Branches[0][0]).Value != 84d) throw new Exception("GH scalar mismatch");
                });

            var list1000Block = MakeBlock("in { width: Number }; width * 2");
            var list1000Solve = BindSolve(list1000Block);
            AttachInputTree(list1000Block, 0, MakeFlatListTree(Enumerable.Range(0, 1000).Select(i => (IGH_Goo)new GH_Number(i))));
            Measure("gh", "gh.solve.list_1000_numbers", "GH round-trip 1,000 GH_Number items",
                () => list1000Solve(new BenchDataAccess(list1000Block), 1000), iterations: 25,
                validate: () => {
                    var da = new BenchDataAccess(list1000Block);
                    list1000Solve(da, 1000);
                    AssertNoErrors(list1000Block, "list_1000_numbers");
                    if (da.Published[0].DataCount != 1000) throw new Exception("Expected 1000 items");
                });

            var list10000Block = MakeBlock("in { width: Number }; width * 2");
            var list10000Solve = BindSolve(list10000Block);
            AttachInputTree(list10000Block, 0, MakeFlatListTree(Enumerable.Range(0, 10000).Select(i => (IGH_Goo)new GH_Number(i))));
            Measure("gh", "gh.solve.list_10000_numbers", "GH round-trip 10,000 GH_Number items",
                () => list10000Solve(new BenchDataAccess(list10000Block), 1000), iterations: 6,
                validate: () => {
                    var da = new BenchDataAccess(list10000Block);
                    list10000Solve(da, 1000);
                    AssertNoErrors(list10000Block, "list_10000_numbers");
                    if (da.Published[0].DataCount != 10000) throw new Exception("Expected 10000 items");
                });

            var ptBlock = MakeBlock("in { pts: Point }; move(pts, vector(0, 0, 10))");
            var ptSolve = BindSolve(ptBlock);
            AttachInputTree(ptBlock, 0, MakeFlatListTree(Enumerable.Range(0, 1000).Select(i => (IGH_Goo)new GH_Point(new Point3d(i, i * 0.5, 0)))));
            Measure("gh", "gh.solve.list_1000_points", "GH round-trip 1,000 GH_Point items",
                () => ptSolve(new BenchDataAccess(ptBlock), 1000), iterations: 15,
                validate: () => {
                    var da = new BenchDataAccess(ptBlock);
                    ptSolve(da, 1000);
                    AssertNoErrors(ptBlock, "list_1000_points");
                    if (da.Published[0].DataCount != 1000) throw new Exception("Expected 1000 points");
                });

            var rectBlock = MakeBlock("in { frames: Rectangle }; out { centers: frames.center, areas: frames.area }");
            var rectSolve = BindSolve(rectBlock);
            AttachInputTree(rectBlock, 0, MakeFlatListTree(Enumerable.Range(0, 500).Select(i => (IGH_Goo)new GH_Rectangle(new Rectangle3d(Plane.WorldXY, 10 + i * 0.1, 5)))));
            Measure("gh", "gh.solve.list_500_rects", "GH round-trip 500 GH_Rectangle -> centers + areas",
                () => rectSolve(new BenchDataAccess(rectBlock), 1000), iterations: 15,
                validate: () => {
                    var da = new BenchDataAccess(rectBlock);
                    rectSolve(da, 1000);
                    AssertNoErrors(rectBlock, "list_500_rects");
                    if (da.Published[0].DataCount != 500 || da.Published[1].DataCount != 500) throw new Exception("Expected 500 rects");
                });

            var addTreeBlock = MakeBlock("in { a: Number, b: Number }; a + b");
            var addTreeSolve = BindSolve(addTreeBlock);
            AttachInputTree(addTreeBlock, 0, MakeBranchTree(100, 20, (b, i) => new GH_Number(b * 20 + i)));
            AttachInputTree(addTreeBlock, 1, MakeBranchTree(100, 20, (b, i) => new GH_Number(i * 0.5)));
            Measure("gh", "gh.solve.tree_100x20_numbers", "GH round-trip 100x20 branch tree (2,000 numbers)",
                () => addTreeSolve(new BenchDataAccess(addTreeBlock), 1000), iterations: 10,
                validate: () => {
                    var da = new BenchDataAccess(addTreeBlock);
                    addTreeSolve(da, 1000);
                    AssertNoErrors(addTreeBlock, "tree_100x20");
                    if (da.Published[0].PathCount != 100 || da.Published[0].DataCount != 2000) throw new Exception("Tree 100x20 mismatch");
                });

            var tree1000Block = MakeBlock("in { width: Number }; width * 2");
            var tree1000Solve = BindSolve(tree1000Block);
            AttachInputTree(tree1000Block, 0, MakeBranchTree(1000, 1, (b, i) => new GH_Number(b)));
            Measure("gh", "gh.solve.tree_1000x1_numbers", "GH round-trip 1,000 single-item branches",
                () => tree1000Solve(new BenchDataAccess(tree1000Block), 1000), iterations: 10,
                validate: () => {
                    var da = new BenchDataAccess(tree1000Block);
                    tree1000Solve(da, 1000);
                    AssertNoErrors(tree1000Block, "tree_1000x1");
                    if (da.Published[0].PathCount != 1000) throw new Exception("Tree 1000x1 mismatch");
                });

            var strNumBlock = MakeBlock("in { width: Number }; width * 2");
            var strNumSolve = BindSolve(strNumBlock);
            AttachInputTree(strNumBlock, 0, MakeFlatListTree(Enumerable.Range(0, 1000).Select(i => (IGH_Goo)new GH_String((i * 1.25).ToString(CultureInfo.InvariantCulture)))));
            Measure("gh", "gh.solve.text_to_number_1000", "GH Unwrap 1,000 GH_String -> Number parse",
                () => strNumSolve(new BenchDataAccess(strNumBlock), 1000), iterations: 15,
                validate: () => {
                    var da = new BenchDataAccess(strNumBlock);
                    strNumSolve(da, 1000);
                    AssertNoErrors(strNumBlock, "text_to_number_1000");
                });

            var txtBlock = MakeBlock("in { s: Text }; upper(s)");
            var txtSolve = BindSolve(txtBlock);
            AttachInputTree(txtBlock, 0, MakeFlatListTree(Enumerable.Range(0, 500).Select(i => (IGH_Goo)new GH_String("item_" + i))));
            Measure("gh", "gh.solve.text_preserve_500", "GH preserveText + OriginalValues (500 GH_String)",
                () => txtSolve(new BenchDataAccess(txtBlock), 1000), iterations: 20,
                validate: () => {
                    var da = new BenchDataAccess(txtBlock);
                    txtSolve(da, 1000);
                    AssertNoErrors(txtBlock, "text_preserve_500");
                });

            // Retained managed heap per unsolved panel (cohort of 500)
            try
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                var cohort = new Slg.BlockComponent[500];
                long memStart = GC.GetTotalMemory(true);
                for (int i = 0; i < cohort.Length; i++) cohort[i] = MakeBlock("width * 2", withLayout: true);
                long memDelta = GC.GetTotalMemory(true) - memStart;
                GC.KeepAlive(cohort);
                long perPanel = memDelta / cohort.Length;
                var memRes = new BenchResult
                {
                    Category = "gh",
                    Id = "gh.memory.unsolved_panel_500",
                    Title = "Managed heap delta per unsolved panel (cohort=500)",
                    Status = "ok",
                    MetricKind = "memory",
                    RetainedBytesPerItem = perPanel,
                    Iterations = 500,
                    Batches = 1
                };
                results.Add(memRes);
                Console.WriteLine("[{0,-8}] {1,-42} {2,10:N0} B/panel", "gh", memRes.Id, perPanel);
            }
            catch (Exception ex)
            {
                results.Add(new BenchResult
                {
                    Category = "gh",
                    Id = "gh.memory.unsolved_panel_500",
                    Title = "Managed heap delta per unsolved panel (cohort=500)",
                    Status = "error",
                    MetricKind = "memory",
                    Note = ex.GetBaseException().Message
                });
            }
        }

        // =====================================================================
        // 4. SLIDER CACHING (Repeated unchanged vs single-slider changing)
        // =====================================================================
        if (Want("slider"))
        {
            // Headless Helix-profile variant using Rectangle3d + Circle so GH_Convert.ToGoo works without rhcommon_c
            const string helixProfileSrc = @"
in { layers: Number, twist: Number, waist: Number }
pitch = 12mm
fin = i -> {
  t = i / (layers - 1)
  w = (118 - waist * sin(t * 180deg)) * 1mm
  frame = world_xy
    |> rotate(t * twist * 1deg)
    |> move(:Z, 22mm + i * pitch)
  rec(frame, w * 2, w * 1.28)
}
fins = range(layers) |> map(fin)
core_ring = circle(point(0, 0, 16mm), 36mm)
base_ring = circle(86mm)
out { fins, core_ring, base_ring }
";
            // Script with an expensive invariant prefix and a cheap slider-dependent tail
            const string heavyPrefixSrc = @"
in { lift: Number }
base_pts = range(1000) |> map(i -> point(i * 10mm, sin(i * 0.1) * 50mm, 0))
summary = range(1000) |> map(i -> sin(i * 0.1) * cos(i * 0.05)) |> sum()
shifted = move(base_pts, vector(0, 0, lift * 1mm))
out { shifted, summary }
";

            var heavyScript = Slg.Script.Compile(heavyPrefixSrc);
            var heavyUnchanged = new Dictionary<string, object> { { "lift", 25d } };
            var heavyChanging = new Dictionary<string, object> { { "lift", 0d } };
            int heavyTick = 0;

            Measure("slider", "slider.core.unchanged_heavy_prefix", "Core: heavy invariant prefix, unchanged slider",
                () => { var _ = heavyScript.RunOutputs(heavyUnchanged, lib); }, iterations: 12,
                validate: () => {
                    var o = heavyScript.RunOutputs(heavyUnchanged, lib);
                    if (((object[])o["shifted"]).Length != 1000) throw new Exception("Heavy prefix mismatch");
                });

            Measure("slider", "slider.core.changing_heavy_prefix", "Core: heavy invariant prefix, changing 1 slider",
                () => {
                    heavyChanging["lift"] = (double)(heavyTick++ % 500);
                    var _ = heavyScript.RunOutputs(heavyChanging, lib);
                }, iterations: 12);

            var heavyCachedUnchanged = MakeCachedRunner(heavyScript);
            var heavyCachedChanging = MakeCachedRunner(heavyScript);
            int heavyCachedTick = 0;

            Measure("slider", "slider.core.cached_unchanged_heavy_prefix", "Core (SolveCache): heavy prefix, unchanged slider",
                () => { var _ = heavyCachedUnchanged(heavyUnchanged); }, iterations: 20,
                validate: () => {
                    var o = heavyCachedUnchanged(heavyUnchanged);
                    if (((object[])o["shifted"]).Length != 1000) throw new Exception("Cached heavy prefix mismatch");
                }, note: cacheNote);

            Measure("slider", "slider.core.cached_changing_heavy_prefix", "Core (SolveCache): heavy prefix, changing 1 slider",
                () => {
                    heavyChanging["lift"] = (double)(heavyCachedTick++ % 500);
                    var _ = heavyCachedChanging(heavyChanging);
                }, iterations: 15, note: cacheNote);

            // Measure cache overhead against the same interpreter. Older builds
            // run the equivalent expression without the contextual cache block.
            foreach (var (name, source, changeList) in new[] {
                ("changing_list", "a = values + 1; b = values * 2; c = a + b; sum(c)", true),
                ("cheap_slider", "a = values + 1; b = a * k; sum(b)", false),
                ("varying_callback", "values |> map(v -> cache { v + len(values) } * k)", false),
                ("invariant_callback", "values |> map(v -> v - cache { average(values) } * k)", false)
            })
            {
                var test = Slg.Script.Compile(hasSolveCache ? source : source.Replace("cache {", "(").Replace("}", ")"));
                foreach (bool cached in new[] { false, true })
                {
                    var values = Enumerable.Range(0, 1000).Select(i => (object)(double)i).ToArray();
                    var input = new Dictionary<string, object> { ["values"] = values, ["k"] = 1d };
                    var run = MakeCachedRunner(test);
                    int step = 0;
                    object Next()
                    {
                        if (changeList) values[^1] = (double)++step;
                        else input["k"] = (double)++step;
                        return (cached ? run(input) : test.RunOutputs(input, lib))["R"];
                    }
                    Measure("slider", "slider.core." + (cached ? "cached_" : "") + name, name,
                        () => { _ = Next(); }, iterations: name == "invariant_callback" ? 2 : 10,
                        validate: () => {
                            Next();
                            var got = Next();
                            var expected = test.RunOutputs(input, lib)["R"];
                            if (got is object[] list ? !list.SequenceEqual((object[])expected) : !Equals(got, expected))
                                throw new Exception("Stale slider output: " + name);
                        }, note: cached ? cacheNote : "RunOutputs");
                }
            }

            // Real GH_NumberSlider wired to BlockComponent for unchanged solve
            var ghProfileBlock = MakeBlock(helixProfileSrc);
            var ghProfileSolve = BindSolve(ghProfileBlock);
            var sLayers = MakeSlider("layers", 8, 48, 28);
            var sTwist = MakeSlider("twist", -270, 270, 155);
            var sWaist = MakeSlider("waist", 0, 54, 35);
            ghProfileBlock.Params.Input[0].AddSource(sLayers);
            ghProfileBlock.Params.Input[1].AddSource(sTwist);
            ghProfileBlock.Params.Input[2].AddSource(sWaist);
            for (int p = 0; p < 3; p++)
            {
                ghProfileBlock.Params.Input[p].CollectData();
                ghProfileBlock.Params.Input[p].ComputeData();
            }

            Measure("slider", "slider.gh.unchanged_helix_profile", "GH SolveAtScale: 3 sliders unchanged (28 fins)",
                () => ghProfileSolve(new BenchDataAccess(ghProfileBlock), 1000), iterations: 25,
                validate: () => {
                    var da = new BenchDataAccess(ghProfileBlock);
                    ghProfileSolve(da, 1000);
                    AssertNoErrors(ghProfileBlock, "slider.gh.unchanged_helix_profile");
                    if (da.Published[0].DataCount != 28) throw new Exception("Expected 28 fin rectangles");
                });

            // Prebuilt per-tick twist trees so we time SLG's SolveAtScale, not GH_NumberSlider UI formatting
            var ghProfileChangingBlock = MakeBlock(helixProfileSrc);
            var ghProfileChangingSolve = BindSolve(ghProfileChangingBlock);
            var fixedLayersTree = MakeScalarTree(new GH_Number(28));
            var fixedWaistTree = MakeScalarTree(new GH_Number(35));
            var twistTrees = Enumerable.Range(0, 270).Select(a => MakeScalarTree(new GH_Number(a))).ToArray();
            AttachInputTree(ghProfileChangingBlock, 0, fixedLayersTree);
            AttachInputTree(ghProfileChangingBlock, 1, twistTrees[0]);
            AttachInputTree(ghProfileChangingBlock, 2, fixedWaistTree);
            var profileOverrides = new GH_Structure<IGH_Goo>[] { fixedLayersTree, twistTrees[0], fixedWaistTree };
            int ghTwistTick = 0;

            Measure("slider", "slider.gh.changing_twist_helix_profile", "GH SolveAtScale: changing twist slider (28 fins)",
                () => {
                    profileOverrides[1] = twistTrees[ghTwistTick++ % twistTrees.Length];
                    ghProfileChangingSolve(new BenchDataAccess(ghProfileChangingBlock, "", profileOverrides), 1000);
                }, iterations: 25,
                validate: () => {
                    profileOverrides[1] = twistTrees[10];
                    var da1 = new BenchDataAccess(ghProfileChangingBlock, "", profileOverrides);
                    ghProfileChangingSolve(da1, 1000);
                    AssertNoErrors(ghProfileChangingBlock, "slider.gh.changing_twist (1)");
                    var r1 = ((GH_Rectangle)da1.Published[0].Branches[0][27]).Value.Plane.XAxis.X;

                    profileOverrides[1] = twistTrees[90];
                    var da2 = new BenchDataAccess(ghProfileChangingBlock, "", profileOverrides);
                    ghProfileChangingSolve(da2, 1000);
                    AssertNoErrors(ghProfileChangingBlock, "slider.gh.changing_twist (2)");
                    var r2 = ((GH_Rectangle)da2.Published[0].Branches[0][27]).Value.Plane.XAxis.X;
                    if (Math.Abs(r1 - r2) < 1e-6) throw new Exception("Changing twist did not affect fin output");
                });

            var ghHeavyUnchangedBlock = MakeBlock(heavyPrefixSrc);
            var ghHeavyUnchangedSolve = BindSolve(ghHeavyUnchangedBlock);
            var liftTrees = Enumerable.Range(0, 200).Select(v => MakeScalarTree(new GH_Number(v))).ToArray();
            AttachInputTree(ghHeavyUnchangedBlock, 0, liftTrees[25]);

            Measure("slider", "slider.gh.unchanged_heavy_prefix", "GH SolveAtScale: heavy prefix, slider unchanged",
                () => ghHeavyUnchangedSolve(new BenchDataAccess(ghHeavyUnchangedBlock), 1000), iterations: 10,
                validate: () => {
                    var da = new BenchDataAccess(ghHeavyUnchangedBlock);
                    ghHeavyUnchangedSolve(da, 1000);
                    AssertNoErrors(ghHeavyUnchangedBlock, "slider.gh.unchanged_heavy_prefix");
                    if (da.Published[0].DataCount != 1000) throw new Exception("Expected 1000 shifted points");
                });

            var ghHeavyChangingBlock = MakeBlock(heavyPrefixSrc);
            var ghHeavyChangingSolve = BindSolve(ghHeavyChangingBlock);
            AttachInputTree(ghHeavyChangingBlock, 0, liftTrees[0]);
            var heavyChangingOverride = new[] { liftTrees[0] };
            int ghLiftTick = 0;

            Measure("slider", "slider.gh.changing_heavy_prefix", "GH SolveAtScale: heavy prefix, slider changing",
                () => {
                    heavyChangingOverride[0] = liftTrees[ghLiftTick++ % liftTrees.Length];
                    ghHeavyChangingSolve(new BenchDataAccess(ghHeavyChangingBlock, "", heavyChangingOverride), 1000);
                }, iterations: 10,
                validate: () => {
                    heavyChangingOverride[0] = liftTrees[5];
                    var da1 = new BenchDataAccess(ghHeavyChangingBlock, "", heavyChangingOverride);
                    ghHeavyChangingSolve(da1, 1000);
                    AssertNoErrors(ghHeavyChangingBlock, "slider.gh.changing_heavy_prefix (1)");
                    var z1 = ((GH_Point)da1.Published[0].Branches[0][0]).Value.Z;
                    heavyChangingOverride[0] = liftTrees[50];
                    var da2 = new BenchDataAccess(ghHeavyChangingBlock, "", heavyChangingOverride);
                    ghHeavyChangingSolve(da2, 1000);
                    AssertNoErrors(ghHeavyChangingBlock, "slider.gh.changing_heavy_prefix (2)");
                    var z2 = ((GH_Point)da2.Published[0].Branches[0][0]).Value.Z;
                    if (Math.Abs(z2 - z1 - 45d) > 1e-6) throw new Exception("Changing lift did not update point Z");
                });
        }

        // =====================================================================
        // 5. HELIX (examples/helix.slg)
        // =====================================================================
        if (Want("helix"))
        {
            var lamp = Slg.Script.Compile(helixSrc);
            var hFixed = new Dictionary<string, object> { { "layers", 28d }, { "twist", 155d }, { "waist", 35d } };
            var hTwist = new Dictionary<string, object> { { "layers", 28d }, { "twist", 0d }, { "waist", 35d } };
            var hWaist = new Dictionary<string, object> { { "layers", 28d }, { "twist", 155d }, { "waist", 0d } };
            var hLayers = new Dictionary<string, object> { { "layers", 28d }, { "twist", 155d }, { "waist", 35d } };
            var h200 = new Dictionary<string, object> { { "layers", 200d }, { "twist", 155d }, { "waist", 35d } };
            int tTick = 0, wTick = 0, lTick = 0;

            Measure("helix", "helix.compile", "Compile examples/helix.slg",
                () => { var _ = Slg.Script.Compile(helixSrc); }, iterations: 50);

            Measure("helix", "helix.run.unchanged_28", "Helix RunOutputs unchanged (28 fins)",
                () => { var _ = lamp.RunOutputs(hFixed, lib); }, iterations: 30,
                validate: () => {
                    var o = lamp.RunOutputs(hFixed, lib);
                    if (((object[])o["fins"]).Length != 28) throw new Exception("Helix fins count mismatch");
                });

            Measure("helix", "helix.run.changing_twist_28", "Helix RunOutputs changing twist 0..269 (28 fins)",
                () => {
                    hTwist["twist"] = (double)(tTick++ % 270);
                    var _ = lamp.RunOutputs(hTwist, lib);
                }, iterations: 30);

            Measure("helix", "helix.run.changing_waist_28", "Helix RunOutputs changing waist 0..53 (28 fins)",
                () => {
                    hWaist["waist"] = (double)(wTick++ % 54);
                    var _ = lamp.RunOutputs(hWaist, lib);
                }, iterations: 30);

            Measure("helix", "helix.run.changing_layers_8_48", "Helix RunOutputs changing layers 8..48",
                () => {
                    hLayers["layers"] = (double)(8 + (lTick++ % 41));
                    var _ = lamp.RunOutputs(hLayers, lib);
                }, iterations: 30);

            Measure("helix", "helix.run.high_res_200", "Helix RunOutputs high-res (200 fins)",
                () => { var _ = lamp.RunOutputs(h200, lib); }, iterations: 8,
                validate: () => {
                    var o = lamp.RunOutputs(h200, lib);
                    if (((object[])o["fins"]).Length != 200) throw new Exception("Helix 200 fins mismatch");
                });

            var helixCachedFixed = MakeCachedRunner(lamp);
            var helixCachedTwist = MakeCachedRunner(lamp);
            var helixCachedWaist = MakeCachedRunner(lamp);
            int ctTick = 0, cwTick = 0;

            Measure("helix", "helix.run.cached_unchanged_28", "Helix (SolveCache) unchanged (28 fins)",
                () => { var _ = helixCachedFixed(hFixed); }, iterations: 40,
                validate: () => {
                    var o = helixCachedFixed(hFixed);
                    if (((object[])o["fins"]).Length != 28) throw new Exception("Helix cached fins mismatch");
                }, note: cacheNote);

            Measure("helix", "helix.run.cached_changing_twist_28", "Helix (SolveCache) changing twist 0..269 (28 fins)",
                () => {
                    hTwist["twist"] = (double)(ctTick++ % 270);
                    var _ = helixCachedTwist(hTwist);
                }, iterations: 30, note: cacheNote);

            Measure("helix", "helix.run.cached_changing_waist_28", "Helix (SolveCache) changing waist 0..53 (28 fins)",
                () => {
                    hWaist["waist"] = (double)(cwTick++ % 54);
                    var _ = helixCachedWaist(hWaist);
                }, iterations: 30, note: cacheNote);
        }

        // =====================================================================
        // 6. LARGE TREES
        // =====================================================================
        if (Want("trees"))
        {
            var lookupHead = Slg.Script.Compile("branch(data, [0, 0])");
            var lookupTail = Slg.Script.Compile("branch(data, [0, 999])");
            var parentExact = Slg.Script.Compile("parent_branch(data, [0, 0])");
            var parentAncestor = Slg.Script.Compile("parent_branch(data, [0, 500, 3, 1])");

            foreach (int size in new[] { 10, 100, 1000 })
            {
                var t = MakeFlatNumericTree(size, 1);
                var inp = new Dictionary<string, object> { { "data", t } };
                Measure("trees", "trees.branch_lookup_" + size, "branch(data, [0, 0]) in " + size + " branches",
                    () => { var _ = lookupHead.Run(inp, lib); }, iterations: 1200);
                if (size == 1000)
                {
                    Measure("trees", "trees.branch_lookup_1000_tail", "branch(data, [0, 999]) in 1,000 branches",
                        () => { var _ = lookupTail.Run(inp, lib); }, iterations: 1200);
                    Measure("trees", "trees.parent_branch_exact_1000", "parent_branch exact hit in 1,000 branches",
                        () => { var _ = parentExact.Run(inp, lib); }, iterations: 800);
                    Measure("trees", "trees.parent_branch_ancestor_1000", "parent_branch ancestor hit {0;500;3;1} in 1,000",
                        () => { var _ = parentAncestor.Run(inp, lib); }, iterations: 800);
                }
            }

            var rawBranches1000 = new List<KeyValuePair<string, object[]>>(1000);
            for (int b = 0; b < 1000; b++)
                rawBranches1000.Add(new KeyValuePair<string, object[]>("0;" + b.ToString(CultureInfo.InvariantCulture), new object[] { 1d, 2d, 3d, 4d, 5d }));
            Measure("trees", "trees.construct_1000x5", "new Tree(1,000 branches x 5 items)",
                () => { var _ = new Slg.Tree(rawBranches1000); }, iterations: 15);

            var nested100x50 = new object[100];
            for (int i = 0; i < 100; i++)
            {
                var row = new object[50];
                for (int j = 0; j < 50; j++) row[j] = (double)(i * 50 + j);
                nested100x50[i] = row;
            }
            Measure("trees", "trees.to_tree_nested_100x50", "Shapes.ToTree(100x50 nested lists)",
                () => { var _ = Slg.Shapes.ToTree(nested100x50); }, iterations: 20);

            var tree500x20A = MakeFlatNumericTree(500, 20, 1.0);
            var tree500x20B = MakeFlatNumericTree(500, 20, 0.5);
            var twoTrees = new Dictionary<string, object> { { "a", tree500x20A }, { "b", tree500x20B } };
            var singleTree500 = new Dictionary<string, object> { { "a", tree500x20A } };

            var liftAdd = Slg.Script.Compile("a + b");
            Measure("trees", "trees.lift_add_500x20", "Elementwise a + b on two 500x20 trees (10,000 items)",
                () => { var _ = liftAdd.Run(twoTrees, lib); }, iterations: 8,
                validate: () => {
                    var res = (Slg.Tree)liftAdd.Run(twoTrees, lib);
                    if (res.Branches.Count != 500) throw new Exception("Lift add mismatch");
                });

            var mapBranchesScript = Slg.Script.Compile("map_branches(a, (items, path) -> map(items, x -> x + 1))");
            Measure("trees", "trees.map_branches_500x20", "map_branches + map over 500x20 tree (10,000 items)",
                () => { var _ = mapBranchesScript.Run(singleTree500, lib); }, iterations: 6);

            var tree1000x5 = MakeFlatNumericTree(1000, 5, 1.0);
            var filterBranchesScript = Slg.Script.Compile("filter_branches(a, (items, path) -> at(path, 1) % 2 == 0)");
            var singleTree1000 = new Dictionary<string, object> { { "a", tree1000x5 } };
            Measure("trees", "trees.filter_branches_1000x5", "filter_branches on 1,000x5 tree",
                () => { var _ = filterBranchesScript.Run(singleTree1000, lib); }, iterations: 12);

            var flattenScript = Slg.Script.Compile("flatten(a)");
            Measure("trees", "trees.flatten_500x20", "flatten(a) on 500x20 tree (10,000 items)",
                () => { var _ = flattenScript.Run(singleTree500, lib); }, iterations: 25,
                validate: () => {
                    if (((object[])flattenScript.Run(singleTree500, lib)).Length != 10000) throw new Exception("Flatten mismatch");
                });

            var graftScript = Slg.Script.Compile("graft(xs)");
            var graftIn = new Dictionary<string, object> { { "xs", Enumerable.Range(0, 1000).Select(i => (object)(double)i).ToArray() } };
            Measure("trees", "trees.graft_1000", "graft(1,000 items -> 1,000 branches)",
                () => { var _ = graftScript.Run(graftIn, lib); }, iterations: 12);

            var deepBranches = new List<KeyValuePair<string, object[]>>(1000);
            for (int b = 0; b < 1000; b++)
                deepBranches.Add(new KeyValuePair<string, object[]>("0;0;" + b.ToString(CultureInfo.InvariantCulture), new object[] { (double)b }));
            var deepTreeIn = new Dictionary<string, object> { { "a", new Slg.Tree(deepBranches) } };
            var simplifyScript = Slg.Script.Compile("simplify(a)");
            Measure("trees", "trees.simplify_1000", "simplify(1,000 branches {0;0;i})",
                () => { var _ = simplifyScript.Run(deepTreeIn, lib); }, iterations: 15);

            var childBranches = new List<KeyValuePair<string, object[]>>(1000);
            var parentBranches = new List<KeyValuePair<string, object[]>>(100);
            for (int p = 0; p < 100; p++)
            {
                parentBranches.Add(new KeyValuePair<string, object[]>("0;" + p.ToString(CultureInfo.InvariantCulture), new object[] { 1.0 + p * 0.01 }));
                for (int c = 0; c < 10; c++)
                    childBranches.Add(new KeyValuePair<string, object[]>("0;" + p.ToString(CultureInfo.InvariantCulture) + ";" + c.ToString(CultureInfo.InvariantCulture),
                        new object[] { (double)(p * 10 + c), (double)(p * 10 + c + 1) }));
            }
            var pmInputs = new Dictionary<string, object>
            {
                { "kids", new Slg.Tree(childBranches) },
                { "rates", new Slg.Tree(parentBranches) }
            };
            var matchParentScript = Slg.Script.Compile("match_parent(kids, rates, (v, k) -> v * k)");
            Measure("trees", "trees.match_parent_1000_to_100", "match_parent (1,000 child branches -> 100 parents)",
                () => { var _ = matchParentScript.Run(pmInputs, lib); }, iterations: 10,
                validate: () => {
                    var res = (Slg.Tree)matchParentScript.Run(pmInputs, lib);
                    if (res.Branches.Count != 1000) throw new Exception("match_parent mismatch");
                });

            var zipScript = Slg.Script.Compile("zip(a, b)");
            Measure("trees", "trees.zip_500x20", "zip(a, b) on two 500x20 trees (10,000 pairs)",
                () => { var _ = zipScript.Run(twoTrees, lib); }, iterations: 10);
        }

        // =====================================================================
        // 7. GEOMETRY (Headless managed RhinoCommon ops only; no rhcommon_c)
        // =====================================================================
        if (Want("geometry"))
        {
            var ptVecScript = Slg.Script.Compile(@"
pts = range(500) |> map(i -> point(i * 10, sin(i * 0.1) * 20, cos(i * 0.1) * 15))
v = unit(vector(1, 2, 3))
out {
  dists: pts |> map(p -> distance(p, p + v * 5)),
  dots: pts |> map(p -> dot(vector(origin, p), v)),
  mid: lerp(first(pts), last(pts), 0.5)
}
");
            Measure("geometry", "geometry.points_vectors_500", "Points + vectors (500 points: unit/distance/dot/lerp)",
                () => { var _ = ptVecScript.RunOutputs(null, lib); }, iterations: 12);

            var planeScript = Slg.Script.Compile(@"
range(500) |> map(i -> world_xy |> rotate(i * 1.5deg) |> move(:Z, i * 10mm) |> local_point(5, 3, 1))
");
            Measure("geometry", "geometry.planes_rotate_move_500", "Planes: 500 rotate + move(:Z) + local_point",
                () => { var _ = planeScript.Run(null, lib); }, iterations: 12);

            var shapesScript = Slg.Script.Compile(@"
range(200) |> map(i -> {
  p = point(i * 20, 0, 0)
  c = circle(p, 10 + i * 0.1)
  b = box(p, 12, 8, 6)
  s = sphere(p, 5)
  cy = cylinder(p, 4, 20)
  c.area + b.volume + s.area + cy.volume
})
");
            Measure("geometry", "geometry.analytic_shapes_200", "Analytic shapes x200 (circle/box/sphere/cylinder + props)",
                () => { var _ = shapesScript.Run(null, lib); }, iterations: 12);

            var sampleTrimScript = Slg.Script.Compile(@"
r = rec(8, 2)
l = line(origin, point(10, 5, 2))
ts = range(200) |> map(i -> i / 199)
out {
  pts: ts |> map(t -> point_at(r, t)),
  segs: range(100) |> map(i -> trim(l, i / 200, 0.5 + i / 200).length)
}
");
            Measure("geometry", "geometry.point_at_trim_300", "point_at(rec) x200 + trim(line).length x100",
                () => { var _ = sampleTrimScript.RunOutputs(null, lib); }, iterations: 15);

            var xformScript = Slg.Script.Compile(@"
t = compose(translation(vector(10, 20, 30)), scaling(origin, 1.5))
pts = range(500) |> map(i -> point(i, i * 0.5, 0))
lines = range(200) |> map(i -> line(point(i, 0, 0), point(i, 10, 5)))
out {
  moved_pts: transform(pts, t),
  moved_lines: transform(lines, t)
}
");
            Measure("geometry", "geometry.transform_pts_lines_700", "compose + transform (500 points + 200 lines)",
                () => { var _ = xformScript.RunOutputs(null, lib); }, iterations: 12);

            var explodeBoxScript = Slg.Script.Compile(@"
faces = range(100) |> map(i -> box(point(i * 20, 0, 0), 10 + i * 0.1, 8, 6) |> explode()) |> flatten()
ordered = faces |> sort_by(f -> f.area)
out { count: len(ordered), max_area: last(ordered).area, normal: last(ordered).normal }
");
            Measure("geometry", "geometry.explode_box_sort_600_faces", "explode(box) x100 -> 600 Rectangle faces + sort_by(.area)",
                () => { var _ = explodeBoxScript.RunOutputs(null, lib); }, iterations: 10,
                validate: () => {
                    var o = explodeBoxScript.RunOutputs(null, lib);
                    if ((double)o["count"] != 600d) throw new Exception("Expected 600 exploded faces");
                });

            var boundsPtsScript = Slg.Script.Compile("bounds_all(pts)");
            var pts1000 = new Dictionary<string, object>
            {
                { "pts", Enumerable.Range(0, 1000).Select(i => (object)new Point3d(i, Math.Sin(i) * 50, Math.Cos(i) * 20)).ToArray() }
            };
            Measure("geometry", "geometry.bounds_all_1000_points", "bounds_all on 1,000 Point3d items",
                () => { var _ = boundsPtsScript.Run(pts1000, lib); }, iterations: 30);

            var boxes200 = new Dictionary<string, object>
            {
                { "pts", Enumerable.Range(0, 200).Select(i => {
                    var plane = Plane.WorldXY;
                    plane.Origin = new Point3d(i * 15, 0, 0);
                    return (object)new Box(plane, new Interval(0, 10), new Interval(0, 8), new Interval(0, 6));
                }).ToArray() }
            };
            Measure("geometry", "geometry.bounds_all_200_boxes", "bounds_all on 200 Box items",
                () => { var _ = boundsPtsScript.Run(boxes200, lib); }, iterations: 30);

            var closestScript = Slg.Script.Compile(@"
s = sphere(10)
pts = range(250) |> map(i -> point(i * 0.5, 15, 5))
out {
  on_plane: pts |> map(p -> closest_point(world_xy, p)),
  on_sphere: pts |> map(p -> closest_point(s, p))
}
");
            Measure("geometry", "geometry.closest_point_500", "closest_point on Plane + Sphere (500 calls)",
                () => { var _ = closestScript.RunOutputs(null, lib); }, iterations: 15);

            // Headless GeometryPreview wireframe projection on Helix outputs (via reflection)
            var previewType = typeof(Slg.BlockComponent).Assembly.GetType("Slg.GeometryPreview");
            var previewCreate = previewType?.GetMethod("Create", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (previewCreate != null)
            {
                var lamp = Slg.Script.Compile(helixSrc);
                var helixOut = lamp.RunOutputs(new Dictionary<string, object> { { "layers", 28d }, { "twist", 155d }, { "waist", 35d } }, lib);
                var makePreview = (Func<IReadOnlyDictionary<string, object>, object?>)
                    Delegate.CreateDelegate(typeof(Func<IReadOnlyDictionary<string, object>, object?>), previewCreate);
                Measure("geometry", "geometry.preview_wireframe_helix", "GeometryPreview.Create wireframe projection (Helix)",
                    () => { var _ = makePreview(helixOut); }, iterations: 30,
                    validate: () => { if (makePreview(helixOut) == null) throw new Exception("Null preview"); });
            }
        }

        // =====================================================================
        // 8. OPTIONAL: Offscreen GDI+ Canvas Paint (disabled by default!)
        // =====================================================================
        if (includeOffscreenCanvas)
        {
            using var canvas = new Grasshopper.GUI.Canvas.GH_Canvas();
            using var bitmap = new Bitmap(1400, 1000);
            using var g = Graphics.FromImage(bitmap);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

            var small = MakeBlock("width * 2", withLayout: true);
            var faceBlock = MakeBlock(faceSrc, withLayout: true);
            foreach (var entry in new[] { ("small", small), ("face_picker", faceBlock) })
            {
                var attr = entry.Item2.Attributes;
                var render = (Action<Grasshopper.GUI.Canvas.GH_Canvas, Graphics, Grasshopper.GUI.Canvas.GH_CanvasChannel>)
                    attr.GetType().GetMethod("Render", NonPublicInstance)!
                        .CreateDelegate(typeof(Action<Grasshopper.GUI.Canvas.GH_Canvas, Graphics, Grasshopper.GUI.Canvas.GH_CanvasChannel>), attr);
                foreach (float z in new[] { 0.25f, 1f })
                {
                    string zTag = z < 0.5f ? "25pct" : "100pct";
                    canvas.Viewport.set_Zoom(false, z);
                    canvas.Viewport.ComputeProjection();
                    g.ResetTransform();
                    g.ScaleTransform(z, z);
                    Measure("offscreen_canvas", "canvas.paint_" + entry.Item1 + "_" + zTag,
                        "Offscreen paint " + entry.Item1 + " @" + zTag,
                        () => render(canvas, g, Grasshopper.GUI.Canvas.GH_CanvasChannel.Objects), iterations: 40);
                }
            }

            var grid = new List<Action<Grasshopper.GUI.Canvas.GH_Canvas, Graphics, Grasshopper.GUI.Canvas.GH_CanvasChannel>>(100);
            for (int i = 0; i < 100; i++)
            {
                var attr = MakeBlock("width * 2", withLayout: true).Attributes;
                attr.Pivot = new PointF(200 + 420 * (i % 10), 150 + 260 * (i / 10));
                attr.ExpireLayout();
                attr.PerformLayout();
                grid.Add((Action<Grasshopper.GUI.Canvas.GH_Canvas, Graphics, Grasshopper.GUI.Canvas.GH_CanvasChannel>)
                    attr.GetType().GetMethod("Render", NonPublicInstance)!
                        .CreateDelegate(typeof(Action<Grasshopper.GUI.Canvas.GH_Canvas, Graphics, Grasshopper.GUI.Canvas.GH_CanvasChannel>), attr));
            }
            canvas.Viewport.set_Zoom(false, 0.25f);
            canvas.Viewport.ComputeProjection();
            g.ResetTransform();
            g.ScaleTransform(0.25f, 0.25f);
            Measure("offscreen_canvas", "canvas.paint_100_small_25pct", "Offscreen paint 100 small panels @25%",
                () => {
                    foreach (var draw in grid) draw(canvas, g, Grasshopper.GUI.Canvas.GH_CanvasChannel.Objects);
                    g.Flush();
                }, iterations: 5);
        }

        return JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true });
    }
}
