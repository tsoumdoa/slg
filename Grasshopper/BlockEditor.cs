namespace Slg;

internal sealed class BlockEditor : Form
{
    private readonly RichTextBox code;
    private readonly Label status;
    private readonly Func<string, PortPlan> plan;
    private readonly Label header;
    public string Source => code.Text;

    public BlockEditor(string source, Func<string, PortPlan> plan)
    {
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

        header = new Label
        {
            Dock = DockStyle.Top, Height = 42,
            AutoEllipsis = true
        };
        code = new RichTextBox
        {
            Dock = DockStyle.Fill, AcceptsTab = true, WordWrap = false, DetectUrls = false,
            BorderStyle = BorderStyle.None, Font = new Font("Consolas", 12),
            ForeColor = Color.FromArgb(211, 250, 233), BackColor = Color.FromArgb(23, 45, 57),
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
        apply.Click += (_, _) => ApplyCode();
        buttons.Controls.AddRange([apply, cancel]);
        Controls.AddRange([code, header, status, buttons]);
        CancelButton = cancel;
        code.TextChanged += (_, _) => ValidateCode();
        ValidateCode();
        ActiveControl = code;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData != (Keys.Control | Keys.Enter)) return base.ProcessCmdKey(ref msg, keyData);
        ApplyCode();
        return true;
    }

    private void ApplyCode()
    {
        if (ValidateCode()) DialogResult = DialogResult.OK;
        else code.Focus();
    }

    private bool ValidateCode()
    {
        try
        {
            var ports = plan(Source);
            header.Text = $"In     {string.Join(", ", ports.Inputs.Append("lib"))}\nOut  {string.Join(", ", ports.Outputs)}";
            var kept = ports.KeptInputs.Select(n => $"in {n}").Concat(ports.KeptOutputs.Select(n => $"out {n}"));
            status.ForeColor = SystemColors.ControlText;
            status.Text = kept.Any() ? $"Keeping unused sockets: {string.Join(", ", kept)}"
                : "Ctrl+Enter applies   ·   Esc cancels   ·   out { points: pts, count: len(pts) }";
            return true;
        }
        catch (Exception ex)
        {
            status.ForeColor = Color.Firebrick;
            status.Text = ex.Message;
            header.Text = "Edit SLG";
            return false;
        }
    }
}
