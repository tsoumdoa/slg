using System.Reflection;
using System.Text;
using System.Text.Json;
using Slg;

const string help = """
    SLG Core for .NET 8
      dotnet Slg.Cli.dll check  [script.slg|-] [--lib shared.slg]
      dotnet Slg.Cli.dll format [script.slg|-] [--check]
      dotnet Slg.Cli.dll run    [script.slg|-] [--lib shared.slg] [--inputs data.json]

    Omit the script or use - to read standard input. Only one stream may use -.
    check reports syntax and Core ports without running the script.
    format writes source to stdout. --check exits 1 for unformatted source.
    run reads a JSON object of socket values and prints a JSON object of results.
    Rhino geometry functions require the Grasshopper plug-in.
    """;

Console.InputEncoding = Console.OutputEncoding = new UTF8Encoding(false);
if (args is [] or ["--help"] or ["-h"])
{
    Console.WriteLine(help);
    return 0;
}
if (args is ["--version"])
{
    var core = typeof(Script).Assembly;
    var version = core.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
    Console.WriteLine(version?.Split('+')[0] ?? core.GetName().Version!.ToString(3));
    return 0;
}

var command = args[0];
string? file = null, lib = null, inputs = null;
bool verify = false;
for (int i = 1; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--lib" when command != "format" && lib == null && i + 1 < args.Length:
            lib = args[++i];
            break;
        case "--inputs" when command == "run" && inputs == null && i + 1 < args.Length:
            inputs = args[++i];
            break;
        case "--check" when command == "format" && !verify:
            verify = true;
            break;
        case var path when file == null && (path == "-" || !path.StartsWith('-')):
            file = path;
            break;
        default:
            Console.Error.WriteLine($"Invalid argument '{args[i]}'. Use --help for usage.");
            return 2;
    }
}
file ??= "-";
if (command is not ("run" or "format" or "check") || new[] { file, lib, inputs }.Count(x => x == "-") > 1)
{
    Console.Error.WriteLine(help);
    return 2;
}

long outputBudget = ExpansionBudget.Limit;
try
{
    string source = Read(file);
    if (command == "format")
    {
        var formatted = Editing.Format(source);
        if (verify && formatted != source.Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd('\n'))
            throw new FormatException("Formatting differs. Run format without --check to see the result.");
        if (!verify) Console.Write(formatted + "\n");
        return 0;
    }

    var script = Script.Compile(source, lib == null ? null : Read(lib));
    var sockets = script.InputNames();
    if (command == "check")
    {
        script.CheckNames();
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            inputs = sockets, outputs = script.OutputNames, exports = script.ModuleExports.Order(StringComparer.Ordinal)
        }));
        return 0;
    }

    var values = new Dictionary<string, object>();
    if (inputs != null)
    {
        using var json = JsonDocument.Parse(Read(inputs));
        if (json.RootElement.ValueKind != JsonValueKind.Object)
            throw new FormatException("Expected a JSON object of SLG input names and values.");
        foreach (var field in json.RootElement.EnumerateObject())
        {
            if (!sockets.Contains(field.Name)) throw new FormatException($"Unknown input '{field.Name}'.");
            if (!values.TryAdd(field.Name, Decode(field.Value))) throw new FormatException($"Duplicate input '{field.Name}'.");
        }
    }
    foreach (string socket in sockets) values.TryAdd(socket, new MissingInput(socket));
    var results = script.RunOutputs(values);
    // Validate the whole response before stdout receives any part of it.
    var response = results.ToDictionary(pair => pair.Key, pair => Encode(pair.Value));
    Console.WriteLine(JsonSerializer.Serialize(response, new JsonSerializerOptions { MaxDepth = 256 }));
    return 0;
}
catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or
    InvalidOperationException or JsonException or ArgumentException or ArithmeticException or NotSupportedException)
{
    Console.Error.WriteLine($"{(file == "-" ? "stdin" : file)}: {e.Message}");
    return 1;
}

static string Read(string path) => path == "-" ? Console.In.ReadToEnd() : File.ReadAllText(path);

static object Decode(JsonElement value) => value.ValueKind switch
{
    JsonValueKind.String => value.GetString()!,
    JsonValueKind.True or JsonValueKind.False => value.GetBoolean(),
    JsonValueKind.Number when double.IsFinite(value.GetDouble()) => value.GetDouble(),
    JsonValueKind.Array => value.EnumerateArray().Select(Decode).ToArray(),
    JsonValueKind.Object when value.EnumerateObject().Count() == 1 &&
        value.TryGetProperty("$tree", out var branches) && branches.ValueKind == JsonValueKind.Object =>
        new Tree(branches.EnumerateObject().Select(b => KeyValuePair.Create(b.Name,
            Decode(b.Value) as object[] ?? throw new FormatException($"Expected an array at branch '{b.Name}'.")))),
    _ => throw new FormatException("Use finite numbers, text, booleans, arrays or a $tree object.")
};

object Encode(object value, int depth = 0)
{
    if (depth > 128 || --outputBudget < 0) throw new InvalidOperationException("JSON output too large or deeply nested.");
    return value switch
    {
        Delegate => throw new InvalidOperationException("Call the function before returning it."),
        double n when !double.IsFinite(n) => throw new InvalidOperationException("JSON requires finite numbers."),
        object[] list => Array.ConvertAll(list, x => Encode(x, depth + 1)),
        Tree tree => new Dictionary<string, object>
        {
            ["$tree"] = tree.Branches.ToDictionary(b => b.Key, b => Encode(b.Value, depth + 1))
        },
        _ => value
    };
}
