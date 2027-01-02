namespace Slg;

/// <summary>Operations on lists: making, slicing, combining and iterating.</summary>
internal static class ListKit
{
    // A longer sequence is almost always a wrong unit or step.
    private const int Longest = 100_000;

    internal static readonly Op[] All =
    [
        // Making
        new("range", "Count up to a stop value, which is left out. Add a start and a step to count differently.", "range(5)",
            (double stop) => Range(0, stop),
            (double start, double stop, double step = 1) => Range(start, stop, step))
            { Shows = ["(stop) → Number[]", "(start, stop, [step = 1]) → Number[]"] },
        new("series", "Count a fixed number of steps from a start value.", "series(2, 3, 4)", (double start, double step, int count) =>
            count is >= 0 and <= Longest ? Series(start, step, count) : throw new ArgumentException($"count must be between 0 and {Longest}."))
            { Shows = ["(start, step, count) → Number[]"] },
        new("repeat", "Repeat an item or a whole list.", "repeat([1, 2], 3)",
            Repeat, (object item, int count) => Repeat([item], count))
            { Shows = ["(items: Item[], count) → Item[]", "(item: Item, count) → Item[]"] },

        // Taking a part
        new("first", "The first item. An empty list stays empty.", "first(range(5))",
            (object[] items) => items.FirstOrDefault(Array.Empty<object>())) { Shows = ["(items: Item[]) → Item"] },
        new("last", "The last item. An empty list stays empty.", "last(range(5))",
            (object[] items) => items.LastOrDefault(Array.Empty<object>())) { Shows = ["(items: Item[]) → Item"] },
        new("drop", "Leave out the first items.", "drop(range(5), 2)", (object[] items, int count) => count >= 0
            ? items[Math.Min(count, items.Length)..] : throw new ArgumentException("count must not be negative."))
            { Shows = ["(items: Item[], count) → Item[]"] },
        new("slice", "The part of a list or text from start up to, but without, stop. Negative positions count from the end.",
            "slice(range(10), 2, 5)",
            (object[] items, int start, int? stop = null) => items[Bounds(start, stop, items.Length)],
            (string text, int start, int? stop = null) => text[Bounds(start, stop, text.Length)])
            { Shows = ["(items: Item[], start, [stop]) → Item[]", "(text: Text, start, [stop]) → Text"] },
        new("take_while", "Keep items from the start until one fails the test.", "take_while([1, 3, 8, 2], n -> n < 5)",
            (object[] items, Func<object, bool> predicate) => items[..Passing(items, predicate)])
            { Shows = ["(items: Item[], predicate: Item -> Boolean) → Item[]"] },
        new("drop_while", "Leave out items from the start until one fails the test.", "drop_while([1, 3, 8, 2], n -> n < 5)",
            (object[] items, Func<object, bool> predicate) => items[Passing(items, predicate)..])
            { Shows = ["(items: Item[], predicate: Item -> Boolean) → Item[]"] },
        new("take_every", "Keep one item out of every few, starting at offset.", "take_every(range(10), 3)", TakeEvery)
            { Shows = ["(items: Item[], step, [offset = 0]) → Item[]"] },
        new("sample", "Pick items at random without repeats. They keep their order.", "sample(range(100), 5)", Sample)
            { Shows = ["(items: Item[], count, [seed = 0]) → Item[]"] },

        // Searching
        new("find", "The first item that passes a test.", "find([1, 4, 9], n -> n > 3)",
            (object[] items, Func<object, bool> predicate) => Array.FindIndex(items, n => predicate(n)) is >= 0 and var i ? items[i]
                : throw new ArgumentException("No item passes the test. Use filter when there may be none."))
            { Shows = ["(items: Item[], predicate: Item -> Boolean) → Item"] },
        new("find_index", "The position of the first item that passes a test.", "find_index([1, 4, 9], n -> n > 3)",
            (object[] items, Func<object, bool> predicate) => Array.FindIndex(items, n => predicate(n)) is >= 0 and var i ? i
                : throw new ArgumentException("No item passes the test. Use indices when there may be none."))
            { Shows = ["(items: Item[], predicate: Item -> Boolean) → Number"] },
        new("index_of", "The position of the first item equal to this one. A list of items gives a position for each.", "index_of([\"A\", \"B\", \"C\"], \"B\")",
            (object[] items, object item) => IndexOf(items, item) is >= 0 and var i ? i
                : throw new ArgumentException("The list does not hold this item. Use includes to check first."))
            { Shows = ["(items: Item[], item: Item) → Number"] },
        new("includes", "Whether a list holds an item. A list of items gives an answer for each.", "includes([1, 2, 3], 2)",
            (object[] items, object item) => IndexOf(items, item) >= 0)
            { Shows = ["(items: Item[], item: Item) → Boolean"] },
        new("count", "How many items pass a test.", "count(range(10), n -> n > 6)",
            (object[] items, Func<object, bool> predicate) =>
            {
                int found = 0;
                foreach (var item in items) if (predicate(item)) found++;
                return found;
            })
            { Shows = ["(items: Item[], predicate: Item -> Boolean) → Number"] },
        new("all", "Whether every flag is true.", "all([true, false])", (bool[] flags) => Array.TrueForAll(flags, flag => flag)),
        new("any", "Whether at least one flag is true.", "any([true, false])", (bool[] flags) => Array.Exists(flags, flag => flag)),

        // Selecting and splitting
        new("mask", "Keep the items whose flag is true. The last flag counts for all items after it.", "mask([1, 2, 3], [true, false, true])",
            (object[] items, bool[] flags) => Divide(items, flags, false)[0])
            { Shows = ["(items: Item[], flags: Boolean[]) → Item[]"] },
        new("dispatch", "Split a list into the items whose flag is true and the others.", "dispatch([1, 2, 3], [true, false, true])",
            (object[] items, bool[] flags) => Divide(items, flags, true))
            { Shows = ["(items: Item[], flags: Boolean[]) → Item[][]"] },
        new("chunk_by", "Split a list wherever the key of an item differs from the one before.", "chunk_by([1, 1, 2, 2, 1], n -> n)", ChunkBy)
            { Shows = ["(items: Item[], key: Item -> Key) → Item[][]"] },
        new("window", "Slide a window over a list, one item at a time.", "window([1, 2, 3, 4], 2)", Window)
            { Shows = ["(items: Item[], size) → Item[][]"] },

        // Comparing
        new("distinct", "Keep the first of every group of equal items.", "distinct([1, 2, 2, 1])",
            (object[] items) => DistinctBy(items, item => item)) { Shows = ["(items: Item[]) → Item[]"] },
        new("distinct_by", "Keep the first item for every different key.", "distinct_by([1.2, 1.7, 2.1], floor)", DistinctBy)
            { Shows = ["(items: Item[], key: Item -> Key) → Item[]"] },
        new("without", "Leave out the items that another list also has.", "without([1, 2, 3, 4], [2, 4])",
            (object[] items, object[] others) => Shared(items, others, false)) { Shows = ["(items: Item[], others: Item[]) → Item[]"] },
        new("common", "Keep the items that another list also has.", "common([1, 2, 3, 4], [2, 4, 6])",
            (object[] items, object[] others) => Shared(items, others, true)) { Shows = ["(items: Item[], others: Item[]) → Item[]"] },

        // Ordering
        new("sort", "Order numbers from small to large, or text by letter.", "sort([3, 1, 2])",
            (double[] items) => { var sorted = (double[])items.Clone(); Array.Sort(sorted); return sorted; },
            (string[] items) => { var sorted = (string[])items.Clone(); Array.Sort(sorted, StringComparer.Ordinal); return sorted; }),
        new("shift", "Start a list at a later item and move the skipped ones to the end.", "shift([1, 2, 3, 4], 1)", Shift)
            { Shows = ["(items: Item[], offset) → Item[]"] },
        new("shuffle", "Put a list in random order.", "shuffle(range(5))", Shuffle)
            { Shows = ["(items: Item[], [seed = 0]) → Item[]"] },

        // Editing
        new("insert_at", "Insert an item so that it lands at this position. -1 adds it at the end.", "insert_at([1, 2, 3], 1, 9)", InsertAt)
            { Shows = ["(items: Item[], index, item: Value) → Item[]"] },
        new("remove_at", "Leave out the item at a position. Negative positions count from the end.", "remove_at([1, 2, 3], 1)", RemoveAt)
            { Shows = ["(items: Item[], index) → Item[]"] },
        new("replace_at", "Exchange the item at a position. Negative positions count from the end.", "replace_at([1, 2, 3], 1, 9)", ReplaceAt)
            { Shows = ["(items: Item[], index, item: Value) → Item[]"] },

        // Combining
        new("concat", "Append one list to another. Nested lists stay nested.", "concat([1, 2], [3, 4])", Concat)
            { Shows = ["(items: Item[], other: Item[]) → Item[]"] },
        new("zip", "Pair the items of two lists of equal length.", "zip([1, 2], [\"a\", \"b\"])", Zip)
            { Shows = ["(items: Item[], other: Item[]) → Item[][]"] },
        new("transpose", "Turn rows into columns. Short rows end early.", "transpose([[1, 2, 3], [4, 5, 6]])", Transpose)
            { Shows = ["(rows: Item[][]) → Item[][]"] },
        new("weave", "Take one item from each list in turn. Longer lists continue when others end.", "weave([[1, 2, 3], [10, 20]])", Weave)
            { Shows = ["(lists: Item[][]) → Item[]"] },
        new("all_pairs", "Pair every item of one list with every item of another.", "all_pairs([1, 2], [10, 20])", AllPairs)
            { Shows = ["(a: Item[], b: Item[]) → Item[][]"] },
        new("combinations", "Every way to choose a number of items, in their order.", "combinations([1, 2, 3], 2)", Combinations)
            { Shows = ["(items: Item[], size) → Item[][]"] },

        // Trees
        new("flip", "Exchange the branches and the items of a tree, so that every branch holds the items of one position. Short branches end early.",
            "flip(tree([[1, 2, 3], [4, 5, 6]]))", (Tree tree) =>
            {
                var columns = Transpose(tree.Values);
                return Tree.Of(columns.Select((_, i) => Shapes.IndexString(i)).ToArray(), columns, tree.IsFlat);
            }),
        new("merge_branches", "Combine two trees. Branches with the same path are joined, and the others are kept.",
            "merge_branches(tree([[1, 2], [3]]), tree([[10], [20]]))", MergeBranches),

        // Iterating
        new("iterate", "Apply a function to its own result again and again, keeping every state.",
            "iterate(1, 5, n -> n * 2)", Iterate),
        new("iterate_until", "Apply a function to its own result until a test passes, keeping every state.",
            "iterate_until(1, n -> n > 100, n -> n * 2)", IterateUntil),
    ];

