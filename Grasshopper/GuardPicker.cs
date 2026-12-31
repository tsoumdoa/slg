using System.Drawing.Drawing2D;

namespace Slg;

/// <summary>Type guard field. Opens in place as a grouped set of chips, not as a separate window.</summary>
internal sealed class GuardPicker : Control
{
    private const string AnyType = "Any";
    private static readonly (string Title, string[] Names)[] Groups = Group();

    private readonly float scale;
    private readonly Font body, small;
    private readonly List<(string Name, Rectangle Box)> chips = [];
    private readonly List<(string Title, int Top)> titles = [];
    private string query = "";
    private int cursor, scroll, extent;
    private int Limit => Math.Max(0, extent - Height);
    private Point ContentPoint(Point point) => new(point.X, point.Y + scroll);

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (!Open || Limit == 0) return;
        scroll = Math.Clamp(scroll - Math.Sign(e.Delta) * Px(52), 0, Limit);
        Invalidate();
    }

    private void Reveal()
    {
        if (!Open || chips.Count == 0) return;
        var r = chips[cursor].Box;
        scroll = Math.Clamp(Math.Min(r.Top - Row, Math.Max(scroll, r.Bottom + Px(3) - Height)), 0, Limit);
    }

    internal event Action? LayoutChanged, Picked;
    internal string? Value { get; private set; }
    internal bool Open { get; private set; }
    internal IEnumerable<string> Choices => Groups.SelectMany(g => g.Names);

    internal GuardPicker(string? value, float scale, Font body, Font small)
    {
        (Value, this.scale, this.body, this.small) = (value, scale, body, small);
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
            ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.StandardDoubleClick, false);
        TabStop = true;
        Cursor = Cursors.Hand;
        BackColor = InspectorInk.Back;
        AccessibleRole = AccessibleRole.ComboBox;
        AccessibleDescription = "Type to search. Use the arrows to browse, Enter to choose and Esc to cancel.";
        Describe();
    }

    // Names come from the language. A guard added there later still appears, under Other.
    private static (string, string[])[] Group()
    {
        var left = SlgTypes.GuardNames.Where(n => n != "Geo").ToList();
        var groups = new List<(string, string[])> { ("", [AnyType]) };
        void Add(string title, string names)
        {
            var found = names.Split(' ').Where(left.Remove).ToArray();
            if (found.Length > 0) groups.Add((title, found));
        }
        Add("Values", "Number Boolean Text Color Interval");
        Add("Frames", "Point Vector Plane Transform");
        Add("Curves", "Curve Line Arc Circle Ellipse Rectangle");
        Add("Shapes", "Geometry Surface Brep Mesh Box Sphere Cylinder");
        Add("Data", "List Tree Function");
        if (left.Count > 0) groups.Add(("Other", left.ToArray()));
        return groups.ToArray();
    }

    private int Px(float n) => (int)Math.Round(n * scale);
    private int Row => Px(23);
    private string Current => Value ?? AnyType;
    private void Describe()
    {
        string label = query.Length == 0 ? "Type guard" : $"Type guard, search {query}";
        string result = !Open ? Current : chips.Count == 0 ? "No matches" : chips[cursor].Name;
        AccessibleName = $"{label}, {result}";
    }

    // Prefer whole names, prefixes, then substrings. For abbreviations, prefer
    // earlier matches so "ln" finds Line before Boolean and "cr" finds Curve before Color.
    private int MatchRank(string name)
    {
        int start = name.IndexOf(query, StringComparison.OrdinalIgnoreCase);
        if (start == 0) return name.Length == query.Length ? 0 : 1;
        if (start > 0) return 2;
        int matched = 0;
        for (int i = 0; i < name.Length; i++)
        {
            if (char.ToLowerInvariant(name[i]) != query[matched]) continue;
            if (++matched == query.Length) return 3 + i;
        }
        return -1;
    }

    internal int HeightFor(int width)
    {
        chips.Clear();
        titles.Clear();
        if (!Open) return Row;
        int left = Px(48), y = Row + Px(4), height = Px(20), gap = Px(2);
        if (query.Length > 0)
        {
            var matches = Choices.Select(name => (name, rank: MatchRank(name)))
                .Where(m => m.rank >= 0).OrderBy(m => m.rank);
            foreach (var match in matches)
            {
                chips.Add((match.name, new Rectangle(Px(5), y, width - Px(12), height)));
                y += height + gap;
            }
            extent = y + Px(2) + (chips.Count == 0 ? height : 0);
            return Math.Min(extent, Row + Px(6) + 6 * (height + gap));
        }
        foreach (var (title, names) in Groups)
        {
            titles.Add((title, y));
            int x = left;
            foreach (var name in names)
            {
                int w = TextRenderer.MeasureText(name, small, Size.Empty, TextFormatFlags.NoPadding).Width + Px(8);
                if (x > left && x + w > width - Px(6)) { x = left; y += height + gap; }
                chips.Add((name, new Rectangle(x, y, w, height)));
                x += w + gap;
            }
            y += height + Px(3);
        }
        extent = y + Px(2);
        return extent;
    }

    internal void Toggle() => ShowChoices(!Open, "");

    private void ShowChoices(bool open, string search)
    {
        Open = open;
        query = search;
        cursor = query.Length == 0 ? Math.Max(0, Choices.ToList().IndexOf(Current)) : 0;
        scroll = 0;
        LayoutChanged?.Invoke();
        Reveal();
        Describe();
        Invalidate();
    }

    internal void Pick(string name)
    {
        if (!Choices.Contains(name)) return;
        Value = name == AnyType ? null : name;
        if (Open) Toggle();
        Describe();
        Picked?.Invoke();
        Invalidate();
    }

    internal bool AcceptSearch()
    {
        if (query.Length == 0) return true;
        if (chips.Count == 0) return false;
        Pick(chips[cursor].Name);
        return true;
    }

    internal bool HandleKey(Keys key)
    {
        if (!Enabled) return false;
        if ((key & ~Keys.Shift) is >= Keys.A and <= Keys.Z)
        {
            ShowChoices(true, query + char.ToLowerInvariant((char)(key & Keys.KeyCode)));
            return true;
        }
        if (!Open)
        {
            if (key is not (Keys.Space or Keys.Down or Keys.Enter or (Keys.Alt | Keys.Down))) return false;
            Toggle();
            return true;
        }
        switch (key)
        {
            case Keys.Escape: Toggle(); return true;
            case Keys.Back when query.Length > 0: ShowChoices(true, query[..^1]); return true;
            case Keys.Tab or (Keys.Shift | Keys.Tab):
                if (key == Keys.Tab) AcceptSearch();
                if (Open) Toggle();
                return false; // Let the inspector move focus.
            case var _ when chips.Count == 0:
                return key is Keys.Enter or Keys.Space or Keys.Left or Keys.Right
                    or Keys.Home or Keys.End or Keys.Up or Keys.Down;
            case Keys.Enter or Keys.Space: Pick(chips[cursor].Name); return true;
            case Keys.Left: MoveTo(cursor - 1); return true;
            case Keys.Right: MoveTo(cursor + 1); return true;
            case Keys.Home: MoveTo(0); return true;
            case Keys.End: MoveTo(chips.Count - 1); return true;
            case Keys.Up or Keys.Down: Step(key == Keys.Down); return true;
            default: return false;
        }
    }

    private void MoveTo(int index)
    {
        cursor = Math.Clamp(index, 0, chips.Count - 1);
        Reveal();
        Describe();
        Invalidate();
    }

    private void Step(bool down)
    {
        var from = chips[cursor].Box;
        int middle = from.Left + from.Width / 2, best = cursor, score = int.MaxValue;
        for (int i = 0; i < chips.Count; i++)
        {
            var box = chips[i].Box;
            int dy = down ? box.Top - from.Top : from.Top - box.Top;
            if (dy <= 0) continue;
            int cost = dy * 1000 + Math.Abs(box.Left + box.Width / 2 - middle);
            if (cost < score) (score, best) = (cost, i);
        }
        MoveTo(best);
    }

    protected override bool IsInputKey(Keys keyData) => true;
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        Focus();
        if (e.Y < Row) Toggle();
        else if (chips.FindIndex(c => c.Box.Contains(ContentPoint(e.Location))) is >= 0 and var hit) Pick(chips[hit].Name);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (e.Y < Row) return;
        int hit = chips.FindIndex(c => c.Box.Contains(ContentPoint(e.Location)));
        if (hit >= 0 && hit != cursor) MoveTo(hit);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        g.Clear(InspectorInk.Back);
        InspectorInk.Box(g, ClientRectangle, InspectorInk.Field, Focused ? InspectorInk.Sage : InspectorInk.Edge, Px(3));
        TextRenderer.DrawText(g, query.Length > 0 ? query : Current, body, new Rectangle(Px(9), 0, Width - Px(36), Row),
            Enabled ? InspectorInk.Text : InspectorInk.Muted, flags | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        if (Focused && query.Length == 0)
            TextRenderer.DrawText(g, "Type to search", small, new Rectangle(0, 0, Width - Px(30), Row),
                InspectorInk.Muted, flags | TextFormatFlags.Right);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float x = Width - Px(16), y = Row / 2f, s = 3.5f * scale, t = Open ? -s / 2 : s / 2;
        using (var pen = new Pen(InspectorInk.Muted, 1.4f * scale))
            g.DrawLines(pen, [new PointF(x - s, y - t), new PointF(x, y + t), new PointF(x + s, y - t)]);
        g.SmoothingMode = SmoothingMode.Default;
        if (!Open) return;
        using (var line = new Pen(InspectorInk.Edge)) g.DrawLine(line, Px(1), Row, Width - Px(2), Row);
        scroll = Math.Min(scroll, Limit);
        if (Limit > 0)
        {
            int track = Height - Row - Px(8);
            int thumb = Math.Max(Px(10), track * track / (track + Limit));
            using var bar = new SolidBrush(InspectorInk.Muted);
            g.FillRectangle(bar, Width - Px(4), Row + Px(4) + scroll * (track - thumb) / Limit, Px(2), thumb);
        }
        var state = g.Save();
        g.SetClip(new Rectangle(0, Row + 1, Width, Height - Row - 1), CombineMode.Intersect);
        if (chips.Count == 0)
            TextRenderer.DrawText(g, "No matches", small, new Rectangle(Px(9), Row, Width - Px(18), Height - Row),
                InspectorInk.Muted, flags);
        foreach (var (title, top) in titles)
            TextRenderer.DrawText(g, title, small, new Rectangle(Px(5), top - scroll, Px(43), Px(20)), InspectorInk.Muted, flags);
        for (int i = 0; i < chips.Count; i++)
        {
            var (name, box) = chips[i];
            box.Offset(0, -scroll);
            if (box.Bottom <= Row || box.Top >= Height) continue;
            bool chosen = query.Length > 0 ? i == cursor : name == Current;
            if (chosen) InspectorInk.Box(g, box, InspectorInk.Sage, i == cursor ? InspectorInk.Text : null, Px(3));
            else if (i == cursor) InspectorInk.Box(g, box, InspectorInk.Back, InspectorInk.Sage, Px(3));
            TextRenderer.DrawText(g, name, small, box, chosen ? InspectorInk.Back : InspectorInk.Text,
                flags | TextFormatFlags.HorizontalCenter);
        }
        g.Restore(state);
    }
}
