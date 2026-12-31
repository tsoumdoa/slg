using System.Drawing.Drawing2D;

namespace Slg;

internal sealed record SocketDraft(string Name, string? Guard = null, bool Tree = false, string Expression = "0");

internal static class InspectorInk
{
    internal static readonly Color Back = Color.FromArgb(37, 36, 33), Field = Color.FromArgb(50, 49, 45),
        Edge = Color.FromArgb(78, 76, 69), Text = PanelSyntax.Colors[0], Muted = PanelSyntax.Colors[3],
        Sage = PanelSyntax.Colors[2], Coral = Color.FromArgb(255, 150, 119);

    internal static GraphicsPath Round(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        float d = radius * 2;
        path.AddArc(r.Left, r.Top, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    internal static void Box(Graphics g, Rectangle r, Color? fill, Color? edge, float radius)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Round(new RectangleF(r.X + .5f, r.Y + .5f, r.Width - 1, r.Height - 1), radius);
        if (fill is { } f) { using var brush = new SolidBrush(f); g.FillPath(brush, path); }
        if (edge is { } e) { using var pen = new Pen(e); g.DrawPath(pen, path); }
        g.SmoothingMode = SmoothingMode.Default;
    }
}

/// <summary>
/// Socket editor hosted directly on the canvas. It never runs a modal loop, and
/// it knows nothing about Grasshopper: the block supplies checks and commands.
/// </summary>
internal sealed class SocketInspector : Control
{
    internal required Func<string, string?> CheckName { get; init; }
    internal required Action<SocketDraft> Commit { get; init; }
    internal required Action Delete { get; init; }
    internal Action? Closed { get; set; }
    internal bool IsClosed { get; private set; }
    internal bool Confirming { get; private set; }
    internal string Note => note.Text;

