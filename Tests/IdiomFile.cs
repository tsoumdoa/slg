using System.Globalization;
using System.Runtime.CompilerServices;
using Xunit;

namespace Slg;

/// <summary>
/// Short scripts with their results, in Idioms/*.txt. They specify the language by example and
/// show how it is meant to be written. A blank line ends a script and its last line is one of:
/// <code>
/// => [1, 2]            the printed result
/// => error: whole      part of the error message
/// => native: Mesh      needs the Rhino kernel, so only names and the inferred type are checked
/// </code>
/// </summary>
public sealed record Idiom(string Source, string Expected, string Where)
{
    public override string ToString() => Where;

    public static TheoryData<Idiom> Load()
    {
        var all = new TheoryData<Idiom>();
        foreach (string file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Idioms"), "*.txt").Order(StringComparer.Ordinal))
        {
            var script = new List<string>();
            int number = 0;
            foreach (string line in File.ReadLines(file))
            {
                number++;
                if (line.StartsWith("##")) continue;
                if (!line.StartsWith("=>")) { if (line.Length > 0 || script.Count > 0) script.Add(line); continue; }
                all.Add(new Idiom(string.Join('\n', script).TrimEnd(), line[2..].Trim(), $"{Path.GetFileName(file)}:{number}"));
                script.Clear();
            }
            if (script.Any(l => l.Length > 0)) throw new FormatException($"{file} ends without a result line.");
        }
        return all;
    }

    public void Check(IReadOnlyDictionary<string, object>? library, Func<object, string?>? show = null)
    {
        var names = library?.Keys;
        if (Expected.StartsWith("error:", StringComparison.Ordinal))
        {
            var error = Assert.ThrowsAny<Exception>(() => { var bad = Script.Compile(Source); bad.CheckNames(names ?? []); bad.Run(library: library); });
            Assert.Contains(Expected[6..].Trim(), error.Message);
            return;
        }
        var script = Script.Compile(Source);
        script.CheckNames(names ?? []);
        Assert.Empty(script.InputNames(names));
        if (Expected.StartsWith("native:", StringComparison.Ordinal))
            Assert.Equal(Expected[7..].Trim(), Editing.InferOutputs(Source).GetValueOrDefault("R"));
        else
            Assert.Equal(Expected, Show(script.Run(library: library), show));
    }

    public static string Show(object value, Func<object, string?>? show = null) => value switch
    {
        double n => (Math.Round(n, 6) + 0.0).ToString("0.######", CultureInfo.InvariantCulture),
        bool flag => flag ? "true" : "false",
        string text => $"\"{text}\"",
        object[] items => "[" + string.Join(", ", items.Select(item => Show(item, show))) + "]",
        Tree tree => string.Join(" ", tree.Branches.Select(b => $"{{{b.Key}}} {Show(b.Value, show)}")),
        Delegate => "Function",
        _ => show?.Invoke(value) ?? value.ToString()!
    };
}
