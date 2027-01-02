namespace Slg;

internal sealed partial class BlockEditor
{
    private const string IndentStep = "  ";

    // Suggestion acceptance, IME and snippet navigation take priority.
    private bool HandleIndent(Keys keyData, bool forceNewline = false)
    {
        if (ActiveControl != code || code.ReadOnly) return false;
        var key = keyData & Keys.KeyCode;
        var modifiers = keyData & Keys.Modifiers;
        // RichEdit otherwise inserts a soft hyphen, nonbreaking hyphen or space.
        if ((key is Keys.OemMinus or Keys.Subtract && modifiers is Keys.Control or (Keys.Control | Keys.Shift))
            || keyData == (Keys.Control | Keys.Shift | Keys.Space)) return true;

        bool comment = modifiers == Keys.Control && key is Keys.OemQuestion or Keys.Divide;
        forceNewline |= keyData == (Keys.Control | Keys.Shift | Keys.Enter);
        if (!comment && !forceNewline && keyData is not (Keys.Enter or Keys.Tab or (Keys.Shift | Keys.Tab)))
            return false;
        int start = code.SelectionStart, length = code.SelectionLength;
        if (key == Keys.Tab && toolbar != 0 && length == 0) return false; // modal focus traversal
        if (keyData == Keys.Enter && length > 0) return false; // normal RichEdit selection replacement

        string text = Source;
        int first = text.AsSpan(0, start).LastIndexOf('\n') + 1;
        if (key == Keys.Enter)
        {
            string before = text[first..start];
            string indent = before[..LeadingSpace(before)];
            string token = Lexer.Tokens(before).LastOrDefault().Text ?? "";
            bool opens = token is "(" or "[" or "{";
            bool deepen = opens || token is "=" or "->" or ":" or "|>" or "then" or "else";
            if (!deepen && indent.Length == 0 && !forceNewline) return false;
            string insert = "\n" + indent + (deepen ? IndentStep : "");
            int caret = start + insert.Length;
            if (opens && start + length < text.Length &&
                (token, text[start + length]) is ("(", ')') or ("[", ']') or ("{", '}'))
                insert += "\n" + indent;
            Edit(start, length, insert, caret);
        }
        else if (keyData == Keys.Tab && length == 0)
        {
            Edit(start, 0, IndentStep, start + IndentStep.Length);
        }
        else
        {
            // A selection ending exactly at the start of a line excludes that line.
            int end = start + length;
            int last = text.IndexOf('\n', length == 0 ? start : end - 1);
            if (last < 0) last = text.Length;
            var lines = text[first..last].Split('\n');
            bool uncomment = comment && lines.Any(line => !string.IsNullOrWhiteSpace(line)) &&
                lines.All(line => string.IsNullOrWhiteSpace(line) || line.AsSpan(LeadingSpace(line)).StartsWith("//"));
            int position = first, a = start, b = end;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                int spaces = LeadingSpace(line);
                int at = comment ? spaces : 0;
                string insert = "";
                int remove = 0;
                if (comment)
                {
                    if (spaces != line.Length || lines.Length == 1)
                    {
                        if (uncomment) remove = line.AsSpan(at).StartsWith("/// ") ? 4 :
                            line.AsSpan(at).StartsWith("// ") ? 3 : 2;
                        else insert = position == 0 && firstLine == 0 ? "/// " : "// ";
                    }
                }
                else if (modifiers == Keys.None) insert = IndentStep;
                else if (spaces != 0) remove = line.StartsWith(IndentStep, StringComparison.Ordinal) ? 2 : 1;
                if (remove != 0 || insert.Length != 0)
                {
                    lines[i] = line.Remove(at, remove).Insert(at, insert);
                    int Map(int point) => point < position + at ? point :
                        Math.Max(point - remove, position + at) + insert.Length;
                    a = Map(a);
                    b = Map(b);
                }
                position += lines[i].Length + 1;
            }
            string replacement = string.Join('\n', lines);
            if (!text.AsSpan(first, last - first).SequenceEqual(replacement))
                Edit(first, last - first, replacement, a, b - a);
        }
        return true;

        static int LeadingSpace(string line) => line.Length - line.AsSpan().TrimStart(" \t").Length;

        void Edit(int index, int count, string replacement, int caret, int selection = 0)
        {
            choices.Hide();
            Replace(index, count, replacement, caret, selection);
            ValidateCode();
        }
    }
}
