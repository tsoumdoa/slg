using System.Text.RegularExpressions;

namespace Slg;

internal sealed partial class BlockEditor
{
    private void SetupChoices()
    {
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

    private static string Word(string prefix) => Regex.Match(prefix, @"\w*$").Value;

    private void Suggest(bool force)
    {
        HideChoices();
        string prefix = Prefix;
        if (code.SelectionLength != 0) return;
        string word = Word(prefix);
        string left = prefix[..(prefix.Length - word.Length)].TrimEnd();
        bool member = left.EndsWith('.');
        bool pipe = left.EndsWith("|>", StringComparison.Ordinal);
        if (!force && !member && !pipe && !left.EndsWith(':') && word.Length < 2) return;
        if (member && left.Length >= 2 && char.IsDigit(left[^2]) && Regex.IsMatch(left, @"(?:^|\W)\d+\.$")) return;
        var matches = Editing.Complete(prefix, names, types);
        if (matches.Length == 0) return;
        choices.BeginUpdate();
        try
        {
            choices.Items.Clear();
            choices.Items.AddRange(matches);
            choices.SelectedIndex = 0;
            choices.TopIndex = 0;
        }
        finally { choices.EndUpdate(); }
        Point pos = code.GetPositionFromCharIndex(code.SelectionStart);
        int width = Math.Min(code.Width, Math.Clamp(matches.Max(m => m.Length) * choices.Font.Height / 2 + Px(26), Px(165), Px(520)));
        int below = code.Height - pos.Y - code.Font.Height;
        int available = Math.Max(pos.Y, below);
        int rows = Math.Clamp((available - 4) / choices.ItemHeight, 1, Math.Min(matches.Length, 6));
        int height = rows * choices.ItemHeight + 4;
        int y = below >= height ? pos.Y + code.Font.Height : Math.Max(0, pos.Y - height);
        choices.SetBounds(code.Left + Math.Clamp(pos.X, 0, code.Width - width), code.Top + y, width, height);
        choices.BringToFront();
        SetHover(null);
        choiceMember = member;
        choicePipe = pipe;
        choiceReceiver = member || pipe ? Editing.ReceiverType(prefix, types) : "";
        choices.Show();
        ShowChoiceExample();
    }

    private void AcceptChoice()
    {
        if (choices.SelectedItem is not string item) return;
        string word = Word(Prefix);
        string name = Regex.Match(item, @"^\w+").Value;
        if (name.Length == 0) return;
        int start = code.SelectionStart - word.Length;
        int end = code.SelectionStart;
        string text = Source;
        // Completing in the middle of an identifier replaces its suffix as well.
        while (end < text.Length && (char.IsAsciiLetterOrDigit(text[end]) || text[end] == '_')) end++;
        bool call = item.StartsWith(name + "(", StringComparison.Ordinal);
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
