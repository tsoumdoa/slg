using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using Grasshopper.GUI;
using Grasshopper.GUI.Canvas;

namespace Slg;

public sealed partial class BlockComponent
{
    private sealed partial class BlockAttributes
    {
        private NumericScrub? scrub;

        private bool BeginScrub(GH_Canvas canvas, GH_CanvasMouseEvent e)
        {
            var block = (BlockComponent)Owner;
            if (block.compact || block.Locked || block.source != sourceCache || dragStart != null ||
                !m_innerBounds.Contains(e.CanvasLocation) || canvas.Controls.OfType<BlockEditor>().Any()) return false;
            int row = (int)Math.Floor((e.CanvasY - m_innerBounds.Top - 6) / Row);
            int col = (int)Math.Floor((e.CanvasX - m_innerBounds.Left - 30) / Cell);
            if (row < 0 || row >= lines.Length || col < 0) return false;
            scrub = NumericScrub.TryStart(block.source, previewStart + row, row, col, previewLimit, e.ControlX);
            if (scrub == null) return false;
            scrub.PixelsPerStep = Math.Max(8, (int)Math.Round(canvas.DeviceDpi / 12d));
            canvas.DocumentChanged += CancelOnSwitch;
            canvas.LostFocus += CancelOnBlur;
            canvas.Invalidate();
            return true;
        }

        private void CancelOnSwitch(GH_Canvas canvas, GH_CanvasDocumentChangedEventArgs e) => EndScrub(canvas, false);
        private void CancelOnBlur(object? sender, EventArgs e) => EndScrub((GH_Canvas)sender!, false);

        public override GH_ObjectResponse RespondToKeyDown(GH_Canvas sender, KeyEventArgs e)
        {
            if (Selected && !Owner.Locked && scrub == null && e.KeyData == Keys.F2 &&
                !sender.Controls.OfType<BlockEditor>().Any())
            {
                e.Handled = true;
                ((BlockComponent)Owner).EditFromKeyboard(sender);
                return GH_ObjectResponse.Handled;
            }
            if (scrub == null || e.KeyCode != Keys.Escape) return base.RespondToKeyDown(sender, e);
            e.Handled = true;
            return EndScrub(sender, false);
        }

        private GH_ObjectResponse EndScrub(GH_Canvas canvas, bool apply)
        {
            canvas.DocumentChanged -= CancelOnSwitch;
            canvas.LostFocus -= CancelOnBlur;
            var active = scrub;
            scrub = null;
            canvas.Invalidate();
            var block = (BlockComponent)Owner;
            if (apply && active != null && !block.Locked && block.source == active.Source &&
                block.OnPingDocument() == canvas.Document && active.Result != active.Source)
            {
                // Changing a literal cannot alter the port plan. Avoid migrating a legacy
                // component or dropping an unrelated disconnected port during a drag.
                try { Script.Compile(active.Result); }
                catch (FormatException) { return GH_ObjectResponse.Release; }
                block.RecordUndoEvent("Adjust SLG number");
                block.source = active.Result;
                block.compiled = null;
                ExpireLayout();
                block.ExpireSolution(true);
            }
            return GH_ObjectResponse.Release;
        }

        // Scrub the written mantissa in integral steps. Avoid floating-point noise
        // and preserve unit suffixes, exponent spelling and trailing decimal zeros.
        private sealed class NumericScrub(string source, int index, int width, int row,
            int column, int controlX, BigInteger digits, string whole, string dot, int places, string tail)
        {
            public string Source => source;
            public int RowIndex => row;
            public int Column => column;
            public int Width => width;
            public string Value { get; private set; } = source.Substring(index, width);
            public string Result => string.Concat(source.AsSpan(0, index), Value, source.AsSpan(index + width));

            public int PixelsPerStep { get; set; } = 8;

            public void Update(int x)
            {
                long steps = ((long)x - controlX) / PixelsPerStep;
                if (steps == 0)
                {
                    Value = source.Substring(index, width);
                    return;
                }
                var number = digits + steps;
                var text = BigInteger.Abs(number).ToString(CultureInfo.InvariantCulture)
                    .PadLeft(places + (whole.StartsWith('0') ? whole.Length : 1), '0');
                string integral = text[..^places];
                if (whole.Contains('_')) integral = Regex.Replace(integral, @"\B(?=(\d{3})+$)", "_");
                if (whole.Length == 0 && integral == "0") integral = "";
                Value = (number.Sign < 0 ? "-" : "") + integral + dot + text[^places..] + tail;
            }

            public static NumericScrub? TryStart(string source, int line, int row, int col, int limit, int controlX)
            {
                int start = 0;
                for (int i = 0; i < line; i++)
                {
                    int n = source.AsSpan(start).IndexOfAny('\r', '\n');
                    if (n < 0) return null;
                    start += n;
                    start += source.AsSpan(start).StartsWith("\r\n") ? 2 : 1;
                }
                int length = source.AsSpan(start).IndexOfAny('\r', '\n');
                var raw = length < 0 ? source[start..] : source.Substring(start, length);
                var display = raw.Replace("\t", "    ").TrimEnd();
                int visible = display.Length > limit ? limit - 1 : display.Length;
                if (col >= visible) return null;

                string previous = "";
                // A leading minus can continue the preceding expression. Keep
                // subtraction intact when a multiline right operand crosses zero.
                if (start > 0 && display.TrimStart().StartsWith('-'))
                    previous = Lexer.Tokens(source[..start]).LastOrDefault(token => token.Kind != TokenKind.Comment).Text ?? "";
                int minus = -1;
                foreach (var token in Lexer.Tokens(display))
                {
                    if (token.Start > col) break;
                    if (col < token.Start + token.Text.Length)
                    {
                        if (token.Start + token.Text.Length > visible || token.Text.Length > 512) return null;
                        var m = Regex.Match(token.Text, @"^([0-9_]*)(\.?)([0-9]*)((?:[eE][+-]?[0-9]+)?[a-z]*)$");
                        if (!m.Success || !BigInteger.TryParse(m.Groups[1].Value.Replace("_", "") + m.Groups[3].Value,
                            NumberStyles.None, CultureInfo.InvariantCulture, out var digits)) return null;

                        int column = token.Start;
                        int width = token.Text.Length;
                        if (minus == column - 1 && minus >= 0)
                        {
                            column--;
                            width++;
                            digits = -digits;
                        }
                        int offset = 0;
                        for (int c = 0; c < column; offset++) c += raw[offset] == '\t' ? 4 : 1;
                        return new(source, start + offset, width, row, column, controlX, digits,
                            m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Length, m.Groups[4].Value);
                    }
                    minus = token.Text == "-" && previous is "" or "=" or "(" or "[" or "," or ":" or "->"
                        or "+" or "-" or "*" or "/" or "%" or "^" or ".." or "|>" or "<" or ">" or ";"
                        or "then" or "else" or "by" ? token.Start : -1;
                    previous = token.Text;
                }
                return null;
            }
        }
    }
}
