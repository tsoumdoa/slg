namespace Slg;

/// <summary>Forms of the language that read like functions. The runtime evaluates them, so that it can skip an argument.</summary>
internal static class SyntaxKit
{
    internal static readonly Op[] All =
    [
        new("try", "Use another value when a calculation fails.", "try(1 / 0, 0)", (Raw)(args => args[0]))
            { Shows = ["(value: Item, fallback: Item) → Item"] },
    ];
}
