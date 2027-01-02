using System.Collections.Frozen;
using System.Globalization;
using Rhino.Geometry;
using Xunit;
using Xunit.Abstractions;

namespace Slg;

/// <summary>Random callbacks give the same values and the same errors compiled and interpreted.</summary>
public class CompiledLambdaTests(ITestOutputHelper log)
{
    private sealed record Cloud(Point3d[] Points);

    private static readonly Op[] Extra =
    [
        new("nearest", "", "", (Point3d[] points, Point3d to) => points.Length == 0
            ? throw new ArgumentException("points must not be empty.") : points.MinBy(p => p.DistanceTo(to))),
        new("cloud_size", "", "", (Cloud cloud, double n) => cloud.Points.Length + n),
        new("frame", "", "", (Plane plane, double n) => plane.Origin + plane.ZAxis * n),
        new("away", "", "", (Vector3d v) => v.Length, (Plane plane, Point3d p) => (p - plane.Origin) * plane.ZAxis),
        new("repeat", "", "", (string text, int count) => count is >= 0 and < 20 ? string.Concat(Enumerable.Repeat(text, count))
            : throw new ArgumentException("count must be from 0 to 19.")),
        new("steps", "", "", (double n, double size = 2) => (int)Math.Clamp(n / size, -1e6, 1e6)),
        new("scaled", "", "", (double n, Units units) => n * units.Meter),
        new("corner", "", "", (Point3d a, Vector3d b) => new[] { a, a + b }),
        new("same", "", "", (Shape shape) => shape),
        new("big", "", "", (double a, double b) => a > b, (Point3d a, double b) => a.X > b),
        new("total", "", "", (double[] items) => items.Sum(), (Point3d[] items) => items.Sum(p => p.X)),
        new("hold", "", "", (Value value) => value),
        new("kind", "", "", (object item) => item is double ? 1 : item is string ? 2 : 3),
        new("how_many", "", "", (object[] items) => items.Length),
        new("either", "", "", (double n, double[] more) => n + more.Length, (Vector3d v, double n) => v.Z - n,
            (Plane plane, object[] more) => plane.Origin.X + more.Length, (Point3d p, Value rest) => p.Y),
        new("field_sum", "", "", (Point3d[] points, Func<Point3d, double> field) => Sample(points.Length, i => field(points[i]), field)),
        new("curve_points", "", "", (int count, Func<double, Point3d> curve) => Sample(count, i => curve(i / 10d), curve)),
        new("height_grid", "", "", (int count, Func<double, double, double> height) => Sample(count, i => height(i, -i), height)),
        new("whole_steps", "", "", (int count, Func<int, int> next) => Sample(count, i => (double)next(i), next)),
        new("flags", "", "", (int count, Func<double, bool> test) => Sample(count, i => test(i), test)),
        new("frames", "", "", (Point3d[] points, Func<Point3d, Plane> place) => Sample(points.Length, i => place(points[i]), place)),
    ];

    private static T[] Sample<T>(int count, Func<int, T> call, Delegate callback)
    {
        var result = new T[count];
        Work.For(count, 1000, (from, to) => { for (int i = from; i < to; i++) result[i] = call(i); }, callback);
        return result;
    }

    // A library that can change stays interpreted.
    private static readonly Dictionary<string, object> Interpreted = WithExtra();
    private static readonly FrozenDictionary<string, object> Compiled = Interpreted.ToFrozenDictionary(StringComparer.Ordinal);

    private static Dictionary<string, object> WithExtra()
    {
        Conversions.Register<Cloud>("Point[]", shared: true, from: v =>
            v is object[] items && items.All(i => i is Point3d) ? new Cloud(items.Cast<Point3d>().ToArray()) : null);
        var library = new Dictionary<string, object>(GeometryIdiomTests.Library, StringComparer.Ordinal);
        foreach (var op in Extra) library[op.Name] = op.Bind(new Units(1000));
        return library;
    }

