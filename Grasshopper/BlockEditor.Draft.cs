using System.Text.RegularExpressions;

namespace Slg;

internal sealed partial class BlockEditor
{
    private bool explicitChoice, closing, confirming;
    private string? activeSignature;
    private string portChange = "", compactError = "";
    private string composition = "";
    internal bool HasError => composition.Length == 0 && error.Length > 0 && !choices.Visible;
    internal bool HasPortWarning => portChange.Length > 0 && !HasError && !choices.Visible;
    internal string CompactHint => HasError ? activeSignature ?? compactError :
        !choices.Visible && composition.Length == 0 && SelectedField() is ({ } session, int index)
            ? $"{index + 1}/{session.Slots.Count} · Tab" : InlineHint;
    internal string InlineHint
    {
        get
        {
            if (composition.Length > 0) return composition;
            if (choices.Visible)
            {
                if (choices.SelectedIndex < 0) return "↑↓ select · Enter newline";
                if (!explicitChoice && SelectedField().Session != null) return "Enter insert · Tab next field";
                return exampleInsertion == null ? "Enter or Tab · insert" : "Enter example · Tab name";
            }
            if (error.Length > 0) return activeSignature == null ? error : $"{error} · {activeSignature}";
            if (SelectedField() is ({ } session, int index)) return $"{index + 1}/{session.Slots.Count} · Tab next · Shift+Tab back · Enter finish";
            return portChange.Length > 0 ? portChange : activeSignature ?? "";
        }
    }

    private static readonly Regex ShiftLineRegex = new(@"(?<!lib: )\bLine (\d+), column ", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private string DescribeChanges(PortPlan ports)
    {
        static string Describe(string[] active, string[] previous, string[] kept, string kind)
        {
            if (kept.Length == 0) return "";
            var fresh = active.Except(previous).ToArray();
            return kept.Length == 1 && fresh.Length == 1
                ? $"{kept[0]} unused · try {fresh[0]} from {kept[0]}"
                : $"Unused {kind} · {string.Join(", ", kept)}";
        }
        var input = Describe(ports.Inputs, inputNames, ports.KeptInputs, "inputs");
        if (input.Length > 0) return input;
        var output = Describe(ports.Outputs, outputNames, ports.KeptOutputs, "outputs");
        if (output.Length > 0) return output;
        List<string>? added = null;
        for (int i = 0; i < ports.Inputs.Length; i++)
            if (Array.IndexOf(inputNames, ports.Inputs[i]) < 0)
                (added ??= []).Add(ports.Inputs[i]);
        return added != null ? $"New input · {string.Join(", ", added)}" : "";
    }

    internal void RestoreDraft(string text)
    {
        Replace(0, code.TextLength, text, 0);
        ValidateCode();
    }

    // The title is a saved source line, but it lives outside RichEdit.
    private static string ShiftLines(string text, int offset) => offset == 0 ? text :
        ShiftLineRegex.Replace(text, m =>
            $"Line {Math.Max(1, int.Parse(m.Groups[1].Value) + offset)}, column ");

    internal void ReportSavedError(string message) =>
        ReportError(ShiftLines(PanelSyntax.EditorDiagnostic(message, OriginalSource), -firstLine));

    internal Func<DialogResult>? ConfirmExit { get; set; }

    internal void RequestCancel()
    {
        if (confirming || closing || IsDisposed) return;
        HideChoices();
        if (toolbar == 0 ? Dirty : Source != baseline)
        {
            confirming = true;
            DialogResult answer;
            try { answer = ConfirmExit?.Invoke() ?? BlockComponent.ConfirmDraft(this); }
            finally { confirming = false; }
            if (IsDisposed) return;
            if (answer == DialogResult.Yes) { ApplyCode(); return; }
            if (answer != DialogResult.No) { FocusCode(); return; }
        }
        closing = true;
        if (Finish != null) Finish(false);
        else DialogResult = DialogResult.Cancel;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (TopLevel && !closing && DialogResult != DialogResult.OK &&
            e.CloseReason == CloseReason.UserClosing && Source != baseline)
        {
            RequestCancel();
            e.Cancel = !closing && DialogResult != DialogResult.OK;
            if (e.Cancel) DialogResult = DialogResult.None;
        }
        base.OnFormClosing(e);
    }

    internal void ActionTip(int action, Point pixel)
    {
        var text = action switch
        {
            -2 => "Drag to move the block",
            0 => "Format   Ctrl+Shift+F",
            1 => "Cancel   Esc",
            2 => "Run   Ctrl+Enter or Shift+Enter",
            _ => InlineHint + "\n" + status.Text + "\n" + header.Text
        };
        if (text == canvasTip) return;
        ClearCanvasTip();
        canvasTip = text;
        tipLocation = pixel;
        tipDelay.Start();
    }
}
