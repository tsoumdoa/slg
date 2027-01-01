using System.Text;

namespace Slg;

public static partial class Editing
{
    private static bool Opens(string token) => token is "(" or "[" or "{";
    private static bool Closes(string token) => token is ")" or "]" or "}";
    private static bool Operator(string token) => token is "+" or "-" or "*" or "/" or "%" or "^" or ".."
        or "==" or "!=" or "<" or ">" or "<=" or ">=" or "=" or "->" or "|>" or "or" or "and" or "not";

    /// <param name="Infix">An operator or a word such as "by", so a value follows.</param>
    /// <param name="Joined">The bracket of an index, which touches the value before it.</param>
    private readonly record struct Piece(string Text, TokenKind Kind, bool Infix = false, bool Joined = false)
    {
        internal bool IsComment => Kind == TokenKind.Comment;
        // The value in $"{value}" touches the text around it.
        internal bool EndsText => Kind is TokenKind.TextStart or TokenKind.TextMiddle;
        internal bool StartsValue => Text.Length == 0 || Infix || EndsText || Text is "," or ";" or ":" || Opens(Text);
    }

    /// <summary>A conditional that does not fit within this many columns gets a line for every branch.</summary>
    private const int LineWidth = 88;

    public static string Format(string source)
    {
        string result = Format(source, out bool again);
        // Breaking a conditional can also open the brackets around it.
        for (int i = 0; again && i < 8; i++)
        {
            string next = Format(result, out _);
            again = next != result;
            result = next;
        }
        if (result != source) Parser.Parse(result);
        return result;
    }