    private static object[] Series(double start, double step, int count)
    {
        ExpansionBudget.Check(count);
        var numbers = new object[count];
        for (int i = 0; i < count; i++) numbers[i] = Result<double>.Box(start + i * step);
        return numbers;
    }

    private static object[] Range(double start, double stop, double step = 1)
    {
        if (step == 0) throw new ArgumentException("step must not be zero.");
        double steps = (stop - start) / step;
        double n = Math.Max(0, Math.Ceiling(steps));
        // Unit conversion and division can put a whole step count just above
        // an integer even when the reconstructed endpoint falls just short.
        // Allow two representable increments, never snapping a short range to zero.
        if (n > 1 && steps <= Math.BitIncrement(Math.BitIncrement(n - 1))) n--;
        else if (n > 0 && (step > 0 ? start + (n - 1) * step >= stop : start + (n - 1) * step <= stop)) n--;
        return n <= Longest ? Series(start, step, (int)n)
            : throw new ArgumentException($"A range can have at most {Longest} numbers. Use a larger step.");
    }

    private static object[] Repeat(object[] items, int count)
    {
        if (count < 0) throw new ArgumentException("count must not be negative.");
        ExpansionBudget.Check((long)items.Length * count);
        var output = new object[items.Length * count];
        for (int i = 0; i < count; i++) items.CopyTo(output, i * items.Length);
        return output;
    }

