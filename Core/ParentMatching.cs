namespace Slg;

/// <summary>Explicit ancestor lookup. Ordinary tree operations still require exact paths.</summary>
public static class ParentMatching
{
    public static void Register(Dictionary<string, object> globals, Func<object, object[], object> invoke)
    {
        globals.TryAdd("parent_branch", (Raw)(args => args is [var lookup, var path]
            ? FindForPath(TreeAccess.AsTree(lookup), path)
            : throw new ArgumentException("Expected parent_branch(lookup, path), e.g. parent_branch(rates, [0, 2, 7]).")));

        globals.TryAdd("align_parent", (Raw)(args => args is [var target, var lookup]
            ? Align(TreeAccess.AsTree(target), TreeAccess.AsTree(lookup), null, MatchMode.Longest)
            : throw new ArgumentException("Expected align_parent(target, lookup).")));

        globals.TryAdd("match_parent", (Raw)(args =>
        {
            if (args.Length is not (3 or 4) || args[2] is not (Native or Raw))
                throw new ArgumentException("Expected match_parent(target, lookup, (item, parent) -> value [, mode]).");
            MatchMode mode = MatchMode.Longest;
            if (args.Length == 4)
            {
                if (args[3] is not string modeText || modeText is not ("longest" or "shortest" or "cycle" or "strict"))
                    throw new ArgumentException("Use a matching mode of \"longest\", \"shortest\", \"cycle\" or \"strict\".");
                mode = Shapes.ParseMode(modeText);
            }
            return Align(TreeAccess.AsTree(args[0]), TreeAccess.AsTree(args[1]), row => invoke(args[2], row), mode);
        }));
    }

    private static object[] FindForPath(Tree lookup, object path)
    {
        Span<char> buffer = stackalloc char[128];
        if (TreeAccess.TryFormatPathKey(path, buffer, out int written, out string? overflow))
        {
            var span = buffer[..written];
            if (lookup.Paths.TryFindAncestor(span, out int idx))
                return lookup.Values[idx];
            throw MissingAncestor(new string(span));
        }
        if (lookup.Paths.TryFindAncestor(overflow!.AsSpan(), out int index))
            return lookup.Values[index];
        throw MissingAncestor(overflow!);
    }

    private static InvalidOperationException MissingAncestor(string path) =>
        new($"No exact or ancestor branch for target {{{path}}}. Add a matching lookup path or one of its parents.");

