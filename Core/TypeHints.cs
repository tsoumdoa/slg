namespace Slg;

public static partial class Editing
{
    public sealed record TypeHint(int Start, int Length, string Name, string Type);

    /// <summary>Capture lexical hints once per valid draft. Never run user code.</summary>
    public static TypeHint[] InferHints(string source, IReadOnlyDictionary<string, string>? types,
        out IReadOnlyDictionary<string, string> outputs)
    {
        var sites = new Dictionary<Expr, Name[]>(ReferenceEqualityComparer.Instance);
        var program = Parser.ParseForHints(source, sites);
        var starts = new List<int> { 0 };
        for (int i = 0; i < source.Length; i++)
        {
            if (source[i] is not ('\r' or '\n')) continue;
            if (source[i] == '\r' && i + 1 < source.Length && source[i + 1] == '\n') i++;
            starts.Add(i + 1);
        }
        var hints = new SortedDictionary<int, TypeHint?>();
        void Record(Expr node, int index, string type)
        {
            if (type.Length == 0) return;
            Name? site = node switch
            {
                Name value => value,
                Call call => call.Site,
                _ => sites[node][index]
            };
            if (site == null || site.Line <= 0) return;
            int start = starts[site.Line - 1] + site.Column - 1;
            string token = site.Id.TrimStart('.');
            // Direction pipes introduce a synthetic move() at the axis location.
            if (!source.AsSpan(start).StartsWith(token, StringComparison.Ordinal)
                || !char.IsAsciiLetter(token[0]) && token[0] is not ('_' or ':')) return;
            if (node is Call { IsPipe: true, Site.Id: "move" }
                && !source.AsSpan(start + token.Length).TrimStart().StartsWith("(")) return;
            // A generic lambda can run at multiple types. Never present the
            // last invocation as if it were the sole possible type.
            if (hints.TryGetValue(start, out var previous))
            {
                if (previous?.Type != type) hints[start] = null;
                return;
            }
            hints.Add(start, new TypeHint(start, token.Length, site.Id, type));
        }

        outputs = new TypeProbe(types, probing: true, observe: Record).Analyze(program);
        return hints.Values.OfType<TypeHint>().ToArray();
    }
}
