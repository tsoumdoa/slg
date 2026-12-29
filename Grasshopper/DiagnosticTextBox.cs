using System.Drawing.Drawing2D;
using System.Text.RegularExpressions;

namespace Slg;

// RichEdit formatting changes the document, selection and undo stack. Paint a
// transient marker after the control paints, using its own scrolled positions.
internal sealed class DiagnosticTextBox : RichTextBox
{
    internal int MarkerStart { get; private set; } = -1;
    internal int MarkerLength { get; private set; }

    internal void Mark(int start, int length = 0)
    {
        if (start == MarkerStart && length == MarkerLength) return;
        MarkerStart = start;
        MarkerLength = length;
        Invalidate();
    }

    protected override void WndProc(ref Message m)
    {
        const int Paint = 0x000F, PrintClient = 0x0318;
        base.WndProc(ref m);
        if (m.Msg is not (Paint or PrintClient) || MarkerStart < 0 || IsDisposed ||
            !IsHandleCreated || MarkerStart + MarkerLength > TextLength) return;
        var first = GetPositionFromCharIndex(MarkerStart);
        if (first.Y >= ClientSize.Height || first.Y + Font.Height < 0) return;
        var last = GetPositionFromCharIndex(MarkerStart + MarkerLength);
        float cell = Font.Height * .5f;
        // A missing token at EOF still deserves a visible insertion marker.
        float right = Math.Max(first.X + cell, last.X);
        if (right < 0 || first.X >= ClientSize.Width) return;
        using var g = m.WParam != IntPtr.Zero ? Graphics.FromHdc(m.WParam) : CreateGraphics();
        CodeDiagnostic.Wave(g, Math.Max(0, first.X), Math.Min(ClientSize.Width, right),
            first.Y + Font.Height - 2, DeviceDpi / 96f);
    }
}

internal readonly record struct CodeDiagnostic(int Line, int Column, int Length)
{
    private static readonly Regex Token = new(
        """\G(?:[a-zA-Z_]\w*|(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?[a-zA-Z]*|\|>|->|==|!=|<=|>=|.)""",
        RegexOptions.CultureInvariant);

    internal static CodeDiagnostic? Locate(string message, string[] lines)
    {
        // Locations originating in a shared Panel belong to its source.
        var match = Regex.Match(message, @"(?<!lib: )\bLine (\d+), column (\d+)");
        if (!match.Success || !int.TryParse(match.Groups[1].Value, out int line) ||
            !int.TryParse(match.Groups[2].Value, out int column) || line < 1 || column < 1) return null;
        if (lines.Length == 0 && line == 1 && column == 1) return new(1, 1, 0);
        if (line > lines.Length || column > lines[line - 1].Length + 1) return null;
        return new(line, column, Token.Match(lines[line - 1], column - 1).Length);
    }

    internal static string Tip(string message) => message switch
    {
        _ when message.Contains("lib: Line ") => "Fix this in the Panel connected to lib.",
        _ when message.Contains("Unknown unit") => "Use mm, cm, m, deg or rad, for example 50mm or 30deg.",
        _ when message.Contains("Duplicate output") => "Give each output a different name.",
        _ when message.Contains("Duplicate binding") => "Bindings are immutable. Choose a new name for the next value.",
        _ when message.Contains("Missing input:") => "Connect the input or check the spelling of the variable.",
        _ when message.Contains("Division by zero") => "Guard the divisor with if(d == 0, 0, n / d).",
        _ when message.Contains("Expected a value after") => "Complete the expression or remove the trailing operator.",
        _ when message.Contains("Expected ',' between values") => "Check for a missing comma or closing bracket.",
        _ when message.Contains("Did you mean") => "Press Ctrl+Space to choose a matching name.",
        _ => ""
    };

    internal static void Wave(Graphics g, float left, float right, float y, float scale = 1)
    {
        if (right <= left) return;
        var state = g.Save();
        try
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var pen = new Pen(Color.FromArgb(255, 131, 101), 1.25f * scale) { LineJoin = LineJoin.Round };
            int steps = Math.Max(2, (int)Math.Ceiling((right - left) / (2 * scale)));
            var wave = new PointF[steps + 1];
            for (int i = 0; i <= steps; i++)
                wave[i] = new(left + (right - left) * i / steps, y + (i % 2 == 0 ? -scale : scale));
            g.DrawLines(pen, wave);
        }
        finally { g.Restore(state); }
    }
}
