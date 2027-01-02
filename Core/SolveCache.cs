using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Linq.Expressions;
using System.Reflection;

namespace Slg;

/// <summary>
/// Bounded per-component incremental solve cache for <see cref="Script.RunCached"/>.
/// Retains at most one entry per cacheable binding, output expression, or explicit cache block,
/// and never retains closures or mutable host objects across runs.
/// </summary>
public sealed class SolveCache
{
    internal const int MaxKeyNodes = 65_536;
    internal const int MaxResultNodes = 100_000;
    internal const int MaxRetainedNodes = 250_000;
    internal int RetainedNodes { get; private set; }
    internal const int MaxDepth = 128;

    private WeakReference<Script>? scriptRef;
    private WeakReference<IReadOnlyDictionary<string, object>>? frozenLibraryRef;
    private bool libraryWasNull;
    private Dictionary<string, LibraryEntrySnapshot>? mutableLibrarySnapshot;
    private long lastMeterBits;
    private CacheEntry?[] entries = [];
    private bool inUse;

    /// <summary>Cache hits recorded during the latest <see cref="Script.RunCached"/> call.</summary>
    public int Hits { get; private set; }

    /// <summary>Cache misses recorded during the latest <see cref="Script.RunCached"/> call.</summary>
    public int Misses { get; private set; }

    public SolveCache() { }

    /// <summary>Drop all cached values and reset hit/miss counters.</summary>
    public void Clear()
    {
        scriptRef = null;
        frozenLibraryRef = null;
        libraryWasNull = false;
        mutableLibrarySnapshot = null;
        lastMeterBits = 0;
        RetainedNodes = 0;
        entries = [];
        Hits = 0;
        Misses = 0;
    }

    internal RunScope BeginRun(
        Script script,
        CachePlan plan,
        IReadOnlyDictionary<string, object>? library,
        IReadOnlyDictionary<string, object>? inputs,
        double meter,
        out bool active)
    {
        // Re-entrant execution on the same cache instance runs uncached to keep
        // outer counters and slots consistent.
        if (inUse)
        {
            active = false;
            return default;
        }
        inUse = true;
        Hits = 0;
        Misses = 0;

        if (HasNonIdentifierKey(inputs))
        {
            active = false;
            return new RunScope(this);
        }

        long meterBits = BitConverter.DoubleToInt64Bits(meter);
        bool sameScript = scriptRef != null && scriptRef.TryGetTarget(out var prevScript) && ReferenceEquals(prevScript, script);
        bool sameMeter = meterBits == lastMeterBits;
        bool sameLibrary = sameScript && sameMeter && LibraryMatches(library);

        if (!sameScript || !sameMeter || !sameLibrary)
            ResetFor(script, plan, library, meterBits);

        active = true;
        return new RunScope(this);
    }

    private void ResetFor(Script script, CachePlan plan, IReadOnlyDictionary<string, object>? library, long meterBits)
    {
        scriptRef = new WeakReference<Script>(script);
        lastMeterBits = meterBits;
        RetainedNodes = 0;
        entries = plan.SlotCount == 0 ? [] : new CacheEntry?[plan.SlotCount];

        if (library == null)
        {
            libraryWasNull = true;
            frozenLibraryRef = null;
            mutableLibrarySnapshot = null;
        }
        else if (library is FrozenDictionary<string, object> frozen && frozen.Comparer.Equals(StringComparer.Ordinal)
            && frozen.Values.All(static value => value is Delegate ||
                (value is not (object[] or Tree) && CacheValues.TryValidateResult(value, out _))))
        {
            libraryWasNull = false;
            frozenLibraryRef = new WeakReference<IReadOnlyDictionary<string, object>>(frozen);
            mutableLibrarySnapshot = null;
        }
        else
        {
            libraryWasNull = false;
            frozenLibraryRef = null;
            mutableLibrarySnapshot = CaptureLibrarySnapshot(library);
        }
    }

