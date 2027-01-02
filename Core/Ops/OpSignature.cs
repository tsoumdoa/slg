namespace Slg;

/// <summary>
/// The readable form of an overload, such as "nearest(point: Point, among: Point[], [count = 1]) → Point[]".
/// A parameter without a type is a Number and one in brackets is optional. A capitalized name that is not an
/// SLG type stands for any type and links the parameters to the result: Item for one item, Value for a value
/// that stays whole.
/// </summary>
internal sealed class OpSignature
{
    internal sealed class Parameter
    {
        internal string Text { get; }
        internal string Name { get; }
        internal string Type { get; }
        internal bool Optional { get; }
        internal bool IsCallback { get; }
        /// <summary>The type without list levels. Several when any of them works.</summary>
        internal string[] Leaves { get; }
        /// <summary>Stands for any type.</summary>
        internal bool IsVariable { get; }
        /// <summary>Takes a list or a tree as it is.</summary>
        internal bool IsWhole { get; }
        /// <summary>List levels it consumes.</summary>
        internal int Rank { get; }

        /// <param name="text">How it is written, when that is already known.</param>
        internal Parameter(string name, string type, bool optional = false, string fallback = "", string? text = null)
        {
            Name = name;
            Type = type;
            Optional = optional;
            string typed = name + (type == "Number" ? "" : ": " + type);
            Text = text ?? (!optional ? typed : fallback.Length == 0 ? $"[{typed}]" : $"[{typed} = {fallback}]");
            IsCallback = type.Contains("->", StringComparison.Ordinal);
            Rank = IsCallback ? 0 : RankOf(type);
            Leaves = IsCallback ? [] : LeafOf(type).Split('|', StringSplitOptions.TrimEntries);
            IsVariable = Leaves is [var leaf] && !Editing.IsType(leaf);
            IsWhole = Leaves is ["Tree"] or ["Value"];
        }

        /// <summary>List levels of the argument to match around this parameter. A tree is no list of lists, and a
        /// parameter for one takes each tree in a list.</summary>
        internal int Lift(ArgumentKind argument) => Type == "Tree" ? argument.Outside
            : IsWhole || IsCallback || IsVariable && Rank > 0 ? 0 : Math.Max(argument.Outside, argument.Rank - Rank);

        /// <summary>The argument is taken apart before this parameter can use it.</summary>
        internal bool IsDeeper(ArgumentKind argument) => Lift(argument) > 0 || argument.IsTree && !IsWhole;

        // 2 for the same type, 1 when it converts, 0 for a list that becomes a tree, otherwise -1.
        internal int Score(ArgumentKind argument)
        {
            if (argument.Type.Length == 0) return 2;
            if (IsCallback) return argument.Type == "Function" ? 2 : -1;
            int best = IsVariable || IsWhole ? 2 : -1;
            foreach (string leaf in Leaves) best = Math.Max(best, Conversions.Score(argument.Type, leaf));
            if (Type == "Tree" && !argument.IsTree && argument.Outside == 0) return 0;
            // A single value becomes a list of one.
            return best == 2 && argument.Rank - argument.Outside < Rank ? 1 : best;
        }
    }

    internal string Text { get; }
    internal string Name { get; }
    internal Parameter[] Parameters { get; }
    internal int Required { get; }
    internal string Result { get; }
    /// <summary>The name and parameters without the result.</summary>
    internal string Call { get; }
    /// <summary>The signature without its first parameter, as a pipe shows it.</summary>
    internal string PipeText { get; }

    /// <param name="result">The type, which notes can follow after a run of spaces.</param>
    internal OpSignature(string name, Parameter[] parameters, string result)
    {
        Name = name;
        Parameters = parameters;
        Required = parameters.Count(p => !p.Optional);
        Result = result.Split("   ")[0].Trim();
        string tail = result.Length == 0 ? "" : " → " + result;
        Call = Write(parameters);
        Text = Call + tail;
        PipeText = Write(parameters.Skip(1)) + tail;

        string Write(IEnumerable<Parameter> shown) => $"{name}({string.Join(", ", shown.Select(p => p.Text))})";
    }

