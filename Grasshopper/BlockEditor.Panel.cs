namespace Slg;

internal sealed partial class BlockEditor
{
    private readonly Button run = new(), cancel = new(), format = new();
    private float scale = 1;
    private int Px(float n) => (int)Math.Round(n * scale);
    private int toolbar = 49;
    private float grid;
    private int firstLine;
    private string caption = "";
    private string baseline = "";
    internal string FullSource => caption + Source;
    internal bool Dirty { get; private set; }
    internal string HeaderHint => InlineHint;
    internal Rectangle CanvasHeader { get; set; }
    private Font? panelFont, choicesFont, codeFont;

    // Only dispose fonts allocated by this editor. The Form's initial font is inherited.
    private static void SetFont(Control control, ref Font? owned, Font replacement)
    {
        var previous = owned;
        // WinForms may retain the old object when Font.Equals returns true.
        if (previous != null && ReferenceEquals(control.Font, previous) && previous.Equals(replacement))
        {
            replacement.Dispose();
            return;
        }
        control.Font = owned = replacement;
        previous?.Dispose();
    }

    internal void PrepareInline()
    {
        toolbar = 0;
        code.UseCanvas();
        code.ScrollBars = RichTextBoxScrollBars.None;
        code.AcceptsTab = true;
        foreach (var item in new Control[] { run, cancel, format, status, header })
        {
            item.Visible = false;
            item.Bounds = Rectangle.Empty;
        }
        var text = Source;
        int newline = text.IndexOf('\n');
        if (newline >= 0 && PanelSyntax.IsTitle(text.AsSpan(0, newline)))
        {
            caption = text[..(newline + 1)];
            firstLine = 1;
            code.Text = text[(newline + 1)..];
            code.ClearUndo();
        }
        baseline = Source;
        InstallCanvasInput();
        void RefreshHeader(object? sender, EventArgs e)
        {
            if (!CanvasHeader.IsEmpty) Parent?.Invalidate(CanvasHeader);
        }
        code.CompositionChanged += text =>
        {
            composition = text;
            HideChoices();
            RefreshHeader(null, EventArgs.Empty);
        };
        status.TextChanged += RefreshHeader;
        code.SelectionChanged += RefreshHeader;
        header.TextChanged += RefreshHeader;
        choices.VisibleChanged += RefreshHeader;
        LayoutPanel();
    }

    // The normal hint can be only a few characters wide on a folded panel.
    // Host this transient message on the canvas, outside the editor's empty clip.
    private Label? saveNotice;
    private System.Windows.Forms.Timer? noticeTimer;

    private void ShowSaveNotice()
    {
        HideChoices();
        ClearCanvasTip();
        Control host = toolbar == 0 && Parent != null ? Parent : this;
        if (saveNotice == null)
        {
            saveNotice = new Label
            {
                AccessibleRole = AccessibleRole.Alert, AccessibleName = "Grasshopper save reminder",
                ForeColor = Color.FromArgb(37, 36, 33), BackColor = Color.FromArgb(252, 193, 100),
                AutoSize = true, UseMnemonic = false, Padding = new Padding(Px(9), Px(5), Px(9), Px(5))
            };
            noticeTimer = new System.Windows.Forms.Timer { Interval = 6000 };
            void Dismiss(object? sender, EventArgs e)
            {
                noticeTimer.Stop();
                saveNotice.Hide();
            }
            noticeTimer.Tick += Dismiss;
            saveNotice.Click += Dismiss;
            code.TextChanged += Dismiss;
            code.SelectionChanged += Dismiss;
            LocationChanged += Dismiss;
            Resize += Dismiss;
            Disposed += (_, _) =>
            {
                noticeTimer.Dispose();
                saveNotice.Dispose();
            };
            host.Controls.Add(saveNotice);
        }
        saveNotice.MaximumSize = new Size(Math.Max(1, Math.Min(Px(360), host.ClientSize.Width)), 0);
        saveNotice.Text = (toolbar == 0 ? Dirty : Source != baseline)
            ? "Draft not saved. Press Ctrl+Enter to run, then Ctrl+S in Grasshopper to save."
            : "File not saved. Close the editor and press Ctrl+S in Grasshopper.";
        var box = host == this ? status.Bounds : Bounds;
        int x = Math.Clamp(box.Left, 0, Math.Max(0, host.ClientSize.Width - saveNotice.Width));
        int y = box.Top - saveNotice.Height - Px(4);
        if (y < 0) y = Math.Max(0, Math.Min(box.Bottom + Px(4), host.ClientSize.Height - saveNotice.Height));
        saveNotice.Location = new Point(x, y);
        saveNotice.Show();
        saveNotice.BringToFront();
        noticeTimer!.Stop();
        noticeTimer.Start();
    }