    private bool LibraryMatches(IReadOnlyDictionary<string, object>? library)
    {
        if (library == null) return libraryWasNull;
        // Frozen dictionaries freeze the mapping only. A list or tree constant can
        // still be edited, so those libraries use the structural snapshot below.
        if (frozenLibraryRef != null)
            return frozenLibraryRef.TryGetTarget(out var prev) && ReferenceEquals(prev, library);
        if (mutableLibrarySnapshot == null || library.Count != mutableLibrarySnapshot.Count) return false;

        int remaining = MaxKeyNodes;
        foreach (var (key, current) in library)
        {
            if (!mutableLibrarySnapshot.TryGetValue(key, out var entry)) return false;
            if (entry.DelegateRef != null)
            {
                if (current is not Delegate || !entry.DelegateRef.TryGetTarget(out var prevDel) || !ReferenceEquals(prevDel, current))
                    return false;
            }
            else if (!CacheValues.MatchesKey(current, entry.KeySnapshot, null, ref remaining, 0))
            {
                return false;
            }
        }
        return true;
    }

    private static Dictionary<string, LibraryEntrySnapshot>? CaptureLibrarySnapshot(IReadOnlyDictionary<string, object> library)
    {
        // Preserve Runtime's Ordinal snapshot semantics for arbitrary caller dictionaries.
        var snapshot = new Dictionary<string, LibraryEntrySnapshot>(library.Count, StringComparer.Ordinal);
        int remaining = MaxKeyNodes;
        foreach (var (key, value) in library)
        {
            if (value is Delegate del)
            {
                if (!snapshot.TryAdd(key, new LibraryEntrySnapshot(null, new WeakReference<object>(del))))
                    return null;
            }
            else if (CacheValues.TryCaptureKey(value, null, ref remaining, 0, out var keySnap))
            {
                if (!snapshot.TryAdd(key, new LibraryEntrySnapshot(keySnap, null)))
                    return null;
            }
            else
            {
                // Mutable non-delegate object in library: conservatively keep cache invalidated.
                return null;
            }
        }
        return snapshot;
    }

    private static bool HasNonIdentifierKey(IReadOnlyDictionary<string, object>? inputs)
    {
        if (inputs == null) return false;
        foreach (var key in inputs.Keys)
            if (key.Length == 0 || !(char.IsAsciiLetter(key[0]) || key[0] == '_'))
                return true;
        return false;
    }

    internal bool TryGet(
        int slotIndex,
        string[] dependencies,
        Runtime.Scope env,
        Runtime runtime,
        object? localValue, out object value,
        out int tickCost,
        out long expansionCost,
        out int depthCost, out int sequenceCost)
    {
        var entry = entries[slotIndex];
        if (entry != null && (localValue != null || MatchesAll(dependencies, entry.Keys, env, runtime)))
        {
            Hits++;
            // Share an immutable expression result inside one run. Detach the
            // persistent snapshot only when first bringing it into that run.
            value = localValue ?? CacheValues.DetachOutput(entry.Value);
            tickCost = entry.TickCost;
            expansionCost = entry.ExpansionCost;
            depthCost = entry.DepthCost;
            sequenceCost = entry.SequenceCost;
            return true;
        }
        Misses++;
        value = null!;
        tickCost = 0;
        expansionCost = 0;
        depthCost = sequenceCost = 0;
        return false;
    }

    internal void Store(
        int slotIndex,
        string[] dependencies,
        Runtime.Scope env,
        Runtime runtime,
        object result, bool explicitBlock,
        int tickCost, long work,
        int depthCost, long expansionCost, int sequenceCost)
    {
        RetainedNodes -= entries[slotIndex]?.Nodes ?? 0;
        entries[slotIndex] = null;
        // A structural key can cost more than a simple lifted operation. Check
        // lengths before walking or copying the inputs, especially during drags.
        if (!explicitBlock)
        {
            long size = result is object[] output ? output.Length : 0;
            foreach (var name in dependencies)
            {
                if (!env.TryGetValue(name, out var item)) continue;
                size += UnwrapInput(item) switch { object[] list => list.Length, Tree tree => tree.Count, _ => 0 };
                if (size >= 64 && tickCost + work <= size * 2) return;
            }
        }
        if (!CacheValues.TryValidateResult(result, out long children)) return;
        int remaining = Math.Min(MaxKeyNodes, MaxRetainedNodes - RetainedNodes - (int)children - 1);
        if (remaining < dependencies.Length) return;
        int initial = remaining;
        var keys = CaptureDependencies(dependencies, env, runtime, ref remaining);
        if (keys == null) return;
        int nodes = initial - remaining + (int)children + 1;
        entries[slotIndex] = new CacheEntry(keys, CacheValues.DetachOutput(result), tickCost, expansionCost, depthCost, sequenceCost, nodes);
        RetainedNodes += nodes;
    }

