namespace Slg;

// Paths and nested rows are SLG values even when separately allocated.
// Bound traversal too, since a compact input may reference a sublist repeatedly.
internal sealed class ItemEquality : IEqualityComparer<object>
{
    internal static readonly ItemEquality Instance = new();

    public new bool Equals(object? x, object? y) => Same(x, y, 0);
    public int GetHashCode(object item) => Hash(item, 0);

    private static void Enter(int depth, int length)
    {
        if (depth > 192) throw new InvalidOperationException("List nested too deeply for comparison.");
        ExpansionBudget.Reserve(length);
    }

    private static bool Same(object? x, object? y, int depth)
    {
        if (ReferenceEquals(x, y)) return true;
        if (x is not object[] a || y is not object[] b) return object.Equals(x, y);
        if (a.Length != b.Length) return false;
        Enter(depth, a.Length);
        for (int i = 0; i < a.Length; i++)
            if (!Same(a[i], b[i], depth + 1)) return false;
        return true;
    }

    private static int Hash(object? item, int depth)
    {
        if (item is not object[] items) return item?.GetHashCode() ?? 0;
        Enter(depth, items.Length);
        var result = new HashCode();
        foreach (var element in items) result.Add(Hash(element, depth + 1));
        return result.ToHashCode();
    }
}
