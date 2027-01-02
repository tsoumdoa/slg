namespace Slg;

public static partial class Editing
{
    internal sealed partial class TypeProbe
    {
        // The declared signature decides everything: take the overload the runtime would call, bind its type
        // variables, run the callbacks over them and wrap the result in the lists or trees that matching adds.
        // Null means that no overload takes these types, so an older function may.
        private Hint? Invoke(Op op, Hint[] args)
        {
            // An empty list calls nothing. The types next to it still tell overloads apart, but need not fit any.
            bool empty = Array.Exists(args, a => a is { Rank: > 0, Length: 0 });
            var kinds = Array.ConvertAll(args, a => new ArgumentKind(a is { Rank: > 0, Length: 0 } ? "" : a.Shape == "Function" ? a.Shape : a.Type, a.Rank, a.Shape == "Tree", Outside(a)));
            var signature = OpSignature.Choose(op.Signatures, kinds, out bool tied);
            if (signature == null && empty) signature = OpSignature.Choose(op.Signatures, Array.ConvertAll(kinds, k => k with { Type = "" }), out tied);
            if (signature == null) return null;
            // An unknown argument only settles a result that the candidates share. An empty list runs the first one.
            if (tied && Array.Exists(args, a => a.Type.Length == 0 && a.Shape != "Function" && a is not { Rank: > 0, Length: 0 })) return new Hint("");

            var bound = new Bindings();
            int lifted = 0;
            var trees = new HashSet<int>();
            for (int i = 0; i < args.Length; i++)
            {
                var parameter = signature.Parameters[i];
                if (parameter.IsCallback) continue;
                // Take the argument apart as matching does and note the levels that are trees.
                var item = args[i];
                int lift = parameter.Lift(kinds[i]);
                lifted = Math.Max(lifted, lift);
                for (int level = 0; level <= lift && !parameter.IsWhole; level++)
                {
                    if (item.Shape == "Tree") trees.Add(level);
                    if (level < lift) item = item.Item;
                }
                // Geometry keeps the type of whatever it receives.
                if (parameter.Leaves is ["Geometry"]) bound.Add("Geometry", args[i].Type);
                // So does a whole tree. A list turns its rows into branches.
                if (parameter.Type == "Tree") bound.Add("Tree", new Hint(args[i].Type, Shape: "Tree", Nested: args[i].Shape == "Tree" ? args[i].Nested : 0));
                if (!parameter.IsVariable) continue;
                for (int level = parameter.Rank; level > 0; level--) item = item.Item;
                if (args[i] is { Rank: > 0, Length: 0 }) bound.Learn(parameter.Leaves[0], item);
                else bound.Add(parameter.Leaves[0], item);
            }
            for (int i = 0; i < args.Length; i++)
            {
                if (!signature.Parameters[i].IsCallback) continue;
                var (from, to) = OpSignature.Callback(signature.Parameters[i].Type);
                var output = args[i].Apply?.Invoke(this, Array.ConvertAll(from, bound.Resolve)) ?? new Hint("");
                for (int level = OpSignature.RankOf(to); level > 0; level--) output = output.Item;
                string leaf = OpSignature.LeafOf(to);
                if (!IsType(leaf)) bound.Learn(leaf, output);
            }
            var result = signature.Result != "Tree" ? bound.Resolve(signature.Result)
                : (Array.Exists(signature.Parameters, p => p.Type == "Tree") ? bound.Resolve("Tree") : args[0].Type) with { Shape = "Tree" };
            for (int level = lifted; level >= 0; level--)
            {
                if (level < lifted) result = result.Wrapped("List", empty && level == lifted - 1 ? 0 : null);
                if (trees.Contains(level)) result = result.AsBranch();
            }
            return result;
        }

        /// <summary>Lists that hold a tree.</summary>
        private static int Outside(Hint hint)
        {
            int lists = 0;
            for (; hint.Shape == "List"; hint = hint.Item) lists++;
            return hint.Shape == "Tree" ? lists : 0;
        }

        /// <summary>What the type variables of a signature stand for.</summary>
        private struct Bindings
        {
            private Dictionary<string, Hint>? known;

            // Items of different types have no common one.
            internal void Add(string name, Hint hint)
            {
                known ??= new(StringComparer.Ordinal);
                if (known.TryGetValue(name, out var other) && other.Kind != "" && hint.Kind != ""
                    && (other.Type, other.Shape, other.Rank) != (hint.Type, hint.Shape, hint.Rank)) hint = new Hint("");
                known[name] = hint;
            }

            /// <summary>A callback or an empty list only fills a gap.</summary>
            internal void Learn(string name, Hint hint)
            {
                known ??= new(StringComparer.Ordinal);
                if (!known.TryGetValue(name, out var other) || other.Kind == "") known[name] = hint;
            }

            internal readonly Hint Resolve(string type)
            {
                string leaf = OpSignature.LeafOf(type);
                var hint = known != null && known.TryGetValue(leaf, out var found) ? found : new Hint(IsType(leaf) && leaf != "Geometry" ? leaf : "");
                for (int level = OpSignature.RankOf(type); level > 0; level--) hint = hint.Wrapped("List");
                return hint;
            }
        }
    }
}