    private static bool MatchesAll(string[] dependencies, object[] storedKeys, Runtime.Scope env, Runtime runtime)
    {
        if (dependencies.Length != storedKeys.Length) return false;
        int remaining = MaxKeyNodes;
        for (int i = 0; i < dependencies.Length; i++)
        {
            object? current = env.TryGetValue(dependencies[i], out var found)
                ? UnwrapInput(found)
                : CacheValues.Absent;
            if (!CacheValues.MatchesKey(current, storedKeys[i], runtime, ref remaining, 0))
                return false;
        }
        return true;
    }

    private static object[]? CaptureDependencies(string[] dependencies, Runtime.Scope env, Runtime runtime, ref int remaining)
    {
        if (dependencies.Length == 0) return [];
        var captured = new object[dependencies.Length];
        for (int i = 0; i < dependencies.Length; i++)
        {
            if (!env.TryGetValue(dependencies[i], out var found))
            {
                if (--remaining < 0) return null;
                captured[i] = CacheValues.Absent;
                continue;
            }
            if (!CacheValues.TryCaptureKey(UnwrapInput(found), runtime, ref remaining, 0, out var snap))
                return null;
            captured[i] = snap;
        }
        return captured;
    }

    // Inspect guarded inputs without forcing their lazy validation on untaken branches.
    internal static object? UnwrapInput(object value) =>
        value is Runtime.GuardedInput guarded ? guarded.RawValue : value;

    internal readonly struct RunScope(SolveCache? owner) : IDisposable
    {
        public void Dispose()
        {
            if (owner != null) owner.inUse = false;
        }
    }

    private sealed record LibraryEntrySnapshot(object? KeySnapshot, WeakReference<object>? DelegateRef);
    private sealed record CacheEntry(object[] Keys, object Value, int TickCost, long ExpansionCost, int DepthCost, int SequenceCost, int Nodes);
}

internal sealed record CacheSlot(int Index, string[] Dependencies);
internal sealed record LambdaMeta(int Id, string[] FreeVars);

/// <summary>
/// Per-Script static dependency plan computed lazily on the first cached run.
/// Assigns one bounded slot to each non-trivial top-level binding, output expression,
/// and explicit cache { ... } block, plus free-variable metadata for every Lambda node.
/// </summary>
internal sealed class CachePlan
{
    internal Dictionary<Expr, CacheSlot> Slots { get; } = new(ReferenceEqualityComparer.Instance);
    internal Dictionary<Lambda, LambdaMeta> Lambdas { get; } = new(ReferenceEqualityComparer.Instance);
    internal int SlotCount { get; private set; }

    private CachePlan() { }

    internal static CachePlan Build(Expr module, Expr program)
    {
        var plan = new CachePlan();
        plan.IndexModule(module);
        plan.IndexProgram(program);
        return plan;
    }

    private void IndexModule(Expr module)
    {
        for (var node = module; node is Let binding; node = binding.Body)
        {
            if (IsAutoCacheable(binding.Value))
                AddSlot(binding, CollectFreeNames(binding.Value));
            IndexNested(binding.Value);
        }
    }

    private void IndexProgram(Expr program)
    {
        var node = program;
        while (node is Let binding)
        {
            if (IsAutoCacheable(binding.Value))
                AddSlot(binding, CollectFreeNames(binding.Value));
            IndexNested(binding.Value);
            node = binding.Body;
        }
        if (node is Outputs outputs)
        {
            foreach (var value in outputs.Values)
            {
                if (IsAutoCacheable(value))
                    AddSlot(value, CollectFreeNames(value));
                IndexNested(value);
            }
        }
        else
        {
            if (IsAutoCacheable(node))
                AddSlot(node, CollectFreeNames(node));
            IndexNested(node);
        }
    }

    // Avoid redundant slots on trivial literals, bare variable aliases, closures,
    // or a direct cache { ... } wrapper (which gets its own explicit slot).
    private static bool IsAutoCacheable(Expr expr) =>
        expr is not (Number or Text or Name or Lambda or Call { IsCache: true });

    private void AddSlot(Expr key, string[] dependencies)
    {
        if (!Slots.ContainsKey(key))
            Slots.Add(key, new CacheSlot(SlotCount++, dependencies));
    }

