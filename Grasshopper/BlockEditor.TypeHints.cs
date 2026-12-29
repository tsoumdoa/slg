namespace Slg;

internal sealed partial class BlockEditor
{
    private Editing.TypeHint[] typeHints = [];
    private readonly ToolTip hover = new() { InitialDelay = 360, ReshowDelay = 100, ShowAlways = true };
    private Editing.TypeHint? hovered;

    private Editing.TypeHint? TypeAt(int position, bool allowEnd)
    {
        int lo = 0, hi = typeHints.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (typeHints[mid].Start <= position) lo = mid + 1;
            else hi = mid;
        }
        if (lo == 0) return null;
        var found = typeHints[lo - 1];
        return position - found.Start < found.Length + (allowEnd ? 1 : 0) ? found : null;
    }

    private static string DescribeHint(Editing.TypeHint item) => $"{item.Name}  →  {item.Type}";

    private string ReferenceToken()
    {
        string source = Source;
        int start = Math.Min(code.SelectionStart, source.Length), end = start;
        static bool WordChar(char c) => char.IsAsciiLetterOrDigit(c) || c == '_';
        while (start > 0 && WordChar(source[start - 1])) start--;
        while (end < source.Length && WordChar(source[end])) end++;
        return source[start..end];
    }

    private void ClearTypeHints()
    {
        typeHints = [];
        SetHover(null);
    }

    private void SetHover(Editing.TypeHint? next)
    {
        if (hovered == next) return;
        hovered = next;
        hover.SetToolTip(code, next == null ? null : DescribeHint(next));
    }

    private void SetupTypeHints()
    {
        code.MouseMove += (_, e) =>
        {
            if (choices.Visible || e.Button != MouseButtons.None) { SetHover(null); return; }
            int index = code.GetCharIndexFromPosition(e.Location);
            var found = TypeAt(index, allowEnd: false);
            if (found != null)
            {
                // RichEdit returns the nearest character even in empty space.
                var start = code.GetPositionFromCharIndex(found.Start);
                var last = code.GetPositionFromCharIndex(found.Start + found.Length - 1);
                if (e.Y < start.Y || e.Y >= start.Y + code.Font.Height ||
                    e.X < start.X || e.X >= last.X + code.Font.Height / 2 + 1)
                    found = null;
            }
            SetHover(found);
        };
        code.MouseLeave += (_, _) => SetHover(null);
        code.VScroll += (_, _) => SetHover(null);
        code.HScroll += (_, _) => SetHover(null);
        Disposed += (_, _) => hover.Dispose();
    }
}
