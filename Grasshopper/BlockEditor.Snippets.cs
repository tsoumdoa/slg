namespace Slg;

internal sealed partial class BlockEditor
{
    // Ranges live only during one insertion. Keep the concrete example as
    // valid SLG throughout, never write snippet syntax into a user's draft.
    private sealed class Snippet(string source, List<(int Start, int Length)> slots, int end, Snippet? parent)
    {
        internal readonly Snippet? Parent = parent;
        internal string Text = source;
        internal readonly List<(int Start, int Length)> Slots = slots;
        internal int End = end;
        internal int Index;
        internal (int Start, int Length) Current => Slots[Index];
    }

    private Snippet? snippetSession;

    private static List<(int Start, int Length)> ArgumentSlots(string example, int offset)
    {
        var result = new List<(int, int)>();
        if (example.StartsWith("f = overload(", StringComparison.Ordinal) && example.Contains(";\n", StringComparison.Ordinal))
        {
            int end = example.IndexOf(";\n", StringComparison.Ordinal);
            return ArgumentSlots(example[4..end], offset + 4);
        }
        int open = example.IndexOf('(');
        if (open < 1 || !example.EndsWith(')') ||
            !example[..open].All(c => char.IsAsciiLetterOrDigit(c) || c == '_')) return result;
        int start = open + 1, depth = 0;
        bool quoted = false;
        for (int i = start; i < example.Length; i++)
        {
            char c = example[i];
            if (quoted && c == '\\') { i++; continue; }
            if (c == '"') { quoted = !quoted; continue; }
            if (quoted) continue;
            if (depth == 0 && c is ',' or ')')
            {
                while (start < i && char.IsWhiteSpace(example[start])) start++;
                int end = i;
                while (end > start && char.IsWhiteSpace(example[end - 1])) end--;
                if (end > start) result.Add((offset + start, end - start));
                start = i + 1;
            }
            else if (c is '(' or '[' or '{') depth++;
            else if (c is ')' or ']' or '}') depth--;
        }
        return result;
    }

    private void TrackSnippet()
    {
        if (snippetSession is not { } session) return;
        string text = Source;
        // Update the innermost field and all ancestors. A click may have
        // moved to a sibling field before this edit.
        while (session != null && !UpdateField(session, text))
            snippetSession = session = session.Parent;
        for (var parent = session?.Parent; parent != null; parent = parent.Parent)
            if (!UpdateField(parent, text)) { snippetSession = null; break; }
    }

    private static bool UpdateField(Snippet session, string text)
    {
        int delta = text.Length - session.Text.Length;
        bool Matches((int Start, int Length) slot)
        {
            var (start, length) = slot;
            return length + delta >= 0 && text.AsSpan(0, start).SequenceEqual(session.Text.AsSpan(0, start))
                && text.AsSpan(start + length + delta).SequenceEqual(session.Text.AsSpan(start + length));
        }
        if (!Matches(session.Current))
        {
            int index = session.Slots.FindIndex(Matches);
            if (index < 0) return false;
            session.Index = index;
        }
        var (start, length) = session.Current;
        session.Text = text;
        session.Slots[session.Index] = (start, length + delta);
        session.End += delta;
        for (int i = session.Index + 1; i < session.Slots.Count; i++)
        {
            var slot = session.Slots[i];
            session.Slots[i] = (slot.Start + delta, slot.Length);
        }
        return true;
    }

    // Read the live selection for both labels and navigation. Do not drop
    // fields on temporary selection changes during a RichEdit replacement.
    private (Snippet? Session, int Index) SelectedField()
    {
        if (snippetSession == null) return (null, -1);
        int start = code.SelectionStart, end = start + code.SelectionLength;
        for (var session = snippetSession; session != null; session = session.Parent)
        {
            int index = session.Slots.FindIndex(slot => start >= slot.Start && end <= slot.Start + slot.Length);
            if (index >= 0) return (session, index);
        }
        return (null, -1);
    }

    private bool NavigateSnippet(Keys key)
    {
        if (snippetSession == null) return false;
        if (key is not (Keys.Tab or (Keys.Shift | Keys.Tab) or Keys.Enter or Keys.Escape)) return false;
        var (session, index) = SelectedField();
        snippetSession = session;
        if (session == null) return false;
        session.Index = index;
        if (key == Keys.Escape && choices.Visible) return false;
        if (choices.Visible && (key == Keys.Tab && explicitChoice || key == Keys.Enter && choices.SelectedIndex >= 0)) return false;
        HideChoices();
        int next = key == Keys.Tab ? session.Index + 1
            : key == (Keys.Shift | Keys.Tab) ? Math.Max(0, session.Index - 1) : session.Slots.Count;
        if (next == session.Slots.Count)
        {
            snippetSession = session.Parent;
            code.Select(session.End, 0);
        }
        else
        {
            session.Index = next;
            var slot = session.Current;
            code.Select(slot.Start, slot.Length);
        }
        ShowHint();
        return true;
    }
}
