namespace Slg;

/// <summary>Operations that summarize a list of numbers. Without numbers there is nothing to report, so an
/// empty list stays empty.</summary>
internal static class StatisticsKit
{
    internal static readonly Op[] All =
    [
        new("extent", "The smallest and the largest number.", "extent([4, 2, 8])",
            (double[] items) => items.Length == 0 ? items : [items.Min(), items.Max()]),
        new("median", "The middle number, or halfway between the two in the middle.", "median([1, 9, 2])",
            (double[] items) => Percentile(items, 0.5)) { Shows = ["(items: Number[]) → Number"] },
        new("percentile", "The number below which a part of the list lies, with t from 0 to 1.", "percentile([10, 20, 30], 0.25)",
            (double[] items, double t) => t is >= 0 and <= 1 ? Percentile(items, t)
                : throw new ArgumentException("t must be between 0 and 1."))
            { Shows = ["(items: Number[], t) → Number"] },
        new("deviation", "How far numbers typically lie from their average, as the standard deviation.", "deviation([2, 4, 4, 4, 5, 5, 7, 9])",
            (double[] items) => items.Length == 0 ? Array.Empty<object>() : (object)Deviation(items)) { Shows = ["(items: Number[]) → Number"] },
        new("histogram", "Count the numbers in equal steps from the smallest to the largest.", "histogram([1, 2, 2, 3, 9], 4)", Histogram)
            { Shows = ["(items: Number[], count) → Number[]"] },
        new("product", "Multiply all numbers.", "product([2, 3, 4])",
            (double[] items) => { double total = 1; foreach (double n in items) total *= n; return total; }),
        new("running_sum", "The total after every number.", "running_sum([3, 4, 3])", (double[] items) =>
        {
            var totals = new double[items.Length];
            double total = 0;
            for (int i = 0; i < items.Length; i++) totals[i] = total += items[i];
            return totals;
        }),
    ];

    private static object Percentile(double[] items, double t)
    {
        if (items.Length == 0) return Array.Empty<object>();
        var sorted = (double[])items.Clone();
        Array.Sort(sorted);
        double position = t * (sorted.Length - 1);
        int below = (int)position;
        double low = sorted[below], high = sorted[Math.Min(below + 1, sorted.Length - 1)];
        return low + (high - low) * (position - below);
    }

    private static double Deviation(double[] items)
    {
        double mean = 0, squares = 0;
        foreach (double n in items) mean += n;
        mean /= items.Length;
        foreach (double n in items) squares += (n - mean) * (n - mean);
        return Math.Sqrt(squares / items.Length);
    }

    private static int[] Histogram(double[] items, int count)
    {
        if (count < 1) throw new ArgumentException("count must be at least 1.");
        ExpansionBudget.Reserve(count);
        var bins = new int[count];
        if (items.Length == 0) return bins;
        double low = items.Min(), size = items.Max() - low;
        // The largest number belongs to the last bin, and equal numbers all to the first.
        foreach (double n in items) bins[size > 0 ? Math.Clamp((int)((n - low) / size * count), 0, count - 1) : 0]++;
        return bins;
    }
}
