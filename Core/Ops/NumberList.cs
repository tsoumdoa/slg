namespace Slg;

/// <summary>A list of numbers that is read once per evaluation, however often a callback passes it.</summary>
internal sealed class NumberList
{
    internal double[] Items { get; }
    private readonly bool ascending = true;

    private NumberList(double[] items)
    {
        Items = items;
        for (int i = 1; i < items.Length; i++) ascending &= items[i] >= items[i - 1];
    }

    internal static object? From(object value) => Arg<double[]>.Read(value, true, out var items) ? new NumberList(items) : null;

    /// <summary>Which of the values of a ramp lies at or before t, and how far t is on the way to the next one.
    /// Before the first and after the last position the ramp stays level.</summary>
    internal static (int Index, double Between) Locate(double t, int count, NumberList? positions)
    {
        if (count == 0) throw new ArgumentException("A ramp needs at least one value.");
        if (positions == null)
        {
            double at = Math.Clamp(t, 0, 1) * (count - 1);
            int step = (int)at;
            return (step, at - step);
        }
        var p = positions.Items;
        if (p.Length != count) throw new ArgumentException($"positions needs one number per value, received {p.Length} for {count}.");
        if (!positions.ascending) throw new ArgumentException("positions must not go down.");
        if (t < p[0]) return (0, 0);
        int low = 0, high = count;
        while (high - low > 1)
        {
            int middle = (low + high) / 2;
            if (p[middle] <= t) low = middle;
            else high = middle;
        }
        return low == count - 1 ? (low, 0) : (low, (t - p[low]) / (p[low + 1] - p[low]));
    }
}
