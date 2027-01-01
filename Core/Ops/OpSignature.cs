namespace Slg;

/// <summary>
/// A readable signature such as "nearest(point: Point, among: Point[], [count = 1]) → Point[]".
/// A parameter without a type is a Number and one in brackets is optional. A capitalized name that
/// is not an SLG type, such as Item, stands for any type and links parameters to the result.
/// </summary>
internal sealed class OpSignature
{
    internal sealed record Parameter(string Text, string Name, string Type, bool Optional)
    {
        internal bool IsCallback => Type.Contains("->", StringComparison.Ordinal);
        internal int Rank => IsCallback ? 0 : RankOf(Type);
        internal string[] Leaves => Type.Replace("[]", "").Split('|', StringSplitOptions.TrimEntries);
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

    private OpSignature(string text)
    {
        Text = text;
        int open = text.IndexOf('(');
        int close = Close(text, open);
        Name = text[..open];
        Parameters = Split(text[(open + 1)..close]).Select(Read).ToArray();
        Required = Parameters.Count(p => !p.Optional);
        Call = text[..(close + 1)];
        var tail = text[(close + 1)..];
        int arrow = tail.IndexOf('→');
        // Domain notes can follow the result after a run of spaces.
        Result = arrow < 0 ? "" : tail[(arrow + 1)..].Trim().Split("   ")[0].Trim();
        PipeText = $"{Name}({string.Join(", ", Parameters.Skip(1).Select(p => p.Text))}){tail}";
    }

    internal static OpSignature Parse(string text) => new(text);

    internal static int RankOf(string type)
    {
        int rank = 0;
        while (type.EndsWith("[]", StringComparison.Ordinal)) { rank++; type = type[..^2]; }
        return rank;
    }

    /// <summary>Types of the arguments and the result of "Item -> Number" or "(State, Item) -> State".</summary>
    internal static (string[] Arguments, string Result) Callback(string type)
    {
        int arrow = type.IndexOf("->", StringComparison.Ordinal);
        string left = type[..arrow].Trim(), right = type[(arrow + 2)..].Trim();
        return (left.StartsWith('(') ? Split(left[1..^1]).ToArray() : [left], right);
    }

    private static Parameter Read(string text)
    {
        bool optional = text.StartsWith('[') && text.EndsWith(']');
        string body = optional ? text[1..^1] : text;
        int equals = body.IndexOf(" = ", StringComparison.Ordinal);
        if (equals >= 0) body = body[..equals];
        int colon = body.IndexOf(':');
        return colon < 0 ? new(text, body.Trim(), "Number", optional)
            : new(text, body[..colon].Trim(), body[(colon + 1)..].Trim(), optional);
    }

    private static int Close(string text, int open)
    {
        int depth = 0;
        for (int i = open; i < text.Length; i++)
        {
            if (text[i] is '(' or '[') depth++;
            else if (text[i] is ')' or ']' && --depth == 0) return i;
        }
        throw new FormatException($"Unbalanced signature: {text}");
    }

    private static IEnumerable<string> Split(string text)
    {
        int depth = 0, start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] is '(' or '[') depth++;
            else if (text[i] is ')' or ']') depth--;
            else if (text[i] == ',' && depth == 0)
            {
                yield return text[start..i].Trim();
                start = i + 1;
            }
        }
        if (text[start..].Trim() is { Length: > 0 } last) yield return last;
    }
}
