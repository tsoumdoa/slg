namespace Slg;

/// <summary>Explicit ancestor lookup. Ordinary tree operations still require exact paths.</summary>
public static class ParentMatching
{
    public static void Register(Dictionary<string, object> globals, Func<object, object[], object> invoke)
    {
        globals.TryAdd("parent_branch", (Raw)(args => args is [var lookup, var path]
            ? Find(AsTree(lookup), TreeAccess.PathKey(path)).Items
            : throw new ArgumentException("Expected parent_branch(lookup, path), e.g. parent_branch(rates, [0, 2, 7]).")));

        globals.TryAdd("align_parent", (Raw)(args => args is [var target, var lookup]
            ? Align(AsTree(target), AsTree(lookup), null, "longest")
            : throw new ArgumentException("Expected align_parent(target, lookup).")));

        globals.TryAdd("match_parent", (Raw)(args =>
        {
            if (args.Length is not (3 or 4) || args[2] is not (Native or Raw))
                throw new ArgumentException("Expected match_parent(target, lookup, (item, parent) -> value [, mode]).");
            if (args.Length == 4 && args[3] is not ("longest" or "shortest" or "cycle" or "strict"))
                throw new ArgumentException("Use a matching mode of \"longest\", \"shortest\", \"cycle\" or \"strict\".");
            return Align(AsTree(args[0]), AsTree(args[1]), row => invoke(args[2], row),
                args.Length == 4 ? (string)args[3] : "longest");
        }));
    }

    // A single GH branch at {0} may arrive as just its contents. Keep an
    // existing tree intact, including any list-valued items awaiting output.
    private static Tree AsTree(object value) => value as Tree ?? Shapes.ToTree(value);

    private static (string Path, object[] Items) Find(Tree lookup, string path)
    {
        // Strip one complete component per step. {0;2} cannot match {0;20}.
        var key = path;
        while (true)
        {
            if (lookup.Branches.TryGetValue(key, out var items)) return (key, items);
            int split = key.LastIndexOf(';');
            if (split < 0) throw new InvalidOperationException(
                $"No exact or ancestor branch for target {{{path}}}. Add a matching lookup path or one of its parents.");
            key = key[..split];
        }
    }

    private static Tree Align(Tree target, Tree lookup, Func<object[], object>? apply, string mode)
    {
        return target.MapBranches((path, items) =>
        {
            var parent = Find(lookup, path);
            try
            {
                if (apply == null)
                {
                    // Shared arrays still expand logically across all descendant paths.
                    ExpansionBudget.Reserve(parent.Items.Length);
                    return parent.Items;
                }
                return (object[])Shapes.Lift(apply, [items, parent.Items], mode);
            }
            // Keep only the innermost target/lookup pair. Wrapping at every
            // recursive call can exhaust the stack while handling an error.
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or ArithmeticException
                && !ex.Data.Contains(typeof(ParentMatching)))
            {
                var error = new InvalidOperationException(
                    $"Target {{{path}}}, lookup {{{parent.Path}}}: {ex.Message}", ex);
                error.Data[typeof(ParentMatching)] = true;
                // Preserve a callback's original location for editor navigation.
                if (ex.Data.Contains(typeof(Runtime))) error.Data[typeof(Runtime)] = true;
                throw error;
            }
        });
    }
}
