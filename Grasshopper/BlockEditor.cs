namespace Slg;

internal sealed partial class BlockEditor : Form
{
    private readonly DiagnosticTextBox code;
    private readonly Label status;
    private readonly Func<string, PortPlan> plan;
    private readonly Label header;
    private readonly ListBox choices = new() { Visible = false, IntegralHeight = false, TabStop = false };
    private readonly string[] names;
    private readonly IReadOnlyDictionary<string, string>? types;
    private string portSummary = "", hint = "", error = "";
    private int diagnosticOffset = -1;
    private bool replacing;
    public Action<bool>? Finish { get; set; }
    public void FocusCode() => code.Focus();
    public string Source => code.Text;

    public BlockEditor(string source, Func<string, PortPlan> plan, string[] names,
        IReadOnlyDictionary<string, string>? types = null)
    {
        this.names = names;
        this.types = types;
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
        code = new DiagnosticTextBox
        {
            Dock = DockStyle.Fill, AcceptsTab = true, WordWrap = false, DetectUrls = false,
            BorderStyle = BorderStyle.None, Font = new Font("Consolas", 12),
            ForeColor = Color.FromArgb(239, 234, 221), BackColor = Color.FromArgb(37, 36, 33),
            Text = source
        };
        status = new Label
        {
            Dock = DockStyle.Bottom, Height = 45, TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true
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
        status.Click += (_, _) => JumpToDiagnostic();
        SetupChoices();
        SetupTypeHints();
        // Input keys can be consumed by RichEdit before the form handles a command.
        code.KeyDown += (_, e) =>
        {
            if (HandleCommand(e.KeyData)) e.SuppressKeyPress = true;
        };
        code.TextChanged += (_, _) =>
        {
            if (replacing) return;
            choices.Hide();
            ValidateCode();
        };
        code.SelectionChanged += (_, _) =>
        {
            if (replacing) return;
            choices.Hide();
            ShowHint();
        };
        code.KeyUp += (_, e) =>
        {
            if (e.Control || e.Alt || e.KeyCode is Keys.Escape or Keys.Tab) return;
            if (e.KeyCode is >= Keys.A and <= Keys.Z or Keys.OemPeriod or Keys.Decimal or Keys.Back or Keys.OemMinus
                or Keys.Space or Keys.OemSemicolon or Keys.OemBackslash or Keys.OemPipe)
                Suggest(false);
        };
        code.VScroll += (_, _) => HideChoices();
        code.HScroll += (_, _) => HideChoices();
        Resize += (_, _) => HideChoices();
        ValidateCode();
        ActiveControl = code;
    }

    private string Prefix => Source[..Math.Min(code.SelectionStart, Source.Length)];

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) =>
        HandleCommand(keyData) || base.ProcessCmdKey(ref msg, keyData);

    private bool HandleCommand(Keys keyData)
    {
        if (keyData == Keys.F1)
        {
            string query = choices.Visible ? ChoiceQuery() : ReferenceToken();
            HideChoices();
            LanguageReference.ShowFor(this, query);
        }
        else if (keyData == (Keys.Control | Keys.Space)) Suggest(true);
        else if (keyData == (Keys.Control | Keys.Enter)) ApplyCode();
        else if (keyData == (Keys.Control | Keys.Shift | Keys.F)) FormatCode();
        else if (keyData == Keys.F8) JumpToDiagnostic();
        else if (choices.Visible && keyData is Keys.Up or Keys.Down or Keys.PageUp or Keys.PageDown)
        {
            int step = keyData is Keys.PageUp or Keys.PageDown ? Math.Max(1, choices.Height / choices.ItemHeight) : 1;
            if (keyData is Keys.Up or Keys.PageUp) step = -step;
            choices.SelectedIndex = Math.Clamp(choices.SelectedIndex + step, 0, choices.Items.Count - 1);
        }
        else if (choices.Visible && keyData == (Keys.Control | Keys.Tab)) InsertExample();
        else if (choices.Visible && keyData == Keys.Tab) AcceptChoice();
        else if (choices.Visible && keyData == Keys.Escape) HideChoices();
        else if (keyData == Keys.Escape && Finish != null) Finish(false);
        else return false;
        return true;
    }

