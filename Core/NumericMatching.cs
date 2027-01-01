using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Slg.Tests")]
[assembly: InternalsVisibleTo("Slg.GeometryTests")]

namespace Slg;

internal enum NumericOp : byte
{
    Add,
    Sub,
    Mul,
    Div,
    Mod,
    Eq,
    Neq,
    Lt,
    Gt,
    Le,
    Ge,
    Pow,
    Neg
}

/// <summary>
/// Low-allocation recursive numeric matching and broadcasting for built-in SLG operators.
/// Falls back seamlessly to the operator's Native delegate on any non-numeric leaf
/// (preserving text ops, boolean equality, host overrides, and exact error messages).
/// </summary>
internal static class NumericMatching
{
    private static readonly object BoxedTrue = true;
    private static readonly object BoxedFalse = false;

    private static readonly (string Name, NumericOp Op)[] BinaryOps =
    [
        ("+", NumericOp.Add),
        ("*", NumericOp.Mul),
        ("-", NumericOp.Sub),
        ("/", NumericOp.Div),
        ("==", NumericOp.Eq),
        ("!=", NumericOp.Neq),
        ("<", NumericOp.Lt),
        (">", NumericOp.Gt),
        ("<=", NumericOp.Le),
        (">=", NumericOp.Ge),
        ("%", NumericOp.Mod),
        ("^", NumericOp.Pow),
    ];

    internal static bool TryParseOp(string name, out NumericOp op)
    {
        switch (name)
        {
            case "+": op = NumericOp.Add; return true;
            case "-": op = NumericOp.Sub; return true;
            case "*": op = NumericOp.Mul; return true;
            case "/": op = NumericOp.Div; return true;
            case "%": op = NumericOp.Mod; return true;
            case "^": op = NumericOp.Pow; return true;
            case "==": op = NumericOp.Eq; return true;
            case "!=": op = NumericOp.Neq; return true;
            case "<": op = NumericOp.Lt; return true;
            case ">": op = NumericOp.Gt; return true;
            case "<=": op = NumericOp.Le; return true;
            case ">=": op = NumericOp.Ge; return true;
            case "neg":
            case "-u": op = NumericOp.Neg; return true;
            default: op = default; return false;
        }
    }

    internal static bool TryLift(
        IReadOnlyDictionary<string, object>? operators,
        Native native,
        object[] args,
        ref int remaining,
        out object result,
        string mode = "longest")
    {
        if (operators is null)
        {
            result = null!;
            return false;
        }
        if (args.Length == 2)
            return TryLiftBinary(operators, native, args[0], args[1], ref remaining, out result, mode);

        if (args.Length == 1 && operators.TryGetValue("neg", out var neg) && ReferenceEquals(neg, native))
        {
            result = LiftUnary(NumericOp.Neg, args[0], native, ref remaining, mode);
            return true;
        }

        result = null!;
        return false;
    }

    internal static bool TryLiftBinary(
        IReadOnlyDictionary<string, object>? operators,
        Native native,
        object left,
        object right,
        ref int remaining,
        out object result,
        string mode = "longest")
    {
        if (operators is null)
        {
            result = null!;
            return false;
        }
        for (int i = 0; i < BinaryOps.Length; i++)
        {
            var (name, op) = BinaryOps[i];
            if (operators.TryGetValue(name, out var builtin) && ReferenceEquals(builtin, native))
            {
                result = LiftBinary(op, left, right, native, ref remaining, mode);
                return true;
            }
        }
        result = null!;
        return false;
    }

    internal static object LiftUnary(
        NumericOp op,
        object arg,
        Native scalarOp,
        ref int remaining,
        string mode = "longest")
    {
        _ = Shapes.ParseMode(mode);
        return MatchUnary(op, arg, scalarOp, 0, ref remaining, out _);
    }

    internal static object LiftBinary(
        NumericOp op,
        object left,
        object right,
        Native scalarOp,
        ref int remaining,
        string mode = "longest")
    {
        var matchMode = Shapes.ParseMode(mode);
        return MatchBinary(op, left, right, scalarOp, matchMode, 0, ref remaining, out _);
    }

