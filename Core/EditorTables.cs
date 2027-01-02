using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Text.RegularExpressions;

namespace Slg;

public static partial class Editing
{
    private static Tables Known => Catalog.Current.Editor;

    /// <summary>A built-in function, as opposed to a constant, a member or an unknown name.</summary>
    internal static bool IsFunction(string name) => Known.ByName.ContainsKey(name);

    internal static string[] KnownOperations => Known.Names;

    /// <summary>What the editor shows for the built-in names of one catalogue. Declared functions
    /// replace the older hand-written entries for the receivers they take and declared members add to them.</summary>
    internal sealed class Tables
    {
        internal Overload[] Signatures { get; }
        internal FrozenDictionary<string, Overload[]> ByName { get; }
        internal FrozenDictionary<string, string[]> MemberCompletions { get; }
        internal string[] AllMemberCompletions { get; }
        /// <summary>Every name the host library defines, including members and constants.</summary>
        internal string[] Names { get; }
        private readonly Dictionary<string, Dictionary<string, string>> members = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> anyReceiver = new(StringComparer.Ordinal);

        internal Tables(Catalog.Snapshot catalog)
        {
            var declared = catalog.Ops.Where(op => char.IsAsciiLetter(op.Name[0])).SelectMany(op => op.Signatures)
                .Select(s => new Overload(s, Receivers(s, catalog.ByName[s.Name]))).ToArray();
            Signatures = [.. Editing.Signatures.Select(s => catalog.ByName.ContainsKey(s.Name) ? s.Without(declared) : s).OfType<Overload>(), .. declared];
            ByName = Signatures.GroupBy(s => s.Name, StringComparer.Ordinal)
                .ToFrozenDictionary(g => g.Key, g => g.ToArray(), StringComparer.Ordinal);

            foreach (var (receiver, names) in Members)
                foreach (string name in names.Split(' ')) Add(receiver, name, Editing.MemberType(name, receiver), Editing.MemberType(name, ""));
            foreach (var property in catalog.Ops.Where(op => op.Name.StartsWith('.')))
            {
                string name = property.Name[1..];
                foreach (var s in property.Signatures)
                    foreach (string receiver in s.Parameters[0].Leaves.Where(IsType)) Add(receiver, name, s.Result, s.Result);
                // A point also works as a plane or a vector, but it has only its own properties.
                foreach (var s in property.Signatures)
                    foreach (string receiver in Receivers(s, property).Split(' ', StringSplitOptions.RemoveEmptyEntries))
                        if (MemberType(name, receiver) == null && (receiver != "Point" || s.Parameters[0].Leaves.Contains(receiver))) Add(receiver, name, s.Result, s.Result);
            }

            void Add(string receiver, string name, string type, string any)
            {
                if (!members.TryGetValue(receiver, out var known)) members.Add(receiver, known = new(StringComparer.Ordinal));
                known[name] = type;
                anyReceiver.TryAdd(name, any);
            }
            MemberCompletions = members.ToFrozenDictionary(m => m.Key,
                m => m.Value.Select(p => p.Key + " → " + p.Value).ToArray(), StringComparer.Ordinal);
            AllMemberCompletions = anyReceiver.Select(p => p.Key + " → " + p.Value).ToArray();
            Names = [.. ByName.Keys, .. anyReceiver.Keys.Select(m => "." + m),
                "origin", "x", "y", "z", "world_xy", "world_yz", "world_zx", "meter"];
            Names = Names.Distinct(StringComparer.Ordinal).ToArray();
        }

        /// <summary>The member's type, or null when the receiver has no such member. An empty receiver is unknown.</summary>
        internal string? MemberType(string member, string receiver) => receiver.Length == 0
            ? anyReceiver.GetValueOrDefault(member)
            : members.TryGetValue(receiver, out var known) ? known.GetValueOrDefault(member) : null;

        internal bool HasMembers(string type) => members.ContainsKey(type);

        // The types that can supply the first argument, directly or by conversion. Empty admits all.
        // A converted type is left out when an overload of the same size takes it as it is, since that one runs.
        private static string Receivers(OpSignature signature, Op op)
        {
            if (signature.Parameters is not [var first, ..] || first.IsCallback) return "";
            if (first.Leaves.Any(leaf => leaf is "List" or "Tree" or "Function" || !IsType(leaf))) return "";
            var direct = op.Signatures.Where(s => s.Parameters.Length == signature.Parameters.Length)
                .SelectMany(s => s.Parameters[0].Leaves).SelectMany(Named).ToHashSet(StringComparer.Ordinal);
            return string.Join(' ', first.Leaves.SelectMany(leaf => Named(leaf)
                .Concat(SlgTypes.Names.Where(other => Conversions.Score(other, leaf) == 1 && !direct.Contains(other)))).Distinct());

            static string[] Named(string leaf) => leaf == "Geometry" ? Geometry.Split(' ') : [leaf];
        }
    }

    /// <summary>A name in a signature that stands for a concrete SLG type. Others are type variables.</summary>
    internal static bool IsType(string name) => Array.IndexOf(SlgTypes.Names, name) >= 0;

    [GeneratedRegex(@"\bItem\b")]
    private static partial Regex ItemType();

    internal sealed class Overload
    {
        private static readonly ConcurrentDictionary<string, FrozenSet<string>> Sets = new(StringComparer.Ordinal);
        private readonly OpSignature signature;
        private readonly string receivers;
        private readonly FrozenSet<string>? receiverSet;

        public string Signature => signature.Text;
        public string Name => signature.Name;
        public int Arity => signature.Parameters.Length;
        /// <summary>List levels the first argument must have, when the catalogue declares them.</summary>
        public int Rank { get; }
        public bool FollowsReceiver { get; }

        public Overload(string text, string receivers = "") : this(OpSignature.Parse(text), receivers) => Rank = 0;

        public Overload(OpSignature signature, string receivers)
        {
            this.signature = signature;
            this.receivers = receivers;
            // The first argument is both the overload discriminator and the pipe receiver.
            if (receivers.Contains(' ')) receiverSet = Sets.GetOrAdd(receivers, static all => all.Split(' ').ToFrozenSet(StringComparer.Ordinal));
            var first = signature.Parameters.FirstOrDefault();
            Rank = first?.Rank ?? 0;
            FollowsReceiver = signature.Result is "same type" || Name is "trim" or "reverse_curve" or "split_curve"
                || first?.Leaves is ["Geometry"] or ["Item"];
        }

        /// <summary>The same for the receivers that no newer overload takes, or null when none are left.</summary>
        internal Overload? Without(Overload[] newer)
        {
            string left = string.Join(' ', receivers.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(type => !Array.Exists(newer, o => o.Name == Name && o.Accepts(type))));
            return left.Length == 0 ? null : new(signature.Text, left);
        }

        public bool Accepts(string type) => type.Length == 0 || receivers.Length == 0
            || (receiverSet?.Contains(type) ?? type == receivers);

        public string Describe(bool pipe, string receiver)
        {
            string text = pipe ? signature.PipeText : signature.Text;
            if (receiver.Length == 0 || !FollowsReceiver) return text;
            if (Name is "trim" or "reverse_curve" or "split_curve" && receiver == "Line") text = text.Replace("→ Curve", "→ Line");
            if (signature.Parameters.FirstOrDefault()?.Leaves is ["Item"]) text = ItemType().Replace(text, receiver);
            return text.Replace("→ same type", "→ " + receiver).Replace("→ Geometry", "→ " + receiver);
        }
    }
}
