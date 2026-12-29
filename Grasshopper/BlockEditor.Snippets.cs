namespace Slg;

internal sealed partial class BlockEditor
{
    // Ranges live only during one insertion. Keep the concrete example as
    // valid SLG throughout, never write snippet syntax into a user's draft.
    private sealed class Snippet(string source, List<(int Start, int Length)> slots, int end)
    {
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
        var (start, length) = session.Current;
        int delta = text.Length - session.Text.Length;
        if (length + delta < 0 || !text.AsSpan(0, start).SequenceEqual(session.Text.AsSpan(0, start))
            || !text.AsSpan(start + length + delta).SequenceEqual(session.Text.AsSpan(start + length)))
        {
            snippetSession = null;
            return;
        }
        session.Text = text;
        session.Slots[session.Index] = (start, length + delta);
        session.End += delta;
        for (int i = session.Index + 1; i < session.Slots.Count; i++)
        {
            var slot = session.Slots[i];
            session.Slots[i] = (slot.Start + delta, slot.Length);
        }
    }

    private bool NavigateSnippet(Keys key)
    {
        if (snippetSession is not { } session) return false;
        var (start, length) = session.Current;
        if (code.SelectionStart < start || code.SelectionStart + code.SelectionLength > start + length)
        {
            snippetSession = null;
            return false;
        }
        if (key is not (Keys.Tab or (Keys.Shift | Keys.Tab) or Keys.Enter or Keys.Escape)) return false;
        if (key == Keys.Escape && choices.Visible) return false;
        if (choices.Visible && (explicitChoice || key == Keys.Enter && choices.SelectedIndex >= 0)) return false;
        HideChoices();
        int next = key == Keys.Tab ? session.Index + 1
            : key == (Keys.Shift | Keys.Tab) ? Math.Max(0, session.Index - 1) : session.Slots.Count;
        if (next == session.Slots.Count)
        {
            snippetSession = null;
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