    private static object MatchUnary(
        NumericOp op,
        object value,
        Native scalarOp,
        int depth,
        ref int remaining,
        out bool allFlat)
    {
        Shapes.CheckDepth(depth);
        if (value is Tree tree)
        {
            allFlat = false;
            int branchCount = tree.Count;
            ExpansionBudget.Reserve(branchCount);
            if (branchCount == 0) return Tree.Empty;

            var srcValues = tree.Values;
            var dstValues = new object[branchCount][];
            long flatRemaining = ExpansionBudget.Limit - 1;
            for (int b = 0; b < branchCount; b++)
            {
                var res = MatchUnary(op, srcValues[b], scalarOp, depth + 1, ref remaining, out bool branchFlat);
                var arr = res as object[] ?? [res];
                if (branchFlat)
                {
                    if (flatRemaining >= 0) flatRemaining -= arr.Length + 1L;
                }
                else
                {
                    Tree.Inspect(arr, ref flatRemaining);
                }
                dstValues[b] = arr;
            }
            return Tree.FromPrevalidated(tree.Paths, dstValues, flatRemaining >= 0);
        }

        if (value is not object[] list)
        {
            var scalar = EvalScalarUnary(op, value, scalarOp, ref remaining);
            allFlat = scalar is not (object[] or Tree);
            return scalar;
        }

        int count = list.Length;
        ExpansionBudget.Reserve(count);
        if (count == 0) { allFlat = true; return Array.Empty<object>(); }
        Shapes.CheckDepth(depth + 1);

        var output = new object[count];
        bool flat = true;
        int rem = remaining;
        for (int i = 0; i < count; i++)
        {
            var item = list[i];
            if (item is double x)
            {
                if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                output[i] = -x;
            }
            else
            {
                remaining = rem;
                object res = item is object[] or Tree
                    ? MatchUnary(op, item, scalarOp, depth + 1, ref remaining, out _)
                    : EvalScalarUnary(op, item, scalarOp, ref remaining);
                rem = remaining;
                if (res is object[] or Tree) flat = false;
                output[i] = res;
            }
        }
        remaining = rem;
        allFlat = flat;
        return output;
    }

