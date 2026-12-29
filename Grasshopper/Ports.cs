using GH_IO.Serialization;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Parameters;

namespace Slg;

internal record PortPlan(string[] Inputs, string[] Outputs, string[] KeptInputs, string[] KeptOutputs)
{
    public required Script Script { get; init; }
    public string[] AllInputs => [.. Inputs, .. KeptInputs];
    public string[] AllOutputs => [.. Outputs, .. KeptOutputs];
}

public sealed partial class BlockComponent
{
    private static readonly string[] HostNames = Geometry.Library(1).Keys.ToArray();
    private bool legacy;
    private IEnumerable<IGH_Param> DataInputs => Params.Input.SkipLast(1);
    private static bool HasData(IGH_Param p) =>
        p.SourceCount > 0 || p is Param_GenericObject { PersistentDataCount: > 0 };

    private string[] Discover(Script script)
    {
        // A renamed v0.1 input can intentionally shadow a host constant such as x.
        var names = script.InputNames(HostNames, DataInputs.Where(p => !legacy || HasData(p)).Select(p => p.NickName));
        if (names.Contains("lib")) throw new FormatException("'lib' is reserved for the shared module.");
        return names.ToArray();
    }

    private void CheckModuleInputs(Script script)
    {
        foreach (var param in DataInputs)
            if (HasData(param) && script.ModuleExports.Contains(param.NickName))
                throw new InvalidOperationException($"Input '{param.NickName}' conflicts with lib. Rename the export or disconnect and clear the input.");
    }

    private PortPlan Plan(Script script)
    {
        CheckModuleInputs(script);
        var inputs = Discover(script);
        var outputs = script.OutputNames.ToArray();
        foreach (var port in script.DeclaredInputs)
        {
            if (port.From is not string old) continue;
            string at = $"Line {port.Site.Line}, column {port.Site.Column}";
            if (DataInputs.Count(p => p.NickName == old) != 1)
                throw new FormatException($"{at}: Cannot rename '{old}'. Use the name of one existing input.");
            if (DataInputs.Any(p => p.NickName == port.Id))
                throw new FormatException($"{at}: Input '{port.Id}' already exists. Choose a new name.");
            if (inputs.Contains(old))
                throw new FormatException($"{at}: Replace references to '{old}' with '{port.Id}' before renaming.");
        }
        foreach (var port in script.OutputRenames)
        {
            string at = $"Line {port.Site.Line}, column {port.Site.Column}";
            if (Params.Output.Count(p => (legacy ? "R" : p.NickName) == port.From) != 1)
                throw new FormatException($"{at}: Cannot rename '{port.From}'. Use the name of one existing output.");
            if (Params.Output.Any(p => (legacy ? "R" : p.NickName) == port.Id))
                throw new FormatException($"{at}: Output '{port.Id}' already exists. Choose a new name.");
        }
        var occupied = DataInputs.Where(HasData).Select(p => p.NickName).ToArray();
        if (occupied.Distinct().Count() != occupied.Length || occupied.Contains("lib"))
            throw new FormatException("Rename duplicate or reserved legacy inputs before applying.");
        return new(inputs, outputs, occupied.Except(inputs).Except(script.DeclaredInputs.Select(p => p.From).OfType<string>()).ToArray(),
            Params.Output.Where(p => p.Recipients.Count != 0)
                .Select(p => legacy ? "R" : p.NickName).Except(outputs)
                .Except(script.OutputRenames.Select(p => p.From)).ToArray()) { Script = script };
    }

    private void ApplySource(string text)
    {
        var plan = Plan(Script.Compile(text, module));
        if (!legacy && text == source && DataInputs.Select(p => p.NickName).SequenceEqual(plan.AllInputs)
            && Params.Output.Select(p => p.NickName).SequenceEqual(plan.AllOutputs)) return;

        RecordUndoEvent("Edit SLG");
        foreach (var port in plan.Script.DeclaredInputs)
        {
            if (port.From is not string old) continue;
            var param = DataInputs.Single(p => p.NickName == old);
            param.NickName = port.Id;
            if (treeInputs.Remove(old)) treeInputs.Add(port.Id);
        }
        if (legacy) Params.Output[0].NickName = "R";
        foreach (var port in plan.Script.OutputRenames)
            Params.Output.Single(p => p.NickName == port.From).NickName = port.Id;
        source = plan.Script.SavedSource;
        compiled = null;
        SetPorts(plan.AllInputs, plan.AllOutputs, false);
        foreach (var port in plan.Script.DeclaredInputs)
            if (port.Type != null)
                DataInputs.First(p => p.NickName == port.Id).Description = $"SLG input • {port.Type}";
        ExpireSolution(true);
    }