    [Fact]
    public void RandomCallbacksAgreeWithTheInterpreter()
    {
        int cases = int.TryParse(Environment.GetEnvironmentVariable("SLG_FUZZ"), out int n) ? n : 1500;
        int first = int.TryParse(Environment.GetEnvironmentVariable("SLG_FUZZ_SEED"), out int s) ? s : 1;
        int compiled = 0, failed = 0;
        for (int seed = first; seed < first + cases; seed++)
        {
            var generator = new Generator(seed);
            string source = generator.Script();
            Expr program;
            try { program = Parser.Parse(source); }
            catch (FormatException e) { throw new InvalidOperationException($"Seed {seed}: {e.Message}\n{source}"); }
            var script = new Script(source, null, program);
            string expected = "";
            // The second solve changes every input and reuses the code of the first.
            for (int solve = 1; solve <= 2; solve++)
            {
                var inputs = generator.Inputs();
                expected = Run(() => Script.Compile(source).Run(inputs, Interpreted));
                string actual = Run(() => script.Run(inputs, Compiled));
                // Compiled code works out once what is the same for every item, so it can stay below a limit.
                if (expected.Contains("This makes more than", StringComparison.Ordinal) || expected.Contains("This takes more than", StringComparison.Ordinal)) continue;
                Assert.True(expected == actual, $"Seed {seed}, solve {solve}\n{source}\n\nInterpreted: {Short(expected)}\nCompiled:    {Short(actual)}");
            }
            bool used = HasCode(program);
            if (used) compiled++;
            if (expected.StartsWith("error", StringComparison.Ordinal)) failed++;
        }
        log.WriteLine($"{cases} scripts, {compiled} compiled, {failed} with an error");
        Assert.InRange(compiled, cases / 2, cases);
        Assert.InRange(failed, cases / 20, cases / 2);

        static string Short(string text) => text.Length > 1500 ? text[..1500] : text;
    }

    [Fact]
    public void OperationsGetCompiledCallbacksThatRunOnManyThreads()
    {
        int conversions = 0, home = Environment.CurrentManagedThreadId;
        bool compiled = false, elsewhere = false;
        Conversions.Register<Counted>("Point[]", from: v => v is object[] ? new Counted(Interlocked.Increment(ref conversions)) : null);
        var library = Library(new("near", "", "", (Counted points, Point3d p) => p.X + 1),
            new("sample", "", "", (int count, Func<Point3d, double> field) =>
            {
                compiled = Callback.IsCompiled(field);
                var result = new double[count];
                Work.For(count, 1000, (from, to) =>
                {
                    if (Environment.CurrentManagedThreadId != home) Volatile.Write(ref elsewhere, true);
                    // On a busy machine the other threads can take a while to arrive.
                    else if (Environment.ProcessorCount > 1) SpinWait.SpinUntil(() => Volatile.Read(ref elsewhere), 10_000);
                    for (int i = from; i < to; i++) result[i] = field(new Point3d(i, 0, 0));
                }, field);
                return result;
            }));
        var inputs = new Dictionary<string, object> { ["ps"] = new object[] { Point3d.Origin }, ["k"] = 2d };
        var result = (object[])Script.Compile("sample(20000, p -> near(ps, p) * k)").Run(inputs, library);
        Assert.Equal(Enumerable.Range(0, 20000).Select(i => (object)((i + 1) * 2d)), result);
        Assert.True(compiled);
        Assert.Equal(Environment.ProcessorCount > 1, elsewhere);
        // The list is read once, not once for every point.
        Assert.Equal(1, conversions);
    }

    private sealed record Counted(int Number);

    [Fact]
    public void ASliderReusesTheCode()
    {
        const string source = "map(range(5000), x -> sin(x) * k)";
        var program = Parser.Parse(source);
        var script = new Script(source, null, program);
        var lambda = (Lambda)((Call)program).Args[1];
        object First(double k) => ((object[])script.Run(new Dictionary<string, object> { ["k"] = k }, Compiled))[1];
        Assert.Equal(Math.Sin(1) * 2, First(2));
        Assert.True(lambda.Profile!.IsCompiled);
        int variants = lambda.Profile.Variants;
        Assert.Equal(Math.Sin(1) * 3, First(3));
        Assert.Equal(variants, lambda.Profile.Variants);
    }