    // The formatter changes whitespace. Keep both ends anchored to the same tokens.
    private static int Remap(string before, string after, int index)
    {
        int old = 0, next = 0;
        while (old < index && old < before.Length)
        {
            if (char.IsWhiteSpace(before[old++])) continue;
            while (next < after.Length && char.IsWhiteSpace(after[next])) next++;
            if (next < after.Length) next++;
        }
        if (index < before.Length && !char.IsWhiteSpace(before[index]))
            while (next < after.Length && char.IsWhiteSpace(after[next])) next++;
        return next;
    }

    private void FormatCode() => TryFormat();

    private bool TryFormat()
    {
        choices.Hide();
        if (!ValidateCode()) { JumpToDiagnostic(); return false; }
        try
        {
            string before = Source, after = Editing.Format(before);
            if (before != after)
            {
                int start = Remap(before, after, code.SelectionStart);
                int end = Remap(before, after, code.SelectionStart + code.SelectionLength);
                Replace(0, before.Length, after, start, end - start);
            }
            code.Focus();
            return ValidateCode();
        }
        catch (Exception ex) { ReportError(ex.Message); return false; }
    }

    private void Replace(int index, int count, string text, int start, int length = 0)
    {
        replacing = true;
        try
        {
            // SelectedText creates one undoable replacement, unlike assigning Text.
            code.Select(index, count);
            code.SelectedText = text;
            code.Select(start, length);
            code.ScrollToCaret();
        }
        finally { replacing = false; }
    }

    private void ApplyCode()
    {
        if (!TryFormat()) return;
        try
        {
            if (Finish != null) Finish(true);
            else DialogResult = DialogResult.OK;
        }
        catch (Exception ex) { ReportError(ex.Message); }
    }

    internal void ReportError(string message)
    {
        diagnosticOffset = -1;
        var location = CodeDiagnostic.Locate(message, code.Lines);
        if (location is { } marker)
        {
            int first = code.GetFirstCharIndexFromLine(marker.Line - 1);
            if (first >= 0) diagnosticOffset = first + marker.Column - 1;
            else if (marker.Line == 1 && code.TextLength == 0) diagnosticOffset = 0;
        }
        code.Mark(diagnosticOffset, location?.Length ?? 0);
        error = message;
        ShowHint();
    }

    private void JumpToDiagnostic()
    {
        choices.Hide();
        code.Focus();
        if (diagnosticOffset < 0) return;
        code.Select(diagnosticOffset, code.MarkerLength);
        code.ScrollToCaret();
    }

    private void ShowHint()
    {
        var signature = Editing.Signature(Prefix, types);
        bool invalid = error.Length != 0;
        var tip = invalid ? CodeDiagnostic.Tip(error) : "";
        header.Text = invalid ? (diagnosticOffset >= 0 ? "F8 to jump    " : "") +
            (tip.Length > 0 ? tip : signature ?? "Check the expression below.") : portSummary;
        status.Cursor = diagnosticOffset >= 0 ? Cursors.Hand : Cursors.Default;
        status.ForeColor = invalid ? Color.FromArgb(255, 150, 119) : ForeColor;
        var context = TypeAt(code.SelectionStart, allowEnd: true);
        status.Text = invalid ? error : context != null
            ? DescribeHint(context) + (signature != null ? "\n" + signature : "")
            : signature ?? hint;
    }

    private static string Describe(string name, IReadOnlyDictionary<string, string>? hints) =>
        hints != null && hints.TryGetValue(name, out string? type) ? $"{name}: {type}" : name;

    private bool ValidateCode()
    {
        try
        {
            ClearTypeHints();
            var source = Source;
            var ports = plan(source);
            typeHints = Editing.InferHints(source, types, out var outputs);
            string inputs = string.Join(", ", ports.Inputs.Select(n => Describe(n, types)).Append("lib"));
            portSummary = $"In     {inputs}\nOut  {string.Join(", ", ports.Outputs.Select(n => Describe(n, outputs)))}";
            var kept = ports.KeptInputs.Select(n => $"in {n}").Concat(ports.KeptOutputs.Select(n => $"out {n}"));
            hint = kept.Any() ? $"Keeping unused sockets: {string.Join(", ", kept)}"
                : "Ctrl+Enter applies   ·   Ctrl+Space suggests   ·   F1 help   ·   Esc cancels";
            error = "";
            diagnosticOffset = -1;
            code.Mark(-1);
            ShowHint();
            return true;
        }
        catch (Exception ex) { ReportError(ex.Message); return false; }
    }
}