    private static object MatchBinary(
        NumericOp op,
        object left,
        object right,
        Native scalarOp,
        MatchMode matchMode,
        int depth,
        ref int remaining,
        out bool allFlat)
    {
        Shapes.CheckDepth(depth);
        var leftTree = left as Tree;
        var rightTree = right as Tree;
        if (leftTree is not null || rightTree is not null)
        {
            allFlat = false;
            Tree first;
            if (leftTree is not null && rightTree is not null)
            {
                if (!ReferenceEquals(leftTree, rightTree)) Shapes.RequireSamePaths(leftTree, rightTree);
                first = leftTree;
            }
            else
            {
                first = leftTree ?? rightTree!;
            }

            int branchCount = first.Count;
            ExpansionBudget.Reserve(branchCount);
            if (branchCount == 0) return Tree.Empty;

            var dstValues = new object[branchCount][];
            long flatRemaining = ExpansionBudget.Limit - 1;
            for (int b = 0; b < branchCount; b++)
            {
                var l = leftTree is not null ? leftTree.Values[b] : left;
                var r = rightTree is not null ? rightTree.Values[b] : right;
                var res = MatchBinary(op, l, r, scalarOp, matchMode, depth + 1, ref remaining, out bool branchFlat);
                var arr = res as object[] ?? [res];
                if (branchFlat)
                {
                    if (flatRemaining >= 0) flatRemaining -= arr.Length + 1L;
                }
                else
                {
                    Tree.Inspect(arr, ref flatRemaining);
                }
                dstValues[b] = arr;
            }
            return Tree.FromPrevalidated(first.Paths, dstValues, flatRemaining >= 0);
        }

        var leftList = left as object[];
        var rightList = right as object[];
        if (leftList is null && rightList is null)
        {
            var scalar = EvalScalarBinary(op, left, right, scalarOp, ref remaining);
            allFlat = scalar is not (object[] or Tree);
            return scalar;
        }

        if (leftList is not null && rightList is null)
        {
            int count = leftList.Length;
            ExpansionBudget.Reserve(count);
            if (count == 0) { allFlat = true; return Array.Empty<object>(); }
            Shapes.CheckDepth(depth + 1);

            var output = new object[count];
            if (TryAsDouble(right, out double ry))
            {
                allFlat = EvalListScalarRange(op, leftList, 0, count, ry, right, output, 0, scalarOp, matchMode, depth + 1, ref remaining);
            }
            else
            {
                allFlat = EvalListNonNumericScalar(op, leftList, right, output, scalarOp, matchMode, depth + 1, ref remaining);
            }
            return output;
        }

        if (leftList is null && rightList is not null)
        {
            int count = rightList.Length;
            ExpansionBudget.Reserve(count);
            if (count == 0) { allFlat = true; return Array.Empty<object>(); }
            Shapes.CheckDepth(depth + 1);

            var output = new object[count];
            if (TryAsDouble(left, out double lx))
            {
                allFlat = EvalScalarListRange(op, lx, left, rightList, 0, count, output, 0, scalarOp, matchMode, depth + 1, ref remaining);
            }
            else
            {
                allFlat = EvalNonNumericScalarList(op, left, rightList, output, scalarOp, matchMode, depth + 1, ref remaining);
            }
            return output;
        }

        int leftLen = leftList!.Length;
        int rightLen = rightList!.Length;
        int min = leftLen < rightLen ? leftLen : rightLen;
        int max = leftLen > rightLen ? leftLen : rightLen;
        if (matchMode == MatchMode.Strict && min != max)
            throw new InvalidOperationException($"Strict matching requires equal list lengths (got {min} and {max}).");

        int total = min == 0 || matchMode == MatchMode.Shortest ? min : max;
        ExpansionBudget.Reserve(total);
        if (total == 0) { allFlat = true; return Array.Empty<object>(); }
        Shapes.CheckDepth(depth + 1);

        var combined = new object[total];
        if (leftLen == rightLen || matchMode == MatchMode.Shortest)
        {
            allFlat = EvalPairedRange(op, leftList, rightList, total, combined, scalarOp, matchMode, depth + 1, ref remaining);
        }
        else if (matchMode == MatchMode.Cycle)
        {
            allFlat = EvalCycle(op, leftList, rightList, total, combined, scalarOp, matchMode, depth + 1, ref remaining);
        }
        else
        {
            bool headFlat = EvalPairedRange(op, leftList, rightList, min, combined, scalarOp, matchMode, depth + 1, ref remaining);
            bool tailFlat;
            if (leftLen > rightLen)
            {
                var rightLast = rightList[rightLen - 1];
                if (rightLast is not (object[] or Tree) && TryAsDouble(rightLast, out double ry))
                    tailFlat = EvalListScalarRange(op, leftList, min, total - min, ry, rightLast, combined, min, scalarOp, matchMode, depth + 1, ref remaining);
                else
                    tailFlat = EvalListObjectRange(op, leftList, min, total - min, rightLast, combined, min, scalarOp, matchMode, depth + 1, ref remaining);
            }
            else
            {
                var leftLast = leftList[leftLen - 1];
                if (leftLast is not (object[] or Tree) && TryAsDouble(leftLast, out double lx))
                    tailFlat = EvalScalarListRange(op, lx, leftLast, rightList, min, total - min, combined, min, scalarOp, matchMode, depth + 1, ref remaining);
                else
                    tailFlat = EvalObjectListRange(op, leftLast, rightList, min, total - min, combined, min, scalarOp, matchMode, depth + 1, ref remaining);
            }
            allFlat = headFlat && tailFlat;
        }
        return combined;
    }

