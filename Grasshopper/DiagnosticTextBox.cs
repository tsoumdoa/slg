using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Slg;

// Paint diagnostic markers independently of syntax colors, using RichEdit's
// own scrolled positions.
internal sealed class DiagnosticTextBox : RichTextBox
{
    private string? highlighted;
    private bool coloring;
    private float rowPixels;
    internal float RowPixels
    {
        set
        {
            if (rowPixels == value) return;
            rowPixels = value;
            highlighted = null;
            Highlight();
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageW(IntPtr window, int message, IntPtr wParam, out IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageW(IntPtr window, int message, IntPtr wParam, ref Point location);

    internal Point ScrollPosition
    {
        get
        {
            var point = Point.Empty;
            SendMessageW(Handle, 0x04DD, IntPtr.Zero, ref point); // EM_GETSCROLLPOS
            return point;
        }
        set => SendMessageW(Handle, 0x04DE, IntPtr.Zero, ref value); // EM_SETSCROLLPOS
    }

    internal void RestoreView(Point previous)
    {
        ScrollPosition = previous;
        var caret = GetPositionFromCharIndex(SelectionStart);
        if (caret.Y < 0 || caret.Y + Font.Height > ClientSize.Height ||
            caret.X < 0 || caret.X >= ClientSize.Width)
            ScrollToCaret();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        highlighted = null;
        Highlight();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        highlighted = null;
        Highlight();
    }

    protected override void OnTextChanged(EventArgs e)
    {
        if (coloring) return;
        Highlight();
        base.OnTextChanged(e);
    }

    // RichEdit's Text Object Model formats independent ranges without moving
    // the selection, caret or viewport. Keep these edits out of undo history.
    internal void Highlight()
    {
        if (!IsHandleCreated || coloring || IsDisposed) return;
        string text = Text;
        if (text == highlighted) return;
        int first = 0, last = text.Length;
        if (highlighted is { } old)
        {
            while (first < last && first < old.Length && text[first] == old[first]) first++;
            int end = old.Length;
            while (last > first && end > first && text[last - 1] == old[end - 1]) { last--; end--; }
            // Only whole lines can be reused. A quote or comment changes everything after it.
            while (first > 0 && text[first - 1] != '\n') first--;
            while (last < text.Length && text[last] != '\n') last++;
        }
        highlighted = text;
        const int GetOleInterface = 0x043C, Suspend = -9999995, Resume = -9999994;
        if (first == last || SendMessageW(Handle, GetOleInterface, IntPtr.Zero, out var ole) == IntPtr.Zero) return;
        coloring = true;
        try
        {
            dynamic doc = Marshal.GetObjectForIUnknown(ole);
            doc.Undo(Suspend);
            try
            {
                doc.Freeze();
                try
                {
                    // tomLineSpaceExactly is measured in points. Include the
                    // final paragraph so newly inserted lines inherit the grid.
                    if (rowPixels > 0)
                        doc.Range(first, last + 1).Para.SetLineSpacing(4, rowPixels * 72f / DeviceDpi);
                    doc.Range(first, last).Font.ForeColor = ColorTranslator.ToOle(ForeColor);
                    foreach (string line in text[first..last].Split('\n'))
                    {
                        foreach (var run in PanelSyntax.Runs(line))
                        {
                            if (run.ColorIndex == 0) continue;
                            int start = first + run.Start;
                            doc.Range(start, start + run.Text.Length).Font.ForeColor =
                                ColorTranslator.ToOle(PanelSyntax.Colors[run.ColorIndex]);
                        }
                        first += line.Length + 1;
                    }
                }
                finally { doc.Unfreeze(); }
            }
            finally { doc.Undo(Resume); }
        }
        catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            // Older RichEdit implementations may not expose TOM via IDispatch.
            // Leave plain editing available.
        }
        finally
        {
            Marshal.Release(ole);
            coloring = false;
        }
    }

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
