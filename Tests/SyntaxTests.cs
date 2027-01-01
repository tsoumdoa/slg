using Xunit;

namespace Slg;

/// <summary>What the scripts in Idioms/syntax.txt cannot show: inputs, caching, limits and the editor.</summary>
public class SyntaxTests
{
    private static Dictionary<string, object> Inputs(params (string Name, object Value)[] values) =>
        values.ToDictionary(v => v.Name, v => v.Value);

    [Fact]
    public void DefaultsFillInputsThatHaveNoData()
    {
        var script = Script.Compile("in { width: Number = 3000, label: Text = \"A\", angle = 0.5pi }\n$\"{label}{width}\"");
        Assert.Equal(["width", "label", "angle"], script.InputNames());
        Assert.Equal("A3000", script.Run());
        Assert.Equal("A3000", script.Run(Inputs(("width", new MissingInput("width")))));
        Assert.Equal("B5", script.Run(Inputs(("width", 5d), ("label", "B"))));
        var cache = new SolveCache();
        Assert.Equal("A3000", script.RunCached(cache: cache)["R"]);
        Assert.Equal("A7", script.RunCached(Inputs(("width", 7d)), cache: cache)["R"]);
        Assert.Equal("A3000", script.RunCached(cache: cache)["R"]);
    }

    [Theory]
    [InlineData("in { a = 1, b = a }\nb", "The default of 'b' must be a fixed value")]
    [InlineData("in { b = sin(1) }\nb", "The default of 'b' must be a fixed value")]
    [InlineData("in { b = }\nb", "Expected a value for 'b'")]
    [InlineData("in { b: Number = \"a\" }\nb", "Input 'b'{0}[0] expects Number, received Text")]
    public void DefaultsAreFixedValues(string source, string message) =>
        Assert.Contains(message, Assert.ThrowsAny<Exception>(() => Script.Compile(source).Run()).Message);

    [Fact]
    public void SocketEditsKeepDefaults()
    {
        const string source = "in { width: Number = 3000, label: Text = \"A\" }\n$\"{label}{width}\"";
        string renamed = PortEditing.Change(source, true, "width", "w");
        Assert.Equal("in { w: Number from width = 3000, label: Text = \"A\" }\n$\"{label}{w}\"", renamed);
        Assert.Equal("in { w: Number = 3000, label: Text = \"A\" }\n$\"{label}{w}\"", Script.Compile(renamed).SavedSource);
        Assert.Equal("in { width: Number = 3000, label: Text = \"A\", depth }\n$\"{label}{width}\"",
            PortEditing.Change(source, true, null, "depth"));
    }

    [Theory]
    [InlineData("0 < w <= 10", "0 < v <= 10")]
    [InlineData("0 < w * 2 <= w", "0 < v * 2 <= v")]
    [InlineData("$\"a {w:0.0} {[w, w][0]}\"", "$\"a {v:0.0} {[v, v][0]}\"")]
    [InlineData("w |> [_, _^w]", "v |> [_, _^v]")]
    [InlineData("if w > 1 then w else -w", "if v > 1 then v else -v")]
    [InlineData("xs = 0..w by w\nxs[w..]", "xs = 0..v by v\nxs[v..]")]
    [InlineData("[a, b] = [w, 2]\n[..[a], w]", "[a, b] = [v, 2]\n[..[a], v]")]
    [InlineData("f = n -> if n < w then n else f(n - w)\ntry(f(w), w)", "f = n -> if n < v then n else f(n - v)\ntry(f(v), v)")]
    [InlineData("[[1]] |> sort_by(len(w))", "[[1]] |> sort_by(len(v))")]
    public void RenamingASocketReachesEveryForm(string source, string expected)
    {
        Assert.Equal(["w"], Script.Compile(source).InputNames());
        Assert.Equal("in { v from w }\n" + expected, PortEditing.Change(source, true, "w", "v"));
    }

    [Theory]
    [InlineData("n -> if n < 1 then 0 else n + f(n - 1)")]
    [InlineData("n -> if n < 1 then 0 else [n] |> map(m -> f(m - 1)) |> sum() |> _ + n")]
    public void RecursionRunsOnASmallStack(string body)
    {
        var script = Script.Compile($"f = {body}\nf(n)");
        object? result = null;
        string? error = null;
        // The thread of a host such as Rhino can have as little as 1 MB.
        var thread = new Thread(() =>
        {
            result = script.Run(Inputs(("n", 150d)));
            error = Assert.ThrowsAny<InvalidOperationException>(() => script.Run(Inputs(("n", 1e6)))).Message;
        }, 1 << 20);
        thread.Start();
        thread.Join();
        Assert.Equal(150d * 151 / 2, result);
        Assert.Contains("nesting limit exceeded", error);
    }