    internal static OpSignature Parse(string text)
    {
        int open = text.IndexOf('(');
        var parts = Split(text, open + 1, out int close);
        string tail = text[close..].TrimStart();
        return new(text[..open], parts.ConvertAll(Read).ToArray(), tail.StartsWith('→') ? tail[1..].TrimStart() : tail);

        static Parameter Read(string text)
        {
            bool optional = text.StartsWith('[') && text.EndsWith(']');
            string body = optional ? text[1..^1] : text;
            if (body.IndexOf(" = ", StringComparison.Ordinal) is > 0 and var equals) body = body[..equals];
            int colon = body.IndexOf(':');
            return colon < 0 ? new(body.Trim(), "Number", optional, text: text)
                : new(body[..colon].Trim(), body[(colon + 1)..].Trim(), optional, text: text);
        }
    }

    // More than all the levels that can be matched around an overload.
    private const int LastResort = 1001;

    /// <summary>
    /// The overload for these arguments. The runtime and type inference choose alike: one that takes them as
    /// they are, then one that converts them, then the one with the fewest list levels matched around it. A
    /// list becomes a tree only when nothing else works. The first declared wins a tie.
    /// </summary>
    /// <param name="tied">An equally good overload has another result.</param>
    /// <param name="apart">Only consider those that take a list or a tree apart.</param>
    internal static OpSignature? Choose(OpSignature[] overloads, ArgumentKind[] args, out bool tied, bool apart = false)
    {
        OpSignature? best = null;
        int least = int.MaxValue;
        tied = false;
        foreach (var overload in overloads)
        {
            if (overload.Fit(args) is not (>= 0 and var fit) || fit > least || apart && fit < 2) continue;
            tied = fit == least && (tied || overload.Result != best!.Result);
            if (fit < least) (best, least) = (overload, fit);
        }
        return best;
    }

    /// <summary>It takes these types as they are, perhaps with lists and trees matched around it.</summary>
    internal bool Suits(ArgumentKind[] args) => Fit(args) is >= 0 and var fit && fit % 2 == 0;

    private int Fit(ArgumentKind[] args)
    {
        if (args.Length < Required || args.Length > Parameters.Length) return -1;
        int lists = 0, trees = 0, converts = 0;
        for (int i = 0; i < args.Length; i++)
        {
            int score = Parameters[i].Score(args[i]);
            if (score < 0) return -1;
            if (score < 2) converts = Math.Max(converts, score == 1 ? 1 : LastResort);
            lists = Math.Max(lists, Parameters[i].Lift(args[i]));
            // All trees are matched together, before any list.
            if (args[i].IsTree && Parameters[i].IsDeeper(args[i])) trees = 1;
        }
        return 2 * (lists + trees) + converts;
    }

    internal static int RankOf(string type)
    {
        int rank = 0;
        while (type.EndsWith("[]", StringComparison.Ordinal)) { rank++; type = type[..^2]; }
        return rank;
    }

    internal static string LeafOf(string type) => type.Replace("[]", "");

    /// <summary>Types of the arguments and the result of "Item -> Number" or "(State, Item) -> State".</summary>
    internal static (string[] Arguments, string Result) Callback(string type)
    {
        int arrow = type.IndexOf("->", StringComparison.Ordinal);
        string left = type[..arrow].Trim(), right = type[(arrow + 2)..].Trim();
        return (left.StartsWith('(') ? Split(left, 1, out _).ToArray() : [left], right);
    }

    /// <summary>The parts between commas up to the bracket that closes the list, and the place after it.</summary>
    internal static List<string> Split(string text, int start, out int end)
    {
        var parts = new List<string>();
        int depth = 0;
        for (int i = start; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '"')
                while (++i < text.Length && text[i] != '"') { if (text[i] == '\\') i++; }
            else if (c is '(' or '[' or '{') depth++;
            else if (c is ')' or ']' or '}' && depth > 0) depth--;
            else if (depth == 0 && c is ',' or ')' or ']' or '}')
            {
                if (text[start..i].Trim() is { Length: > 0 } part) parts.Add(part);
                start = i + 1;
                if (c == ',') continue;
                end = start;
                return parts;
            }
        }
        throw new FormatException($"Unbalanced signature: {text}");
    }
}