    private static Tree Align(Tree target, Tree lookup, Func<object[], object>? apply, MatchMode mode)
    {
        int targetCount = target.Count;
        ExpansionBudget.Reserve(targetCount);
        if (targetCount == 0) return Tree.Empty;

        var targetKeys = target.Paths.Keys;
        var targetValues = target.Values;
        var lookupKeys = lookup.Paths.Keys;
        var lookupValues = lookup.Values;
        int lookupCount = lookupKeys.Length;

        if (lookupCount == 0)
            throw MissingAncestor(targetKeys[0]);

        var dstValues = new object[targetCount][];
        long flatRemaining = ExpansionBudget.Limit - 1;

        if (ReferenceEquals(target.Paths, lookup.Paths))
        {
            for (int i = 0; i < targetCount; i++)
            {
                var result = ApplyMatch(targetKeys[i], targetValues[i], lookupKeys[i], lookupValues[i], apply, mode);
                Tree.Inspect(result, ref flatRemaining);
                dstValues[i] = result;
            }
            return Tree.FromPrevalidated(target.Paths, dstValues, flatRemaining >= 0);
        }

        if (lookupCount == 1)
        {
            string onlyKey = lookupKeys[0];
            var onlyItems = lookupValues[0];
            for (int i = 0; i < targetCount; i++)
            {
                string path = targetKeys[i];
                if (!TreePaths.IsPrefixOrEqual(onlyKey.AsSpan(), path.AsSpan()))
                    throw MissingAncestor(path);
                var result = ApplyMatch(path, targetValues[i], onlyKey, onlyItems, apply, mode);
                Tree.Inspect(result, ref flatRemaining);
                dstValues[i] = result;
            }
            return Tree.FromPrevalidated(target.Paths, dstValues, flatRemaining >= 0);
        }

        // When target is tiny compared to a large lookup tree, probe lookup's
        // zero-allocation span index directly instead of scanning all lookup keys.
        bool useIndexedLookup = lookup.Paths.HasHashTable
            ? lookupCount > targetCount * 4
            : lookupCount > targetCount * 8 && lookupCount > 32;

        if (useIndexedLookup)
        {
            if (targetCount >= 4)
            {
                var table = lookup.Paths.EnsureHashTable();
                for (int i = 0; i < targetCount; i++)
                {
                    string path = targetKeys[i];
                    if (!lookup.Paths.TryFindAncestorIndexed(path.AsSpan(), table, out int parentIndex))
                        throw MissingAncestor(path);
                    var result = ApplyMatch(path, targetValues[i], lookupKeys[parentIndex], lookupValues[parentIndex], apply, mode);
                    Tree.Inspect(result, ref flatRemaining);
                    dstValues[i] = result;
                }
            }
            else
            {
                for (int i = 0; i < targetCount; i++)
                {
                    string path = targetKeys[i];
                    if (!lookup.Paths.TryFindAncestor(path.AsSpan(), out int parentIndex))
                        throw MissingAncestor(path);
                    var result = ApplyMatch(path, targetValues[i], lookupKeys[parentIndex], lookupValues[parentIndex], apply, mode);
                    Tree.Inspect(result, ref flatRemaining);
                    dstValues[i] = result;
                }
            }
            return Tree.FromPrevalidated(target.Paths, dstValues, flatRemaining >= 0);
        }

        // Both trees are sorted in canonical lexicographic path order, so every
        // ancestor precedes all its descendants as a contiguous interval.
        // Maintain the active ancestor chain on a monotonic stack in O(N + M).
        Span<int> stack = stackalloc int[64];
        int[]? heapStack = null;
        int top = 0;
        int lookupCursor = 0;

        for (int i = 0; i < targetCount; i++)
        {
            string targetPath = targetKeys[i];
            var targetSpan = targetPath.AsSpan();

            while (lookupCursor < lookupCount && TreePaths.ComparePaths(lookupKeys[lookupCursor].AsSpan(), targetSpan) <= 0)
            {
                var candidateSpan = lookupKeys[lookupCursor].AsSpan();
                while (top > 0 && !TreePaths.IsPrefixOrEqual(lookupKeys[stack[top - 1]].AsSpan(), candidateSpan))
                    top--;

                if (top == stack.Length)
                {
                    int nextSize = stack.Length * 2;
                    if (heapStack is null)
                    {
                        heapStack = new int[nextSize];
                        stack.CopyTo(heapStack);
                    }
                    else
                    {
                        Array.Resize(ref heapStack, nextSize);
                    }
                    stack = heapStack;
                }
                stack[top++] = lookupCursor++;
            }

            while (top > 0 && !TreePaths.IsPrefixOrEqual(lookupKeys[stack[top - 1]].AsSpan(), targetSpan))
                top--;

            if (top == 0)
                throw MissingAncestor(targetPath);

            int parentIndex = stack[top - 1];
            var result = ApplyMatch(targetPath, targetValues[i], lookupKeys[parentIndex], lookupValues[parentIndex], apply, mode);
            Tree.Inspect(result, ref flatRemaining);
            dstValues[i] = result;
        }

        return Tree.FromPrevalidated(target.Paths, dstValues, flatRemaining >= 0);
    }

    private static object[] ApplyMatch(
        string targetPath,
        object[] items,
        string parentPath,
        object[] parentItems,
        Func<object[], object>? apply,
        MatchMode mode)
    {
        try
        {
            if (apply == null)
            {
                // Shared arrays still expand logically across all descendant paths.
                ExpansionBudget.Reserve(parentItems.Length);
                return parentItems;
            }
            return (object[])Shapes.LiftBinary(apply, items, parentItems, mode);
        }
        // Keep only the innermost target/lookup pair. Wrapping at every
        // recursive call can exhaust the stack while handling an error.
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or ArithmeticException
            && !ex.Data.Contains(typeof(ParentMatching)))
        {
            var error = new InvalidOperationException(
                $"Target {{{targetPath}}}, lookup {{{parentPath}}}: {ex.Message}", ex);
            error.Data[typeof(ParentMatching)] = true;
            // Preserve a callback's original location for editor navigation.
            if (ex.Data.Contains(typeof(Runtime))) error.Data[typeof(Runtime)] = true;
            throw error;
        }
    }
}