    [Theory]
    [InlineData("v^2 + v^k")]
    [InlineData("xs[v] + xs[-1]")]
    [InlineData("rows[1][v]")]
    [InlineData("len(xs[v..])")]
    [InlineData("how_many([..xs, v])")]
    [InlineData("{ [a, b] = [v, k]; a - b }")]
    [InlineData("$\"{v:0.00} m\"")]
    [InlineData("#ff8800")]
    [InlineData("0 < v + 1 <= 10 and not v == k")]
    [InlineData("v + 1 |> _ * _")]
    [InlineData("(v, 0, k).x")]
    [InlineData("if v < 1 then 1turn else try(1 / v, 0)")]
    public void TheseFormsCompile(string body)
    {
        var program = Parser.Parse($"map([0, 1, 2], v -> {body})");
        var inputs = new Dictionary<string, object>
        {
            ["k"] = 2d, ["xs"] = new object[] { 1d, 2d, 3d }, ["rows"] = new object[] { new object[] { 1d }, new object[] { 4d, 5d, 6d } }
        };
        Assert.DoesNotContain("error", Run(() => new Script("", null, program).Run(inputs, Compiled)));
        Assert.True(HasCode(program));
    }

    [Theory]
    // A value that fails although nothing uses it.
    [InlineData("map([1, 1000], v -> [v, v^v][0])")]
    // Trees are equal only to themselves, also inside a key.
    [InlineData("group_by([1, 2], v -> total([tree, 1]))")]
    // The corners of every outline count toward the budget.
    [InlineData("map(range(25), v -> polygon(v + 1, 100000)) |> len()")]
    public void BothPathsAgree(string source)
    {
        var inputs = new Dictionary<string, object> { ["tree"] = new Tree(new Dictionary<string, object[]> { ["0"] = [1d, 2d] }) };
        string Solve(IReadOnlyDictionary<string, object> library) => Run(() => Script.Compile(source).Run(inputs, library));
        Assert.Equal(Solve(Interpreted), Solve(Compiled));
    }

    [Theory]
    // Interpreted, compiled, and inside one operation.
    [InlineData("sum_by(range(2000), x -> sum_by(range(2000), y -> len([x, y])))", true)]
    [InlineData("sum_by(range(2000), x -> sum_by(range(2000), y -> len([x, y])))", false)]
    [InlineData("r = range(90000)\nsum_by(range(2000), k -> fold(r, k, (s, x) -> sin(s + x)))", false)]
    [InlineData("wait(1000, x -> x + 1)", false)]
    [InlineData("range(1) |> map(i -> try(sum_by(range(2000), x -> sum_by(range(2000), y -> len([x, y]))), i))", true)]
    [InlineData("try(wait(1000, x -> x + 1), 0)", false)]
    public void TheHostCanStopAnEvaluation(string source, bool interpreted)
    {
        var library = Library(new Op("wait", "", "", (int count, Func<double, double> f) =>
        {
            Work.For(count, 1_000_000, (from, to) => Thread.Sleep(1), f);
            return 0d;
        }));
        int asked = 0, home = Environment.CurrentManagedThreadId;
        bool Stop()
        {
            Assert.Equal(home, Environment.CurrentManagedThreadId);
            return ++asked == 2;
        }
        Assert.Throws<OperationCanceledException>(() => Script.Compile(source).RunCached(null,
            interpreted ? new Dictionary<string, object>(library) : library, null, Stop));
        Assert.Equal(2, asked);
        // Nothing of the stopped evaluation stays behind.
        Assert.Equal(3d, Script.Compile("1 + 2").Run(null, library));
    }

    private static FrozenDictionary<string, object> Library(params Op[] extra) =>
        Interpreted.Concat(extra.Select(op => new KeyValuePair<string, object>(op.Name, op.Bind(new Units(1000)))))
            .ToFrozenDictionary(StringComparer.Ordinal);