    private void IndexNested(Expr expr)
    {
        while (expr is Let let)
        {
            IndexNested(let.Value);
            expr = let.Body;
        }
        switch (expr)
        {
            case Call { IsCache: true, Target: Lambda cacheLambda } cacheCall:
                AddSlot(cacheCall, CollectFreeNames(cacheLambda.Body));
                IndexNested(cacheLambda.Body);
                break;
            case Call call:
                IndexNested(call.Target);
                foreach (var arg in call.Args) IndexNested(arg);
                break;
            case Lambda lambda:
                if (!Lambdas.ContainsKey(lambda))
                    Lambdas.Add(lambda, new LambdaMeta(Lambdas.Count, CollectFreeNames(lambda)));
                foreach (var def in lambda.Defaults)
                    if (def != null) IndexNested(def);
                IndexNested(lambda.Body);
                break;
            case Items items:
                foreach (var item in items.Values) IndexNested(item);
                break;
            case Outputs outputs:
                foreach (var value in outputs.Values) IndexNested(value);
                break;
        }
    }

    private static string[] CollectFreeNames(Expr expr)
    {
        var bound = new HashSet<string>(StringComparer.Ordinal);
        var free = new HashSet<string>(StringComparer.Ordinal);
        Visit(expr, bound, free);
        if (free.Count == 0) return [];
        var result = free.ToArray();
        Array.Sort(result, StringComparer.Ordinal);
        return result;

        static void Visit(Expr node, HashSet<string> bound, HashSet<string> free)
        {
            List<string>? locals = null;
            while (node is Let let)
            {
                Visit(let.Value, bound, free);
                if (bound.Add(let.Id)) (locals ??= []).Add(let.Id);
                node = let.Body;
            }
            switch (node)
            {
                // Private output bindings ($outN) feed the next pipeline stage.
                case Name { IsIdentifier: true } n:
                    if (!bound.Contains(n.Id)) free.Add(n.Id);
                    break;
                case Lambda lambda:
                    List<string>? added = null;
                    for (int i = 0; i < lambda.Parameters.Length; i++)
                    {
                        if (lambda.Defaults[i] is Expr def) Visit(def, bound, free);
                        if (bound.Add(lambda.Parameters[i])) (added ??= []).Add(lambda.Parameters[i]);
                    }
                    Visit(lambda.Body, bound, free);
                    if (added != null)
                        foreach (var p in added) bound.Remove(p);
                    break;
                case Call { IsCache: true, Target: Lambda cacheLambda }:
                    Visit(cacheLambda.Body, bound, free);
                    break;
                case Call call:
                    Visit(call.Target, bound, free);
                    foreach (var arg in call.Args) Visit(arg, bound, free);
                    break;
                case Items items:
                    foreach (var item in items.Values) Visit(item, bound, free);
                    break;
                case Outputs outputs:
                    foreach (var value in outputs.Values) Visit(value, bound, free);
                    break;
            }
            if (locals != null)
                foreach (var local in locals) bound.Remove(local);
        }
    }
}

/// <summary>
/// Conservative value-safety classifier, snapshot builder, and zero-allocation structural comparator.
/// Accepts primitives, strings, SLG lists/trees of safe values, and pure immutable value types
/// (including Rhino analytic structs such as Point3d, Plane, Box, Cylinder, Circle, Transform, Color).
/// Rejects mutable reference types (e.g. Brep, Curve, Surface, Mesh), structs with reference/pointer
/// fields, and retains zero closures across runs.
/// </summary>
internal static class CacheValues
{
    internal static readonly object Absent = new();
    private static readonly object Self = new();

    private enum TypeSafety : byte
    {
        Unsafe = 0,
        Primitive,
        Double,
        Float,
        SafeValueType,
        Immutable,
        InputSentinel
    }

    private sealed record ArrayKey(object[] Items);
    private sealed record TreeKey(string[] Paths, object[][] Branches);
    private sealed record ClosureKey(int LambdaId, object[] Captured);
    private sealed record OverloadKey(ClosureKey[] Cases);

    private static readonly ConcurrentDictionary<Type, TypeSafety> TypeCache = new();
    private static readonly ConcurrentDictionary<Type, Func<object, object, bool>> ValueComparers = new();

    private static TypeSafety Classify(Type type) =>
        TypeCache.GetOrAdd(type, static t => ComputeClassification(t, []));