    // Avoid both the native edit menu and a second ToolStrip message loop.
    private sealed class SocketTextBox : TextBox
    {
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x7B) { m.Result = 0; return; }
            base.WndProc(ref m);
        }
    }

    internal readonly TextBox NameField;
    internal readonly TextBox? ExpressionField;
    internal readonly GuardPicker? Guards;
    internal readonly InkSwitch? Tree;
    internal readonly InkButton Apply, Cancel, Remove;

    private readonly bool input, adding, startedRemoving;
    private readonly string? removeBlocked;
    private readonly SocketDraft initial;
    private readonly string idleNote;
    private readonly Label note;
    private readonly Font body, small, title, mono;
    private readonly float scale;
    private readonly List<(string Text, Point At)> captions = [];
    private bool busy, failed;

    private int Px(float n) => (int)Math.Round(n * scale);

    internal SocketInspector(SocketDraft initial, bool input, bool adding, float scale,
        bool canEdit = true, bool canRemove = true, string? removeBlocked = null, bool removing = false)
    {
        (this.initial, this.input, this.adding, this.scale) = (initial, input, adding, scale);
        (this.removeBlocked, startedRemoving, Confirming) = (removeBlocked, removing, removing);
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
            ControlStyles.ResizeRedraw | ControlStyles.ContainerControl, true);
        Font Pixels(string family, float size, FontStyle style = FontStyle.Regular) =>
            new(family, Math.Max(1, size * scale), style, GraphicsUnit.Pixel);
        body = Pixels("Segoe UI", 12);
        small = Pixels("Segoe UI", 11f);
        title = Pixels("Segoe UI Semibold", 12.5f);
        mono = Pixels("Consolas", 12);
        Font = body;
        BackColor = InspectorInk.Back;
        ForeColor = InspectorInk.Text;
        Cursor = Cursors.Default;
        AccessibleRole = AccessibleRole.Pane;
        AccessibleName = $"{(adding ? "Add" : "Edit")} {(input ? "input" : "output")}";

        TextBox Field(string label, string text, Font font)
        {
            var field = new SocketTextBox { Text = text, AccessibleName = label, Font = font, BorderStyle = BorderStyle.None,
                BackColor = InspectorInk.Field, ForeColor = InspectorInk.Text, ReadOnly = !canEdit,
                ShortcutsEnabled = true };
            field.GotFocus += (_, _) => Invalidate();
            field.LostFocus += (_, _) => Invalidate();
            field.TextChanged += (_, _) => Check();
            Listen(field);
            return field;
        }
        NameField = Field(input ? "Input name" : "Output name", initial.Name, mono);
        if (input)
        {
            Guards = new GuardPicker(initial.Guard, scale, body, small) { Enabled = canEdit };
            Guards.LayoutChanged += Arrange;
            Guards.Picked += Check;
            Listen(Guards);
            Tree = new InkSwitch(scale) { Text = "Tree access", Checked = initial.Tree, Font = body,
                AccessibleDescription = "Keep branch paths, even for a single item." };
            Tree.CheckedChanged += (_, _) => Check();
            Listen(Tree);
        }
        else if (adding) ExpressionField = Field("Output expression", initial.Expression, mono);

        idleNote = !canEdit ? "The script no longer uses this socket."
            : adding && !input ? "A local name or any SLG expression." : "";
        note = new Label { UseMnemonic = false, Font = small, BackColor = BackColor, ForeColor = InspectorInk.Muted,
            AccessibleRole = AccessibleRole.StatusBar };

        InkButton Button(InkKind kind, Action click)
        {
            var button = new InkButton(kind, scale) { Font = body };
            button.Click += (_, _) => click();
            Listen(button);
            return button;
        }
        Remove = Button(InkKind.Danger, () => { if (Confirming) RunDelete(); else SetConfirming(true); });
        Cancel = Button(InkKind.Quiet, Back);
        Apply = Button(InkKind.Primary, Submit);
        Apply.Text = adding ? "Add" : "Apply";
        canRemoveSocket = canRemove && !adding;

        // Creation order is tab order.
        Controls.Add(NameField);
        if (ExpressionField != null) Controls.Add(ExpressionField);
        if (Guards != null) Controls.Add(Guards);
        if (Tree != null) Controls.Add(Tree);
        Controls.AddRange([note, Apply, Cancel, Remove]);
        SetConfirming(removing);
    }

    private readonly bool canRemoveSocket;

    internal SocketDraft Draft => new(NameField.Text.Trim(), Guards?.Value, Tree?.Checked ?? false,
        ExpressionField?.Text.Trim() ?? initial.Expression);
    internal bool Dirty => !Confirming && Draft != initial;

    internal void FocusFirst()
    {
        if (IsClosed) return;
        if (Confirming) (Remove.Enabled ? Remove : Cancel).Focus();
        else { NameField.Focus(); NameField.SelectAll(); }
    }

    private void SetConfirming(bool value)
    {
        Confirming = value;
        failed = false;
        foreach (Control? field in new Control?[] { NameField, ExpressionField, Guards, Tree })
            if (field != null) field.Visible = !value;
        Apply.Visible = !value;
        Remove.Visible = value || canRemoveSocket;
        Remove.Filled = value;
        Remove.Enabled = !value || removeBlocked == null && canRemoveSocket;
        Cancel.Text = value ? "Keep" : "Cancel";
        Remove.Text = "Remove";
        if (value) SetNote(removeBlocked ?? "Undo brings it back.", false);
        else Check();
        if (IsHandleCreated) FocusFirst();
    }

    private void SetNote(string text, bool error)
    {
        note.Text = text;
        note.ForeColor = error ? InspectorInk.Coral : InspectorInk.Muted;
        Arrange();
    }

    private void Check()
    {
        if (note == null || Apply == null || Confirming) return;
        failed = false;
        var name = Draft.Name;
        string? problem = name == initial.Name ? null : CheckName?.Invoke(name);
        // An empty new field is unfinished, not wrong.
        failed = problem != null && name.Length > 0;
        Apply.Enabled = name.Length > 0 && problem == null;
        SetNote(failed ? problem! : idleNote, failed);
    }

    internal void Submit()
    {
        if (busy || IsClosed || Confirming) return;
        if (Guards?.AcceptSearch() == false) { Guards.Focus(); return; }
        var draft = Draft;
        if (!adding && draft == initial) { Close(); return; }
        if ((adding || draft.Name != initial.Name) && CheckName(draft.Name) is { } problem)
        {
            failed = true;
            SetNote(problem, true);
            NameField.Focus();
            return;
        }
        Run(() => Commit(draft));
    }

    private void RunDelete()
    {
        if (!busy && !IsClosed && Remove.Enabled) Run(Delete);
    }

    // A solution can pump messages. Keep a second click from applying twice, and
    // leave the draft open with the reason when the block rejects the edit.
    private void Run(Action action)
    {
        busy = true;
        try
        {
            action();
            Close();
        }
        catch (Exception ex)
        {
            if (IsClosed) return;
            failed = true;
            SetNote(ex.Message, true);
        }
        finally { busy = false; }
    }

    private void Back()
    {
        if (Confirming && !startedRemoving) SetConfirming(false);
        else Close();
    }

    /// <summary>A click on empty canvas dismisses an untouched inspector, but never discards typing.</summary>
    internal bool DismissFromOutside()
    {
        if (busy) return false;
        if (Dirty)
        {
            if (!failed) SetNote("Not applied yet. Enter applies, Esc discards.", false);
            return false;
        }
        Close();
        return true;
    }

    // This can run inside a child's own Click. Hide now, destroy the windows after the event unwinds.
    internal void Close()
    {
        if (IsClosed) return;
        IsClosed = true;
        var host = Parent;
        Closed?.Invoke();
        if (host is { IsHandleCreated: true, IsDisposed: false })
        {
            if (ContainsFocus) host.Focus();
            Hide();
            host.BeginInvoke(Dispose);
        }
        else Dispose();
    }

    private int heightBudget = int.MaxValue;
    internal void FitHeight(int value)
    {
        if (heightBudget == value) return;
        heightBudget = value;
        if (Guards?.Open == true) Arrange();
    }

    private void Arrange()
    {
        if (IsClosed || IsDisposed || note == null) return;
        SuspendLayout();
        int pad = Px(9), width = Px(232), inner = width - 2 * pad, row = Px(23);
        int y = Px(27);
        captions.Clear();
        void Caption(string text) { captions.Add((text, new Point(pad, y))); y += Px(15); }
        void Place(TextBox field)
        {
            field.SetBounds(pad + Px(9), y + (row - field.PreferredHeight) / 2, inner - Px(18), field.PreferredHeight);
            y += row + Px(5);
        }
        if (!Confirming)
        {
            Caption("Name");
            Place(NameField);
            if (ExpressionField != null) { Caption("Expression"); Place(ExpressionField); }
            if (Guards != null)
            {
                Caption("Type");
                int max = Math.Max(Px(75), heightBudget - Px(note.Text.Length == 0 ? 150 : 192));
                Guards.SetBounds(pad, y, inner, Math.Min(max, Guards.HeightFor(inner)));
                y += Guards.Height + Px(3);
            }
            if (Tree != null) { Tree.SetBounds(pad, y, inner, Px(21)); y += Px(23); }
        }
        note.Visible = note.Text.Length > 0;
        if (note.Visible)
        {
            int height = TextRenderer.MeasureText(note.Text, small, new Size(inner, 0),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + Px(2);
            note.SetBounds(pad - Px(3), y, inner + Px(6), Math.Min(height, Px(110)));
            y += note.Height + Px(4);
        }
        y += Px(4);
        int action = Px(60);
        if (Confirming)
        {
            Remove.SetBounds(width - pad - action, y, action, row);
            Cancel.SetBounds(Remove.Left - Px(6) - Px(54), y, Px(54), row);
        }
        else
        {
            Apply.SetBounds(width - pad - action, y, action, row);
            Cancel.SetBounds(Apply.Left - Px(6) - Px(54), y, Px(54), row);
            int text = TextRenderer.MeasureText(Remove.Text, body, Size.Empty, TextFormatFlags.NoPadding).Width;
            Remove.SetBounds(pad - Px(8), y, text + 2 * Px(8), row);
        }
        Size = new Size(width, y + row + pad);
        ResumeLayout();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var flags = TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
        using (var edge = new Pen(InspectorInk.Edge)) g.DrawRectangle(edge, 0, 0, Width - 1, Height - 1);
        int pad = Px(9);
        string side = input ? "input" : "output";
        string heading = Confirming ? $"Remove {initial.Name}?" : adding ? $"Add {side}" : initial.Name;
        string kind = Confirming || adding ? "" : side;
        int tail = kind.Length == 0 ? 0 : Px(54);
        TextRenderer.DrawText(g, heading, title, new Rectangle(pad, Px(5), Width - 2 * pad - tail - Px(8), Px(22)),
            InspectorInk.Text, flags);
        if (tail > 0)
            TextRenderer.DrawText(g, kind, small, new Rectangle(Width - pad - tail, Px(6), tail, Px(18)),
                InspectorInk.Muted, flags | TextFormatFlags.Right | TextFormatFlags.SingleLine);
        foreach (var (text, at) in captions)
            TextRenderer.DrawText(g, text, small, at, InspectorInk.Muted, flags);
        foreach (var field in new[] { NameField, ExpressionField })
            if (field != null && !Confirming)
                InspectorInk.Box(g, FieldBox(field), InspectorInk.Field, failed && field == NameField ? InspectorInk.Coral
                    : field.Focused ? InspectorInk.Sage : InspectorInk.Edge, Px(3));
    }

    private Rectangle FieldBox(TextBox field)
    {
        int row = Px(23);
        return new(Px(9), field.Top - (row - field.Height) / 2, Width - 2 * Px(9), row);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (Confirming) return;
        foreach (var field in new[] { NameField, ExpressionField })
            if (field != null && FieldBox(field).Contains(e.Location)) field.Focus();
    }

    // Keyboard. Rhino's message loop does not always run WinForms preprocessing, so
    // every child also reports KeyDown. A handled key reaches only one of the two paths.
    private void Listen(Control child) => child.KeyDown += (_, e) =>
    {
        if (HandleKey(e.KeyData)) e.SuppressKeyPress = true;
    };

    internal bool HandleKey(Keys key)
    {
        if (IsClosed) return false;
        var active = Controls.Cast<Control>().FirstOrDefault(c => c.Focused);
        if (active is GuardPicker picker && picker.HandleKey(key)) return true;
        switch (key)
        {
            case Keys.Escape:
                Back();
                return true;
            case Keys.Enter when active is InkButton button:
                button.PerformClick();
                return true;
            case Keys.Enter or (Keys.Control | Keys.Enter):
                if (Confirming) RunDelete(); else Submit();
                return true;
            case Keys.Tab or (Keys.Shift | Keys.Tab):
                SelectNextControl(active, key == Keys.Tab, true, false, true);
                return true;
            default:
                return false;
        }
    }

    // Stop here. Otherwise the canvas and Rhino's command line see the typing.
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) => HandleKey(keyData);
    protected override bool ProcessKeyPreview(ref Message m) => false;
    protected override bool ProcessDialogKey(Keys keyData) => false;
    protected override bool ProcessDialogChar(char charCode) => false;

    protected override void WndProc(ref Message m)
    {
        // Wheel and context-menu messages bubble to the parent window by default.
        if (m.Msg is 0x20A or 0x20E or 0x7B) { m.Result = 0; return; }
        base.WndProc(ref m);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsClosed)
        {
            // The canvas itself is going away.
            IsClosed = true;
            Closed?.Invoke();
        }
        base.Dispose(disposing);
        if (disposing) foreach (var font in new[] { body, small, title, mono }) font.Dispose();
    }
}

