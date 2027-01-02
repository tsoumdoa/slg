namespace Slg;

// Lower short, pure unary callbacks to a numeric stack program once per closure. This costs next to
// nothing, so it serves the loops that are too short for LambdaCompiler.
// Only the final operation can produce a boolean. Everything else (including
// division, units, free variables and host calls) keeps interpreter diagnostics.
internal sealed class NumericCallback
{
    private enum Op : byte { Input, Literal, Add, Sub, Mul, Lt, Gt, Le, Ge, Eq, Ne }
    private readonly record struct Instruction(Op Code, double Value = 0);
    private readonly Instruction[] program;
    internal int Cost { get; }

    private NumericCallback(Instruction[] program)
    {
        this.program = program;
        // Each binary operator charges Eval(call), Eval(target), Invoke.
        // A full binary expression with n operators has n+1 leaf evaluations.
        Cost = 4 * (program.Length / 2) + 1;
    }

    internal static NumericCallback? Create(Lambda lambda, IReadOnlyDictionary<string, object> env)
    {
        if (lambda.Parameters.Length != 1 || lambda.Types[0] is not (null or "Number") ||
            lambda.Body is not Call { Target: Name { Id: "+" or "-" or "*" or "^" or "<" or ">" or "<=" or ">=" or "==" or "!=" } })
            return null;
        Span<Instruction> buffer = stackalloc Instruction[31];
        int count = 0;
        return Emit(lambda.Body, lambda.Parameters[0], env, buffer, ref count, 0)
            ? new NumericCallback(buffer[..count].ToArray()) : null;
    }

    private static bool Emit(Expr expr, string parameter, IReadOnlyDictionary<string, object> env,
        Span<Instruction> buffer, ref int count, int depth)
    {
        if (depth > 8 || count >= buffer.Length) return false;
        switch (expr)
        {
            case Number { Unit: "" } n: buffer[count++] = new(Op.Literal, n.Value); return true;
            case Name n when n.Id == parameter: buffer[count++] = new(Op.Input); return true;
            // x^2 is x * x.
            case Call { Target: Name { Id: "^" } power, Args: [Name or Number, Number { Value: 2, Unit: "" }] args }:
                return Emit(new Call(power with { Id = "*" }, [args[0], args[0]]), parameter, env, buffer, ref count, depth);
            case Call { Target: Name op, Args: [var left, var right] }:
                Op? code = op.Id switch
                {
                    "+" => Op.Add, "-" => Op.Sub, "*" => Op.Mul,
                    "<" => Op.Lt, ">" => Op.Gt, "<=" => Op.Le, ">=" => Op.Ge,
                    "==" => Op.Eq, "!=" => Op.Ne, _ => null
                };
                if (code == null || (depth != 0 && code >= Op.Lt) || env.ContainsKey(op.Id) ||
                    !Emit(left, parameter, env, buffer, ref count, depth + 1) ||
                    !Emit(right, parameter, env, buffer, ref count, depth + 1) || count >= buffer.Length) return false;
                buffer[count++] = new(code.Value);
                return true;
            default: return false;
        }
    }

    internal object Invoke(double x)
    {
        Span<double> stack = stackalloc double[16];
        int n = 0;
        foreach (var instruction in program)
        {
            if (instruction.Code == Op.Input) { stack[n++] = x; continue; }
            if (instruction.Code == Op.Literal) { stack[n++] = instruction.Value; continue; }
            double b = stack[--n], a = stack[n - 1];
            switch (instruction.Code)
            {
                case Op.Add: stack[n - 1] = a + b; break;
                case Op.Sub: stack[n - 1] = a - b; break;
                case Op.Mul: stack[n - 1] = a * b; break;
                case Op.Lt: return a < b;
                case Op.Gt: return a > b;
                case Op.Le: return a <= b;
                case Op.Ge: return a >= b;
                case Op.Eq: return a == b;
                case Op.Ne: return a != b;
            }
        }
        return stack[0];
    }
}
