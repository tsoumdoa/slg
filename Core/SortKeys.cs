namespace Slg;

/// <summary>Orders items by a key each. A key is a number, a text or a list of them, where a later part only
/// decides between items that agree on every earlier one. Equal keys keep their order.</summary>
internal static class SortKeys
{
    internal static object[] Order(object[] items, object[] keys)
    {
        Check(keys);
        var order = new int[items.Length];
        for (int i = 0; i < order.Length; i++) order[i] = i;
        // Sorting plain numbers or texts is several times faster than comparing keys, and usually settles nearly everything.
        if (!Array.TrueForAll(keys, key => Count(key) > 0)) Array.Sort(order, (a, b) => Compare(a, b, 0));
        else if (keys.Length > 0 && Part(keys[0], 0) is string) By(Array.ConvertAll(keys, key => (string)Part(key, 0)), StringComparer.Ordinal);
        else By(Array.ConvertAll(keys, key => Number(Part(key, 0))), Comparer<double>.Default);
        return Array.ConvertAll(order, i => items[i]);

        void By<T>(T[] first, IComparer<T> comparer)
        {
            Array.Sort(first, order, comparer);
            for (int from = 0, to; from < order.Length; from = to)
            {
                for (to = from + 1; to < order.Length && comparer.Compare(first[to], first[from]) == 0; to++) { }
                if (to - from == 1) continue;
                var ties = order.AsSpan(from, to - from);
                if (keys[0] is object[]) ties.Sort((a, b) => Compare(a, b, 1));
                else ties.Sort();
            }
        }

        int Compare(int a, int b, int start)
        {
            int left = Count(keys[a]), right = Count(keys[b]);
            for (int i = start; i < left && i < right; i++)
            {
                object x = Part(keys[a], i), y = Part(keys[b], i);
                int result = x is string text ? string.CompareOrdinal(text, (string)y) : Number(x).CompareTo(Number(y));
                if (result != 0) return result;
            }
            return left != right ? left.CompareTo(right) : a.CompareTo(b);
        }
    }

    private static int Count(object key) => key is object[] parts ? parts.Length : 1;
    private static object Part(object key, int index) => key is object[] parts ? parts[index] : key;
    private static double Number(object value) => value is double n ? n : Convert.ToDouble(value);

    // Every position needs one type throughout, or the order would depend on which pairs meet.
    private static void Check(object[] keys)
    {
        var texts = new List<bool>();
        foreach (var key in keys)
        {
            bool fits = key is object[] == keys[0] is object[];
            for (int i = 0; fits && i < Count(key); i++)
            {
                var part = Part(key, i);
                bool text = part is string;
                if (i == texts.Count) texts.Add(text);
                fits = texts[i] == text && (text || part is double or float or int or long);
            }
            if (!fits) throw new InvalidOperationException("sort_by keys must be all Number or all Text, or lists with the same types in the same order.");
        }
    }
}
