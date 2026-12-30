using System.Diagnostics.CodeAnalysis;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Slg;

// Paint diagnostic markers independently of syntax colors, using RichEdit's
// own scrolled positions.
internal sealed class DiagnosticTextBox : RichTextBox
{
    private string? highlighted;
    private string? cachedText;
    private bool coloring, canvas;
    internal event Action? SuggestAfterInput;
    internal bool Composing { get; private set; }
    internal event Action<string>? CompositionChanged;

    [AllowNull]
    public override string Text
    {
        get => cachedText ??= base.Text;
        set
        {
            cachedText = null;
            base.Text = value;
        }
    }

    [DllImport("imm32.dll")]
    private static extern IntPtr ImmGetContext(IntPtr window);
    [DllImport("imm32.dll")]
    private static extern bool ImmReleaseContext(IntPtr window, IntPtr context);
    [DllImport("imm32.dll")]
    private static extern int ImmGetCompositionStringW(IntPtr context, uint index, [Out] byte[] buffer, int size);

    private void ReadComposition()
    {
        // RichEdit owns composition and commits the final text. Mirror only
        // the temporary composition string because its inline HWND is clipped.
        var window = Handle;
        var context = ImmGetContext(window);
        if (context == IntPtr.Zero) return;
        try
        {
            var buffer = new byte[512];
            int bytes = ImmGetCompositionStringW(context, 8, buffer, buffer.Length);
            CompositionChanged?.Invoke(bytes > 0 && bytes <= buffer.Length
                ? System.Text.Encoding.Unicode.GetString(buffer, 0, bytes) : "");
        }
        finally { ImmReleaseContext(window, context); }
    }

    private void EndComposition()
    {
        if (!Composing) return;
        Composing = false;
        CompositionChanged?.Invoke("");
    }

    protected override void OnLostFocus(EventArgs e)
    {
        EndComposition();
        base.OnLostFocus(e);
    }
    internal void UseCanvas()
    {
        canvas = true;
        highlighted = null;
    }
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

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageW(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

    // WinForms Select sorts the endpoints. EM_SETSEL keeps the active end
    // of a backward drag so subsequent Shift+Arrow extends from the caret.
    internal void SelectFrom(int anchor, int caret) =>
        SendMessageW(Handle, 0x00B1, anchor, caret);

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
        cachedText = null;
        base.OnHandleCreated(e);
        highlighted = null;
        Highlight();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        cachedText = null;
        base.OnHandleDestroyed(e);
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        // AnchorToCode updates RowPixels immediately after changing the font.
        if (canvas) return;
        highlighted = null;
        Highlight();
    }

    protected override void OnTextChanged(EventArgs e)
    {
        if (coloring) return;
        cachedText = null;
        if (!canvas) Highlight();
        base.OnTextChanged(e);
    }

    // RichEdit's Text Object Model formats independent ranges without moving
    // the selection, caret or viewport. Keep these edits out of undo history.
    internal void Highlight()
    {
        if (!IsHandleCreated || coloring || IsDisposed) return;
        // The hidden RichEdit needs only the paragraph spacing. Set it on
        // handle creation and zoom, then let inserted paragraphs inherit it.
        if (canvas && rowPixels <= 0) return;
        string text = canvas ? "" : Text;
        if (!canvas && text == highlighted) return;
        int first = 0, last = canvas ? TextLength : text.Length;
        if (!canvas && highlighted is { } old)
        {
            while (first < last && first < old.Length && text[first] == old[first]) first++;
            int end = old.Length;
            while (last > first && end > first && text[last - 1] == old[end - 1]) { last--; end--; }
            // Only whole lines can be reused. A quote or comment changes everything after it.
            while (first > 0 && text[first - 1] != '\n') first--;
            while (last < text.Length && text[last] != '\n') last++;
        }
        if (!canvas) highlighted = text;
        const int GetOleInterface = 0x043C, Suspend = -9999995, Resume = -9999994;
        if ((!canvas && first == last) || SendMessageW(Handle, GetOleInterface, IntPtr.Zero, out var ole) == IntPtr.Zero) return;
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
                    if (canvas) return;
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
        if (!canvas) Invalidate();
    }