    private static string Run(Func<object> script)
    {
        LambdaProfile.Eager = true;
        try { return Print(script()); }
        // Where an endless recursion meets the end of the stack depends on everything around it.
        catch (InvalidOperationException e) when (e.Message.Contains("nesting limit exceeded", StringComparison.Ordinal)) { return "error nesting limit"; }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or ArithmeticException) { return $"error {e.GetType().Name}: {e.Message}"; }
        finally { LambdaProfile.Eager = false; }
    }

    private static bool HasCode(Expr? expr) => expr switch
    {
        Let let => HasCode(let.Value) || HasCode(let.Body),
        Lambda lambda => lambda.Profile?.IsCompiled == true || HasCode(lambda.Body),
        Call call => HasCode(call.Target) || call.Args.Any(HasCode),
        Items items => items.Values.Any(HasCode),
        _ => false
    };

    // Every bit counts, including the type and the sign of zero.
    private static string Print(object value) => value switch
    {
        double n => n.ToString("R", CultureInfo.InvariantCulture),
        object[] items => "[" + string.Join(", ", items.Select(Print)) + "]",
        Tree tree => string.Join(" ", tree.Branches.Select(b => b.Key + Print(b.Value))),
        Point3d p => $"P({Print(p.X)} {Print(p.Y)} {Print(p.Z)})",
        Vector3d v => $"V({Print(v.X)} {Print(v.Y)} {Print(v.Z)})",
        Plane p => $"F{Print(p.Origin)}{Print(p.XAxis)}{Print(p.ZAxis)}",
        Delegate => "function",
        _ => $"{value.GetType().Name} {value}"
    };

    /// <summary>Writes scripts that mostly make sense.</summary>
    private sealed class Generator(int seed)
    {
        private readonly Random random = new(seed);
        private int names;

        private sealed record Local(string Name, string Type);

        internal Dictionary<string, object> Inputs()
        {
            int count = random.Next(12) == 0 ? 4000 : random.Next(2, 14);
            var inputs = new Dictionary<string, object>
            {
                ["k"] = Number(), ["whole"] = (double)random.Next(-1, 5), ["flag"] = random.Next(2) == 0, ["word"] = "ab"[..random.Next(3)],
                ["base"] = new Point3d(Number(), Number(), Number()), ["dir"] = new Vector3d(Number(), Number(), 1),
                ["xs"] = List(count, () => Number()), ["ps"] = List(count, () => new Point3d(Number(), Number(), Number())),
                ["rows"] = List(random.Next(1, 4), () => List(random.Next(1, 4), () => Number())),
                ["ts"] = List(count, () => "abc"[..random.Next(4)]), ["few"] = List(random.Next(4), () => new Point3d(Number(), Number(), 0))
            };
            if (random.Next(10) == 0 && count < 100)
                inputs["xs"] = new Tree(new Dictionary<string, object[]> { ["0"] = (object[])inputs["xs"], ["1"] = [], ["4"] = [2d, 3d] });
            return inputs;
        }

        internal string Script()
        {
            const string helpers = """
                half = (n: Number) -> n / 2
                lift = (p, by = k * 2) -> { up = p.z + by; point(p.x, p.y, up) }
                size = overload((n: Number) -> n * n, (p: Point) -> distance_sq(p), (t: Text) -> 7)
                apply = (f, v) -> f(v)
                fact = n -> if n < 1 then 1 else n * fact(n - 1)
                spread = (v, w) -> v - w
                """;
            return "distance_sq = q -> q.x * q.x + q.y * q.y\n" + helpers + "\n" + Loop();
        }

        private double Number() => random.Next(14) switch
        {
            0 => 0, 1 => 1, 2 => -1, 3 => 1e200, 4 => 0.1, 5 when random.Next(6) == 0 => double.NaN,
            6 when random.Next(6) == 0 => double.PositiveInfinity, 7 => -0d, _ => Math.Round(random.NextDouble() * 20 - 8, random.Next(3))
        };

        private object[] List(int count, Func<object> item)
        {
            var items = Enumerable.Range(0, count).Select(_ => item()).ToArray();
            // Now and then an item of another type, or a nested list.
            if (count > 0 && random.Next(8) == 0) items[random.Next(count)] = random.Next(3) switch { 0 => "odd", 1 => new object[] { 1d, 2d }, _ => 3d };
            return items;
        }

        private string Loop()
        {
            var x = new Local("v", Pick("number", "number", "point", "text"));
            string list = x.Type switch { "number" => "xs", "point" => "ps", _ => "ts" };
            if (random.Next(5) == 0 && x.Type == "number") list = "range(0, 5, 0.25)";
            string One(string type) => Lambda([x], type);
            string Two(Local a, Local b, string type) => Lambda([a, b], type);
            var index = new Local("i", "number");
            var next = new Local("w", x.Type);
            string any = Pick("number", "number", "point", "vector", "flag", "text", "plane");
            switch (random.Next(22))
            {
                case 0: case 1: case 2: case 3: return $"map({list}, {One(any)})";
                case 4: return $"filter({list}, {One("flag")})";
                case 5: return $"sort_by({list}, {One(Pick("number", "text"))})";
                case 6: return $"{Pick("min_by", "max_by")}({list}, {One(Pick("number", "text"))})";
                case 7: return $"sum_by({list}, {One("number")})";
                case 8: return $"{Pick("fold", "scan")}({list}, 1, {Two(new("s", "number"), x, "number")})";
                case 9: return $"{Pick("fold", "scan")}({list}, base, {Two(new("s", "point"), x, "point")})";
                case 10: return $"pairwise({list}, {Two(x, next, any)})";
                case 11: return $"map_index({list}, {Two(x, index, any)})";
                case 12: return $"filter_index({list}, {Two(x, index, "flag")})";
                case 13: return $"{Pick("indices", "partition")}({list}, {One("flag")})";
                case 14: return $"tabulate({random.Next(30)}, {Lambda([index], any)})";
                case 15: return $"grid({random.Next(5)}, {random.Next(5)}, {Two(index, new("j", "number"), any)})";
                case 16: return $"filter_map({list}, {One("flag")}, {One(any)})";
                case 17: return $"flat_map({list}, {Header([x])}[{Value(any, [x], 2)}, {Value(any, [x], 2)}])";
                case 18: return $"group_by({list}, {One(Pick("number", "flag", "text"))})";
                case 19: return $"field_sum(ps, {Lambda([new("p", "point")], Pick("number", "number", "flag"))})";
                case 20: return Pick($"curve_points({random.Next(20)}, {Lambda([index], Pick("point", "vector"))})",
                    $"height_grid({random.Next(20)}, {Two(index, new("j", "number"), "number")})",
                    $"whole_steps({random.Next(20)}, {Lambda([index], "number")})",
                    $"frames(ps, {Lambda([new("p", "point")], Pick("plane", "point"))})", $"flags({random.Next(20)}, {Lambda([index], "flag")})");
                default: return Pick($"range(3) |> map(i -> xs[i] + k) |> zip(rows[0]) |> map({Lambda([x with { Type = "number" }, next with { Type = "number" }], "number")})",
                    $"ps |> map(.x ^ {Value("number", [], 2)})", $"ps |> filter(0 < .z <= {Value("number", [], 2)})",
                    "map(xs, sin)", "map(ps, away)", "sort_by(xs, half)", "map(ps, lift)", "map(ps, size)", "map(xs, size)", "pairwise(xs, big)", "filter(xs, half)");
            }
        }

        private string Header(Local[] parameters)
        {
            string Typed(Local p) => p.Type is "number" or "point" && random.Next(4) == 0
                ? $"{p.Name}: {(p.Type == "number" ? "Number" : "Point")}" : p.Name;
            var names = parameters.Select(Typed).ToArray();
            return parameters.Length == 1 && !names[0].Contains(':') ? names[0] + " -> " : $"({string.Join(", ", names)}) -> ";
        }

        private string Lambda(Local[] parameters, string type)
        {
            string header = Header(parameters);
            if (random.Next(3) > 0) return header + Value(type, parameters, random.Next(1, 5));
            var scope = parameters.ToList();
            var lines = new List<string>();
            for (int i = random.Next(1, 4); i > 0; i--)
            {
                if (random.Next(6) == 0)
                {
                    var pair = new[] { new Local("a" + names++, "number"), new Local("a" + names++, "point") };
                    lines.Add($"[{pair[0].Name}, {pair[1].Name}] = [{Value("number", scope, 2)}, {Value("point", scope, 1)}{(random.Next(30) == 0 ? ", 1" : "")}]");
                    scope.AddRange(pair);
                    continue;
                }
                string kind = Pick("number", "point", "flag", "vector");
                // Sometimes hide an outer name.
                string name = random.Next(6) == 0 && !scope.Exists(l => l.Name == "k") ? "k" : "a" + names++;
                lines.Add($"{name} = {Value(kind, scope, 2)}");
                scope.Add(new(name, kind));
            }
            return header + "{ " + string.Join("; ", lines) + "; " + Value(type, scope, 3) + " }";
        }

        private string Pick(params string[] options) => options[random.Next(options.Length)];

        private string Value(string type, IReadOnlyList<Local> scope, int depth)
        {
            string N() => Value("number", scope, depth - 1);
            string P() => Value("point", scope, depth - 1);
            string V() => Value("vector", scope, depth - 1);
            string F() => Value("flag", scope, depth - 1);
            string T() => Value("text", scope, depth - 1);
            string Any() => Value(Pick("number", "point", "text", "flag", "vector"), scope, depth - 1);
            if (random.Next(150) == 0) return Any();
            var locals = scope.Where(l => l.Type == type).ToArray();
            if (depth <= 0 || random.Next(5) == 0)
            {
                if (locals.Length > 0 && random.Next(4) > 0) return locals[random.Next(locals.Length)].Name;
                return type switch
                {
                    "number" => Pick("k", "whole", "2", "0.5", "pi", "30deg", "15mm", "3", "0", "len(few)", "sum([1, whole])", "base.x", "total(few)"),
                    "point" => Pick("base", "origin", "point(1, 2)", "first(ps)", "nearest(few, base)"),
                    "vector" => Pick("dir", ":Z", "x", "vector(0, 1, 2)", "unit(vector(1, 2, 3))"),
                    "flag" => Pick("flag", "true", "false", "k > 1"),
                    "plane" => Pick("world_xy", "world_yz"),
                    _ => Pick("word", "\"b\"", "\"abc\"", "\"\"")
                };
            }
            if (random.Next(20) == 0) return $"(if {Pick(F(), F(), $"[{F()}, {F()}]")} then {Value(type, scope, depth - 1)} else {Value(type, scope, depth - 1)})";
            if (random.Next(20) == 0) return $"try({Value(type, scope, depth - 1)}, {Value(random.Next(8) == 0 ? "text" : type, scope, depth - 1)})";
            // One value used twice, and a list taken apart.
            if (type == "number" && random.Next(15) == 0) return $"({N()} |> {Pick("_ * _", $"pow(_, {N()})", $"[_, {N()}][{Pick("0", "-1", "2")}]", $"max({N()}, _ + 1)")})";
            if (random.Next(12) == 0) return $"if({F()}, {Value(type, scope, depth - 1)}, {Value(random.Next(8) == 0 ? "text" : type, scope, depth - 1)})";
            // A loop inside the callback makes a closure for every item.
            if (type == "number" && random.Next(25) == 0)
                return $"{Pick("sum_by(range(3), ", "sum_by(few, ")}{Lambda([new("r" + names, Pick("number", "point"))], "number")})";
            if (random.Next(25) == 0) return $"cache {{ {Value(type, scope, depth - 1)} }}";
            if (random.Next(25) == 0) return $"(q -> {Value(type, [.. scope, new("q", "number")], depth - 1)})({N()})";
            switch (type)
            {
                case "number":
                    return random.Next(48) switch
                    {
                        0 or 1 or 2 => $"({N()} + {N()})", 3 or 4 => $"({N()} - {N()})", 5 or 6 or 7 => $"({N()} * {N()})",
                        8 => $"({N()} / {N()})", 9 => $"({N()} % {N()})", 10 => $"(-{N()})",
                        11 => $"{Pick("sin", "cos", "abs", "floor", "sqrt", "half", "size")}({N()})",
                        12 => $"{Pick("min", "max", "pow", "atan2")}({N()}, {N()})", 13 => $"clamp({N()}, 0, {N()})",
                        14 => $"remap({N()}, 0, {N()})", 15 => $"round({N()}, {Pick("1", "whole", "2", "k")})",
                        16 or 17 => $"({P()}).{Pick("x", "y", "z")}", 18 => $"({V()}).z", 19 => $"{Pick("away", "size", "distance_sq")}({P()})",
                        20 => $"at(xs, {Pick("whole", "1", "0", N())})", 21 => $"steps({N()})", 22 => $"scaled({N()})",
                        23 => $"cloud_size(few, {N()})", 24 => $"total([{N()}, {N()}])",
                        26 => $"kind({Pick(Any(), "few", $"[{N()}, {T()}]")})", 27 => $"how_many({Pick(Any(), "ps", $"[{N()}, {P()}]")})",
                        28 => $"either({Pick(N(), P(), V())}, {Pick(N(), $"[{N()}]", $"[{P()}, {N()}]", T(), "few", "[]")})",
                        30 or 31 => $"({N()})^{Pick("2", "3", "0.5", "-1", $"({N()})")}", 32 or 33 => $"xs[{Pick("0", "-1", "whole", "99", N())}]",
                        34 or 35 => $"rows[{Pick("0", "-1", N())}][{Pick("0", "whole", N())}]", 36 => $"len(xs[{Pick("1", "", "whole")}..{Pick("-1", "", "3", N())}])",
                        37 => $"total(rows[{Pick("0", "-1", N())}])", 38 => $"total([{N()}, ..rows[{Pick("0", N())}]])", 39 => $"total([{N()}, ..[{N()}, {N()}]])",
                        40 when random.Next(3) == 0 => $"fact({Pick("3", N())})", 41 => $"how_many([..few, {N()}, ..xs[0..2]])", 42 => $"len({T()}[0..{N()}])",
                        43 => $"spread({N()}, {N()})", 44 => $"dot({V()}, {V()})", 45 => $"angle({V()}, {V()})",
                        46 => $"({V()}).length", 47 => $"distance({P()}, {P()})",
                        29 when random.Next(4) == 0 => $"hold({N()})", _ => $"apply({Pick("half", "sin", "size")}, {N()})"
                    };
                case "point":
                    return random.Next(18) switch
                    {
                        13 => $"move({P()}, {V()})", 14 => $"rotate({P()}, {N()}{Pick("", $", {V()}", $", {P()}", ", world_yz")})",
                        15 => $"scale({P()}, {Pick("2", N())}{Pick("", $", {P()}")})", 16 => $"mirror({P()}, {Value("plane", scope, depth - 1)})",
                        17 => $"{Pick("abs", "floor", "sign")}({P()})",
                        0 or 1 => $"point({N()}, {N()}, {N()})", 2 => $"({P()} + {V()})", 3 => $"({P()} * {N()})", 4 => $"({P()} {Pick("+", "-", "*", "/")} {P()})",
                        5 => $"nearest({Pick("ps", "few", $"[{P()}, {P()}]")}, {P()})", 6 => $"lift({P()})", 7 => $"lift({P()}, {N()})",
                        11 => $"({N()}, {N()}{Pick("", $", {N()}")})", 12 => $"{Pick("ps", "few")}[{Pick("0", "-1", "whole", N())}]",
                        8 => $"frame({Value(Pick("plane", "point"), scope, depth - 1)}, {N()})", 9 => $"at(ps, {Pick("whole", "0", "7")})", _ => $"same({P()})"
                    };
                case "vector":
                    return random.Next(10) switch
                    {
                        6 => $"rotate({V()}, {N()}{Pick("", $", {V()}", ", world_yz")})", 7 => $"cross({V()}, {V()})", 8 => $"reflect({V()}, {V()})",
                        9 => $"{Pick("min", "max")}({V()}, {Pick(N(), V())})",
                        0 => $"vector({N()}, {N()})", 1 => $"({P()} - {P()})", 2 => $"({V()} * {N()})", 3 => $"(-{V()})",
                        4 => $"({V()} + {V()})", _ => $"vector({P()})"
                    };
                case "flag":
                    return random.Next(12) switch
                    {
                        0 or 1 or 2 => $"({N()} {Pick("<", ">", "<=", ">=", "==", "!=")} {N()})", 3 => $"({F()} and {F()})", 4 => $"({F()} or {F()})",
                        5 => $"not({F()})", 9 or 10 => $"({N()} {Pick("<", "<=", ">")} {N()} {Pick("<", "<=", ">=")} {N()})", 11 => $"(not {N()} == {N()})", 6 => $"({T()} {Pick("==", "<", "!=", ">=")} {T()})", 7 => $"big({Value(Pick("number", "point"), scope, depth - 1)}, {N()})",
                        _ => $"contains({T()}, {T()})"
                    };
                case "plane": return $"if({F()}, {Pick("world_xy", "world_zx")}, world_yz)";
                default:
                    return random.Next(8) switch
                    {
                        4 or 5 => $"$\"a{{{Value(Pick("number", "text", "point", "flag"), scope, depth - 1)}}}b{{{N()}{Pick("", ":0.00", ":000", ":D3")}}}\"",
                        6 => $"{T()}[{Pick("0", "-1", "whole")}]", 7 => $"{T()}[{Pick("", "1")}..{Pick("2", "", "whole")}]",
                        0 => $"({T()} + {T()})", 1 => $"repeat({T()}, {Pick("2", "whole", N())})", 2 => $"replace({T()}, \"a\", {T()})", _ => $"if({F()}, {T()}, {T()})"
                    };
            }
        }
    }
}
