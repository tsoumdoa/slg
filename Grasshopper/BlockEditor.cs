namespace Slg;

internal sealed class BlockEditor : Form
{
    private readonly RichTextBox code;
    private readonly Label status;
    private readonly Func<string, PortPlan> plan;
    private readonly Label header;
    private readonly ListBox choices = new() { Visible = false, IntegralHeight = false, TabStop = false };
    private readonly string[] names;
    public Action<bool>? Finish { get; set; }
    public void FocusCode() => code.Focus();
    public string Source => code.Text;

    public BlockEditor(string source, Func<string, PortPlan> plan, string[] names)
    {
        this.names = names;
        this.plan = plan;
        Text = "SLG  /  Edit block";
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimumSize = new Size(400, 230);
        ClientSize = new Size(490, Math.Clamp(185 + 22 * source.Count(c => c == '\n'), 245, 520));
        Padding = new Padding(14);
        KeyPreview = true;
        BackColor = Color.FromArgb(48, 47, 43);
        ForeColor = Color.FromArgb(239, 234, 221);

        header = new Label
        {
            Dock = DockStyle.Top, Height = 42,
            AutoEllipsis = true
        };
        code = new RichTextBox
        {
            Dock = DockStyle.Fill, AcceptsTab = true, WordWrap = false, DetectUrls = false,
            BorderStyle = BorderStyle.None, Font = new Font("Consolas", 12),
            ForeColor = Color.FromArgb(239, 234, 221), BackColor = Color.FromArgb(37, 36, 33),
            Text = source
        };
        status = new Label
        {
            Dock = DockStyle.Bottom, Height = 45, TextAlign = ContentAlignment.MiddleLeft,
            Text = "The final expression becomes R. Press Ctrl+Enter to apply."
        };

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, Height = 38, FlowDirection = FlowDirection.RightToLeft
        };
        var apply = new Button { Text = "Apply", Width = 90, Height = 30 };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Width = 90, Height = 30 };
        var format = new Button { Text = "Format", Width = 80, Height = 30 };
        format.Click += (_, _) => FormatCode();
        cancel.Click += (_, _) => Finish?.Invoke(false);
        foreach (var button in new[] { apply, cancel, format })
        {
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.BackColor = button == apply ? Color.FromArgb(184, 208, 148) : Color.FromArgb(74, 72, 65);
            button.ForeColor = button == apply ? code.BackColor : ForeColor;
        }
        apply.Click += (_, _) => ApplyCode();
        buttons.Controls.AddRange([apply, cancel, format]);
        Controls.AddRange([code, header, status, buttons]);
        CancelButton = cancel;
        choices.BackColor = BackColor;
        choices.ForeColor = ForeColor;
        choices.Font = new Font("Consolas", 10);
        choices.DrawMode = DrawMode.OwnerDrawFixed;
        choices.ItemHeight = choices.Font.Height + 6;
        choices.DrawItem += (_, e) =>
        {
            if (e.Index < 0) return;
            bool selected = e.State.HasFlag(DrawItemState.Selected);
            using var fill = new SolidBrush(selected ? Color.FromArgb(184, 208, 148) : BackColor);
            e.Graphics.FillRectangle(fill, e.Bounds);
            TextRenderer.DrawText(e.Graphics, choices.Items[e.Index]?.ToString(), choices.Font, e.Bounds,
                selected ? code.BackColor : ForeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        };
        choices.Click += (_, _) => AcceptChoice();
        Controls.Add(choices);
        choices.BringToFront();
        code.TextChanged += (_, _) => { ValidateCode(); Suggest(false); };
        code.SelectionChanged += (_, _) =>
        {
            choices.Hide();
            if (status.ForeColor == ForeColor)
                status.Text = Editing.Signature(Prefix) ?? hint;
        };
        code.KeyUp += (_, e) =>
        {
            if (!e.Control && (e.KeyCode is >= Keys.A and <= Keys.Z or Keys.OemPeriod or Keys.Back))
                Suggest(false);
        };
        ValidateCode();
        ActiveControl = code;
    }

    private string hint = "";
    private string Prefix => Source[..Math.Min(code.SelectionStart, Source.Length)];
    private static string Word(string prefix) => System.Text.RegularExpressions.Regex.Match(prefix, @"\w*$").Value;

    private void Suggest(bool force)
    {
        string prefix = Prefix;
        choices.Hide();
        if (prefix.Split('\n')[^1].Contains("//") || code.SelectionLength != 0) return;
        if (!force && !prefix.EndsWith('.') && Word(prefix).Length < 2) return;
        var matches = Editing.Complete(prefix, names);
        if (matches.Length == 0) return;
        choices.Items.Clear();
        choices.Items.AddRange(matches);
        choices.SelectedIndex = 0;
        Point pos = code.GetPositionFromCharIndex(code.SelectionStart);
        int width = Math.Min(code.Width, Math.Clamp(matches.Max(m => m.Length) * 9 + 26, 165, 450));
        int height = Math.Min(choices.ItemHeight * Math.Min(matches.Length, 5) + 5, Math.Max(25, code.Height / 2));
        choices.SetBounds(code.Left + Math.Clamp(pos.X, 0, code.Width - width),
            code.Top + (pos.Y + code.Font.Height + height <= code.Height ? pos.Y + code.Font.Height : Math.Max(0, pos.Y - height)),
            width, height);
        choices.Show();
        if (prefix.EndsWith('.'))
        {
            header.Text = "Members   ·   ↑ ↓ select   ·   Tab accepts";
            status.ForeColor = ForeColor;
            status.Text = "Select a property or continue typing. Esc closes the menu.";
        }
    }

    private void AcceptChoice()
    {
        if (choices.SelectedItem is not string item) return;
        string word = Word(Prefix);
        bool call = item.Contains('(') && !Source[code.SelectionStart..].StartsWith('(');
        string name = item.Split('(', ' ')[0];
        code.Select(code.SelectionStart - word.Length, word.Length);
        code.SelectedText = name + (call ? "()" : "");
        if (call) code.SelectionStart--;
        choices.Hide();
        code.Focus();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.Space)) Suggest(true);
        else if (keyData == (Keys.Control | Keys.Enter)) ApplyCode();
        else if (keyData == (Keys.Control | Keys.Shift | Keys.F)) FormatCode();
        else if (choices.Visible && keyData is Keys.Up or Keys.Down)
            choices.SelectedIndex = Math.Clamp(choices.SelectedIndex + (keyData == Keys.Up ? -1 : 1), 0, choices.Items.Count - 1);
        else if (choices.Visible && keyData == Keys.Tab) AcceptChoice();
        else if (choices.Visible && keyData == Keys.Escape) choices.Hide();
        else if (keyData == Keys.Escape && Finish != null) Finish(false);
        else return base.ProcessCmdKey(ref msg, keyData);
        return true;
    }

    private void FormatCode()
    {
        if (!ValidateCode()) return;
        string formatted = Editing.Format(Source);
        if (formatted != Source)
        {
            int cursor = code.SelectionStart;
            code.SelectAll();
            code.SelectedText = formatted;
            code.SelectionStart = Math.Min(cursor, formatted.Length);
        }
        choices.Hide();
        code.Focus();
    }

    private void ApplyCode()
    {
        try
        {
            if (!ValidateCode()) { code.Focus(); return; }
            FormatCode();
            if (Finish != null) Finish(true);
            else DialogResult = DialogResult.OK;
        }
        catch (Exception ex) { status.ForeColor = Color.Salmon; status.Text = ex.Message; }
    }

    private bool ValidateCode()
    {
        try
        {
            var ports = plan(Source);
            header.Text = $"In     {string.Join(", ", ports.Inputs.Append("lib"))}\nOut  {string.Join(", ", ports.Outputs)}";
            var kept = ports.KeptInputs.Select(n => $"in {n}").Concat(ports.KeptOutputs.Select(n => $"out {n}"));
            status.ForeColor = ForeColor;
            hint = kept.Any() ? $"Keeping unused sockets: {string.Join(", ", kept)}"
                : "Ctrl+Enter applies   ·   Ctrl+Space suggests   ·   Tab accepts   ·   Esc cancels";
            status.Text = Editing.Signature(Prefix) ?? hint;
            return true;
        }
        catch (Exception ex)
        {
            status.ForeColor = Color.FromArgb(255, 150, 119);
            status.Text = ex.Message;
            header.Text = Editing.Signature(Prefix) ?? "Edit SLG";
            return false;
        }
    }
}