    private void PasteText()
    {
        if (ReadOnly) return;
        string text;
        try { text = Clipboard.GetText(TextDataFormat.UnicodeText); }
        catch (System.Runtime.InteropServices.ExternalException) { return; }
        if (text.Length != 0) InsertPlainText(text);
    }

    private void InsertPlainText(string text)
    {
        cachedText = null;
        SelectedText = PanelSyntax.EditorText(text);
    }

    protected override bool ProcessCmdKey(ref Message m, Keys keyData)
    {
        if (keyData is (Keys.Control | Keys.V) or (Keys.Control | Keys.Shift | Keys.V) or (Keys.Shift | Keys.Insert))
        {
            PasteText();
            return true;
        }
        // RichEdit shortcuts can silently reformat a selection or change line
        // spacing. Clipboard, history and SLG shortcuts retain their normal path.
        var key = keyData & Keys.KeyCode;
        var modifiers = keyData & Keys.Modifiers;
        if (modifiers == Keys.Control && key is Keys.B or Keys.I or Keys.U or Keys.L or Keys.R
            or Keys.E or Keys.J or Keys.T or Keys.D1 or Keys.D2 or Keys.D5 or Keys.Oemplus) return true;
        if (modifiers == (Keys.Control | Keys.Shift) && key is Keys.L or Keys.T
            or Keys.Oemplus or Keys.OemPeriod or Keys.Oemcomma) return true;
        return base.ProcessCmdKey(ref m, keyData);
    }

    private static bool MayMutateText(ref Message m) => m.Msg switch
    {
        0x000C or 0x00C2 or 0x00C7 or 0x0102 or 0x0109 or 0x010E or 0x0286
            or 0x0300 or 0x0302 or 0x0303 or 0x0304 or 0x0449 or 0x0454 or 0x0461 => true,
        0x0100 => (Keys)(int)m.WParam is Keys.Delete or Keys.Back or Keys.Return or Keys.Tab or Keys.Insert
            || (ModifierKeys & Keys.Control) != 0,
        _ => false
    };

    protected override void WndProc(ref Message m)
    {
        const int Paint = 0x000F, PrintClient = 0x0318, PasteMessage = 0x0302;
        if (MayMutateText(ref m)) cachedText = null;
        // Leave composition keys (especially Enter and Esc) to the input method.
        if (m.Msg == 0x10D) Composing = true; // WM_IME_STARTCOMPOSITION
        if (canvas && m.Msg == 0x10F && ((long)m.LParam & 8) != 0) ReadComposition();
        if (m.Msg == 0x10E) EndComposition(); // WM_IME_ENDCOMPOSITION
        if (m.Msg == PasteMessage) { PasteText(); return; }
        base.WndProc(ref m);
        // WM_CHAR finishes inserting before the physical key is released.
        // A fast Enter or Tab must see the popup for the current character.
        if (!IsDisposed && !Composing && (m.Msg == 0x10E ||
            m.Msg == 0x102 && (ModifierKeys & (Keys.Control | Keys.Alt)) == 0 &&
            (char.IsAsciiLetter((char)m.WParam) || (char)m.WParam is '.' or '\b' or '_' or ' ' or ':' or '|' or '>')))
            SuggestAfterInput?.Invoke();
        if (canvas || m.Msg is not (Paint or PrintClient) || MarkerStart < 0 || IsDisposed ||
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
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex Location = new(
        @"(?<!lib: )\bLine (\d+), column (\d+)",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    internal static CodeDiagnostic? Locate(string message, string[] lines)
    {
        // Locations originating in a shared Panel belong to its source.
        var match = Location.Match(message);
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
