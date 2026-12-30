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

    // RichEdit consumes CR CR LF as a single soft break and truncates at NUL.
    // Normalize only SLG line endings. JSON escapes keep Unicode separators
    // inside strings and comments rather than starting new paragraphs.
    internal static string EditorText(string text) =>
        NormalizeLines(text).Replace("\0", @"\u0000").Replace("\u2028", @"\u2028").Replace("\u2029", @"\u2029");

    private static string NormalizeLines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

    internal static string DisplayLines(string text) => EditorText(text);

    // Saved diagnostics use parser columns. Escaping a separator adds five
    // cells before any later token. Library positions belong to another source.
    internal static string EditorDiagnostic(string message, string source)
    {
        if (source.AsSpan().IndexOfAny('\0', '\u2028', '\u2029') < 0) return message;
        var lines = NormalizeLines(source).Split('\n');
        return Regex.Replace(message, @"(?<!lib: )\bLine (\d+), column (\d+)", match =>
        {
            if (!int.TryParse(match.Groups[1].Value, out int line) || line < 1 || line > lines.Length ||
                !int.TryParse(match.Groups[2].Value, out int column) || column < 1 || column > lines[line - 1].Length + 1)
                return match.Value;
            return $"Line {line}, column {EditorText(lines[line - 1][..(column - 1)]).Length + 1}";
        });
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
