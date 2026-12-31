using Grasshopper.Kernel;

namespace Slg;

public sealed partial class BlockComponent
{
    internal void ChangePort(bool input, string? oldName, string? newName, string expression = "0") =>
        ChangeSocket(input, oldName, newName, expression, null);

    internal void InsertPort(bool input, int index, string name, string expression) =>
        ChangeSocket(input, null, name, expression, index);

    internal void SetInputGuard(string name, string? guard)
    {
        RequireSocketEdit();
        if (name == "lib") throw new InvalidOperationException("'lib' is reserved for the shared module.");
        var current = Plan(Script.Compile(source, module));
        RequireSocketOrder(true, current.Inputs);
        if (!current.Inputs.Contains(name) || DataInputs.Count(p => p.NickName == name) != 1)
            throw new InvalidOperationException($"Expected one active input named '{name}'. Reopen the socket menu.");
        string edited = PortEditing.SetGuard(source, name, guard, current.Inputs, module);
        var next = Plan(Script.Compile(edited, module));
        if (!next.Inputs.SequenceEqual(current.Inputs) || !next.Outputs.SequenceEqual(current.Outputs) ||
            next.InputMoves != null || next.OutputMoves != null)
            throw new InvalidOperationException("Changing this type would also change sockets. Edit the input declaration in code.");
        ApplySource(edited);
    }

    // A menu can stay open while the document changes. Recheck the current
    // sockets and source before creating an undo entry or touching any wire.
    private void RequireSocketEdit()
    {
        if (Locked) throw new InvalidOperationException("Unlock this block before editing sockets.");
        if (inline != null || interrupted?.Original == source)
            throw new InvalidOperationException("Run or cancel the draft before editing sockets.");
    }

    private void RequireSocketOrder(bool input, string[] active)
    {
        IEnumerable<IGH_Param> ports = input ? DataInputs : Params.Output;
        if (!ports.Take(active.Length).Select(p => !input && legacy ? "R" : p.NickName).SequenceEqual(active))
            throw new InvalidOperationException("The source and sockets differ. Run the block and reopen the socket menu.");
    }

    private void ChangeSocket(bool input, string? oldName, string? newName, string expression, int? insertAt,
        bool asTree = false, InputWire? wire = null)
    {
        RequireSocketEdit();
        if (oldName == null && newName == null)
            throw new ArgumentException("Specify a socket to add, rename or remove.");
        if (input && (oldName == "lib" || newName == "lib"))
            throw new InvalidOperationException("'lib' is reserved for the shared module.");

        string side = input ? "input" : "output";
        IEnumerable<IGH_Param> sockets = input ? DataInputs : Params.Output;
        string Label(IGH_Param p) => !input && legacy ? "R" : p.NickName;
        if (oldName != null)
        {
            var matches = sockets.Where(p => Label(p) == oldName).ToArray();
            if (matches.Length != 1)
                throw new InvalidOperationException($"Expected one {side} named '{oldName}'. Reopen the socket menu.");
            if (oldName == newName) return;
            var port = matches[0];
            if (newName == null && (HasData(port) || port.HasProxySources || port.Recipients.Count > 0))
                throw new InvalidOperationException($"Disconnect the wires and clear stored data before removing {side} '{oldName}'.");
        }
        if (newName != null && sockets.Any(p => Label(p) == newName))
            throw new InvalidOperationException($"The {side} '{newName}' already exists. Choose another name.");

        var current = Plan(Script.Compile(source, module));
        string[] original = input ? current.Inputs : current.Outputs;
        if (insertAt < 0 || insertAt > original.Length)
            throw new InvalidOperationException($"This {side} position is no longer available. Reopen the socket menu.");

        // A previously connected, now unused socket has no declaration to
        // rewrite. Applying the unchanged script prunes detached sockets.
        if (newName == null)
        {
            if (!original.Contains(oldName))
            {
                ApplySource(source);
                return;
            }
            // Removing the last named result unwraps it to the default R.
            // Do not start feeding it to a previously unused recipient.
            if (!input && current.Outputs.Length == 1 && current.KeptOutputs.Contains("R"))
                throw new InvalidOperationException("Disconnect the unused R output before removing the last named output.");
        }

        RequireSocketOrder(input, original);
        int slot = oldName == null ? insertAt ?? original.Length : Array.IndexOf(original, oldName);
        if (slot < 0)
            throw new InvalidOperationException($"The {side} '{oldName}' is unused. Restore it in the code before renaming.");
        string edited = PortEditing.Change(source, input, oldName, newName, expression, module,
            oldName == null || input && newName != null ? slot : -1, current.Inputs);
        var plan = Plan(Script.Compile(edited, module));
        var active = input ? plan.Inputs : plan.Outputs;
        if (newName != null && !active.Contains(newName))
            throw new InvalidOperationException($"'{newName}' would not create an {side} socket. Choose another name.");
        if (oldName != null && active.Contains(oldName))
            throw new InvalidOperationException($"The script still uses {side} '{oldName}'. Edit its references first.");
        var moves = input ? plan.InputMoves : plan.OutputMoves;
        if (oldName != null && newName != null && moves?.GetValueOrDefault(oldName)?.Id != newName)
            throw new InvalidOperationException($"Cannot safely transfer {side} '{oldName}' to '{newName}'.");
        if (newName != null)
        {
            var expected = original.ToList();
            if (oldName == null) expected.Insert(slot, newName);
            else expected[slot] = newName;
            if (!active.SequenceEqual(expected))
                throw new InvalidOperationException($"The {side} order would change. Review the socket declarations in code.");
        }
        ApplySocketSource(edited, input && oldName == null ? newName : null, asTree, wire);
    }
}
