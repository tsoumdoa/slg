namespace Slg;

/// <summary>Operations on lists: slicing, iteration, statistics.</summary>
internal static class ListKit
{
    internal static readonly Op[] All =
    [
        new("distinct", "Keep the first of every group of equal items.", "distinct([1, 2, 2, 1])",
            (object[] items) => items.Distinct(ItemEquality.Instance).ToArray())
            { Shows = ["(items: Item[]) → Item[]"] },
        new("window", "Slide a window over a list, one item at a time.", "window([1, 2, 3, 4], 2)", Window)
            { Shows = ["(items: Item[], size) → Item[][]"] },
        new("iterate", "Apply a function to its own result again and again, keeping every state.",
            "iterate(1, 5, n -> n * 2)", Iterate)
            { Shows = ["(start: State, count, step: State -> State) → State[]"] },
    ];

    private static object[][] Window(object[] items, int size)
    {
        if (size < 1) throw new ArgumentException("size must be at least 1.");
        int count = Math.Max(0, items.Length - size + 1);
        ExpansionBudget.Reserve((long)count * size);
        var windows = new object[count][];
        for (int i = 0; i < count; i++) windows[i] = items[i..(i + size)];
        return windows;
    }

    private static object[] Iterate(object start, int count, Func<object, object> step)
    {
        if (count < 0) throw new ArgumentException("count must not be negative.");
        ExpansionBudget.Reserve(count + 1L);
        var states = new object[count + 1];
        states[0] = start;
        for (int i = 1; i <= count; i++) states[i] = step(states[i - 1]);
        return states;
    }
}
