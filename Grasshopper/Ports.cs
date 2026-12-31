using GH_IO.Serialization;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Parameters;

namespace Slg;

internal record PortPlan(string[] Inputs, string[] Outputs, string[] KeptInputs, string[] KeptOutputs)
{
    public required Script Script { get; init; }
    public IReadOnlyDictionary<string, Name>? InputMoves { get; init; }
    public IReadOnlyDictionary<string, Name>? OutputMoves { get; init; }
    public string[] AllInputs => [.. Inputs, .. KeptInputs];
    public string[] AllOutputs => [.. Outputs, .. KeptOutputs];
}

public sealed partial class BlockComponent
{
    internal static readonly string[] HostNames = Geometry.Library(1).Keys.ToArray();
    private bool legacy;
    private IReadOnlyList<int> pipeLines = [];
    private readonly Dictionary<string, string> pipeTypes = new(StringComparer.Ordinal);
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

    // Resolve the entire permutation against the original names before recording undo.
    // An occupied destination is safe only if its socket is also moving in this edit.
    private static void ValidateMoves(Dictionary<string, Name> moves, IEnumerable<string> current,
        string[] requested, string side)
    {
        var originals = current.ToLookup(n => n, StringComparer.Ordinal);
        var destinations = moves.Values.Select(site => site.Id).ToHashSet(StringComparer.Ordinal);
        var retained = requested.Except(destinations).ToHashSet(StringComparer.Ordinal);
        foreach (var (old, site) in moves)
        {
            string at = $"Line {site.Line}, column {site.Column}";
            if (originals[old].Count() != 1)
                throw new FormatException($"{at}: Cannot rename '{old}'. Use the name of one existing {side}.");
            if (originals.Contains(site.Id) && !moves.ContainsKey(site.Id))
                throw new FormatException($"{at}: The {side} '{site.Id}' already exists. Rename it in the same edit or choose a free name.");
            if (retained.Contains(old))
                throw new FormatException($"{at}: Replace references to '{old}' with '{site.Id}' before renaming.");
        }
    }

    private PortPlan Plan(Script script)
    {
        CheckModuleInputs(script);
        var inputs = Discover(script);
        var outputs = script.OutputNames.ToArray();
        Dictionary<string, Name>? inputMoves = null, outputMoves = null;
        foreach (var port in script.DeclaredInputs)
            if (port.From is string old) (inputMoves ??= new(StringComparer.Ordinal)).Add(old, port.Site);
        foreach (var port in script.OutputRenames)
            (outputMoves ??= new(StringComparer.Ordinal)).Add(port.From, port.Site);
        if (inputMoves != null)
            ValidateMoves(inputMoves, DataInputs.Select(p => p.NickName), inputs, "input");
        if (outputMoves != null)
            ValidateMoves(outputMoves, Params.Output.Select(p => legacy ? "R" : p.NickName), outputs, "output");
        var occupied = DataInputs.Where(HasData).Select(p => p.NickName).ToArray();
        if (occupied.Distinct().Count() != occupied.Length || occupied.Contains("lib"))
            throw new FormatException("Rename duplicate or reserved legacy inputs before applying.");
        return new(inputs, outputs, occupied.Except(inputs).Where(n => inputMoves?.ContainsKey(n) != true).ToArray(),
            Params.Output.Where(p => p.Recipients.Count != 0)
                .Select(p => legacy ? "R" : p.NickName).Except(outputs)
                .Where(n => outputMoves?.ContainsKey(n) != true).ToArray())
            { Script = script, InputMoves = inputMoves, OutputMoves = outputMoves };
    }

    private void ApplySource(string text) => ApplySocketSource(text, null, false);

    private void ApplySocketSource(string text, string? accessName, bool asTree, InputWire? wire = null)
    {
        var plan = Plan(Script.Compile(text, module));
        if (!legacy && text == source && DataInputs.Select(p => p.NickName).SequenceEqual(plan.AllInputs)
            && Params.Output.Select(p => p.NickName).SequenceEqual(plan.AllOutputs)) return;

        RecordUndoEvent("Edit SLG");
        if (plan.InputMoves is { } inputMoves)
        {
            // Visit each physical socket exactly once. Looking up the next socket by
            // nickname after changing one would confuse cycles and overlapping chains.
            foreach (var param in DataInputs)
                if (inputMoves.TryGetValue(param.NickName, out var site)) param.NickName = site.Id;
            var movedTrees = treeInputs.Select(n => inputMoves.GetValueOrDefault(n)?.Id ?? n).ToArray();
            treeInputs.Clear();
            treeInputs.UnionWith(movedTrees);
        }
        if (legacy) Params.Output[0].NickName = "R";
        if (plan.OutputMoves is { } outputMoves)
            foreach (var param in Params.Output)
                if (outputMoves.TryGetValue(param.NickName, out var site)) param.NickName = site.Id;
        source = plan.Script.SavedSource;
        pipeLines = plan.Script.PipeOutputLines;
        pipeTypes.Clear();
        solveCache.Clear();
        compiled = null;
        // Reconcile reuses this validated socket by name. Both it and its wire
        // belong to the same undo snapshot and are ready before the first solve.
        if (wire != null) Params.RegisterInputParam(wire.Input, Params.Input.Count - 1);
        SetPorts(plan.AllInputs, plan.AllOutputs, false);
        // Finalize access before expiring the solution so the graph never
        // sees an intermediate value with the wrong shape.
        if (accessName != null)
        {
            if (asTree) treeInputs.Add(accessName);
            else treeInputs.Remove(accessName);
        }
        foreach (var port in plan.Script.DeclaredInputs)
            if (port.Type != null)
                DataInputs.First(p => p.NickName == port.Id).Description = $"SLG input • {port.Type}";
        wire?.Input.AddSource(wire.Source);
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
        if (Attributes is BlockAttributes panel) panel.LinkSockets();
        Params.OnParametersChanged();
        Attributes?.ExpireLayout();
    }

    private static Param_GenericObject NewSocket(string name, bool input) => new()
    {
        Name = name, NickName = name, Access = GH_ParamAccess.tree,
        Optional = input, Description = input ? "SLG input" : "SLG result"
    };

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
                param = NewSocket(name, input);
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
        solveCache.Clear();
        compiled = null;
        module = "";
        // GH restores parameter IDs, wires and persistent values by index.
        // Rebuild the saved layout first, even when lib is unavailable.
        bool automatic = reader.ItemExists("SlgAutomatic") && reader.GetBoolean("SlgAutomatic");
        pipeTypes.Clear();
        pipeLines = [];
        if (automatic && source.Contains("|>") && source.Contains("out"))
        {
            try { pipeLines = Script.Compile(source).PipeOutputLines; }
            catch (FormatException) { /* Keep the archived socket layout for an invalid draft. */ }
        }
        int inputs = automatic ? reader.GetInt32("SlgInputCount") : 3;
        int outputs = automatic ? reader.GetInt32("SlgOutputCount") : 1;
        string Name(string side, int i) => reader.FindChunk("param_" + side, i).GetString("NickName");
        SetPorts(Enumerable.Range(0, inputs).Select(i => Name("input", i)).ToArray(),
            automatic ? Enumerable.Range(0, outputs).Select(i => Name("output", i)).ToArray() : ["R"], !automatic, reader);
        bool ok = base.Read(reader);
        if (Attributes is BlockAttributes panel) panel.LinkSockets();
        OnPingDocument()?.DestroyAttributeCache();
        base.Hidden = true;
        Params.Input[^1].MutableNickName = false;
        return ok;
    }
}