    // Match surviving sockets by name, then reorder the very same objects.
    // The module stays last and is never replaced.
    private void SetPorts(string[] inputs, string[] outputs, bool manual, GH_IReader? snapshot = null)
    {
        legacy = manual;
        treeInputs.IntersectWith(inputs);
        Reconcile(DataInputs.OrderByDescending(HasData).ToList(), inputs, true, snapshot);
        Reconcile(Params.Output.ToList(), outputs, false, snapshot);
        Params.OnParametersChanged();
        Attributes?.ExpireLayout();
    }

    private void Reconcile(List<IGH_Param> old, string[] names, bool input, GH_IReader? snapshot)
    {
        var ordered = new List<IGH_Param>();
        foreach (var name in names)
        {
            // An undo snapshot may predate a rename. Reusing by name here would
            // unregister the renamed socket, disconnecting its live recipients.
            var chunk = snapshot?.FindChunk(input ? "param_input" : "param_output", ordered.Count);
            var id = chunk?.ItemExists("InstanceGuid") == true ? chunk.GetGuid("InstanceGuid") : Guid.Empty;
            var param = id == Guid.Empty ? old.Find(p => p.NickName == name) : old.Find(p => p.InstanceGuid == id);
            if (param == null)
            {
                param = new Param_GenericObject
                {
                    Name = name, NickName = name, Access = GH_ParamAccess.tree,
                    Optional = input, Description = input ? "SLG input" : "SLG result"
                };
                if (input) Params.RegisterInputParam(param, Params.Input.Count - 1);
                else Params.RegisterOutputParam(param);
            }
            else old.Remove(param);
            if (!legacy)
            {
                param.Name = name;
                param.Description = input ? "SLG input" : "SLG result";
            }
            param.MutableNickName = legacy;
            ordered.Add(param);
        }
        foreach (var param in old)
        {
            if (input) Params.UnregisterInputParameter(param, true);
            else Params.UnregisterOutputParameter(param, true);
        }
        var list = input ? Params.Input : Params.Output;
        for (int i = 0; i < ordered.Count; i++) list[i] = ordered[i];
    }

    public override bool Write(GH_IWriter writer)
    {
        writer.SetString("SlgSource", source);
        writer.SetString("SlgTreeInputs", string.Join(",", treeInputs.Order(StringComparer.Ordinal)));
        writer.SetSingle("SlgWidth", codeWidth);
        writer.SetSingle("SlgHeight", codeHeight);
        writer.SetBoolean("SlgGeometryPreview", showGeometry);
        writer.SetBoolean("SlgCompact", compact);
        writer.SetBoolean("SlgAutomatic", !legacy);
        writer.SetInt32("SlgInputCount", Params.Input.Count - 1);
        writer.SetInt32("SlgOutputCount", Params.Output.Count);
        return base.Write(writer);
    }

    public override bool Read(GH_IReader reader)
    {
        reader.TryGetString("SlgSource", ref source);
        treeInputs.Clear();
        if (reader.ItemExists("SlgTreeInputs"))
            treeInputs.UnionWith(reader.GetString("SlgTreeInputs").Split(',', StringSplitOptions.RemoveEmptyEntries));
        codeWidth = reader.ItemExists("SlgWidth") ? reader.GetSingle("SlgWidth") : 0;
        codeHeight = reader.ItemExists("SlgHeight") ? reader.GetSingle("SlgHeight") : 0;
        if (!(codeWidth is >= 143 and <= 1800 && codeHeight >= 0)) codeWidth = codeHeight = 0;
        showGeometry = reader.ItemExists("SlgGeometryPreview") && reader.GetBoolean("SlgGeometryPreview");
        warningCaption = null;
        unused?.Clear();
        errorCaption = null;
        errorSite = null;
        preview = null;
        compact = reader.ItemExists("SlgCompact") && reader.GetBoolean("SlgCompact");
        compiled = null;
        module = "";
        // GH restores parameter IDs, wires and persistent values by index.
        // Rebuild the saved layout first, even when lib is unavailable.
        bool automatic = reader.ItemExists("SlgAutomatic") && reader.GetBoolean("SlgAutomatic");
        int inputs = automatic ? reader.GetInt32("SlgInputCount") : 3;
        int outputs = automatic ? reader.GetInt32("SlgOutputCount") : 1;
        string Name(string side, int i) => reader.FindChunk("param_" + side, i).GetString("NickName");
        SetPorts(Enumerable.Range(0, inputs).Select(i => Name("input", i)).ToArray(),
            automatic ? Enumerable.Range(0, outputs).Select(i => Name("output", i)).ToArray() : ["R"], !automatic, reader);
        bool ok = base.Read(reader);
        base.Hidden = true;
        Params.Input[^1].MutableNickName = false;
        return ok;
    }
}