internal enum InkKind { Primary, Quiet, Danger }

internal sealed class InkButton : Button
{
    private readonly InkKind kind;
    private readonly float scale;
    private bool hot, filled;

    internal InkButton(InkKind kind, float scale)
    {
        (this.kind, this.scale) = (kind, scale);
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        UseMnemonic = false;
        Cursor = Cursors.Hand;
        BackColor = InspectorInk.Back;
    }

    internal bool Filled { get => filled; set { filled = value; Invalidate(); } }

    protected override void OnMouseEnter(EventArgs e) { hot = true; base.OnMouseEnter(e); Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { hot = false; base.OnMouseLeave(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(InspectorInk.Back);
        var color = kind switch { InkKind.Primary => InspectorInk.Sage, InkKind.Danger => InspectorInk.Coral, _ => InspectorInk.Text };
        bool solid = kind == InkKind.Primary || filled;
        Color? fill = !Enabled ? solid ? InspectorInk.Field : null
            : solid ? hot ? ControlPaint.Light(color, .35f) : color : hot ? InspectorInk.Field : null;
        var ink = !Enabled ? InspectorInk.Muted : solid ? InspectorInk.Back : color;
        var r = ClientRectangle;
        if (fill != null) InspectorInk.Box(g, r, fill, null, 3 * scale);
        if (Focused)
        {
            r.Inflate(-(int)(2 * scale), -(int)(2 * scale));
            InspectorInk.Box(g, r, null, ink, 2 * scale);
        }
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, ink,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }
}

internal sealed class InkSwitch : CheckBox
{
    private readonly float scale;

    internal InkSwitch(float scale)
    {
        this.scale = scale;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        AutoSize = false;
        UseMnemonic = false;
        Cursor = Cursors.Hand;
        BackColor = InspectorInk.Back;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(InspectorInk.Back);
        int w = (int)(30 * scale), h = (int)(16 * scale), knob = h - (int)(6 * scale);
        var track = new Rectangle(Width - w, (Height - h) / 2, w, h);
        InspectorInk.Box(g, track, Checked ? InspectorInk.Sage : InspectorInk.Field,
            Focused ? InspectorInk.Text : Checked ? InspectorInk.Sage : InspectorInk.Edge, h / 2f - 1);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var brush = new SolidBrush(Checked ? InspectorInk.Back : InspectorInk.Muted);
        int gap = (h - knob) / 2;
        g.FillEllipse(brush, Checked ? track.Right - gap - knob : track.Left + gap, track.Top + gap, knob, knob);
        TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, track.Left, Height), InspectorInk.Text,
            TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
    }
}
