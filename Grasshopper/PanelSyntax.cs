using System.Text.RegularExpressions;

namespace Slg;

internal static class PanelSyntax
{
    // Keep a toggled first line available to Ctrl+/ in the inline editor.
    internal static bool IsTitle(ReadOnlySpan<char> line)
    {
        line = line.TrimStart();
        return line.StartsWith("//") && !line.StartsWith("/// ");
    }

    internal const float Row = 15, Cell = 6.6f;
    internal static readonly Color[] Colors =
    [
        Color.FromArgb(239, 234, 221), Color.FromArgb(236, 186, 119),
        Color.FromArgb(184, 208, 148), Color.FromArgb(161, 157, 145)
    ];

    internal static readonly Regex Tokens = new(
        @"""(?:\\.|[^""\\])*""|//.*|:[XYZ]\b|[a-zA-Z_]\w*|(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?[a-zA-Z]*|\|>|->|\S",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    internal readonly record struct Run(int Start, string Text, int ColorIndex);

    internal static IEnumerable<Run> Runs(string text)
    {
        int start = 0, end = 0, color = -1;
        foreach (Match token in Tokens.Matches(text))
        {
            string word = token.Value;
            int next = word switch
            {
                "in" or "from" or "out" or "|>" or "->" or "if" or "and" or "or" or "not" or "true" or "false" => 2,
                _ when word[0] is '"' or ':' && word.Length > 1 => 1,
                _ when word.StartsWith("//") => 3,
                _ when char.IsDigit(word[0]) || word.Length > 1 && word[0] == '.' => 1,
                _ when char.IsLetter(word[0]) && text.AsSpan(token.Index + word.Length).StartsWith("(") => 2,
                _ => 0
            };
            if (next != color)
            {
                if (color >= 0) yield return new(start, text[start..end], color);
                color = next;
                start = token.Index;
            }
            end = token.Index + token.Length;
        }
        if (color >= 0) yield return new(start, text[start..end], color);
    }
}