    private static bool EvalListScalarRange(
        NumericOp op,
        object[] left,
        int srcStart,
        int count,
        double ry,
        object rightBoxed,
        object[] output,
        int dstStart,
        Native scalarOp,
        MatchMode matchMode,
        int nextDepth,
        ref int remaining)
    {
        bool flat = true;
        int rem = remaining;
        int end = srcStart + count;
        int dst = dstStart;
        switch (op)
        {
            case NumericOp.Add:
                for (int i = srcStart; i < end; i++, dst++)
                {
                    var lv = left[i];
                    if (lv is double lx)
                    {
                        if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                        output[dst] = lx + ry;
                    }
                    else output[dst] = EvalSlow(op, lv, rightBoxed, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
                }
                break;
            case NumericOp.Sub:
                for (int i = srcStart; i < end; i++, dst++)
                {
                    var lv = left[i];
                    if (lv is double lx)
                    {
                        if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                        output[dst] = lx - ry;
                    }
                    else output[dst] = EvalSlow(op, lv, rightBoxed, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
                }
                break;
            case NumericOp.Mul:
                for (int i = srcStart; i < end; i++, dst++)
                {
                    var lv = left[i];
                    if (lv is double lx)
                    {
                        if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                        output[dst] = lx * ry;
                    }
                    else output[dst] = EvalSlow(op, lv, rightBoxed, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
                }
                break;
            case NumericOp.Div:
                for (int i = srcStart; i < end; i++, dst++)
                {
                    var lv = left[i];
                    if (lv is double lx)
                    {
                        if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                        if (ry == 0) { remaining = rem; ThrowDivisionByZero(); }
                        output[dst] = lx / ry;
                    }
                    else output[dst] = EvalSlow(op, lv, rightBoxed, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
                }
                break;
            case NumericOp.Mod:
                for (int i = srcStart; i < end; i++, dst++)
                {
                    var lv = left[i];
                    if (lv is double lx)
                    {
                        if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                        if (ry == 0) { remaining = rem; ThrowDivisionByZero(); }
                        output[dst] = lx % ry;
                    }
                    else output[dst] = EvalSlow(op, lv, rightBoxed, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
                }
                break;
            case NumericOp.Pow:
                for (int i = srcStart; i < end; i++, dst++)
                {
                    var lv = left[i];
                    if (lv is double lx)
                    {
                        if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                        output[dst] = Power(lx, ry);
                    }
                    else output[dst] = EvalSlow(op, lv, rightBoxed, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
                }
                break;
            case NumericOp.Eq:
                for (int i = srcStart; i < end; i++, dst++)
                {
                    var lv = left[i];
                    if (lv is double lx)
                    {
                        if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                        output[dst] = BoxBool(lx == ry);
                    }
                    else output[dst] = EvalSlow(op, lv, rightBoxed, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
                }
                break;
            case NumericOp.Neq:
                for (int i = srcStart; i < end; i++, dst++)
                {
                    var lv = left[i];
                    if (lv is double lx)
                    {
                        if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                        output[dst] = BoxBool(lx != ry);
                    }
                    else output[dst] = EvalSlow(op, lv, rightBoxed, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
                }
                break;
            case NumericOp.Lt:
                for (int i = srcStart; i < end; i++, dst++)
                {
                    var lv = left[i];
                    if (lv is double lx)
                    {
                        if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                        output[dst] = BoxBool(lx < ry);
                    }
                    else output[dst] = EvalSlow(op, lv, rightBoxed, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
                }
                break;
            case NumericOp.Gt:
                for (int i = srcStart; i < end; i++, dst++)
                {
                    var lv = left[i];
                    if (lv is double lx)
                    {
                        if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                        output[dst] = BoxBool(lx > ry);
                    }
                    else output[dst] = EvalSlow(op, lv, rightBoxed, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
                }
                break;
            case NumericOp.Le:
                for (int i = srcStart; i < end; i++, dst++)
                {
                    var lv = left[i];
                    if (lv is double lx)
                    {
                        if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                        output[dst] = BoxBool(lx <= ry);
                    }
                    else output[dst] = EvalSlow(op, lv, rightBoxed, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
                }
                break;
            case NumericOp.Ge:
                for (int i = srcStart; i < end; i++, dst++)
                {
                    var lv = left[i];
                    if (lv is double lx)
                    {
                        if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                        output[dst] = BoxBool(lx >= ry);
                    }
                    else output[dst] = EvalSlow(op, lv, rightBoxed, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
                }
                break;
            default:
                remaining = rem;
                throw new InvalidOperationException();
        }
        remaining = rem;
        return flat;
    }

    private static bool EvalScalarListRange(
        NumericOp op,
        double lx,
        object leftBoxed,
        object[] right,
        int srcStart,
        int count,
        object[] output,
        int dstStart,
        Native scalarOp,
        MatchMode matchMode,
        int nextDepth,
        ref int remaining)
    {
        bool flat = true;
        int rem = remaining;
        int end = srcStart + count;
        int dst = dstStart;
        switch (op)
        {
            case NumericOp.Add:
                for (int i = srcStart; i < end; i++, dst++)
                {
                    var rv = right[i];
                    if (rv is double ry)
                    {
                        if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                        output[dst] = lx + ry;
                    }
                    else output[dst] = EvalSlow(op, leftBoxed, rv, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
                }
                break;
            case NumericOp.Sub:
                for (int i = srcStart; i < end; i++, dst++)
                {
                    var rv = right[i];
                    if (rv is double ry)
                    {
                        if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                        output[dst] = lx - ry;
                    }
                    else output[dst] = EvalSlow(op, leftBoxed, rv, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
                }
                break;
            case NumericOp.Mul:
                for (int i = srcStart; i < end; i++, dst++)
                {
                    var rv = right[i];
                    if (rv is double ry)
                    {
                        if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                        output[dst] = lx * ry;
                    }
                    else output[dst] = EvalSlow(op, leftBoxed, rv, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
                }
                break;
            case NumericOp.Div:
                for (int i = srcStart; i < end; i++, dst++)
                {
                    var rv = right[i];
                    if (rv is double ry)
                    {
                        if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                        if (ry == 0) { remaining = rem; ThrowDivisionByZero(); }
                        output[dst] = lx / ry;
                    }
                    else output[dst] = EvalSlow(op, leftBoxed, rv, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
                }
                break;
            case NumericOp.Mod:
                for (int i = srcStart; i < end; i++, dst++)
                {
                    var rv = right[i];
                    if (rv is double ry)
                    {
                        if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                        if (ry == 0) { remaining = rem; ThrowDivisionByZero(); }
                        output[dst] = lx % ry;
                    }
                    else output[dst] = EvalSlow(op, leftBoxed, rv, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
                }
                break;
            case NumericOp.Pow:
                for (int i = srcStart; i < end; i++, dst++)
                {
                    var rv = right[i];
                    if (rv is double ry)
                    {
                        if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                        output[dst] = Power(lx, ry);
                    }
                    else output[dst] = EvalSlow(op, leftBoxed, rv, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
                }
                break;
            case NumericOp.Eq:
                for (int i = srcStart; i < end; i++, dst++)
                {
                    var rv = right[i];
                    if (rv is double ry)
                    {
                        if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                        output[dst] = BoxBool(lx == ry);
                    }
                    else output[dst] = EvalSlow(op, leftBoxed, rv, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
                }
                break;
            case NumericOp.Neq:
                for (int i = srcStart; i < end; i++, dst++)
                {
                    var rv = right[i];
                    if (rv is double ry)
                    {
                        if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                        output[dst] = BoxBool(lx != ry);
                    }
                    else output[dst] = EvalSlow(op, leftBoxed, rv, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
                }
                break;
            case NumericOp.Lt:
                for (int i = srcStart; i < end; i++, dst++)
                {
                    var rv = right[i];
                    if (rv is double ry)
                    {
                        if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                        output[dst] = BoxBool(lx < ry);
                    }
                    else output[dst] = EvalSlow(op, leftBoxed, rv, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
                }
                break;
            case NumericOp.Gt:
                for (int i = srcStart; i < end; i++, dst++)
                {
                    var rv = right[i];
                    if (rv is double ry)
                    {
                        if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                        output[dst] = BoxBool(lx > ry);
                    }
                    else output[dst] = EvalSlow(op, leftBoxed, rv, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
                }
                break;
            case NumericOp.Le:
                for (int i = srcStart; i < end; i++, dst++)
                {
                    var rv = right[i];
                    if (rv is double ry)
                    {
                        if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                        output[dst] = BoxBool(lx <= ry);
                    }
                    else output[dst] = EvalSlow(op, leftBoxed, rv, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
                }
                break;
            case NumericOp.Ge:
                for (int i = srcStart; i < end; i++, dst++)
                {
                    var rv = right[i];
                    if (rv is double ry)
                    {
                        if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                        output[dst] = BoxBool(lx >= ry);
                    }
                    else output[dst] = EvalSlow(op, leftBoxed, rv, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
                }
                break;
            default:
                remaining = rem;
                throw new InvalidOperationException();
        }
        remaining = rem;
        return flat;
    }

    private static bool EvalPairedRange(
        NumericOp op,
        object[] left,
        object[] right,
        int count,
        object[] output,
        Native scalarOp,
        MatchMode matchMode,
        int nextDepth,
        ref int remaining)
    {
        bool flat = true;
        int rem = remaining;
        switch (op)
        {
            case NumericOp.Add:
                for (int i = 0; i < count; i++)
                {
                    var lv = left[i];
                    var rv = right[i];
                    if (lv is double lx && rv is double ry)
                    {
                        if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                        output[i] = lx + ry;
                    }
                    else output[i] = EvalSlow(op, lv, rv, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
                }
                break;
            case NumericOp.Sub:
                for (int i = 0; i < count; i++)
                {
                    var lv = left[i];
                    var rv = right[i];
                    if (lv is double lx && rv is double ry)
                    {
                        if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                        output[i] = lx - ry;
                    }
                    else output[i] = EvalSlow(op, lv, rv, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
                }
                break;
            case NumericOp.Mul:
                for (int i = 0; i < count; i++)
                {
                    var lv = left[i];
                    var rv = right[i];
                    if (lv is double lx && rv is double ry)
                    {
                        if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                        output[i] = lx * ry;
                    }
                    else output[i] = EvalSlow(op, lv, rv, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
                }
                break;
            case NumericOp.Div:
                for (int i = 0; i < count; i++)
                {
                    var lv = left[i];
                    var rv = right[i];
                    if (lv is double lx && rv is double ry)
                    {
                        if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                        if (ry == 0) { remaining = rem; ThrowDivisionByZero(); }
                        output[i] = lx / ry;
                    }
                    else output[i] = EvalSlow(op, lv, rv, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
                }
                break;
            case NumericOp.Mod:
                for (int i = 0; i < count; i++)
                {
                    var lv = left[i];
                    var rv = right[i];
                    if (lv is double lx && rv is double ry)
                    {
                        if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                        if (ry == 0) { remaining = rem; ThrowDivisionByZero(); }
                        output[i] = lx % ry;
                    }
                    else output[i] = EvalSlow(op, lv, rv, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
                }
                break;
            case NumericOp.Pow:
                for (int i = 0; i < count; i++)
                {
                    var lv = left[i];
                    var rv = right[i];
                    if (lv is double lx && rv is double ry)
                    {
                        if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                        output[i] = Power(lx, ry);
                    }
                    else output[i] = EvalSlow(op, lv, rv, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
                }
                break;
            case NumericOp.Eq:
                for (int i = 0; i < count; i++)
                {
                    var lv = left[i];
                    var rv = right[i];
                    if (lv is double lx && rv is double ry)
                    {
                        if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                        output[i] = BoxBool(lx == ry);
                    }
                    else output[i] = EvalSlow(op, lv, rv, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
                }
                break;
            case NumericOp.Neq:
                for (int i = 0; i < count; i++)
                {
                    var lv = left[i];
                    var rv = right[i];
                    if (lv is double lx && rv is double ry)
                    {
                        if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                        output[i] = BoxBool(lx != ry);
                    }
                    else output[i] = EvalSlow(op, lv, rv, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
                }
                break;
            case NumericOp.Lt:
                for (int i = 0; i < count; i++)
                {
                    var lv = left[i];
                    var rv = right[i];
                    if (lv is double lx && rv is double ry)
                    {
                        if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                        output[i] = BoxBool(lx < ry);
                    }
                    else output[i] = EvalSlow(op, lv, rv, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
                }
                break;
            case NumericOp.Gt:
                for (int i = 0; i < count; i++)
                {
                    var lv = left[i];
                    var rv = right[i];
                    if (lv is double lx && rv is double ry)
                    {
                        if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                        output[i] = BoxBool(lx > ry);
                    }
                    else output[i] = EvalSlow(op, lv, rv, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
                }
                break;
            case NumericOp.Le:
                for (int i = 0; i < count; i++)
                {
                    var lv = left[i];
                    var rv = right[i];
                    if (lv is double lx && rv is double ry)
                    {
                        if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                        output[i] = BoxBool(lx <= ry);
                    }
                    else output[i] = EvalSlow(op, lv, rv, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
                }
                break;
            case NumericOp.Ge:
                for (int i = 0; i < count; i++)
                {
                    var lv = left[i];
                    var rv = right[i];
                    if (lv is double lx && rv is double ry)
                    {
                        if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                        output[i] = BoxBool(lx >= ry);
                    }
                    else output[i] = EvalSlow(op, lv, rv, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
                }
                break;
            default:
                remaining = rem;
                throw new InvalidOperationException();
        }
        remaining = rem;
        return flat;
    }

    private static bool EvalCycle(
        NumericOp op,
        object[] left,
        object[] right,
        int total,
        object[] output,
        Native scalarOp,
        MatchMode matchMode,
        int nextDepth,
        ref int remaining)
    {
        bool flat = true;
        int rem = remaining;
        int leftLen = left.Length;
        int rightLen = right.Length;
        int li = 0, ri = 0;
        for (int i = 0; i < total; i++)
        {
            var lv = left[li];
            var rv = right[ri];
            if (lv is double lx && rv is double ry)
            {
                if (--rem < 0) { remaining = rem; ThrowEvaluationBudget(); }
                output[i] = EvalDoubleBinary(op, lx, ry, ref rem, ref remaining);
            }
            else
            {
                output[i] = EvalSlow(op, lv, rv, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
            }
            if (++li == leftLen) li = 0;
            if (++ri == rightLen) ri = 0;
        }
        remaining = rem;
        return flat;
    }

    private static bool EvalListNonNumericScalar(
        NumericOp op,
        object[] left,
        object right,
        object[] output,
        Native scalarOp,
        MatchMode matchMode,
        int nextDepth,
        ref int remaining)
    {
        bool flat = true;
        int rem = remaining;
        for (int i = 0; i < left.Length; i++)
            output[i] = EvalSlow(op, left[i], right, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
        remaining = rem;
        return flat;
    }

    private static bool EvalNonNumericScalarList(
        NumericOp op,
        object left,
        object[] right,
        object[] output,
        Native scalarOp,
        MatchMode matchMode,
        int nextDepth,
        ref int remaining)
    {
        bool flat = true;
        int rem = remaining;
        for (int i = 0; i < right.Length; i++)
            output[i] = EvalSlow(op, left, right[i], scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
        remaining = rem;
        return flat;
    }

    private static bool EvalListObjectRange(
        NumericOp op,
        object[] left,
        int srcStart,
        int count,
        object right,
        object[] output,
        int dstStart,
        Native scalarOp,
        MatchMode matchMode,
        int nextDepth,
        ref int remaining)
    {
        bool flat = true;
        int rem = remaining;
        int end = srcStart + count;
        int dst = dstStart;
        for (int i = srcStart; i < end; i++, dst++)
            output[dst] = EvalSlow(op, left[i], right, scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
        remaining = rem;
        return flat;
    }

    private static bool EvalObjectListRange(
        NumericOp op,
        object left,
        object[] right,
        int srcStart,
        int count,
        object[] output,
        int dstStart,
        Native scalarOp,
        MatchMode matchMode,
        int nextDepth,
        ref int remaining)
    {
        bool flat = true;
        int rem = remaining;
        int end = srcStart + count;
        int dst = dstStart;
        for (int i = srcStart; i < end; i++, dst++)
            output[dst] = EvalSlow(op, left, right[i], scalarOp, matchMode, nextDepth, ref rem, ref remaining, ref flat);
        remaining = rem;
        return flat;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static object EvalSlow(
        NumericOp op,
        object lv,
        object rv,
        Native scalarOp,
        MatchMode matchMode,
        int nextDepth,
        ref int rem,
        ref int remaining,
        ref bool flat)
    {
        remaining = rem;
        object res = lv is object[] or Tree || rv is object[] or Tree
            ? MatchBinary(op, lv, rv, scalarOp, matchMode, nextDepth, ref remaining, out _)
            : EvalScalarBinary(op, lv, rv, scalarOp, ref remaining);
        rem = remaining;
        if (res is object[] or Tree) flat = false;
        return res;
    }

    private static object EvalScalarUnary(NumericOp op, object value, Native scalarOp, ref int remaining)
    {
        if (--remaining < 0) ThrowEvaluationBudget();
        if (op == NumericOp.Neg && TryAsDouble(value, out double x))
            return -x;
        return scalarOp([value]);
    }

    private static object EvalScalarBinary(NumericOp op, object left, object right, Native scalarOp, ref int remaining)
    {
        if (--remaining < 0) ThrowEvaluationBudget();
        if (TryAsDouble(left, out double x) && TryAsDouble(right, out double y))
        {
            return op switch
            {
                NumericOp.Add => x + y,
                NumericOp.Sub => x - y,
                NumericOp.Mul => x * y,
                NumericOp.Div => y == 0 ? throw new InvalidOperationException("Division by zero.") : x / y,
                NumericOp.Mod => y == 0 ? throw new InvalidOperationException("Division by zero.") : x % y,
                NumericOp.Pow => Power(x, y),
                NumericOp.Eq => BoxBool(x == y),
                NumericOp.Neq => BoxBool(x != y),
                NumericOp.Lt => BoxBool(x < y),
                NumericOp.Gt => BoxBool(x > y),
                NumericOp.Le => BoxBool(x <= y),
                NumericOp.Ge => BoxBool(x >= y),
                _ => throw new InvalidOperationException()
            };
        }
        return scalarOp([left, right]);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static object EvalDoubleBinary(NumericOp op, double x, double y, ref int rem, ref int remaining) => op switch
    {
        NumericOp.Add => x + y,
        NumericOp.Sub => x - y,
        NumericOp.Mul => x * y,
        NumericOp.Div => y == 0 ? ThrowDivZeroAndSync(rem, ref remaining) : x / y,
        NumericOp.Mod => y == 0 ? ThrowDivZeroAndSync(rem, ref remaining) : x % y,
        NumericOp.Pow => Power(x, y),
        NumericOp.Eq => BoxBool(x == y),
        NumericOp.Neq => BoxBool(x != y),
        NumericOp.Lt => BoxBool(x < y),
        NumericOp.Gt => BoxBool(x > y),
        NumericOp.Le => BoxBool(x <= y),
        NumericOp.Ge => BoxBool(x >= y),
        _ => throw new InvalidOperationException()
    };

    internal static double Power(double x, double y)
    {
        if (y == 2) return x * x;
        double result = Math.Pow(x, y);
        if (double.IsFinite(result)) return result;
        throw new InvalidOperationException(x == 0 ? "Division by zero." : double.IsNaN(result)
            ? "A negative number needs a whole exponent, for example (-2)^3." : "The power is too large.");
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryAsDouble(object v, out double d)
    {
        if (v is double x) { d = x; return true; }
        if (v is int i) { d = i; return true; }
        if (v is long l) { d = l; return true; }
        if (v is float f) { d = f; return true; }
        d = 0;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static object BoxBool(bool value) => value ? BoxedTrue : BoxedFalse;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowEvaluationBudget() =>
        throw new InvalidOperationException("Evaluation budget exceeded.");

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowDivisionByZero() =>
        throw new InvalidOperationException("Division by zero.");

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static object ThrowDivZeroAndSync(int rem, ref int remaining)
    {
        remaining = rem;
        throw new InvalidOperationException("Division by zero.");
    }
}