    private static Range Bounds(int start, int? stop, int length)
    {
        int from = Limit(start);
        return from..Math.Max(from, Limit(stop ?? length));

        int Limit(int position) => Math.Clamp(position < 0 ? position + length : position, 0, length);
    }

    private static int Passing(object[] items, Func<object, bool> predicate)
    {
        int count = 0;
        while (count < items.Length && predicate(items[count])) count++;
        return count;
    }

    private static object[] TakeEvery(object[] items, int step, int offset = 0)
    {
        if (step < 1) throw new ArgumentException("step must be at least 1.");
        if (offset < 0) throw new ArgumentException("offset must not be negative.");
        int count = offset >= items.Length ? 0 : (items.Length - 1 - offset) / step + 1;
        var output = new object[count];
        for (int i = 0; i < count; i++) output[i] = items[offset + i * step];
        return output;
    }

    // Visit every item once and keep it with the chance that leaves the right number for the rest.
    private static object[] Sample(object[] items, int count, int seed = 0)
    {
        if (count < 0) throw new ArgumentException("count must not be negative.");
        count = Math.Min(count, items.Length);
        var rng = new Rng(seed);
        var output = new object[count];
        for (int i = 0, kept = 0; kept < count; i++)
            if (rng.Next(items.Length - i) < count - kept) output[kept++] = items[i];
        return output;
    }