    [Fact]
    public void RecursiveFunctionsAreCachedLikeOthers()
    {
        var script = Script.Compile("""
            f = n -> if n < 1 then k else f(n - 1) + 1
            total = range(1000) |> map(i -> f(3)) |> sum()
            total
            """);
        var cache = new SolveCache();
        Assert.Equal(5000d, script.RunCached(Inputs(("k", 2d)), cache: cache)["R"]);
        Assert.Equal(5000d, script.RunCached(Inputs(("k", 2d)), cache: cache)["R"]);
        Assert.True(cache.Hits > 0);
        Assert.Equal(6000d, script.RunCached(Inputs(("k", 3d)), cache: cache)["R"]);
    }

    [Fact]
    public void ModulesUseTheNewForms()
    {
        const string library = "[a, b] = [1, 2]\nfact = n -> if n < 2 then a else n * fact(n - 1)\nbetween = x -> 0 < x + 1 < b";
        Assert.Equal(["a", "b", "between", "fact"], Script.Compile("1", library).ModuleExports.Order());
        Assert.Equal(new object[] { 24d, true }, Script.Compile("[fact(4), between(0)]", library).Run());
    }

    [Theory]
    [InlineData("0..3", "Number")]
    [InlineData("\"abc\"[1]", "Text")]
    [InlineData("$\"{1}\"", "Text")]
    [InlineData("#fff", "Color")]
    [InlineData("f = n -> if n < 2 then 1 else n * f(n - 1)\nf(3)", "Number")]
    [InlineData("f = n -> f(n)\nf(3)", null)]
    [InlineData("zip([1], [2]) |> map((a, b) -> a + b)", "Number")]
    [InlineData("[a, b] = [\"x\", \"y\"]\na", "Text")]
    [InlineData("in { label = \"A\" }\nlabel", "Text")]
    [InlineData("try(number(\"x\"), 0)", "Number")]
    [InlineData("if [true, false] then 1 else 2", "Number")]
    [InlineData("2^[1, 2]", "Number")]
    [InlineData("3 |> _ * 2", "Number")]
    public void TypesAreInferred(string source, string? type) =>
        Assert.Equal(type, Editing.InferOutputs(source).GetValueOrDefault("R"));

    // The editor analyzes the text up to the caret, so each of these is a draft that someone typed.
    private static readonly Dictionary<string, string> Types = new() { ["pts"] = "List<Point>", ["line"] = "Line", ["w"] = "Number" };

    [Theory]
    [InlineData("pts |> sort_by(.")]
    [InlineData("pts |> sort_by(-.")]
    [InlineData("pts |> filter(.x > 1 and .")]
    [InlineData("pts |> map((.x, .")]
    [InlineData("pts |> _[0].")]
    [InlineData("pts |> [_, _[0].")]
    [InlineData("pts[0].")]
    [InlineData("pts[1..3][0].")]
    [InlineData("[..pts, pts[0].")]
    [InlineData("$\"{w} and {line.start.")]
    [InlineData("$\"{\"a\"}{pts[0].")]
    [InlineData("if w > 1 then line.start.")]
    [InlineData("if pts[0].")]
    [InlineData("if w > 1 then 2 else line.start.")]
    [InlineData("[a, b] = [line.start, line.end]\nb.")]
    [InlineData("f = n -> line.start\nf(1).")]
    [InlineData("0 < w < pts[0].")]
    [InlineData("w^line.start.")]
    [InlineData("0..line.start.")]
    [InlineData("try(line.start.")]
    [InlineData("zip(pts, pts) |> map((a, b) -> b.")]
    public void MembersAreOfferedInEveryForm(string prefix)
    {
        string[] found = Editing.CompleteWithReceiver(prefix, null, Types, out string receiver);
        Assert.Equal("Point", receiver);
        Assert.Contains(found, item => item.StartsWith("x "));
    }

    [Theory]
    [InlineData("width = 3\n0..wi", "width")]
    [InlineData("width = 3\n0..", "width")]
    [InlineData("width = 3\n[1, 2][wi", "width")]
    [InlineData("width = 3\n$\"{wi", "width")]
    [InlineData("width = 3\nif wi", "width")]
    [InlineData("width = 3\nif width > 1 then wi", "width")]
    [InlineData("width = 3\nif width > 1 th", "then")]
    [InlineData("width = 3\nif width > 1 then 2 el", "else")]
    [InlineData("width = 3\n0..width b", "by")]
    [InlineData("[width, b] = [1, 2]\n(wi", "width")]
    [InlineData("in { width = 3 }\nwi", "width")]
    [InlineData("width = n -> wi", "width(n)")]
    [InlineData("1 |> tr", "try(fallback: Number)")]
    public void NamesAreOfferedInEveryForm(string prefix, string expected) =>
        Assert.Contains(Editing.Complete(prefix), item => item == expected || item.StartsWith(expected + " "));

