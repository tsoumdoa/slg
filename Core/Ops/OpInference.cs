namespace Slg;

public static partial class Editing
{
    internal sealed partial class TypeProbe
    {
        // The declared signature decides everything: pick the overload that fits the arguments,
        // bind its type variables, run the callbacks over them and wrap the result in the lists
        // or trees that matching adds around it.
        private Hint Invoke(Op op, Hint[] args)
        {
            // An empty list calls nothing, so the types next to it do not matter.
            bool empty = Array.Exists(args, a => a is { Rank: > 0, Length: 0 });
            if (Select(op.Signatures, empty ? Array.ConvertAll(args, _ => new Hint("")) : args) is not { } signature) return "";
            var bound = new Dictionary<string, Hint>(StringComparer.Ordinal);
            int lifted = 0;
            bool tree = false;
            // Beside a list or a function, a parameter for any value takes a list as that value.
            bool whole = Array.Exists(signature.Parameters, p => p.Rank > 0 || p.IsCallback);
            for (int i = 0; i < args.Length; i++)
            {
                var parameter = signature.Parameters[i];
                if (parameter.IsCallback) continue;
                tree |= args[i].Shape == "Tree" && parameter.Type != "Tree";
                if (parameter.Leaves is not [var leaf, ..] || leaf == "Tree") continue;
                if (IsType(leaf))
                {
                    // Geometry keeps the type of whatever it receives.
                    if (leaf == "Geometry") bound.TryAdd(leaf, args[i].Type);
                    lifted = Math.Max(lifted, args[i].Rank - parameter.Rank);
                    continue;
                }
                var item = args[i];
                for (int level = 0; level < parameter.Rank; level++) item = item.Item;
                if (parameter.Rank == 0 && op.Matches && !whole)
                {
                    lifted = Math.Max(lifted, item.Rank);
                    item = item.Type;
                }
                if (args[i] is { Rank: > 0, Length: 0 }) bound.TryAdd(leaf, item);
                // Items of different types have no common one.
                else if (bound.TryGetValue(leaf, out var other) && other.Kind != "" && (other.Type, other.Shape, other.Rank) != (item.Type, item.Shape, item.Rank))
                    bound[leaf] = new Hint("");
                else bound[leaf] = item;
            }
            for (int i = 0; i < args.Length; i++)
            {
                if (!signature.Parameters[i].IsCallback) continue;
                var (from, to) = OpSignature.Callback(signature.Parameters[i].Type);
                var output = args[i].Apply?.Invoke(this, Array.ConvertAll(from, type => Resolve(type, bound))) ?? new Hint("");
                for (int level = OpSignature.RankOf(to); level > 0; level--) output = output.Item;
                string leaf = to.Replace("[]", "");
                if (!IsType(leaf) && (!bound.TryGetValue(leaf, out var known) || known.Kind == "")) bound[leaf] = output;
            }
            var result = signature.Result == "Tree" ? new Hint(args[0].Type, Shape: "Tree") : Resolve(signature.Result, bound);
            for (int level = lifted; level > 0; level--) result = result.Wrapped("List", empty && level == 1 ? 0 : null);
            return tree && result.Shape != "Tree" ? result.AsBranch() : result;
        }

        private static Hint Resolve(string type, Dictionary<string, Hint> bound)
        {
            string leaf = type.Replace("[]", "");
            var hint = bound.TryGetValue(leaf, out var known) ? known : new Hint(IsType(leaf) && leaf != "Geometry" ? leaf : "");
            for (int level = OpSignature.RankOf(type); level > 0; level--) hint = hint.Wrapped("List");
            return hint;
        }

        // Unknown arguments fit every overload, so they only settle a result all candidates share.
        private static OpSignature? Select(OpSignature[] signatures, Hint[] args)
        {
            OpSignature? best = null;
            int bestScore = -1;
            bool ambiguous = false;
            foreach (var signature in signatures)
            {
                if (args.Length < signature.Required || args.Length > signature.Parameters.Length) continue;
                int score = 0;
                for (int i = 0; i < args.Length && score >= 0; i++)
                {
                    var parameter = signature.Parameters[i];
                    if (parameter.IsCallback || args[i].Type == "" || !parameter.Leaves.All(IsType)) continue;
                    int fit = parameter.Leaves.Max(leaf => leaf == "Geometry" ? SlgTypes.Score(args[i].Type, leaf)
                        : Conversions.Score(args[i].Type, leaf));
                    score = fit < 0 ? -1 : score + fit;
                }
                if (score < 0 || score < bestScore) continue;
                ambiguous = score == bestScore && best!.Result != signature.Result;
                if (score == bestScore) continue;
                best = signature;
                bestScore = score;
            }
            return ambiguous ? null : best;
        }
    }
}
