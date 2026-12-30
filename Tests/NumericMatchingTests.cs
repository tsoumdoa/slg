using Xunit;

namespace Slg;

public class NumericMatchingTests
{
    private static Native MakeScalarOp(string op, Native? hostFallback = null) => args =>
    {
        if (args.Length != (op == "neg" ? 1 : 2))
            throw new InvalidOperationException($"{op} expects {(op == "neg" ? 1 : 2)} arguments, received {args.Length}.");
        if (args.Length == 2 && args[0] is string left && args[1] is string right)
        {
            int order = string.CompareOrdinal(left, right);
            return op switch
            {
                "+" => left + right,
                "==" => order == 0,
                "!=" => order != 0,
                "<" => order < 0,
                "<=" => order <= 0,
                ">" => order > 0,
                ">=" => order >= 0,
                _ => throw new InvalidOperationException($"'{op}' is not defined for text.")
            };
        }
        if (op == "+" && (args[0] is string || args[1] is string))
            throw new InvalidOperationException("To join text with a number or boolean, convert it first, for example \"n = \" + text(3).");
        if (args is [bool first, bool second] && op is "==" or "!=")
            return op == "==" ? first == second : first != second;
        if (hostFallback != null && (args[0] is not (double or float or int or long) || args.Length == 2 && args[1] is not (double or float or int or long)))
            return hostFallback(args);
        double x = Convert.ToDouble(args[0]);
        if (op == "neg") return -x;
        double y = Convert.ToDouble(args[1]);
        return op switch
        {
            "+" => x + y,
            "-" => x - y,
            "*" => x * y,
            "/" or "%" when y == 0 => throw new InvalidOperationException("Division by zero."),
            "/" => x / y,
            "%" => x % y,
            "==" => x == y,
            "!=" => x != y,
            ">" => x > y,
            "<" => x < y,
            ">=" => x >= y,
            "<=" => x <= y,
            _ => throw new InvalidOperationException()
        };
    };