    // In SLG a newline can distinguish a call from the next statement.
    // Keep user newlines, and only add breaks at expression-safe boundaries.
    private static string Format(string source, out bool again)
    {
        again = false;
        var layout = Parser.ParseForFormat(source).Layout;
        var tokens = new List<Piece>();
        var places = new List<int>();
        var lexer = new Lexer(source);
        for (int i = 0; lexer.Next();)
        {
            if (lexer.Kind == TokenKind.Space) continue;
            if (lexer.Kind == TokenKind.NewLine) { tokens.Add(new("\n", lexer.Kind)); continue; }
            string text = source.Substring(lexer.Start, lexer.Length);
            if (lexer.Kind == TokenKind.Comment) { tokens.Add(new(text, lexer.Kind)); continue; }
            places.Add(tokens.Count);
            tokens.Add(new(text, lexer.Kind, Operator(text) || layout.Words.Contains(i), layout.Joined.Contains(i)));
            i++;
        }

        // Expand the enclosing argument list, list or output record when one of
        // its expressions has a pipeline. Leave short calls on a single line.
        var groups = new Stack<int>();
        var expanded = new HashSet<int>();
        Piece prior = default, significant = new("", default);
        prior = significant;
        int inText = 0;
        for (int i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            string text = token.Text;
            if (token.Kind == TokenKind.TextStart) inText++;
            if (token.Kind == TokenKind.TextEnd) inText--;
            if (text == "{" && significant.Text == "->" && inText == 0)
            {
                expanded.Add(i);
                foreach (var group in groups) expanded.Add(group);
            }
            if (token.Kind != TokenKind.NewLine && !token.IsComment) significant = token;
            // Label and type separators follow an identifier. A world axis
            // instead follows an operator, delimiter, or the start of a line.
            if (text == ":" && (prior.Infix || prior.Kind != TokenKind.Name)) tokens[i] = token with { Text = ":axis" };
            if (!token.IsComment) prior = token;
            if (Opens(text)) groups.Push(i);
            else if (Closes(text)) groups.Pop();
            else if (inText == 0 && (text is "\n" or "|>" || text == ";" && groups.TryPeek(out int brace) && tokens[brace].Text == "{")
                && groups.TryPeek(out int open)) expanded.Add(open);
        }

        var conditionals = layout.Conditionals.ToDictionary(c => places[c.Key],
            c => (Else: places[c.Value.Else], End: places[c.Value.End]));
        // Where to break before an "else", with the indent of that line.
        var branches = new Dictionary<int, int>();
        var chains = new Stack<(int End, int Chain)>();
        int joined = -1;
        // The width on one line, or 0 when a pipe, a block or a comment needs its own line.
        int Width(int from, int end)
        {
            int width = 0;
            for (int i = from; i <= end; i++)
            {
                if (tokens[i].Kind == TokenKind.NewLine) continue;
                if (tokens[i].IsComment || expanded.Contains(i) || tokens[i].Text is "|>" or ";") return 0;
                width += tokens[i].Text.Length + 1;
            }
            return width;
        }

        var output = new StringBuilder(source.Length);
        var levels = new Stack<(int Indent, int Body, int Chain, bool Expanded)>();
        int indent = 0, body = 0, chain = 0, newlines = 0;
        bool pendingPipe = false, breakAfter = false, unary = false;
        var previous = new Piece("", default);
        for (int i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            string text = token.Text;
            if (token.Kind == TokenKind.NewLine) { if (i > joined) newlines++; continue; }
            while (chains.TryPeek(out var outer) && i > outer.End) chain = chains.Pop().Chain;
            bool branch = branches.Remove(i, out int branchIndent);
            if (branch) newlines = 1;
            if (token.Kind == TokenKind.TextStart) inText++;
            if (token.Kind == TokenKind.TextEnd) inText--;
            // Delay the pipe until its target. Comments after a trailing pipe
            // then stay on the original line without consuming the next stage.
            if (text == "|>" && inText == 0) { pendingPipe = true; continue; }
            bool pipe = pendingPipe && !token.IsComment;
            bool close = Closes(text);
            bool breakBefore = false;
            if (close) (indent, body, chain, breakBefore) = levels.Pop();

            if (newlines > 0 || pipe || breakBefore || breakAfter && !token.IsComment)
            {
                if (output.Length > 0) output.Append('\n', Math.Max(newlines, 1));
                if (branch) indent = chain = branchIndent;
                else if (!close)
                {
                    bool continuation = previous.Infix || previous.Text == ":";
                    indent = pipe ? chain + 1 : body + (continuation ? 1 : 0);
                    if (!pipe && !token.IsComment)
                        chain = previous.Text is "=" or "->" or ":" ? indent : body;
                }
                output.Append(' ', indent * 2);
            }
            else if (output.Length > 0)
            {
                if (token.IsComment) output.Append("  ");
                else if (!unary && SpaceBetween(previous, token)) output.Append(' ');
            }
            newlines = 0;
            if (token.IsComment)
            {
                output.Append(text.TrimEnd(' ', '\t'));
                continue;
            }
            if (pipe)
            {
                output.Append("|> ");
                pendingPipe = false;
            }
            output.Append(text == ":axis" ? ":" : text);
            unary = text is "+" or "-" && (pipe || previous.StartsValue);
            if (inText == 0 && conditionals.Remove(i, out var conditional))
            {
                int line = output.ToString().LastIndexOf('\n') + 1, width = Width(i, conditional.End);
                if (width > 0) joined = Math.Max(joined, conditional.End);
                if (width == 0 || output.Length - line + width > LineWidth)
                {
                    again = true;
                    int column = output.Length - line == indent * 2 + text.Length ? indent : indent + 1;
                    chains.Push((conditional.End, chain));
                    for (bool more = true; more; )
                    {
                        branches[conditional.Else] = column;
                        int next = conditional.Else + 1;
                        while (next < tokens.Count && tokens[next].Kind == TokenKind.NewLine) next++;
                        more = conditionals.Remove(next, out conditional);
                    }
                }
            }
            previous = token;
            breakAfter = text == ";" && inText == 0 || text == "," && levels.TryPeek(out var level) && level.Expanded;
            if (Opens(text))
            {
                breakAfter = expanded.Contains(i);
                levels.Push((indent, body, chain, breakAfter));
                if (breakAfter) body = chain = indent + 1;
            }
        }
        return output.ToString();
    }

    private static bool SpaceBetween(Piece before, Piece after)
    {
        string a = before.Text, b = after.Text;
        if (before.EndsText || after.Kind is TokenKind.TextMiddle or TokenKind.TextEnd || after.Joined || a == ":axis") return false;
        if (b is "," or ";" or ":" or ")" or "]" || a is "(" or "[" or ".") return false;
        // A range and a power bind their sides together. "1. ..3" must not become "1...3".
        if (b == "..") return a == "," || a.EndsWith('.');
        if (a == ".." && after is { Kind: TokenKind.Name, Infix: true }) return true;
        if (a is ".." or "^" || b == "^") return false;
        // "1 .x" must not become "1.x", which the lexer would read as a length literal.
        if (b == ".") return char.IsAsciiDigit(a[0]) || before.StartsValue;
        if (b == "(") return before.StartsValue;
        return true;
    }
}
