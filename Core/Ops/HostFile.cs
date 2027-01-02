using System.Text;

namespace Slg;

/// <summary>The operations of the Grasshopper plug-in and the types that convert, as text for tools that run
/// without it. A geometry test writes Host.txt again whenever the declarations change.</summary>
internal static class HostFile
{
    private const string Break = " \u23ce ";

    internal static string Write(IEnumerable<Op> ops)
    {
        var text = new StringBuilder("Written by GeometryTests from Grasshopper/Ops. Do not edit.\n\ntypes\n");
        foreach (var (name, others) in Conversions.All) text.Append("  ").Append(name).Append(": ").AppendJoin(' ', others).Append('\n');
        foreach (var op in Catalog.Combine([.. ops]).OrderBy(op => op.Name, StringComparer.Ordinal))
        {
            text.Append('\n').Append(op.Name).Append('\n')
                .Append("  ").Append(op.Help.Replace("\n", Break)).Append('\n')
                .Append("  ").Append(op.Example.Replace("\n", Break)).Append('\n');
            foreach (var s in op.Signatures) text.Append("  ").Append(s.Text[op.Name.Length..]).Append('\n');
        }
        return text.ToString();
    }

    internal static Op[] Read()
    {
        using var stream = typeof(HostFile).Assembly.GetManifestResourceStream("Slg.Host.txt")!;
        return Read(new StreamReader(stream).ReadToEnd().ReplaceLineEndings("\n"));
    }

    internal static Op[] Read(string text)
    {
        var blocks = Array.ConvertAll(text.Split("\n\n", StringSplitOptions.RemoveEmptyEntries), block => block.TrimEnd().Split('\n'));
        foreach (string line in blocks[1].Skip(1))
            if (line.Split(": ") is [var name, var others]) Conversions.Accept(name.Trim(), others.Split(' '));
        return Array.ConvertAll(blocks[2..], lines =>
        {
            return new Op(lines[0], lines[1].Trim().Replace(Break, "\n"), lines[2].Trim().Replace(Break, "\n"), (Raw)(_ => throw NotLoaded(lines[0])))
                { Shows = lines[3..].Select(s => s.Trim()).ToArray(), IsDescribed = true };
        });
    }

    private static InvalidOperationException NotLoaded(string name) => new($"{name} needs the Grasshopper plug-in.");
}
