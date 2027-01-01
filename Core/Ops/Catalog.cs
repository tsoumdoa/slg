using System.Collections.Frozen;

namespace Slg;

/// <summary>Every declared operation. The host adds its own once, when the plug-in loads.</summary>
public static class Catalog
{
    /// <summary>An immutable view of the catalogue with everything derived from it.</summary>
    internal sealed class Snapshot(Op[] declared)
    {
        private Editing.Tables? editor;

        /// <summary>One entry per declaration, each with its own example.</summary>
        internal Op[] Declared { get; } = declared;
        /// <summary>One entry per name, combining the overloads that several kits declare.</summary>
        internal Op[] Ops { get; } = declared.GroupBy(op => op.Name, StringComparer.Ordinal).Select(Op.Combine).ToArray();
        internal FrozenDictionary<string, Op> ByName => byName ??= Ops.ToFrozenDictionary(op => op.Name, StringComparer.Ordinal);
        private FrozenDictionary<string, Op>? byName;
        internal Editing.Tables Editor => editor ??= new Editing.Tables(this);
    }

    private static readonly Op[] Core = [.. NumberKit.All, .. ColorKit.All, .. ListKit.All, .. TextKit.All];
    private static volatile Snapshot current = new(Core);

    internal static Snapshot Current => current;

    // Core operations never depend on the model scale.
    internal static FrozenDictionary<string, object> CoreFunctions { get; } =
        current.Ops.ToFrozenDictionary(op => op.Name, op => (object)op.Bind(new Units(1)), StringComparer.Ordinal);

    /// <summary>Add host operations. An existing name gains their overloads.</summary>
    public static void Add(IEnumerable<Op> ops)
    {
        lock (Core) current = new([.. current.Declared, .. ops]);
    }

    /// <summary>One operation per name.</summary>
    public static IReadOnlyList<Op> Ops => current.Ops;

    internal static bool IsCallback(string name, int index) => current.ByName.TryGetValue(name, out var op)
        && Array.Exists(op.Signatures, s => index < s.Parameters.Length && s.Parameters[index].IsCallback);
}