    private static int IndexOf(object[] items, object item) => Array.FindIndex(items, other => ItemEquality.Instance.Equals(other, item));

    private static object[][] Divide(object[] items, bool[] flags, bool others)
    {
        int count = items.Length == 0 || flags.Length == 0 ? 0 : Math.Max(items.Length, flags.Length);
        ExpansionBudget.Check(count);
        var yes = new List<object>();
        var no = new List<object>();
        for (int i = 0; i < count; i++)
        {
            var item = items[Math.Min(i, items.Length - 1)];
            if (flags[Math.Min(i, flags.Length - 1)]) yes.Add(item);
            else if (others) no.Add(item);
        }
        return [yes.ToArray(), no.ToArray()];
    }

    private static object[][] ChunkBy(object[] items, Func<object, object> key)
    {
        var runs = new List<object[]>();
        object? previous = null;
        int start = 0;
        for (int i = 0; i < items.Length; i++)
        {
            var next = key(items[i]);
            if (i > 0 && !ItemEquality.Instance.Equals(previous, next))
            {
                runs.Add(items[start..i]);
                start = i;
            }
            previous = next;
        }
        if (items.Length > 0) runs.Add(items[start..]);
        return runs.ToArray();
    }

    private static object[][] Window(object[] items, int size)
    {
        if (size < 1) throw new ArgumentException("size must be at least 1.");
        int count = Math.Max(0, items.Length - size + 1);
        ExpansionBudget.Check((long)count * size);
        var windows = new object[count][];
        for (int i = 0; i < count; i++) windows[i] = items[i..(i + size)];
        return windows;
    }

    private static object[] DistinctBy(object[] items, Func<object, object> key)
    {
        var seen = new HashSet<object>(ItemEquality.Instance);
        var output = new List<object>();
        foreach (var item in items)
            if (seen.Add(key(item))) output.Add(item);
        return output.ToArray();
    }

    private static object[] Shared(object[] items, object[] others, bool keep)
    {
        var known = new HashSet<object>(others, ItemEquality.Instance);
        return Array.FindAll(items, item => known.Contains(item) == keep);
    }

    private static object[] Shift(object[] items, int offset)
    {
        if (items.Length == 0) return [];
        int start = offset % items.Length;
        if (start < 0) start += items.Length;
        var output = new object[items.Length];
        Array.Copy(items, start, output, 0, items.Length - start);
        Array.Copy(items, 0, output, items.Length - start, start);
        return output;
    }

    private static object[] Shuffle(object[] items, int seed = 0)
    {
        var rng = new Rng(seed);
        var output = (object[])items.Clone();
        for (int i = output.Length - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (output[i], output[j]) = (output[j], output[i]);
        }
        return output;
    }

    // The position in a list of this length, where -1 is the last one.
    private static int Position(int index, int length, int items)
    {
        int position = index < 0 ? index + length : index;
        return (uint)position < (uint)length ? position
            : throw new ArgumentException($"index {index} is outside a list of {items} item{(items == 1 ? "" : "s")}.");
    }

    private static object[] InsertAt(object[] items, int index, Value item)
    {
        int at = Position(index, items.Length + 1, items.Length);
        var output = new object[items.Length + 1];
        Array.Copy(items, output, at);
        output[at] = item.Inner;
        Array.Copy(items, at, output, at + 1, items.Length - at);
        return output;
    }

    private static object[] RemoveAt(object[] items, int index)
    {
        int at = Position(index, items.Length, items.Length);
        var output = new object[items.Length - 1];
        Array.Copy(items, output, at);
        Array.Copy(items, at + 1, output, at, output.Length - at);
        return output;
    }

    private static object[] ReplaceAt(object[] items, int index, Value item)
    {
        int at = Position(index, items.Length, items.Length);
        var output = (object[])items.Clone();
        output[at] = item.Inner;
        return output;
    }

    private static object[] Concat(object[] items, object[] other)
    {
        var output = new object[items.Length + other.Length];
        items.CopyTo(output, 0);
        other.CopyTo(output, items.Length);
        return output;
    }

