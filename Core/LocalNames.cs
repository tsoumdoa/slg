using System.Collections.Immutable;

namespace Slg;

/// <summary>The local names at one point of a script, for the walks that do not evaluate it.</summary>
internal readonly struct LocalNames
{
    private readonly ImmutableHashSet<string> names, data;

    private LocalNames(ImmutableHashSet<string> names, ImmutableHashSet<string> data) => (this.names, this.data) = (names, data);

    /// <param name="shared">Exports of lib, which can be functions.</param>
    /// <param name="inputs">Sockets, which only carry data.</param>
    internal LocalNames(IEnumerable<string> shared, IEnumerable<string> inputs)
        : this(ImmutableHashSet.CreateRange(shared).Union(inputs), ImmutableHashSet.CreateRange(inputs)) { }

    internal IEnumerable<string> All => names;
    internal bool Contains(string name) => names.Contains(name);

    /// <summary>A call of this name runs the local function instead of a built-in one. Data never hides a function.</summary>
    internal bool Hides(string name) => names.Contains(name) && !data.Contains(name);

    /// <param name="value">What the name is bound to. A parameter can receive anything.</param>
    internal LocalNames Add(string name, Expr? value = null)
    {
        bool plain = value is Number or Text or Items || value is Call { Target: Name op } && Runtime.IsOperator(op.Id);
        return new(names.Add(name), plain ? data.Add(name) : data.Remove(name));
    }
}
