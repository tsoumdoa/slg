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

    internal readonly record struct Run(int Start, string Text, int ColorIndex);

    internal static List<Run> Runs(string text)
    {
        var runs = new List<Run>();
        int start = 0, end = 0, color = -1;
        string previous = "";
        bool value = false;
        foreach (var (kind, at, word) in Lexer.Tokens(text))
        {
            bool axis = previous == ":" && end == at && word is "X" or "Y" or "Z" && !value;
            int next = kind switch
            {
                TokenKind.Comment => 3,
                TokenKind.Symbol => word is "|>" or "->" ? 2 : word == ":" && !value && IsAxis(text, at) ? 1 : 0,
                TokenKind.Name when axis => 1,
                TokenKind.Name => word is "in" or "from" or "out" or "if" or "and" or "or" or "not" or "true" or "false"
                    // Only names outside the form that they belong to.
                    || value && word is "then" or "else" or "by"
                    || text.AsSpan(at + word.Length).StartsWith("(") ? 2 : 0,
                TokenKind.Unknown => word[0] is '"' or '$' ? 1 : 0,
                _ => 1
            };
            if (kind != TokenKind.Comment)
            {
                // A colon after a value separates a type or a label, so it starts no axis.
                if (word != ":") value = kind == TokenKind.Name ? next != 2 || word is "true" or "false"
                    : kind is TokenKind.Number or TokenKind.Text or TokenKind.TextEnd or TokenKind.Color || word is ")" or "]" or "}";
                previous = word;
            }
            if (next != color)
            {
                if (color >= 0) runs.Add(new(start, text[start..end], color));
                color = next;
                start = at;
            }
            end = at + word.Length;
        }
        if (color >= 0) runs.Add(new(start, text[start..end], color));
        return runs;
    }

    private static bool IsAxis(string text, int colon) => colon + 1 < text.Length && text[colon + 1] is 'X' or 'Y' or 'Z'
        && (colon + 2 == text.Length || !char.IsAsciiLetterOrDigit(text[colon + 2]) && text[colon + 2] != '_');
}
