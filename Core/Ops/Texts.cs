using System.Globalization;
using System.Text.RegularExpressions;

namespace Slg;

/// <summary>Operations on text: formatting, reading and editing.</summary>
internal static partial class TextKit
{
    internal static readonly Op[] All =
    [
        new("text", "Write a number or boolean as text.", "text(42)",
            (double value) => Write(value), (string value) => value, (bool value) => value ? "true" : "false")
            { Shows = ["(value: Text|Number|Boolean) → Text"] },
        new("number", "Read text as a number.", "number(\"3.14\")",
            (string text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ? n
                : throw new ArgumentException($"\"{Short(text)}\" is not a number. Use numbers to find the numbers inside a text.")),
        new("numbers", "Find every number inside a text.", "numbers(\"12 x 30.5\")", (string text) =>
            NumberPattern().Matches(text).Select(m => double.Parse(m.ValueSpan, NumberStyles.Float, CultureInfo.InvariantCulture)).ToArray()),
        new("format", "Write a number with a pattern, such as \"0.00\" for two decimals or \"000\" for leading zeros.", "format(3.14159, \"0.00\")", Format),
        new("letter", "Count in letters for drawing grids: 0 is A, 25 is Z and 26 is AA.", "letter([0, 1, 26])", Letter),

        new("upper", "Change text to capital letters.", "upper(\"slg\")", (string text) => text.ToUpperInvariant()),
        new("lower", "Change text to small letters.", "lower(\"SLG\")", (string text) => text.ToLowerInvariant()),
        new("strip", "Remove spaces and line breaks around a text.", "strip(\"  A-101 \")", (string text) => text.Trim()),
        new("pad_left", "Fill a text from the left until it has this width.", "pad_left(\"7\", 3, \"0\")", PadLeft),
        new(".length", "The number of characters.", "\"A-101\".length", (string text) => text.Length),

        new("contains", "Whether one text occurs in another.", "contains(\"abc\", \"b\")",
            (string text, string part) => text.Contains(part, StringComparison.Ordinal)),
        new("starts_with", "Whether a text starts with another.", "starts_with(\"A-101\", \"A\")",
            (string text, string part) => text.StartsWith(part, StringComparison.Ordinal)),
        new("ends_with", "Whether a text ends with another.", "ends_with(\"A-101\", \"01\")",
            (string text, string part) => text.EndsWith(part, StringComparison.Ordinal)),
        new("replace", "Replace every occurrence of one text with another.", "replace(\"A-1-2\", \"-\", \".\")",
            (string text, string from, string to) => from.Length > 0 ? text.Replace(from, to, StringComparison.Ordinal)
                : throw new ArgumentException("from must not be empty.")),

        new("split", "Split a text at every separator.", "split(\"x,y\", \",\")",
            (string text, string separator) => separator.Length > 0 ? text.Split(separator)
                : throw new ArgumentException("separator must not be empty. Use chars for single characters.")),
        new("join", "Write a list as one text with a separator between the items.", "join([\"A\", \"B\"], \"-\")",
            (object[] items, string separator) => string.Join(separator, items.Select(Write)))
            { Shows = ["(items: Text[]|Number[]|Boolean[], separator: Text) → Text"] },
        new("chars", "Split a text into its characters.", "chars(\"A-1\")", (string text) => Array.ConvertAll(text.ToCharArray(), c => c.ToString())),
        new("rewrite", "Replace every character by its rule at the same time, again and again, as in an L-system.",
            "rewrite(\"A\", [[\"A\", \"AB\"], [\"B\", \"A\"]], 4)", Rewrite),
    ];

    private static string Write(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static string Write(object value) => value switch
    {
        string text => text,
        double number => Write(number),
        bool flag => flag ? "true" : "false",
        float or int or long => Write(Convert.ToDouble(value)),
        object[] => throw new ArgumentException("join needs single items. Use map to join each row."),
        _ => throw new ArgumentException($"{Conversions.KindOf(value)} has no text. Use text, numbers or booleans.")
    };

    private static string Short(string text) => text.Length <= 40 ? text : text[..40] + "…";

    // A minus after a letter or digit is a dash, as in A-101. Any other one is a sign.
    [GeneratedRegex(@"((?<![\w.)])[-+])?([0-9]+(\.[0-9]+)?|(?<![0-9.])\.[0-9]+)([eE][-+]?[0-9]+)?", RegexOptions.ExplicitCapture)]
    private static partial Regex NumberPattern();

    private static string Format(double value, string pattern)
    {
        // A standard pattern is a letter with a number of digits, which could ask for a text of any size.
        bool standard = pattern.Length > 0 && char.IsAsciiLetter(pattern[0]) && pattern.AsSpan(1).IndexOfAnyExceptInRange('0', '9') < 0;
        if (standard && pattern.Length > 3) throw new ArgumentException("pattern can ask for at most 99 digits.");
        try
        {
            // D and X only exist for whole numbers.
            return standard && pattern[0] is 'D' or 'd' or 'X' or 'x' && Math.Abs(value) < 1e15 && value == Math.Truncate(value)
                ? ((long)value).ToString(pattern, CultureInfo.InvariantCulture)
                : value.ToString(pattern, CultureInfo.InvariantCulture);
        }
        catch (FormatException)
        {
            throw new ArgumentException($"pattern \"{pattern}\" does not fit {Write(value)}. Use 0 for every digit, such as \"0.00\" or \"000\".");
        }
    }

    private static string Letter(int index)
    {
        if (index < 0) throw new ArgumentException("index must not be negative. 0 is A.");
        string letters = "";
        for (long n = index + 1L; n > 0; n = (n - 1) / 26) letters = (char)('A' + (n - 1) % 26) + letters;
        return letters;
    }

    private static string PadLeft(string text, int width, string fill = " ")
    {
        if (fill.Length != 1) throw new ArgumentException("fill must be a single character.");
        if (width <= text.Length) return text;
        ExpansionBudget.Reserve(width);
        return text.PadLeft(width, fill[0]);
    }

    private static string Rewrite(string text, string[][] rules, int count = 1)
    {
        if (count < 0) throw new ArgumentException("count must not be negative.");
        if (!Array.TrueForAll(rules, rule => rule is [{ Length: 1 }, _]))
            throw new ArgumentException("rules must be pairs of one character and its replacement, such as [[\"A\", \"AB\"]].");
        var table = new string?[rules.Length == 0 ? 0 : rules.Max(rule => rule[0][0]) + 1];
        foreach (var rule in rules)
        {
            ref var replacement = ref table[rule[0][0]];
            if (replacement != null) throw new ArgumentException($"rules has two replacements for \"{rule[0]}\".");
            replacement = rule[1];
        }
        for (; count > 0; count--)
        {
            // Know the length first. It can grow by any factor in every round.
            long length = 0;
            foreach (char c in text) length += c < table.Length && table[c] is { } longer ? longer.Length : 1;
            ExpansionBudget.Reserve(length);
            text = string.Create((int)length, (text, table), static (output, state) =>
            {
                int at = 0;
                foreach (char c in state.text)
                {
                    if (c < state.table.Length && state.table[c] is { } replacement)
                    {
                        replacement.CopyTo(output[at..]);
                        at += replacement.Length;
                    }
                    else output[at++] = c;
                }
            });
        }
        return text;
    }
}
