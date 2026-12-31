using System.Text.RegularExpressions;

namespace Slg;

internal sealed partial class BlockEditor : Form
{
    private static readonly Regex DidYouMeanRegex = new(@"Did you mean '([^']+)'\?", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex LineColumnPrefixRegex = new(@"^Line (\d+), column \d+:\s*", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private readonly DiagnosticTextBox code;
    private readonly Label status;
    private readonly Func<Script, PortPlan> plan;
    private readonly Label header;
    private readonly ListBox choices = new() { Visible = false, IntegralHeight = false, TabStop = false };
    private readonly string[] names, inputNames, outputNames;
    private string module;
    internal Func<string>? CurrentModule { get; init; }
    private readonly IReadOnlyDictionary<string, string>? types;
    private string portSummary = "", hint = "", error = "";
    private int diagnosticOffset = -1;
    private bool replacing;
    private string? analyzedSource;
    private string? signatureSource, signatureModule, cachedSignature;
    private int signatureCaret = -1;
    private string? barHeader, barStatus;
    public Action<bool>? Finish { get; set; }

    public string Source => code.Text;
    internal string OriginalSource { get; }

    public BlockEditor(string source, Func<Script, PortPlan> plan, string[] names,
        IReadOnlyDictionary<string, string>? types, string module, string[] inputNames, string[] outputNames, bool inline = false)
    {
        OriginalSource = source;
        this.names = names;
        this.inputNames = inputNames;
        this.outputNames = outputNames;
        this.module = module;
        this.types = types;
        this.plan = plan;
        Text = "SLG  /  Edit block";
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimumSize = new Size(400, 230);
        ClientSize = new Size(490, Math.Clamp(185 + 22 * source.Count(c => c == '\n'), 245, 520));
        KeyPreview = true;
        BackColor = Color.FromArgb(37, 36, 33);
        ForeColor = Color.FromArgb(239, 234, 221);
        header = new Label { AutoEllipsis = true };
        code = new DiagnosticTextBox
        {
            AcceptsTab = true, WordWrap = false, DetectUrls = false,
            BorderStyle = BorderStyle.None, AccessibleName = "SLG script", Font = codeFont = new Font("Consolas", 12),
            ForeColor = Color.FromArgb(239, 234, 221), BackColor = Color.FromArgb(37, 36, 33),
            ScrollBars = RichTextBoxScrollBars.None, Text = PanelSyntax.EditorText(source)
        };
        if (inline) code.UseCanvas();
        status = new Label { AutoEllipsis = true };
        baseline = code.Text;
        SetupPanel(inline);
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
            TrackSnippet();
            if (replacing || Source == analyzedSource) return;
            choices.Hide();
            ValidateCode();
        };
        code.SelectionChanged += (_, _) =>
        {
            if (replacing) return;
            choices.Hide();
            ShowHint();
        };
        code.SuggestAfterInput += () => { if (!replacing) Suggest(false); };
        code.VScroll += (_, _) => HideChoices();
        code.HScroll += (_, _) => HideChoices();
        Resize += (_, _) => HideChoices();
        ValidateCode();
        ActiveControl = code;
    }

    private string Prefix
    {
        get
        {
            string text = Source;
            int caret = Math.Min(code.SelectionStart, text.Length);
            return caret == text.Length ? text : text[..caret];
        }
    }

    private string? CurrentSignature()
    {
        string source = Source;
        int caret = Math.Min(code.SelectionStart, source.Length);
        string currentModule = module;
        if (signatureCaret == caret && signatureModule == currentModule && signatureSource != null &&
            (ReferenceEquals(signatureSource, source) ||
             signatureSource.Length >= caret && source.AsSpan(0, caret).SequenceEqual(signatureSource.AsSpan(0, caret))))
            return cachedSignature;
        signatureSource = source;
        signatureCaret = caret;
        signatureModule = currentModule;
        string prefix = caret == source.Length ? source : source[..caret];
        return cachedSignature = Editing.Signature(prefix, types, ModuleHints);
    }

    private void SetBarText(string nextHeader, string nextStatus)
    {
        if (barHeader != nextHeader)
        {
            barHeader = nextHeader;
            header.Text = nextHeader;
        }
        if (barStatus != nextStatus)
        {
            barStatus = nextStatus;
            status.Text = nextStatus;
        }
    }

    // GH previews keys on its document window and sends letters and digits
    // to Rhino. End preview here but let RichEdit process the original key.
    protected override bool ProcessKeyPreview(ref Message msg) =>
        TopLevel && base.ProcessKeyPreview(ref msg);

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) =>
        HandleCommand(keyData) || (TopLevel && base.ProcessCmdKey(ref msg, keyData));