    [Theory]
    [InlineData("$\"{max(")]
    [InlineData("if max(")]
    [InlineData("[1, 2][max(")]
    [InlineData("0..max(")]
    [InlineData("3 |> [_, max(")]
    public void SignaturesShowInEveryForm(string prefix) => Assert.Contains("max(", Editing.Signature(prefix));

    public static TheoryData<Idiom> Idioms() => Idiom.Load();

    // Typing never throws anything but the located errors that the editor shows.
    [Theory]
    [MemberData(nameof(Idioms), DisableDiscoveryEnumeration = true)]
    public void EveryPrefixIsAValidDraft(Idiom idiom) => CheckPrefixes(idiom.Source);

    [Theory]
    [InlineData("pts |> sort_by(-.z) |> map((.x, .y + 1, distance(.start, (0, 0)))) |> out(a)\nbox |> .corners |> out(b)")]
    [InlineData("in { width: Number = 3m, at = (0, 0), c = #f80 }\nplane |> plane.x |> -60mm |> :Z |> 2")]
    [InlineData("out { a: $\"{0..3:0.0} {{}} {$\"{1}\"}\", b from c: if x > 1 then { } else [..1] }")]
    public void UnfinishedGeometryIsAValidDraft(string source) => CheckPrefixes(source);

    private static void CheckPrefixes(string source)
    {
        for (int length = 0; length <= source.Length; length++)
        {
            string draft = source[..length];
            Editing.Complete(draft);
            Editing.Signature(draft);
            Editing.ReceiverType(draft);
            try
            {
                var script = Editing.AnalyzeDraft(draft, null, null, out var hints, out _);
                script.InputNames();
                Assert.All(hints, hint => Assert.InRange(hint.Start + hint.Length, 1, draft.Length));
                Editing.Format(draft);
                script.CheckNames();
            }
            catch (FormatException error) { Assert.Matches(@"Line \d+, column \d+", error.Message); }
        }
    }

    [Theory]
    [MemberData(nameof(Idioms), DisableDiscoveryEnumeration = true)]
    public void EveryIdiomIsFormatted(Idiom idiom)
    {
        if (idiom.Expected.StartsWith("error:")) return;
        string formatted = Editing.Format(idiom.Source);
        Assert.Equal(formatted, Editing.Format(formatted));
        Assert.Equal(Tree(Parser.Parse(idiom.Source)), Tree(Parser.Parse(formatted)));
    }

    // The tree without the positions.
    private static string Tree(Expr expr) => expr switch
    {
        Text text => $"\"{text.Value}\"",
        Number number => $"{number.Value:R}{number.Unit}",
        Name name => name.Id,
        Items items => $"[{string.Join(" ", items.Values.Select(Tree))}]",
        Let let => $"(let {let.Id}{(let.Recursive ? "*" : "")} {Tree(let.Value)} {Tree(let.Body)})",
        Lambda lambda => $"(fn {string.Join(" ", lambda.Parameters.Select((p, i) => p + ":" + lambda.Types[i] + (lambda.Defaults[i] is Expr value ? "=" + Tree(value) : "")))} {Tree(lambda.Body)})",
        Call call => $"({(call.IsPipe ? "|" : "")}{Tree(call.Target)} {string.Join(" ", call.Args.Select(Tree))})",
        Outputs outputs => $"(out {string.Join(" ", outputs.Labels.Zip(outputs.Values, (label, value) => label + ":" + Tree(value)))})",
        InputBlock inputs => $"(in {string.Join(" ", inputs.Ports.Select(p => $"{p.Id}:{p.Type}:{p.From}={(p.Default == null ? "" : Tree(p.Default))}"))} {Tree(inputs.Body)})",
        _ => throw new NotSupportedException(expr.GetType().Name)
    };

    // Random programs, written with random spaces and line breaks.
    private sealed class Writer(Random random)
    {
        private int depth;

        private string Pick(params string[] choices) => choices[random.Next(choices.Length)];
        private string Gap() => Pick("", " ", "  ");
        private string Break() => Pick("", " ", "\n", " // note\n");

