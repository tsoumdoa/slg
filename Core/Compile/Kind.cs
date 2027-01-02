namespace Slg;

/// <summary>The type of a value as the compiler sees it. A list of points is Point3d[], and a list of mixed
/// items is object[].</summary>
internal static class Kind
{
    /// <summary>The item type of an empty list, which fits every list parameter.</summary>
    internal abstract class Nothing;

    // A callback can capture the same long list for every item, so look at it once per evaluation.
    internal static Type Of(object value) => value is object[] list
        ? (Type)Derived.Of(list, typeof(Kind), static v => OfList((object[])v, 0))! : value.GetType();

    private static Type OfList(object[] items, int depth)
    {
        Type? kind = null;
        foreach (var item in items)
        {
            var type = item is object[] row ? depth < 4 ? OfList(row, depth + 1) : typeof(object[]) : item.GetType();
            if (kind == null || kind == typeof(Nothing[]) && type.IsArray) kind = type;
            else if (kind != type && !(type == typeof(Nothing[]) && kind.IsArray)) return typeof(object[]);
        }
        return (kind ?? typeof(Nothing)).MakeArrayType();
    }

    /// <summary>A value of this type cannot have a more specific one at run time.</summary>
    internal static bool IsExact(Type type) => type.IsValueType || type.IsSealed;

    /// <summary>Rhino's reference types are disposable and may only be used on one thread.</summary>
    internal static bool IsDisposable(Type type) => typeof(IDisposable).IsAssignableFrom(ItemOf(type));

    /// <summary>The type of the items in a list, or in its rows.</summary>
    internal static Type ItemOf(Type type)
    {
        while (type.IsArray) type = type.GetElementType()!;
        return type;
    }
}
