namespace Slg;

internal sealed class BlockEditor : Form
{
    private readonly RichTextBox code;
    private readonly Label status;
    public string Source => code.Text;

    public BlockEditor(string source, IEnumerable<string> inputs)
    {
        Text = "SLG  /  Edit block";
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimumSize = new Size(520, 350);
        ClientSize = new Size(640, 430);
        Padding = new Padding(14);
        KeyPreview = true;

        var header = new Label
        {
            Dock = DockStyle.Top, Height = 32,
            Text = $"Inputs   {string.Join("   ·   ", inputs)}      |      lib supplies shared bindings",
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
        try
        {
            Script.Compile(Source);
            DialogResult = DialogResult.OK;
        }
        catch (Exception ex)
        {
            status.ForeColor = Color.Firebrick;
            status.Text = ex.Message;
            code.Focus();
        }
    }
}