    private static Dictionary<string, object> BuildGlobals(Native? hostFallback = null)
    {
        var globals = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var op in new[] { "+", "-", "*", "/", "%", "==", "!=", "<", ">", "<=", ">=", "neg" })
            globals[op] = MakeScalarOp(op, hostFallback);
        globals["-u"] = globals["neg"];
        return globals;
    }

    [Theory]
    [InlineData("+", "Add")]
    [InlineData("-", "Sub")]
    [InlineData("*", "Mul")]
    [InlineData("/", "Div")]
    [InlineData("%", "Mod")]
    [InlineData("==", "Eq")]
    [InlineData("!=", "Neq")]
    [InlineData("<", "Lt")]
    [InlineData(">", "Gt")]
    [InlineData("<=", "Le")]
    [InlineData(">=", "Ge")]
    [InlineData("neg", "Neg")]
    [InlineData("-u", "Neg")]
    public void TryParseOpRecognizesAllBuiltins(string name, string expected)
    {
        Assert.True(NumericMatching.TryParseOp(name, out var actual));
        Assert.Equal(expected, actual.ToString());
    }

    [Fact]
    public void AllBinaryAndUnaryOpsMatchShapesLiftAcrossModesAndShapes()
    {
        var globals = BuildGlobals();
        var ops = new[] { "+", "-", "*", "/", "%", "==", "!=", "<", ">", "<=", ">=" };
        var modes = new[] { "longest", "shortest", "cycle", "strict" };

        var cases = new (object Left, object Right, bool StrictOk)[]
        {
            (new object[] { 1d, 2d, 3d }, 2d, true),
            (10d, new object[] { 2d, 5d, 10d }, true),
            (new object[] { 1d, 2d, 3d }, new object[] { 4d, 5d, 6d }, true),
            (new object[] { 1d, 2d, 3d, 4d }, new object[] { 10d, 20d }, false),
            (new object[] { 10d, 20d }, new object[] { 1d, 2d, 3d, 4d }, false),
            (Array.Empty<object>(), new object[] { 1d, 2d }, false),
            (new object[] { 1d, 2d }, Array.Empty<object>(), false),
            (new object[] { new object[] { 1d, 2d }, new object[] { 3d }, Array.Empty<object>() },
             new object[] { new object[] { 10d }, new object[] { 20d, 30d } }, false),
            (new object[] { 1, 2L, 3.5f, 4d }, new object[] { 2L, 3, 2d, 0.5f }, true),
        };

        foreach (var opName in ops)
        {
            var native = (Native)globals[opName];
            foreach (var mode in modes)
            {
                foreach (var (left, right, strictOk) in cases)
                {
                    if (mode == "strict" && !strictOk)
                    {
                        int r1 = 10000;
                        var ex = Assert.Throws<InvalidOperationException>(() =>
                            NumericMatching.TryLift(globals, native, [left, right], ref r1, out _, mode));
                        Assert.Contains("Strict matching requires equal list lengths", ex.Message);
                        continue;
                    }

                    int remFast = 10000;
                    int remRef = 10000;
                    Assert.True(NumericMatching.TryLift(globals, native, [left, right], ref remFast, out var actual, mode));
                    var expected = Shapes.Lift(a => { remRef--; return native(a); }, [left, right], mode);

                    AssertDeepEqual(expected, actual);
                    Assert.Equal(remRef, remFast);
                }
            }
        }

        // Unary neg on list, nested list, and tree
        var negNative = (Native)globals["neg"];
        foreach (var input in new object[]
        {
            new object[] { 1d, -2d, 0d, 3, 4L, 5.5f },
            new object[] { new object[] { 1d, 2d }, Array.Empty<object>() },
            new Tree([KeyValuePair.Create("0;1", new object[] { 2d, 3d }), KeyValuePair.Create("0;2", Array.Empty<object>())])
        })
        {
            int remFast = 10000;
            int remRef = 10000;
            Assert.True(NumericMatching.TryLift(globals, negNative, [input], ref remFast, out var actual));
            var expected = Shapes.Lift(a => { remRef--; return negNative(a); }, [input]);
            AssertDeepEqual(expected, actual);
            Assert.Equal(remRef, remFast);
        }
    }

    [Fact]
    public void TreeNumericOperationsSharePathsAndPreserveIsFlat()
    {
        var globals = BuildGlobals();
        var add = (Native)globals["+"];
        var gt = (Native)globals[">"];
        var a = new Tree([
            KeyValuePair.Create("0;2", new object[] { 1d, 2d }),
            KeyValuePair.Create("0;10", new object[] { 3d }),
            KeyValuePair.Create("1;0", Array.Empty<object>())
        ]);
        var b = new Tree([
            KeyValuePair.Create("0;2", new object[] { 10d }),
            KeyValuePair.Create("0;10", new object[] { 20d, 30d }),
            KeyValuePair.Create("1;0", new object[] { 99d })
        ]);

        int rem = 10000;
        Assert.True(NumericMatching.TryLift(globals, add, [a, b], ref rem, out var sumObj));
        var sum = Assert.IsType<Tree>(sumObj);
        Assert.Same(a.Paths, sum.Paths);
        Assert.True(sum.IsFlat);
        Assert.Equal(new object[] { 11d, 12d }, sum.Branches["0;2"]);
        Assert.Equal(new object[] { 23d, 33d }, sum.Branches["0;10"]);
        Assert.Empty(sum.Branches["1;0"]);

        Assert.True(NumericMatching.TryLift(globals, gt, [sum, 20d], ref rem, out var cmpObj));
        var cmp = Assert.IsType<Tree>(cmpObj);
        Assert.Same(a.Paths, cmp.Paths);
        Assert.True(cmp.IsFlat);
        Assert.Equal(new object[] { false, false }, cmp.Branches["0;2"]);
        Assert.Equal(new object[] { true, true }, cmp.Branches["0;10"]);
        Assert.Empty(cmp.Branches["1;0"]);

        // Tree with nested list item preserves IsFlat = false.
        var nestedTree = new Tree([KeyValuePair.Create("0", new object[] { new object[] { 1d, 2d } })]);
        Assert.False(nestedTree.IsFlat);
        Assert.True(NumericMatching.TryLift(globals, add, [nestedTree, 5d], ref rem, out var nestedSumObj));
        var nestedSum = Assert.IsType<Tree>(nestedSumObj);
        Assert.False(nestedSum.IsFlat);
        Assert.Equal(new object[] { 6d, 7d }, Assert.IsType<object[]>(nestedSum.Branches["0"][0]));
    }

    [Fact]
    public void HostOverridesTextBoolAndMixedListsFallbackSeamlessly()
    {
        int fallbackCalls = 0;
        Native hostAdd = args => { fallbackCalls++; return args.Length == 1 ? $"host({args[0]})" : $"host({args[0]},{args[1]})"; };
        var globals = BuildGlobals(hostAdd);
        var add = (Native)globals["+"];
        var eq = (Native)globals["=="];
        var neg = (Native)globals["neg"];

        // Mixed numeric + custom host object: numeric element takes fast path, custom takes fallback.
        var custom = new object();
        int rem = 1000;
        Assert.True(NumericMatching.TryLift(globals, add, [new object[] { 3d, custom }, 4d], ref rem, out var res));
        var arr = Assert.IsType<object[]>(res);
        Assert.Equal(7d, arr[0]);
        Assert.Equal($"host({custom},4)", arr[1]);
        Assert.Equal(1, fallbackCalls);
        Assert.Equal(998, rem);

        // Text concatenation
        Assert.True(NumericMatching.TryLift(globals, add, [new object[] { "a", "b" }, "!"], ref rem, out var textRes));
        Assert.Equal(new object[] { "a!", "b!" }, Assert.IsType<object[]>(textRes));

        // Text + number still throws exact diagnostic
        var textErr = Assert.Throws<InvalidOperationException>(() =>
            NumericMatching.TryLift(globals, add, [new object[] { 1d }, "x"], ref rem, out _));
        Assert.Contains("text(3)", textErr.Message);

        // Bool equality
        Assert.True(NumericMatching.TryLift(globals, eq, [new object[] { true, false }, new object[] { true, true }], ref rem, out var boolRes));
        Assert.Equal(new object[] { true, false }, Assert.IsType<object[]>(boolRes));

        // Unary neg with host fallback on non-number
        Assert.True(NumericMatching.TryLift(globals, neg, [new object[] { 2d, custom }], ref rem, out var negRes));
        var negArr = Assert.IsType<object[]>(negRes);
        Assert.Equal(-2d, negArr[0]);
        Assert.Equal(2, fallbackCalls);
    }

    [Fact]
    public void DivisionByZeroTickBudgetAndArityFallbackAreExact()
    {
        var globals = BuildGlobals();
        var div = (Native)globals["/"];
        var mod = (Native)globals["%"];
        var neg = (Native)globals["neg"];
        var add = (Native)globals["+"];

        // Empty list / 0 does not throw.
        int rem = 100;
        Assert.True(NumericMatching.TryLift(globals, div, [Array.Empty<object>(), 0d], ref rem, out var empty));
        Assert.Empty(Assert.IsType<object[]>(empty));
        Assert.Equal(100, rem);

        // Nested empty list / 0 does not throw.
        Assert.True(NumericMatching.TryLift(globals, div, [new object[] { Array.Empty<object>() }, 0d], ref rem, out var nestedEmpty));
        Assert.Empty(Assert.IsType<object[]>(Assert.Single(Assert.IsType<object[]>(nestedEmpty))));

        // Division by zero ticks before throwing.
        rem = 10;
        Assert.Throws<InvalidOperationException>(() =>
            NumericMatching.TryLift(globals, div, [new object[] { 4d, 8d }, new object[] { 2d, 0d }], ref rem, out _));
        Assert.Equal(8, rem);

        // Negative zero divides as zero.
        rem = 10;
        Assert.Throws<InvalidOperationException>(() =>
            NumericMatching.TryLift(globals, mod, [new object[] { 4d }, -0.0], ref rem, out _));
        Assert.Equal(9, rem);

        // Budget exhausted BEFORE division by zero throws budget error first.
        rem = 0;
        var budgetErr = Assert.Throws<InvalidOperationException>(() =>
            NumericMatching.TryLift(globals, div, [new object[] { 1d }, 0d], ref rem, out _));
        Assert.Contains("Evaluation budget exceeded", budgetErr.Message);

        // Wrong arity, null operators, or non-builtin returns false so caller falls back to Shapes.Lift.
        rem = 10;
        Assert.False(NumericMatching.TryLift(null, add, [new object[] { 1d }, 2d], ref rem, out _));
        Assert.False(NumericMatching.TryLiftBinary(null, add, new object[] { 1d }, 2d, ref rem, out _));
        Assert.False(NumericMatching.TryLift(globals, neg, [1d, 2d], ref rem, out _));
        Assert.False(NumericMatching.TryLift(globals, add, [1d], ref rem, out _));
        Native customNative = a => a[0];
        Assert.False(NumericMatching.TryLift(globals, customNative, [new object[] { 1d }, 2d], ref rem, out _));

        // FrozenDictionary works identically to Dictionary (matching Runtime.hostOperators).
        var frozen = System.Collections.Frozen.FrozenDictionary.ToFrozenDictionary(globals, StringComparer.Ordinal);
        Assert.True(NumericMatching.TryLift(frozen, add, [new object[] { 1d, 2d }, 3d], ref rem, out var frozenSum));
        Assert.Equal(new object[] { 4d, 5d }, Assert.IsType<object[]>(frozenSum));
        Assert.True(NumericMatching.TryLiftBinary(frozen, (Native)frozen["*"], new object[] { 2d, 3d }, 4d, ref rem, out var frozenProd));
        Assert.Equal(new object[] { 8d, 12d }, Assert.IsType<object[]>(frozenProd));
    }

    [Fact]
    public void DepthAndExpansionBudgetsAreEnforced()
    {
        var globals = BuildGlobals();
        var add = (Native)globals["+"];

        object deep = new object[] { 1d };
        for (int i = 0; i < 128; i++) deep = new object[] { deep };
        int rem = 10000;
        var depthErr = Assert.Throws<InvalidOperationException>(() =>
            NumericMatching.TryLift(globals, add, [deep, 1d], ref rem, out _));
        Assert.Contains("Collection nesting exceeds 128 levels", depthErr.Message);

        // Depth 128 with empty leaf does not throw (matches Shapes.Lift).
        object deepEmpty = Array.Empty<object>();
        for (int i = 0; i < 128; i++) deepEmpty = new object[] { deepEmpty };
        Assert.True(NumericMatching.TryLift(globals, add, [deepEmpty, 1d], ref rem, out _));

        using (ExpansionBudget.Enter())
        {
            ExpansionBudget.Reserve(ExpansionBudget.Limit - 2);
            var ex = Assert.Throws<InvalidOperationException>(() =>
                NumericMatching.TryLift(globals, add, [new object[] { 1d, 2d, 3d }, 1d], ref rem, out _));
            Assert.Contains("Collection expansion budget exceeded", ex.Message);
        }
    }

    private static void AssertDeepEqual(object expected, object actual)
    {
        if (expected is Tree et)
        {
            var at = Assert.IsType<Tree>(actual);
            Assert.Equal(et.Branches.Keys, at.Branches.Keys);
            foreach (var key in et.Branches.Keys)
                AssertDeepEqual(et.Branches[key], at.Branches[key]);
            return;
        }
        if (expected is object[] ea)
        {
            var aa = Assert.IsType<object[]>(actual);
            Assert.Equal(ea.Length, aa.Length);
            for (int i = 0; i < ea.Length; i++)
                AssertDeepEqual(ea[i], aa[i]);
            return;
        }
        Assert.Equal(expected, (object)actual);
    }
}