    internal void Execute(int action)
    {
        if (action == 0) FormatCode();
        if (action == 1) RequestCancel();
        if (action == 2) ApplyCode();
    }


    private void SetupPanel(bool inline = false)
    {
        DoubleBuffered = true;
        code.TabIndex = 0;
        format.TabIndex = 1;
        cancel.TabIndex = 2;
        run.TabIndex = 3;
        status.AccessibleName = "SLG status and diagnostics";
        header.AccessibleName = "SLG inputs, outputs and editing help";
        if (!inline)
        {
            code.ScrollBars = RichTextBoxScrollBars.Both;
            code.AcceptsTab = false;
            Load += (_, _) => ScaleModal(DeviceDpi);
            DpiChanged += (_, _) =>
            {
                // WinForms auto-scales the child controls after DpiChanged.
                // Set the final pixel metrics once native scaling is complete.
                if (toolbar != 0 && IsHandleCreated)
                    BeginInvoke(() => { if (!IsDisposed) ScaleModal(DeviceDpi); });
            };
        }
        Disposed += (_, _) => panelFont?.Dispose();
        choices.Disposed += (_, _) => choicesFont?.Dispose();
        code.Disposed += (_, _) => codeFont?.Dispose();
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
        ActionButton(run, "▶  Run", "Format and run   Ctrl+Enter or Shift+Enter");
        format.Click += (_, _) => FormatCode();
        cancel.Click += (_, _) => RequestCancel();
        run.Click += (_, _) => ApplyCode();
        Controls.AddRange([code, header, status, format, cancel, run]);
        CancelButton = cancel;
        cancel.DialogResult = DialogResult.None; // RequestCancel decides after confirmation.
        void UpdateTip(object? sender, EventArgs e)
        {
            if (toolbar == 0) return;
            var detail = status.Text + Environment.NewLine + header.Text;
            hover.SetToolTip(status, detail);
            hover.SetToolTip(header, detail);
        }
        header.TextChanged += UpdateTip;
        status.TextChanged += UpdateTip;
        void PaintGutter(object? sender, EventArgs e)
        {
            if (toolbar != 0) Invalidate(new Rectangle(0, toolbar, code.Left, ClientSize.Height));
        }
        code.VScroll += PaintGutter;
        code.TextChanged += PaintGutter;
        code.SelectionChanged += PaintGutter;
        Resize += (_, _) => LayoutPanel();
        LayoutPanel();
    }

    private void ScaleModal(int dpi)
    {
        if (toolbar == 0) return;
        scale = dpi / 96f;
        toolbar = Px(49);
        SetFont(this, ref panelFont, new Font("Segoe UI", Px(13), GraphicsUnit.Pixel));
        SetFont(choices, ref choicesFont, new Font("Consolas", Px(14), GraphicsUnit.Pixel));
        choices.ItemHeight = choices.Font.Height + Px(6);
        LayoutPanel();
    }

