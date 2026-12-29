using System.Text.RegularExpressions;

namespace Slg;

internal sealed partial class BlockEditor
{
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
            choices.SelectedIndex = index;
            ShowChoiceExample();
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

    private static string Word(string prefix) => Regex.Match(prefix, @"\w*\z").Value;

    private Editing.ModuleInfo? moduleHints;
    private Editing.ModuleInfo? ModuleHints => string.IsNullOrWhiteSpace(module) ? null : moduleHints ??= new(module);
    private Editing.CompletionScope? choiceScope;
    private bool choiceCallback;

    // Only a bare name at the start of a callback slot should be inserted as
    // a value. In a lambda body or nested expression calls still need "()".
    private static bool AtCallback(string left, Editing.CompletionScope? scope)
    {
        if (left.Contains('"') || left.Contains("//", StringComparison.Ordinal))
            left = Regex.Replace(left, """//[^\r\n]*|"(?:\\.|[^"\\])*["]""", m => m.Value[0] == '/' ? "" : "0").TrimEnd();
        if (!left.EndsWith('(') && !left.EndsWith(',')) return false;
        int depth = 0, argument = 0;
        for (int i = left.Length - 1; i >= 0; i--)
        {
            char c = left[i];
            if (c is ')' or ']' or '}') depth++;
            if (c == ',' && depth == 0) argument++;
            if (c is not ('(' or '[' or '{')) continue;
            if (depth > 0) { depth--; continue; }
            if (c != '(') return false;
            var before = left.AsSpan(0, i).TrimEnd();
            int start = before.Length;
            while (start > 0 && (char.IsAsciiLetterOrDigit(before[start - 1]) || before[start - 1] == '_')) start--;
            var op = before[start..].ToString();
            if (before[..start].TrimEnd().EndsWith("|>", StringComparison.Ordinal)) argument++;
            return scope?.IsCallback(op, argument) == true;
        }
        return false;
    }

    private void Suggest(bool force)
    {
        HideChoices();
        string prefix = Prefix;
        if (code.SelectionLength != 0) return;
        string word = Word(prefix);
        string left = prefix[..(prefix.Length - word.Length)].TrimEnd();
        bool member = left.EndsWith('.');
        bool pipe = left.EndsWith("|>", StringComparison.Ordinal);
        var rename = Regex.Match(left, @"\b(in|out)\s*\{[^{}]*\bfrom$");
        bool annotation = left.EndsWith(':') && (!Regex.IsMatch(left, @"\w\s*:$") ||
            Regex.IsMatch(left, @"[(,{]\s*[A-Za-z_]\w*\s*:$") &&
            (left.LastIndexOf('(') > left.LastIndexOf('{') || Regex.IsMatch(left, @"\bin\s*\{[^}]*$")));
        if (!force && !rename.Success && !member && !pipe && !annotation && word.Length < 2) return;
        if (member && left.Length >= 2 && char.IsDigit(left[^2]) && Regex.IsMatch(left, @"(?:^|\W)\d+\.$")) return;
        string receiver = "";
        choiceScope = null;
        var matches = rename.Success
            ? (rename.Groups[1].Value == "in" ? inputNames : outputNames)
                .Where(n => n.StartsWith(word, StringComparison.OrdinalIgnoreCase)).ToArray()
            : Editing.CompleteWithReceiver(prefix, inputNames, types, out receiver, ModuleHints, out choiceScope);
        if (matches.Length == 0) return;
        choices.BeginUpdate();
        try
        {
            choices.Items.Clear();
            choices.Items.AddRange(matches);
            // An empty pipe or member prefix should never insert an arbitrary
            // first item. Any highlighted suggestion is accepted by Enter.
            bool exactValue = matches.Any(x => x == word || x.StartsWith(word + " →", StringComparison.Ordinal));
            choices.SelectedIndex = force || word.Length > 0 && !exactValue ? 0 : -1;
            choices.TopIndex = 0;
        }
        finally { choices.EndUpdate(); }
        if (!PlaceChoices(matches)) return;
        explicitChoice = force;
        choiceCallback = AtCallback(left, choiceScope);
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
        string name = Regex.Match(item, @"^\w+").Value;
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