    private bool HandleCommand(Keys keyData)
    {
        if (code.Composing) return false;
        if (keyData is (Keys.Control | Keys.Enter) or (Keys.Shift | Keys.Enter))
        {
            ApplyCode();
            return true;
        }
        // An unselected popup promises a newline, even inside a snippet.
        // Consume the key here so RichEdit cannot dispatch it to the field twice.
        if (choices.Visible && choices.SelectedIndex < 0)
        {
            if (keyData == (Keys.Control | Keys.Tab)) return true;
            if (keyData == Keys.Enter)
            {
                HideChoices();
                return HandleIndent(keyData, forceNewline: SelectedField().Session != null);
            }
        }
        if (NavigateSnippet(keyData)) return true;
        if (keyData == (Keys.Control | Keys.S)) ShowSaveNotice();
        else if (keyData == Keys.F1)
        {
            string query = choices.Visible ? ChoiceQuery() : ReferenceToken();
            HideChoices();
            LanguageReference.ShowFor(this, query);
        }
        else if (keyData == (Keys.Control | Keys.Space)) Suggest(true);
        else if (keyData == (Keys.Control | Keys.Shift | Keys.F)) FormatCode();
        else if (keyData == Keys.F8) JumpToDiagnostic();
        else if (choices.Visible && keyData is Keys.Up or Keys.Down or Keys.PageUp or Keys.PageDown)
        {
            explicitChoice = true;
            UpdateChoiceLegend();
            int step = keyData is Keys.PageUp or Keys.PageDown ? Math.Max(1, choices.Height / choices.ItemHeight) : 1;
            if (keyData is Keys.Up or Keys.PageUp) step = -step;
            choices.SelectedIndex = Math.Clamp(choices.SelectedIndex + step, 0, choices.Items.Count - 1);
        }
        else if (choices.Visible && (keyData == Keys.Enter || keyData == (Keys.Control | Keys.Tab))) InsertExample();
        else if (choices.Visible && keyData == Keys.Tab && choices.SelectedIndex < 0)
        {
            HideChoices();
            return HandleIndent(keyData);
        }
        else if (choices.Visible && keyData == Keys.Tab && choicePipe && ChoiceName() == "out" && exampleInsertion != null)
            InsertExample();
        else if (choices.Visible && keyData == Keys.Tab) AcceptChoice();
        else if (choices.Visible && keyData == Keys.Escape) HideChoices();
        else if (keyData == Keys.Escape) RequestCancel();
        else return HandleIndent(keyData);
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
        var previous = code.ScrollPosition;
        replacing = true;
        try
        {
            // SelectedText creates one undoable replacement, unlike assigning Text.
            code.Select(index, count);
            code.SelectedText = text;
            code.Select(start, length);
            code.RestoreView(previous);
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
        // RichEdit counts vertical tabs and form feeds as visual breaks.
        // Parser coordinates count only logical SLG lines.
        var lines = Source.Split('\n');
        var location = CodeDiagnostic.Locate(message, lines);
        if (location is { } marker)
        {
            diagnosticOffset = marker.Column - 1;
            for (int i = 0; i < marker.Line - 1; i++) diagnosticOffset += lines[i].Length + 1;
        }
        code.Mark(diagnosticOffset, location?.Length ?? 0);
        error = ShiftLines(message, firstLine);
        var correction = DidYouMeanRegex.Match(error);
        compactError = correction.Success ? $"{correction.Groups[1].Value}?" :
            LineColumnPrefixRegex.Replace(error, "L$1 · ");
        ShowHint();
    }

    internal void JumpToDiagnostic()
    {
        choices.Hide();
        code.Focus();
        if (diagnosticOffset < 0) return;
        code.Select(diagnosticOffset, code.MarkerLength);
        if (toolbar == 0) Follow(diagnosticOffset);
        code.ScrollToCaret();
    }

    private void ShowHint()
    {
        var signature = CurrentSignature();
        activeSignature = signature;
        bool invalid = error.Length != 0;
        var tip = invalid ? CodeDiagnostic.Tip(error) : "";
        string nextHeader = invalid ? (diagnosticOffset >= 0 ? "F8 to jump    " : "") +
            (tip.Length > 0 ? tip : signature ?? "Check the expression below.") : portSummary;
        var nextCursor = diagnosticOffset >= 0 ? Cursors.Hand : Cursors.Default;
        if (status.Cursor != nextCursor) status.Cursor = nextCursor;
        var nextColor = invalid ? Color.FromArgb(255, 150, 119) : ForeColor;
        if (status.ForeColor != nextColor) status.ForeColor = nextColor;
        var context = TypeAt(code.SelectionStart, allowEnd: true);
        if (context != null && !invalid) activeSignature ??= DescribeHint(context);
        string nextStatus = invalid ? error : context != null
            ? DescribeHint(context) + (signature != null ? "   ·   " + signature : "")
            : signature ?? hint;
        SetBarText(nextHeader, nextStatus);
    }

    private static string Describe(string name, IReadOnlyDictionary<string, string>? hints) =>
        hints != null && hints.TryGetValue(name, out string? type) ? $"{name}: {type}" : name;

    private bool ValidateCode()
    {
        try
        {
            ClearTypeHints();
            if (CurrentModule?.Invoke() is { } latest && latest != module)
            {
                module = latest;
                moduleHints = null;
                signatureCaret = -1;
            }
            var source = Source;
            analyzedSource = source;
            var script = Editing.AnalyzeDraft(source, module, types, out var hints, out var outputs, ref moduleHints);
            var ports = plan(script);
            typeHints = hints;
            Dictionary<string, InputSpec>? declared = ports.Script.DeclaredInputs.Count > 0
                ? ports.Script.DeclaredInputs.ToDictionary(p => p.Id) : null;
            string inputs = string.Join(", ", ports.Inputs.Select(n =>
                declared != null && declared.TryGetValue(n, out var spec) && spec.Type != null ? $"{n}: {spec.Type}" : Describe(n, types)).Append("lib"));
            portSummary = $"In   {inputs}     →     Out   {string.Join(", ", ports.Outputs.Select(n => Describe(n, outputs)))}";
            hint = ports.KeptInputs.Length == 0 && ports.KeptOutputs.Length == 0
                ? "Ctrl+Space suggests   ·   F1 help"
                : $"Keeping unused sockets: {string.Join(", ", ports.KeptInputs.Select(n => $"in {n}").Concat(ports.KeptOutputs.Select(n => $"out {n}")))}";
            portChange = DescribeChanges(ports);
            // The library is a snapshot. A stale or unsolved module must not
            // prevent saving a draft that will resolve on the next solve.
            try { script.CheckNames(BlockComponent.HostNames); }
            catch (FormatException warning) { ReportError(warning.Message); return true; }
            compactError = error = "";
            diagnosticOffset = -1;
            code.Mark(-1);
            ShowHint();
            return true;
        }
        catch (Exception ex) { ReportError(ex.Message); return false; }
    }
}
