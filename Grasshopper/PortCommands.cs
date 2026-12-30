using Grasshopper.Kernel;

namespace Slg;

public sealed partial class BlockComponent
{
    // A menu can stay open while the document changes. Recheck the current
    // sockets and source before creating an undo entry or touching any wire.
    internal void ChangePort(bool input, string? oldName, string? newName, string expression = "0")
    {
        if (Locked) throw new InvalidOperationException("Unlock this block before editing sockets.");
        if (inline != null || interrupted?.Original == source)
            throw new InvalidOperationException("Run or cancel the draft before editing sockets.");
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

        // A previously connected, now unused socket has no declaration to
        // rewrite. Applying the unchanged script prunes detached sockets.
        if (newName == null)
        {
            var current = Plan(Script.Compile(source, module));
            if (!(input ? current.Inputs : current.Outputs).Contains(oldName))
            {
                ApplySource(source);
                return;
            }
            // Removing the last named result unwraps it to the default R.
            // Do not start feeding it to a previously unused recipient.
            if (!input && current.Outputs.Length == 1 && current.KeptOutputs.Contains("R"))
                throw new InvalidOperationException("Disconnect the unused R output before removing the last named output.");
        }

        string edited = PortEditing.Change(source, input, oldName, newName, expression, module);
        var plan = Plan(Script.Compile(edited, module));
        var active = input ? plan.Inputs : plan.Outputs;
        if (newName != null && !active.Contains(newName))
            throw new InvalidOperationException($"'{newName}' would not create an {side} socket. Choose another name.");
        if (oldName != null && active.Contains(oldName))
            throw new InvalidOperationException($"The script still uses {side} '{oldName}'. Edit its references first.");
        var moves = input ? plan.InputMoves : plan.OutputMoves;
        if (oldName != null && newName != null && moves?.GetValueOrDefault(oldName)?.Id != newName)
            throw new InvalidOperationException($"Cannot safely transfer {side} '{oldName}' to '{newName}'.");
        ApplySource(edited);
    }
}
