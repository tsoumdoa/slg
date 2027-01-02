using System.Collections.Frozen;

namespace Slg;

/// <summary>Every declared operation. The host adds its own once, when the plug-in loads.</summary>
public static class Catalog
{
    /// <summary>An immutable view of the catalogue with everything derived from it.</summary>
    internal sealed class Snapshot(Op[] declared, Op[] described)
    {
        private Editing.Tables? editor;
        private FrozenDictionary<string, Op>? byName;

        /// <summary>One entry per declaration, each with its own example.</summary>
        internal Op[] Declared { get; } = declared;
        /// <summary>One entry per name, combining the overloads that several kits declare.</summary>
        internal Op[] Ops { get; } = Combine([.. declared, .. described]);
        internal FrozenDictionary<string, Op> ByName => byName ??= Ops.ToFrozenDictionary(op => op.Name, StringComparer.Ordinal);
        internal Editing.Tables Editor => editor ??= new Editing.Tables(this);
    }

    private static readonly Op[] Core = [.. NumberKit.All, .. ColorKit.All, .. ListKit.All, .. StatisticsKit.All, .. TextKit.All, .. SyntaxKit.All];
    private static volatile Snapshot? current;

    // Without a host, such as in the command line tool, the editor still knows what the plug-in offers.
    internal static Snapshot Current
    {
        get
        {
            if (current is { } known) return known;
            lock (Core) return current ??= new(Core, HostFile.Read());
        }
    }

    // Core operations never depend on the model scale.
    internal static FrozenDictionary<string, object> CoreFunctions { get; } =
        Combine(Core).ToFrozenDictionary(op => op.Name, op => (object)op.Bind(new Units(1)), StringComparer.Ordinal);

    /// <summary>Add host operations. An existing name gains their overloads.</summary>
    public static void Add(IEnumerable<Op> ops)
    {
        lock (Core)
        {
            Host = [.. Host, .. ops];
            current = new([.. Core, .. Host], []);
        }
    }

    internal static Op[] Host { get; private set; } = [];

    /// <summary>One operation per name.</summary>
    public static IReadOnlyList<Op> Ops => Current.Ops;

    /// <summary>The operations that the host adds or extends, also with an older function of the same name.</summary>
    public static IEnumerable<Op> HostOps(IReadOnlyDictionary<string, object> older)
    {
        var added = Host.ToHashSet();
        return Current.Ops.Where(op => older.ContainsKey(op.Name) || Array.Exists(op.Parts, added.Contains)).ToArray();
    }

    internal static Op[] Combine(Op[] declared) =>
        declared.GroupBy(op => op.Name, StringComparer.Ordinal).Select(Op.Combine).ToArray();

    internal static bool IsCallback(string name, int index) => Current.ByName.TryGetValue(name, out var op) && op.IsCallback(index);
}
