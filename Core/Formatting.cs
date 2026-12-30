using System.Text;

namespace Slg;

public static partial class Editing
{
    private static bool Opens(string token) => token is "(" or "[" or "{";
    private static bool Closes(string token) => token is ")" or "]" or "}";
    private static bool Operator(string token) => token is "+" or "-" or "*" or "/" or "%"
        or "==" or "!=" or "<" or ">" or "<=" or ">=" or "=" or "->" or "|>" or "or" or "and" or "not";

    // In SLG a newline can distinguish a call from the next statement.
    // Keep user newlines, and only add breaks at expression-safe boundaries.
    public static string Format(string source)
    {
        Parser.Parse(source);
        // Normalize only lexer newline tokens. Unicode separators inside
        // comments and strings belong to those tokens and must stay there.
        var tokens = new List<string>();
        foreach (var match in Parser.Lexeme.EnumerateMatches(source.AsSpan()))
        {
            var token = source.AsSpan(match.Index, match.Length);
            if (token[0] is not (' ' or '\t')) tokens.Add(token[0] == '\r' ? "\n" : token.ToString());
        }

        // Expand the enclosing argument list, list or output record when one of
        // its expressions has a pipeline. Leave short calls on a single line.
        var groups = new Stack<int>();
        var expanded = new HashSet<int>();
        string prior = "", significant = "";
        for (int i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token == "{" && significant == "->")
            {
                expanded.Add(i);
                foreach (var group in groups) expanded.Add(group);
            }
            if (token != "\n" && !token.StartsWith("//", StringComparison.Ordinal)) significant = token;
            // Label and type separators follow an identifier. A world axis
            // instead follows an operator, delimiter, or the start of a line.
            if (token == ":" && (prior.Length == 0 || Operator(prior) || !(char.IsAsciiLetter(prior[0]) || prior[0] == '_')))
                tokens[i] = ":axis";
            if (!token.StartsWith("//", StringComparison.Ordinal)) prior = token;
            if (Opens(token)) groups.Push(i);
            else if (Closes(token)) groups.Pop();
            else if ((token is "\n" or "|>" || token == ";" && groups.TryPeek(out int brace) && tokens[brace] == "{")
                && groups.TryPeek(out int open)) expanded.Add(open);
        }

        var output = new StringBuilder(source.Length);
        var levels = new Stack<(int Indent, int Body, int Chain, bool Expanded)>();
        int indent = 0, body = 0, chain = 0, newlines = 0;
        bool pendingPipe = false, breakAfter = false, unary = false;
        string previous = "";
        for (int i = 0; i < tokens.Count; i++)
        {
            string token = tokens[i];
            if (token == "\n") { newlines++; continue; }
            // Delay the pipe until its target. Comments after a trailing pipe
            // then stay on the original line without consuming the next stage.
            if (token == "|>") { pendingPipe = true; continue; }
            bool comment = token.StartsWith("//", StringComparison.Ordinal);
            bool pipe = pendingPipe && !comment;
            bool close = Closes(token);
            bool breakBefore = false;
            if (close) (indent, body, chain, breakBefore) = levels.Pop();

            if (newlines > 0 || pipe || breakBefore || breakAfter && !comment)
            {
                if (output.Length > 0) output.Append('\n', Math.Max(newlines, 1));
                if (!close)
                {
                    bool continuation = Operator(previous) || previous == ":";
                    indent = pipe ? chain + 1 : body + (continuation ? 1 : 0);
                    if (!pipe && !comment)
                        chain = previous is "=" or "->" or ":" ? indent : body;
                }
                output.Append(' ', indent * 2);
            }
            else if (output.Length > 0)
            {
                if (comment) output.Append("  ");
                else if (!unary && SpaceBetween(previous, token)) output.Append(' ');
            }
            newlines = 0;
            if (comment)
            {
                output.Append(token.TrimEnd(' ', '\t'));
                continue;
            }
            if (pipe)
            {
                output.Append("|> ");
                pendingPipe = false;
            }
            output.Append(token == ":axis" ? ":" : token);
            unary = token is "+" or "-" && (pipe || previous is "" or "," or ";" or ":" || Opens(previous) || Operator(previous));
            previous = token;
            breakAfter = token == ";" || token == "," && levels.TryPeek(out var level) && level.Expanded;
            if (Opens(token))
            {
                breakAfter = expanded.Contains(i);
                levels.Push((indent, body, chain, breakAfter));
                if (breakAfter) body = chain = indent + 1;
            }
        }
        var result = output.ToString();
        if (result != source) Parser.Parse(result);
        return result;
    }

    private static bool SpaceBetween(string before, string after)
    {
        if (before == ":axis") return false;
        if (after is "," or ";" or ":" or ")" or "]" || before is "(" or "[" or ".") return false;
        // "1 .x" must not become "1.x", which the lexer would read as a length literal.
        if (after == ".") return char.IsAsciiDigit(before[0]);
        if (after == "(") return Operator(before) || before is "," or ":" or "{" or ";";
        return true;
    }
}