    private static TypeSafety ComputeClassification(Type type, HashSet<Type> visiting)
    {
        if (type == typeof(double)) return TypeSafety.Double;
        if (type == typeof(float)) return TypeSafety.Float;
        if (type == typeof(bool) || type == typeof(string) || type == typeof(int) || type == typeof(long)
            || type == typeof(decimal) || type == typeof(short) || type == typeof(byte) || type == typeof(sbyte)
            || type == typeof(ushort) || type == typeof(uint) || type == typeof(ulong) || type == typeof(char)
            || type.IsEnum)
            return TypeSafety.Primitive;
        if (type == typeof(MissingInput) || type == typeof(InvalidInput))
            return TypeSafety.InputSentinel;
        if (typeof(IImmutable).IsAssignableFrom(type)) return TypeSafety.Immutable;
        if (!type.IsValueType || type == typeof(IntPtr) || type == typeof(UIntPtr) || type.IsPointer)
            return TypeSafety.Unsafe;
        if (!visiting.Add(type)) return TypeSafety.Unsafe;
        try
        {
            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (field.IsDefined(typeof(System.Runtime.CompilerServices.FixedBufferAttribute), false))
                    return TypeSafety.Unsafe;
                var kind = ComputeClassification(field.FieldType, visiting);
                if (kind is TypeSafety.Unsafe or TypeSafety.InputSentinel) return TypeSafety.Unsafe;
            }
            return TypeSafety.SafeValueType;
        }
        finally { visiting.Remove(type); }
    }

    internal static bool TryValidateResult(object? value, out long expansionCost)
    {
        expansionCost = 0;
        int remaining = SolveCache.MaxResultNodes;
        return Validate(value, ref expansionCost, ref remaining, 0);

        static bool Validate(object? item, ref long cost, ref int remaining, int depth)
        {
            if (item == null || depth > SolveCache.MaxDepth || --remaining < 0) return false;
            if (item is double or bool or string) return true;
            if (item is object[] list)
            {
                cost += list.Length;
                if (list.Length > remaining) return false;
                for (int i = 0; i < list.Length; i++)
                    if (!Validate(list[i], ref cost, ref remaining, depth + 1)) return false;
                return true;
            }
            if (item is Tree tree)
            {
                cost += tree.Branches.Count;
                remaining -= tree.Branches.Count;
                if (remaining < 0) return false;
                foreach (var branch in tree.Branches.Values)
                {
                    cost += branch.Length;
                    if (branch.Length > remaining) return false;
                    for (int i = 0; i < branch.Length; i++)
                        if (!Validate(branch[i], ref cost, ref remaining, depth + 1)) return false;
                }
                return true;
            }
            if (item is Delegate or Runtime.GuardedInput) return false;
            var safety = Classify(item.GetType());
            return safety is TypeSafety.Primitive or TypeSafety.Double or TypeSafety.Float or TypeSafety.SafeValueType or TypeSafety.Immutable;
        }
    }

    internal static bool TryCaptureKey(object? value, Runtime? runtime, ref int remaining, int depth, out object snapshot)
    {
        snapshot = null!;
        if (value == null || depth > SolveCache.MaxDepth || --remaining < 0) return false;
        if (ReferenceEquals(value, Absent)) { snapshot = Absent; return true; }
        if (value is double or bool or string) { snapshot = value; return true; }

        if (value is object[] list)
        {
            if (list.Length > remaining) return false;
            var copy = list.Length == 0 ? [] : new object[list.Length];
            for (int i = 0; i < list.Length; i++)
            {
                if (!TryCaptureKey(list[i], runtime, ref remaining, depth + 1, out var elem)) return false;
                copy[i] = elem;
            }
            snapshot = new ArrayKey(copy);
            return true;
        }

        if (value is Tree tree)
        {
            int count = tree.Branches.Count;
            if (count > remaining) return false;
            remaining -= count;
            var paths = new string[count];
            var branches = new object[count][];
            int b = 0;
            foreach (var (path, items) in tree.Branches)
            {
                if (items.Length > remaining) return false;
                paths[b] = path;
                var copy = items.Length == 0 ? [] : new object[items.Length];
                for (int i = 0; i < items.Length; i++)
                {
                    if (!TryCaptureKey(items[i], runtime, ref remaining, depth + 1, out var elem)) return false;
                    copy[i] = elem;
                }
                branches[b++] = copy;
            }
            snapshot = new TreeKey(paths, branches);
            return true;
        }

        if (value is Raw { Target: Runtime.Closure closure })
        {
            if (!TryCaptureClosure(closure, runtime, ref remaining, depth + 1, out var closureKey)) return false;
            snapshot = closureKey;
            return true;
        }

        if (value is Raw { Target: Runtime.OverloadSet overload })
        {
            var cases = new ClosureKey[overload.Cases.Length];
            for (int i = 0; i < overload.Cases.Length; i++)
            {
                if (!TryCaptureClosure(overload.Cases[i], runtime, ref remaining, depth + 1, out var caseKey)) return false;
                cases[i] = caseKey;
            }
            snapshot = new OverloadKey(cases);
            return true;
        }

        if (value is Delegate) return false;

        var safety = Classify(value.GetType());
        if (safety == TypeSafety.Unsafe) return false;
        snapshot = value;
        return true;
    }

    private static bool TryCaptureClosure(Runtime.Closure closure, Runtime? runtime, ref int remaining, int depth, out ClosureKey key)
    {
        key = null!;
        if (runtime == null || !ReferenceEquals(runtime, closure.Owner) || depth > SolveCache.MaxDepth || !runtime.Plan.Lambdas.TryGetValue(closure.Definition, out var meta))
            return false;
        var free = meta.FreeVars;
        if (free.Length > remaining) return false;
        var captured = free.Length == 0 ? [] : new object[free.Length];
        for (int i = 0; i < free.Length; i++)
        {
            if (!closure.Env.TryGetValue(free[i], out var found))
            {
                if (--remaining < 0) return false;
                captured[i] = Absent;
                continue;
            }
            // A recursive function holds itself.
            if (found is Raw { Target: Runtime.Closure self } && ReferenceEquals(self, closure)) { captured[i] = Self; continue; }
            if (!TryCaptureKey(SolveCache.UnwrapInput(found), runtime, ref remaining, depth + 1, out var elem))
                return false;
            captured[i] = elem;
        }
        key = new ClosureKey(meta.Id, captured);
        return true;
    }

    internal static bool MatchesKey(object? current, object? stored, Runtime? runtime, ref int remaining, int depth)
    {
        if (current == null || stored == null || depth > SolveCache.MaxDepth || --remaining < 0) return false;
        if (ReferenceEquals(current, stored))
        {
            // Arrays and Trees are always stored wrapped in ArrayKey/TreeKey so
            // caller mutation of an input array is always detected by structural comparison.
            if (current is object[] or Tree) return false;
            return true;
        }
        if (ReferenceEquals(current, Absent) || ReferenceEquals(stored, Absent)) return false;

        if (stored is ArrayKey arrayKey)
        {
            if (current is not object[] list || list.Length != arrayKey.Items.Length) return false;
            for (int i = 0; i < list.Length; i++)
                if (!MatchesKey(list[i], arrayKey.Items[i], runtime, ref remaining, depth + 1)) return false;
            return true;
        }

        if (stored is TreeKey treeKey)
        {
            if (current is not Tree tree || tree.Branches.Count != treeKey.Paths.Length) return false;
            int b = 0;
            foreach (var (path, items) in tree.Branches)
            {
                if (!string.Equals(path, treeKey.Paths[b], StringComparison.Ordinal)) return false;
                var expected = treeKey.Branches[b++];
                if (items.Length != expected.Length) return false;
                for (int i = 0; i < items.Length; i++)
                    if (!MatchesKey(items[i], expected[i], runtime, ref remaining, depth + 1)) return false;
            }
            return true;
        }

        if (stored is ClosureKey closureKey)
        {
            return current is Raw { Target: Runtime.Closure closure }
                && MatchesClosure(closure, closureKey, runtime, ref remaining, depth + 1);
        }

        if (stored is OverloadKey overloadKey)
        {
            if (current is not Raw { Target: Runtime.OverloadSet overload }
                || overload.Cases.Length != overloadKey.Cases.Length) return false;
            for (int i = 0; i < overload.Cases.Length; i++)
                if (!MatchesClosure(overload.Cases[i], overloadKey.Cases[i], runtime, ref remaining, depth + 1)) return false;
            return true;
        }

        var type = current.GetType();
        if (type != stored.GetType()) return false;

        if (current is double a)
            return BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits((double)stored);
        if (current is bool ba) return ba == (bool)stored;
        if (current is string sa) return string.Equals(sa, (string)stored, StringComparison.Ordinal);
        if (current is float fa)
            return BitConverter.SingleToInt32Bits(fa) == BitConverter.SingleToInt32Bits((float)stored);

        var safety = Classify(type);
        if (safety is TypeSafety.Unsafe or TypeSafety.Immutable) return false;
        if (safety == TypeSafety.SafeValueType)
            return ValueComparers.GetOrAdd(type, BuildValueComparer)(current, stored);
        return object.Equals(current, stored);
    }

    private static bool MatchesClosure(Runtime.Closure closure, ClosureKey expected, Runtime? runtime, ref int remaining, int depth)
    {
        if (runtime == null || !ReferenceEquals(runtime, closure.Owner) || depth > SolveCache.MaxDepth || !runtime.Plan.Lambdas.TryGetValue(closure.Definition, out var meta))
            return false;
        if (meta.Id != expected.LambdaId || meta.FreeVars.Length != expected.Captured.Length) return false;
        for (int i = 0; i < meta.FreeVars.Length; i++)
        {
            object? current = closure.Env.TryGetValue(meta.FreeVars[i], out var found)
                ? SolveCache.UnwrapInput(found)
                : Absent;
            if (current is Raw { Target: Runtime.Closure self } && ReferenceEquals(self, closure))
            {
                if (!ReferenceEquals(expected.Captured[i], Self)) return false;
                continue;
            }
            if (!MatchesKey(current, expected.Captured[i], runtime, ref remaining, depth + 1))
                return false;
        }
        return true;
    }

    // Copy only validated cache entries, on insertion and retrieval. Branch arrays
    // and nested lists can be changed by callers of the public embedding API.
    internal static object DetachOutput(object value)
    {
        if (value is Tree tree)
        {
            var branches = new object[tree.Count][];
            for (int i = 0; i < branches.Length; i++)
                branches[i] = (object[])DetachOutput(tree.Values[i]);
            return Tree.FromPrevalidated(tree.Paths, branches, tree.IsFlat);
        }
        if (value is not object[] list || list.Length == 0) return value;
        var copy = (object[])list.Clone();
        for (int i = 0; i < copy.Length; i++)
            if (copy[i] is object[] or Tree) copy[i] = DetachOutput(copy[i]);
        return copy;
    }

    // Compile a zero-allocation bit-exact field comparator per pure value type.
    // Avoids ValueType.Equals reflection/boxing on Rhino structs like Box and Cylinder.
    private static readonly MethodInfo DoubleBits = typeof(BitConverter).GetMethod(nameof(BitConverter.DoubleToInt64Bits), [typeof(double)])!;
    private static readonly MethodInfo FloatBits = typeof(BitConverter).GetMethod(nameof(BitConverter.SingleToInt32Bits), [typeof(float)])!;
    private static readonly MethodInfo StringEq = typeof(string).GetMethod(nameof(string.Equals), [typeof(string), typeof(string), typeof(StringComparison)])!;

    private static Func<object, object, bool> BuildValueComparer(Type type)
    {
        var leftObj = Expression.Parameter(typeof(object), "left");
        var rightObj = Expression.Parameter(typeof(object), "right");
        var left = Expression.Variable(type, "a");
        var right = Expression.Variable(type, "b");
        var body = Expression.Block(
            [left, right],
            Expression.Assign(left, Expression.Unbox(leftObj, type)),
            Expression.Assign(right, Expression.Unbox(rightObj, type)),
            BuildComparison(left, right, type));
        return Expression.Lambda<Func<object, object, bool>>(body, leftObj, rightObj).Compile();
    }

    private static Expression BuildComparison(Expression left, Expression right, Type type)
    {
        if (type == typeof(double))
            return Expression.Equal(Expression.Call(DoubleBits, left), Expression.Call(DoubleBits, right));
        if (type == typeof(float))
            return Expression.Equal(Expression.Call(FloatBits, left), Expression.Call(FloatBits, right));
        if (type == typeof(string))
            return Expression.Call(StringEq, left, right, Expression.Constant(StringComparison.Ordinal));
        if (type.IsPrimitive || type.IsEnum || type == typeof(decimal))
            return Expression.Equal(left, right);

        Expression? combined = null;
        foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            var cmp = BuildComparison(Expression.Field(left, field), Expression.Field(right, field), field.FieldType);
            combined = combined == null ? cmp : Expression.AndAlso(combined, cmp);
        }
        return combined ?? Expression.Constant(true);
    }
}
