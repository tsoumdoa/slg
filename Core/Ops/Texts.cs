namespace Slg;

/// <summary>Operations on text: formatting and editing.</summary>
internal static class TextKit
{
    internal static readonly Op[] All =
    [
        new("replace", "Replace every occurrence of one text with another.", "replace(\"A-1-2\", \"-\", \".\")",
            (string text, string from, string to) => from.Length > 0 ? text.Replace(from, to, StringComparison.Ordinal)
                : throw new ArgumentException("from must not be empty.")),
    ];
}
