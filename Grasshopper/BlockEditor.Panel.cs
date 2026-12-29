namespace Slg;

internal sealed partial class BlockEditor
{
    private readonly Button run = new(), cancel = new(), format = new();
    private float scale = 1;
    private int Px(float n) => (int)Math.Round(n * scale);
    private int toolbar = 30;

    private void SetupPanel()
    {
        DoubleBuffered = true;
        var bar = Color.FromArgb(48, 47, 43);
        foreach (var label in new[] { header, status })
        {
            label.BackColor = bar;
            label.TextAlign = ContentAlignment.MiddleLeft;
            label.UseMnemonic = false;
        }
        header.ForeColor = PanelSyntax.Colors[3];
        void ActionButton(Button button, string text, string tip)
        {
            button.Text = text;
            button.AccessibleName = text;
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.BackColor = bar;
            button.ForeColor = button == run ? PanelSyntax.Colors[2] : ForeColor;
            button.Cursor = Cursors.Hand;
            button.FlatAppearance.MouseOverBackColor = Color.FromArgb(67, 67, 53);
            hover.SetToolTip(button, tip);
        }
        ActionButton(format, "Format", "Format   Ctrl+Shift+F");
        ActionButton(cancel, "Cancel", "Discard draft   Esc");
        ActionButton(run, "▶  Run", "Format and run   Ctrl+Enter");
        format.Click += (_, _) => FormatCode();
        cancel.Click += (_, _) =>
        {
            if (Finish != null) Finish(false);
            else DialogResult = DialogResult.Cancel;
        };
        run.Click += (_, _) => ApplyCode();
        Controls.AddRange([code, header, status, format, cancel, run]);
        CancelButton = cancel;
        void UpdateTip(object? sender, EventArgs e) =>
            hover.SetToolTip(status, status.Text + Environment.NewLine + header.Text);
        header.TextChanged += UpdateTip;
        status.TextChanged += UpdateTip;
        code.VScroll += (_, _) => Invalidate();
        code.TextChanged += (_, _) => Invalidate();
        code.SelectionChanged += (_, _) => Invalidate();
        Resize += (_, _) => LayoutPanel();
        LayoutPanel();
    }

    internal void AnchorToCode(Rectangle body, int headerTop, double zoom)
    {
        int height = Math.Max(20, body.Top - headerTop);
        var target = new Rectangle(body.Left, body.Top - height, Math.Max(105, body.Width),
            height + Math.Max(20, body.Height));
        if (Bounds == target && toolbar == height && Font.Unit == GraphicsUnit.Pixel) return;
        toolbar = height;
        // Viewport projection already includes the screen transform. Applying
        // Windows scaling again makes text twice as big on a 200% display.
        float next = Math.Clamp((float)zoom, 1, Math.Max(1, DeviceDpi / 96f));
        if (scale != next || Font.Unit != GraphicsUnit.Pixel)
        {
            scale = next;
            Font = new Font("Segoe UI", 12 * scale, GraphicsUnit.Pixel);
            choices.Font = new Font("Consolas", 13 * scale, GraphicsUnit.Pixel);
            choices.ItemHeight = choices.Font.Height + Px(5);
        }
        float px = Math.Clamp((float)zoom * 12, 10, 48);
        if (code.Font.Unit != GraphicsUnit.Pixel || Math.Abs(code.Font.Size - px) > .1f)
        {
            code.Font = new Font("Consolas", px, FontStyle.Regular, GraphicsUnit.Pixel);
        }
        Bounds = target;
        LayoutPanel();
    }

    private void LayoutPanel()
    {
        int w = ClientSize.Width;
        float fontSize = code.Font.Unit == GraphicsUnit.Pixel ? code.Font.Size : code.Font.SizeInPoints * DeviceDpi / 72;
        int left = Math.Max(20, (int)(fontSize * 2.5));
        int top = toolbar + Math.Max(2, Math.Min(left / 5, (ClientSize.Height - toolbar) / 6));
        code.SetBounds(left, top, Math.Max(1, w - left - 2), Math.Max(1, ClientSize.Height - top));
        bool compact = w < Px(250);
        int button = Math.Min(Px(compact ? 30 : 59), w / 3);
        format.Text = compact ? "≡" : "Format";
        cancel.Text = compact ? "×" : "Cancel";
        run.Text = compact ? "▶" : "▶ Run";
        run.SetBounds(w - button, 0, button, toolbar);
        cancel.SetBounds(w - button * 2, 0, button, toolbar);
        format.SetBounds(w - button * 3, 0, button, toolbar);
        int inset = TopLevel ? Px(30) : Px(5);
        status.SetBounds(inset, 0, Math.Max(0, format.Left - inset), toolbar);
        header.Visible = false;
        Invalidate();
    }

    public void FocusCode(Point? click = null)
    {
        code.Focus();
        if (click is not Point point) return;
        // The preview uses the first comment as its title. Match its first
        // visible line, keeping the comment reachable by scrolling up.
        if (Source.TrimStart(' ', '\t').StartsWith("//") && code.Lines.Length > 1)
            ScrollCaption(code.Handle, 0x00B6, 0, 1);
        point.Offset(-Left - code.Left, -Top - code.Top);
        code.Select(code.GetCharIndexFromPosition(point), 0);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint ScrollCaption(nint handle, uint message, nint wParam, nint lParam);

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (code == null || !code.IsHandleCreated) return;
        var g = e.Graphics;
        int y = toolbar;
        using var bar = new SolidBrush(header.BackColor);
        using var line = new Pen(Color.FromArgb(74, 72, 65));
        g.FillRectangle(bar, 0, 0, Width, y);
        g.DrawLine(line, 0, y, Width, y);
        if (TopLevel && format.Left > Px(26)) BlockComponent.DrawMark(g, Px(7), format.Top + Px(4), Px(19), PanelSyntax.Colors[2]);
        int rule = code.Left * 3 / 4;
        g.DrawLine(line, rule, y + 3, rule, ClientSize.Height - 3);
        using var font = new Font("Segoe UI", code.Font.Height * .65f, GraphicsUnit.Pixel);
        int first = code.GetLineFromCharIndex(code.GetCharIndexFromPosition(Point.Empty));
        int last = code.GetLineFromCharIndex(code.TextLength);
        for (int i = Math.Max(0, first); i <= last; i++)
        {
            int start = code.GetFirstCharIndexFromLine(i);
            if (start < 0) break;
            int row = code.Top + code.GetPositionFromCharIndex(start).Y;
            if (row >= ClientSize.Height) break;
            if (row < y) continue;
            TextRenderer.DrawText(g, (i + 1).ToString(), font, new Rectangle(0, row, rule - 3, code.Font.Height),
                PanelSyntax.Colors[3], TextFormatFlags.NoPadding | TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        }
    }
}