    internal void AnchorToCode(Rectangle body, double zoom)
    {
        // Reassigning RichEdit.Font while handling a text change records an
        // extra formatting undo. Growth and panning only change the bounds.
        if (grid == (float)zoom && grid > 0)
        {
            if (Bounds != body) Bounds = body;
            return;
        }
        // Viewport projection already includes the screen transform. Applying
        // Windows scaling again makes text twice as big on a 200% display.
        float next = Math.Clamp((float)zoom, 1, Math.Max(1, DeviceDpi / 96f));
        if (scale != next || Font.Unit != GraphicsUnit.Pixel)
        {
            scale = next;
            SetFont(this, ref panelFont, new Font("Segoe UI", 12 * scale, GraphicsUnit.Pixel));
            SetFont(choices, ref choicesFont, new Font("Consolas", 13 * scale, GraphicsUnit.Pixel));
            choices.ItemHeight = choices.Font.Height + Px(5);
        }
        float px = Math.Clamp((float)zoom * 12, 5, 120);
        // Inline text is rendered in canvas coordinates. RichEdit records a
        // font assignment as an edit even when the text does not change.
        // Set its base font only on entry, then update paragraph spacing via TOM.
        if (grid == 0)
        {
            SetFont(code, ref codeFont, new Font("Consolas", px, FontStyle.Regular, GraphicsUnit.Pixel));
        }
        grid = (float)zoom;
        code.RowPixels = grid * 15;
        Bounds = body;
        LayoutPanel();
    }

    private void LayoutPanel()
    {
        int w = ClientSize.Width;
        float fontSize = code.Font.Unit == GraphicsUnit.Pixel ? code.Font.Size : code.Font.SizeInPoints * DeviceDpi / 72;
        int left = Math.Max(6, (int)Math.Round(fontSize * 2.5));
        int top = toolbar + Math.Max(2, (int)Math.Round(fontSize / 2));
        code.SetBounds(left, top, Math.Max(1, w - left - 2), Math.Max(1, ClientSize.Height - top));
        if (toolbar == 0) return;
        bool compact = w < Px(340);
        int button = Math.Min(Px(compact ? 30 : 68), w / 3);
        int primary = Px(28);
        format.Text = compact ? "≡" : "Format";
        cancel.Text = compact ? "×" : "Cancel";
        run.Text = compact ? "▶" : "▶ Run";
        run.SetBounds(w - button, 0, button, primary);
        cancel.SetBounds(w - button * 2, 0, button, primary);
        format.SetBounds(w - button * 3, 0, button, primary);
        int inset = TopLevel ? Px(30) : Px(5);
        status.SetBounds(inset, 0, Math.Max(0, format.Left - inset), primary);
        header.SetBounds(inset, primary, Math.Max(0, w - inset - Px(6)), toolbar - primary);
        Invalidate();
    }

    public void FocusCode() => code.Focus();

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (toolbar == 0 || code == null || !code.IsHandleCreated) return;
        var g = e.Graphics;
        int y = toolbar;
        using var bar = new SolidBrush(header.BackColor);
        using var line = new Pen(Color.FromArgb(74, 72, 65));
        if (toolbar > 0)
        {
            g.FillRectangle(bar, 0, 0, Width, y);
            g.DrawLine(line, 0, y, Width, y);
        }
        if (TopLevel && format.Left > Px(26)) BlockComponent.DrawMark(g, Px(7), format.Top + Px(4), Px(19), PanelSyntax.Colors[2]);
        int rule = grid > 0 ? (int)Math.Round(22 * grid) : code.Left * 3 / 4;
        g.DrawLine(line, rule, y + 3, rule, ClientSize.Height - 3);
        float unit = grid > 0 ? grid : code.Font.Height / 15f;
        using var font = new Font("Segoe UI", unit * 10, GraphicsUnit.Pixel);
        using var ink = new SolidBrush(PanelSyntax.Colors[3]);
        using var template = StringFormat.GenericTypographic;
        using var fmt = new StringFormat(template);
        fmt.Alignment = StringAlignment.Far;
        fmt.LineAlignment = StringAlignment.Center;
        fmt.FormatFlags = StringFormatFlags.NoWrap;
        int first = code.GetLineFromCharIndex(code.GetCharIndexFromPosition(Point.Empty));
        int last = code.GetLineFromCharIndex(code.TextLength);
        for (int i = Math.Max(0, first); i <= last; i++)
        {
            int start = code.GetFirstCharIndexFromLine(i);
            if (start < 0) break;
            int row = code.Top + code.GetPositionFromCharIndex(start).Y;
            if (row >= ClientSize.Height) break;
            if (row < y) continue;
            g.DrawString((i + firstLine + 1).ToString(), font, ink,
                new RectangleF(0, row, unit * 17, unit * 15), fmt);
        }
    }
}
