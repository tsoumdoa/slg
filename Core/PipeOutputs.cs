namespace Slg;

// Token indices are also used by socket edits. An empty pair gets a stable
// explicit label when the script is applied to the component.
internal sealed record PipeOutput(int Pipe, int Close, Name Label, int InsertAt, Expr Value, Name Reference);

public sealed partial class Parser
{
    private List<PipeOutput>? pipes;
    private HashSet<string>? pipeNames;
    private List<OutputRename>? pipeRenames;

    // Lower each tap to a private binding shared by the output and the rest
    // of the pipe. This keeps evaluation, caching and inference single-pass.
    private Expr ReadResult(bool customOut)
    {
        Expr last;
        while (true)
        {
            last = Expression(1, customOut ? Tail.None : Tail.Output);
            if (pipes == null) return last;
            if (!ReferenceEquals(last, pipes[^1].Reference) || Current.Text == "") break;
            if (!Take(";") && Current.Line == tokens[index - 1].Line) break;
            if (Current.Text == "") break;
        }
        var labels = pipes.Select(p => p.Label.Id).ToList();
        var values = pipes.Select(p => (Expr)p.Reference).ToList();
        var sites = declarations == null ? null : pipes.Select(p => p.Label).ToList();
        if (!ReferenceEquals(last, pipes[^1].Reference))
        {
            if (!pipeNames!.Add("R")) throw Error(tokens[resultStart], "Duplicate output 'R'. Name the final result with |> out(name)");
            labels.Add("R");
            values.Add(last);
            sites?.Add(new Name("R"));
        }
        ValidateOutputRenames(pipeNames!, pipeRenames);
        var outputs = new Outputs(labels.ToArray(), values.ToArray())
        {
            Pipes = pipes.ToArray(), Renames = pipeRenames == null ? [] : pipeRenames.AsReadOnly()
        };
        declarations?.Add(outputs, sites!.ToArray());
        Expr result = outputs;
        for (int i = pipes.Count - 1; i >= 0; i--)
            result = new Let(pipes[i].Reference.Id, pipes[i].Value, result);
        return result;
    }

    private Name ReadPipeOutput(Expr value)
    {
        pipes ??= [];
        pipeNames ??= new(StringComparer.Ordinal);
        int pipe = index - 1;
        index += 2; // out(
        var site = Current;
        bool auto = site.Text == ")";
        string label = auto ? SuggestedLabel(value) : ReadName();
        if (!pipeNames.Add(label)) throw Error(site, $"Duplicate output '{label}'");
        var name = Located(site, label);
        var start = Current;
        if (Take("from"))
        {
            var old = Current;
            var from = ReadName();
            pipeRenames ??= [];
            if (old.Line != start.Line || from == label || pipeRenames.Any(r => r.From == from))
                throw Error(old, $"Invalid or repeated output rename from '{from}'");
            pipeRenames.Add(new OutputRename(name, from) { Start = start.Position, End = old.Position + from.Length });
        }
        Expect(")");
        var reference = new Name($"$out{pipes.Count}");
        pipes.Add(new(pipe, index - 1, name, auto ? site.Position : -1, value, reference));
        return reference;
    }

    private string SuggestedLabel(Expr value)
    {
        while (value is Let let) value = let.Body;
        string stem = value switch
        {
            Call { Target: Name { Id: "move" } } => "moved",
            Call { Target: Name op } => op.Id.TrimStart('.'),
            Name n when n.Id.StartsWith('$') => "result",
            Name n => n.Id.TrimStart(':'),
            _ => "result"
        };
        if (!Identifier(stem)) stem = "result";
        string label = stem;
        for (int i = 2; pipeNames!.Contains(label); i++) label = $"{stem}_{i}";
        return label;
    }
}

public static partial class Editing
{
    // Parse only a prefix that actually requests an output. The parser picks
    // the same name for Tab completion and for a hand-written empty out().
    private static string? PipeOutputSuggestion(string left)
    {
        try
        {
            var node = Parser.Parse(left + "out()");
            if (node is InputBlock input) node = input.Body;
            while (node is Let let) node = let.Body;
            return node is Outputs { Pipes.Length: > 0 } outputs ? $"out({outputs.Labels[^1]})" : null;
        }
        catch (FormatException) { return null; }
    }
}
