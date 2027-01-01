using System.Text.RegularExpressions;

namespace Slg;

internal sealed partial class BlockEditor
{
    private static readonly Regex RenameRegex = new(@"\b(in|out)\s*\{[^{}]*\bfrom$", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex ColonWordRegex = new(@"\w\s*:$", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex AnnotationRegex = new(@"[(,{]\s*[A-Za-z_]\w*\s*:$", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex InBlockRegex = new(@"\bin\s*\{[^}]*$", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex DigitDotRegex = new(@"(?:^|\W)\d+\.$", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex AssignEndRegex = new(@"(?:^|[^!=<>])=$", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    private static string LeadingWord(string text)
    {
        int i = 0;
        while (i < text.Length && IsWordChar(text[i])) i++;
        return i == 0 ? "" : text[..i];
    }

    private void SetupChoices()
    {
        choices.BackColor = BackColor;
        choices.ForeColor = ForeColor;
        choices.AccessibleName = "SLG suggestions";
        choices.Font = choicesFont = new Font("Consolas", 10);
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
        choices.SelectedIndexChanged += (_, _) =>
        {
            if (choices.Visible) ShowChoiceExample();
        };
        choices.MouseClick += (_, e) =>
        {
            int index = choices.IndexFromPoint(e.Location);
            if (e.Button != MouseButtons.Left || index < 0) return;
            // WinForms can raise MouseClick before SelectedIndexChanged.
            // Resolve the clicked row now, even when the index already changed.
            if (choices.SelectedIndex != index) choices.SelectedIndex = index;
            else ShowChoiceExample();
            InsertExample();
        };
        Controls.Add(choices);
        choices.BringToFront();
    }

    private void HideChoices()
    {
        if (!choices.Visible) return;
        choices.Hide();
        ShowHint();
    }

    private static string Word(string prefix)
    {
        int i = prefix.Length;
        while (i > 0 && IsWordChar(prefix[i - 1])) i--;
        return i == prefix.Length ? "" : prefix[i..];
    }

    private Editing.ModuleInfo? moduleHints;
    private Editing.ModuleInfo? ModuleHints => string.IsNullOrWhiteSpace(module) ? null : moduleHints ??= new(module);
    private Editing.CompletionScope? choiceScope;
    private bool choiceCallback;

    private void Suggest(bool force)
    {
        HideChoices();
        string prefix = Prefix;
        if (code.SelectionLength != 0) return;
        if (!force && prefix.EndsWith("|o", StringComparison.Ordinal))
        {
            string expanded = prefix[..^1] + "> o";
            if (Editing.Complete(expanded, inputNames, types, ModuleHints).FirstOrDefault()?.StartsWith("out(") == true)
            {
                Replace(prefix.Length - 1, 1, "> o", expanded.Length);
                prefix = expanded;
            }
        }
        string word = Word(prefix);
        string left = prefix[..(prefix.Length - word.Length)].TrimEnd();
        bool member = left.EndsWith('.') && !left.EndsWith("..", StringComparison.Ordinal);
        bool pipe = left.EndsWith("|>", StringComparison.Ordinal);
        var rename = left.EndsWith("from", StringComparison.Ordinal) ? RenameRegex.Match(left) : Match.Empty;
        bool annotation = left.EndsWith(':') && (!ColonWordRegex.IsMatch(left) ||
            AnnotationRegex.IsMatch(left) &&
            (left.LastIndexOf('(') > left.LastIndexOf('{') || InBlockRegex.IsMatch(left)));
        if (!force && !rename.Success && !member && !pipe && !annotation && word.Length < 2) return;
        if (member && left.Length >= 2 && char.IsDigit(left[^2]) && DigitDotRegex.IsMatch(left)) return;
        string receiver = "";
        choiceScope = null;
        choiceCallback = false;
        var matches = rename.Success
            ? (rename.Groups[1].Value == "in" ? inputNames : outputNames)
                .Where(n => n.StartsWith(word, StringComparison.OrdinalIgnoreCase)).ToArray()
            : Editing.CompleteWithReceiver(prefix, inputNames, types, out receiver, ModuleHints, out choiceScope, out choiceCallback);
        if (matches.Length == 0) return;
        choices.BeginUpdate();
        try
        {
            choices.Items.Clear();
            choices.Items.AddRange(matches);
            // An empty pipe or member prefix should never insert an arbitrary
            // first item. Any highlighted suggestion is accepted by Enter.
            bool exactValue = matches.Any(x => x == word || x.StartsWith(word + " →", StringComparison.Ordinal));
            // A complete user function is itself a valid assignment value.
            // Leave it unselected until the user explicitly requests a call.
            bool functionValue = choiceScope?.IsCustom(word) == true &&
                AssignEndRegex.IsMatch(left) &&
                matches.Any(m => m.StartsWith(word + "(", StringComparison.Ordinal));
            choices.SelectedIndex = force || word.Length > 0 && !exactValue && !functionValue ? 0 : -1;
            choices.TopIndex = 0;
        }
        finally { choices.EndUpdate(); }
        if (!PlaceChoices(matches)) return;
        explicitChoice = force;
        SetHover(null);
        choiceMember = member;
        choicePipe = pipe;
        choiceReceiver = receiver;
        choices.Show();
        ShowChoiceExample();
    }

    private void AcceptChoice()
    {
        if (choices.SelectedIndex < 0 && choices.Items.Count > 0) choices.SelectedIndex = 0;
        if (choices.SelectedItem is not string item) return;
        string word = Word(Prefix);
        string name = LeadingWord(item);
        if (name.Length == 0) return;
        int start = code.SelectionStart - word.Length;
        int end = code.SelectionStart;
        string text = Source;
        // Completing in the middle of an identifier replaces its suffix as well.
        while (end < text.Length && (char.IsAsciiLetterOrDigit(text[end]) || text[end] == '_')) end++;
        bool call = !choiceCallback && item.StartsWith(name + "(", StringComparison.Ordinal);
        int opening = end;
        while (opening < text.Length && text[opening] is ' ' or '\t') opening++;
        bool existing = call && opening < text.Length && text[opening] == '(';
        int caret = start + name.Length + (call ? 1 : 0) + (existing ? opening - end : 0);
        choices.Hide();
        Replace(start, end - start, name + (call && !existing ? "()" : ""), caret);
        ValidateCode();
        code.Focus();
    }
}