        public string Program()
        {
            string[] lines = Enumerable.Range(0, random.Next(4)).Select(i => random.Next(4) switch
            {
                0 => $"[a{i}, _, b{i}]{Gap()}={Gap()}{Value()}",
                1 => $"f{i} = (p, q{Gap()}: Number = {Number()}) -> {{{Break()}r = {Value()}{Pick("; ", "\n")}{Value()}{Break()}}}",
                2 => $"f{i} = n -> if n < 1 then 0 else f{i}(n{Gap()}-{Gap()}1)",
                _ => $"v{i}{Gap()}={Gap()}{Value()}"
            }).ToArray();
            string inputs = random.Next(4) == 0 ? $"in {{ k: Number = {Number()},{Gap()}t = \"A\" }}\n" : "";
            string result = random.Next(3) switch
            {
                0 => $"out {{{Break()}a: {Value()},{Break()}b{Gap()}:{Gap()}{Value()} }}",
                1 => $"{Operand()}{Break()}|> out(a)",
                _ => Value()
            };
            return inputs + string.Concat(lines.Select(line => line + Pick("\n", ";\n", "\n\n"))) + result;
        }

        private string Number() => Pick("0", "12", "1_000", "2.5", ".5", "3.", "2pi", "4mm", "1e3", "0.5turn");

        private string Value()
        {
            if (depth > 5) return Operand();
            depth++;
            string value = random.Next(9) switch
            {
                0 => $"{Operand()}{Gap()}{Pick("+", "-", "*", "/", "^", "==", "%")}{Break()}{Operand()}",
                1 => $"{Operand()} {Pick("and", "or")} not {Operand()}",
                2 => $"{Number()}{Gap()}<{Gap()}{Operand()}{Gap()}<={Gap()}{Operand()}",
                3 => $"{Operand()}{Gap()}..{Gap()}{Operand()}{Pick("", " by " + Operand())}",
                4 => $"if {Value()}{Pick(" ", "\n")}then {Value()}{Pick(" ", "\n")}else {Value()}",
                5 => $"{Operand()}{Break()}|> {Pick($"map({Member()})", $"[_, _{Gap()}*{Gap()}{Number()}]", "_[0]", ".center", "map(_ -> _ + 1)", "sum()", "len")}",
                6 => $"x{Gap()}->{Break()}{Value()}",
                7 => $"-{Gap()}{Operand()}",
                _ => Operand()
            };
            depth--;
            return value;
        }

        private string Member() => Pick("-.z", ".x^2", ".center.x", "distance(.start, p)", "(.x, .y)", ".x > 1 and .y < 2");

        private string Operand()
        {
            if (depth > 5) return Pick(Number(), "a", "xs");
            depth++;
            string value = random.Next(12) switch
            {
                0 => $"({Gap()}{Value()}{Break()})",
                1 => $"[{Gap()}{Value()},{Break()}..{Operand()}{Gap()}]",
                2 => $"xs[{Value()}]",
                3 => $"xs[{Pick("", Operand())}..{Pick("", Operand())}]",
                4 => $"$\"{Pick("", "a {{ ")}{{{Gap()}{Operand()}{Pick("", ":0.00")}}}{Pick("", " \\\"b")}\"",
                5 => $"({Operand()},{Gap()}{Operand()})",
                6 => $"max({Value()},{Break()}{Value()})",
                7 => $"{Pick("p", "(1, 2)", "f(1)")}.center",
                8 => Pick("#f80", "#ff8800cc", "\"text\"", ":Z", "true", "then", "by"),
                9 => $"try({Value()}, {Number()})",
                _ => Number()
            };
            depth--;
            return value;
        }
    }

    [Fact]
    public void FormattingKeepsTheTreeOfRandomPrograms()
    {
        int valid = 0;
        for (int seed = 0; seed < 3000; seed++)
        {
            string source = new Writer(new Random(seed)).Program();
            Expr parsed;
            try { parsed = Parser.Parse(source); }
            // The writer knows no precedence, so a pipe after a lambda or 1..2..3 can slip in.
            catch (FormatException) { continue; }
            valid++;
            string formatted;
            try { formatted = Editing.Format(source); }
            catch (FormatException error) { throw new FormatException($"Seed {seed}: {error.Message}\n{source}"); }
            Assert.True(Tree(parsed) == Tree(Parser.Parse(formatted)), $"Seed {seed} changed.\n{source}\n--- became\n{formatted}");
            Assert.True(formatted == Editing.Format(formatted), $"Seed {seed} is not stable.\n{formatted}\n--- became\n{Editing.Format(formatted)}");
        }
        Assert.InRange(valid, 1500, 3000);
    }
}