    private static object[][] Zip(object[] items, object[] other)
    {
        if (items.Length != other.Length)
            throw new ArgumentException($"zip requires equal lengths, received {items.Length} and {other.Length}. Use shortest or longest to match uneven lists.");
        var pairs = new object[items.Length][];
        for (int i = 0; i < pairs.Length; i++) pairs[i] = [items[i], other[i]];
        return pairs;
    }

    // How many rows reach each column. Counting first keeps uneven rows linear.
    private static int[] Heights(object[][] rows)
    {
        var heights = new int[rows.Length == 0 ? 0 : rows.Max(row => row.Length)];
        foreach (var row in rows)
            for (int i = 0; i < row.Length; i++) heights[i]++;
        return heights;
    }

    private static object[][] Transpose(object[][] rows)
    {
        var heights = Heights(rows);
        var columns = Array.ConvertAll(heights, height => new object[height]);
        Array.Clear(heights);
        foreach (var row in rows)
            for (int i = 0; i < row.Length; i++) columns[i][heights[i]++] = row[i];
        return columns;
    }

    private static object[] Weave(object[][] lists)
    {
        long total = lists.Sum(list => (long)list.Length);
        ExpansionBudget.Check(total);
        var next = Heights(lists);
        for (int i = 0, start = 0; i < next.Length; i++) (next[i], start) = (start, start + next[i]);
        var output = new object[total];
        foreach (var list in lists)
            for (int i = 0; i < list.Length; i++) output[next[i]++] = list[i];
        return output;
    }

    private static object[][] AllPairs(object[] a, object[] b)
    {
        ExpansionBudget.Check(3L * a.Length * b.Length);
        var pairs = new object[a.Length * b.Length][];
        int i = 0;
        foreach (var left in a)
            foreach (var right in b) pairs[i++] = [left, right];
        return pairs;
    }

    private static object[][] Combinations(object[] items, int size)
    {
        if (size < 1) throw new ArgumentException("size must be at least 1.");
        if (size > items.Length) return [];
        long count = 1;
        for (int i = 1; i <= size && count <= ExpansionBudget.Limit; i++) count = count * (items.Length - size + i) / i;
        ExpansionBudget.Check(count);
        ExpansionBudget.Check(count * (size + 1L));
        var output = new object[count][];
        var chosen = new int[size];
        for (int i = 0; i < size; i++) chosen[i] = i;
        for (int row = 0; ; row++)
        {
            output[row] = Array.ConvertAll(chosen, i => items[i]);
            // Advance the last position that still has room and restart the ones after it.
            int at = size - 1;
            while (at >= 0 && chosen[at] == items.Length - size + at) at--;
            if (at < 0) return output;
            chosen[at]++;
            for (int i = at + 1; i < size; i++) chosen[i] = chosen[i - 1] + 1;
        }
    }

    // Both trees keep their branches in path order, so one pass over each is enough.
    private static Tree MergeBranches(Tree a, Tree b)
    {
        string[] left = a.Paths.Keys, right = b.Paths.Keys;
        var paths = new List<string>(left.Length + right.Length);
        var branches = new List<object[]>(left.Length + right.Length);
        for (int i = 0, j = 0; i < left.Length || j < right.Length;)
        {
            int order = i == left.Length ? 1 : j == right.Length ? -1 : TreePaths.ComparePaths(left[i], right[j]);
            paths.Add(order <= 0 ? left[i] : right[j]);
            branches.Add(order < 0 ? a.Values[i] : order > 0 ? b.Values[j] : Concat(a.Values[i], b.Values[j]));
            if (order <= 0) i++;
            if (order >= 0) j++;
        }
        return Tree.Of(paths.ToArray(), branches.ToArray(), a.IsFlat && b.IsFlat);
    }

    private static Value[] Iterate(Value start, int count, Func<Value, Value> step)
    {
        if (count < 0) throw new ArgumentException("count must not be negative.");
        ExpansionBudget.Check(count + 1L);
        var states = new Value[count + 1];
        states[0] = start;
        for (int i = 1; i <= count; i++) states[i] = step(states[i - 1]);
        return states;
    }

    private static Value[] IterateUntil(Value start, Func<Value, bool> done, Func<Value, Value> step, int limit = 1000)
    {
        if (limit < 0) throw new ArgumentException("limit must not be negative.");
        var states = new List<Value> { start };
        while (!done(states[^1]))
        {
            if (states.Count > limit)
                throw new ArgumentException($"The test did not pass within {limit} steps. Check it, or raise limit.");
            ExpansionBudget.Check(states.Count + 1L);
            states.Add(step(states[^1]));
        }
        return states.ToArray();
    }
}
