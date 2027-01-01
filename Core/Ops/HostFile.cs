using System.Text;

namespace Slg;

/// <summary>The operations of the Grasshopper plug-in as text, for tools that run without it. A geometry test
/// writes Host.txt again whenever the declarations change.</summary>
internal static class HostFile
{
    private const string Except = "  except ";
    private const string Break = " \u23ce ";

    internal static string Write(IEnumerable<Op> ops)
    {
        var text = new StringBuilder("Written by GeometryTests from Grasshopper/Ops. Do not edit.\n");
        foreach (string line in Conversions.Describe()) text.Append(line).Append('\n');
        foreach (var op in Catalog.Combine([.. ops]).OrderBy(op => op.Name, StringComparer.Ordinal))
        {
            text.Append('\n').Append(op.Name).Append('\n')
                .Append("  ").Append(op.Help).Append('\n')
                .Append("  ").Append(op.Example.Replace("\n", Break)).Append('\n');
            if (op.Except.Length > 0) text.Append(Except).Append(op.Except).Append('\n');
            foreach (var s in op.Signatures) text.Append("  ").Append(s.Text[op.Name.Length..]).Append('\n');
        }
        return text.ToString();
    }

    internal static Op[] Read()
    {
        using var stream = typeof(HostFile).Assembly.GetManifestResourceStream("Slg.Host.txt")!;
        string text = new StreamReader(stream).ReadToEnd().ReplaceLineEndings("\n");
        var blocks = text.Split("\n\n", StringSplitOptions.RemoveEmptyEntries);
        foreach (string line in blocks[0].Split('\n')) Conversions.Learn(line);
        return blocks.Skip(1).Select(block =>
        {
            var lines = block.TrimEnd().Split('\n');
            string except = lines[3].StartsWith(Except, StringComparison.Ordinal) ? lines[3][Except.Length..] : "";
            return new Op(lines[0], lines[1].Trim(), lines[2].Trim().Replace(Break, "\n"), (Raw)(_ => throw NotLoaded(lines[0])))
                { Except = except, Shows = lines[(except.Length > 0 ? 4 : 3)..].Select(s => s.Trim()).ToArray(), IsDescribed = true };
        }).ToArray();
    }

    private static InvalidOperationException NotLoaded(string name) => new($"{name} needs the Grasshopper plug-in.");
}
