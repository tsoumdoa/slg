using System.Linq.Expressions;
using System.Reflection;

namespace Slg;

/// <summary>
/// Turns a lambda into a typed delegate. Every expression has a static CLR type, operations are called
/// without boxing, and called lambdas are placed inline.
/// </summary>
/// <remarks>
/// <para>The interpreter stays the reference. Whatever the compiler does not understand makes it return
/// null, and the lambda is interpreted. Compiled code gives up on an item at anything unusual, such as a
/// division by zero or a result that is not finite. The interpreter then runs that item again and reports
/// the error, so there are no messages here.</para>
/// <para>To support another form, add a case to <see cref="Form"/>.</para>
/// </remarks>
internal sealed class LambdaCompiler
{
    private const int MaxNodes = 2000, MaxDepth = 100;
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly MethodInfo CompareText = typeof(string).GetMethod(nameof(string.CompareOrdinal), [typeof(string), typeof(string)])!;
    private static readonly MethodInfo JoinText = typeof(string).GetMethod(nameof(string.Concat), [typeof(string), typeof(string)])!;
    private static readonly MethodInfo ReadOnce = typeof(Reader).GetMethod(nameof(Reader.Once), Hidden)!;
    private static readonly Expression True = Expression.Constant(true, typeof(object)), False = Expression.Constant(false, typeof(object));

    /// <summary>What is known about a subexpression.</summary>
    private sealed record Value(Type Type, Expression Code)
    {
        /// <summary>A number that is certainly finite.</summary>
        internal bool Finite { get; init; }
        /// <summary>It comes from around the lambda and is the same for every item.</summary>
        internal Slot? Slot { get; init; }
        /// <summary>The value this closure captured. Only for choosing overloads, never part of the code.</summary>
        internal object? Sample { get; init; }
        /// <summary>A list written in the lambda.</summary>
        internal Value[]? Items { get; init; }
        internal Function? Function { get; init; }
        internal bool IsNumber => Type == typeof(double) && Function == null;
        internal bool IsFlag => Type == typeof(bool) && Function == null;
        internal bool IsText => Type == typeof(string) && Function == null;
        internal bool IsList => Type.IsArray && Function == null;
    }

    /// <summary>A function known while compiling: a lambda with its scope, or an operation.</summary>
    private sealed record Function(Lambda? Lambda, Place? Place, TypedOp? Op, Function[]? Cases = null);

    /// <summary>The names in scope: locals of the compiled code, then the scope of a closure.</summary>
    private sealed record Place(Runtime.Scope Env, Slot? Home, string? Name = null, Value? Local = null, Place? Outer = null)
    {
        internal Place With(string name, Value value) => new(Env, Home, name, value, this);
        internal Value? Find(string name)
        {
            for (var p = this; p != null; p = p.Outer)
                if (p.Name == name) return p.Local;
            return null;
        }
        internal bool Contains(string name) => Find(name) != null || Env.ContainsKey(name);
    }

    private readonly Runtime runtime;
    private readonly List<Slot> slots = [];
    private readonly List<object?> samples = [];
    private readonly List<ParameterExpression> locals = [];
    private readonly List<Expression> loads = [];
    private readonly Dictionary<(Slot?, object, Type?), Value?> known = [];
    private readonly ParameterExpression values = Expression.Parameter(typeof(object[]), "values");
    private readonly List<int> lists = [];
    private readonly LabelTarget exit = Expression.Label();
    private List<Expression> code = [];
    private int nodes, depth, deepest, steps;
    private bool threads = true;

    private LambdaCompiler(Runtime runtime) => this.runtime = runtime;

    /// <summary>The code for arguments of these types with the values this closure captured, or null when
    /// something is not supported.</summary>
    /// <param name="result">The type an operation expects, or null for the natural one.</param>
    internal static (LambdaCode Code, object?[] Values)? Compile(Runtime.Closure closure, Type[] arguments, Type? result)
    {
        var compiler = new LambdaCompiler(closure.Owner);
        try { return compiler.Build(closure, arguments, result) is { } code ? (code, [.. compiler.samples]) : null; }
        // Evaluating a captured expression failed. The interpreter reports it if the lambda gets that far.
        catch (Exception e) when (e is not OperationCanceledException) { return null; }
    }

    private LambdaCode? Build(Runtime.Closure closure, Type[] arguments, Type? wanted)
    {
        var parameters = Array.ConvertAll(arguments, t => Expression.Parameter(t));
        var given = Array.ConvertAll(parameters, p => p.Type == typeof(int)
            ? new Value(typeof(double), Expression.Convert(p, typeof(double))) { Finite = true } : new Value(p.Type, p));
        var value = Inline(new Function(closure.Definition, new Place(closure.Env, null), null), given, true);
        if (value == null) return null;
        var output = wanted == null ? Natural(value) : Fits(value, wanted, true) == true ? Pass(value, wanted, true) : null;
        if (output == null) return null;
        if (Kind.IsDisposable(output.Type) || Array.Exists(arguments, Kind.IsDisposable)) threads = false;

        var done = Expression.Parameter(typeof(bool).MakeByRefType(), "done");
        var answer = Local(output.Type);
        code.AddRange([Expression.Assign(answer, output), Expression.Assign(done, Expression.Constant(true)), Expression.Label(exit), answer]);
        var signature = (arguments.Length == 1 ? typeof(Code<,>) : typeof(Code<,,>)).MakeGenericType([.. arguments, output.Type]);
        var function = Expression.Lambda(signature, Expression.Block(locals, [.. loads, .. code]), [values, .. parameters, done]).Compile();
        return new LambdaCode(function, arguments, output.Type, wanted, [.. slots], [.. lists], steps, deepest, threads,
            // An operation means the same in every script.
            closure.Definition.Body is Call { Target: Operation } ? null : closure.Owner.Host, closure.Owner.Inputs);
    }

    private static Expression? Natural(Value value) => value.Function != null ? null : value.Items != null ? Boxed(value) : value.Code;

    // ---- Statements ----

    private ParameterExpression Local(Type type)
    {
        var local = Expression.Variable(type);
        locals.Add(local);
        return local;
    }

    private Value Keep(Value value)
    {
        if (value.Function != null || value.Code is ParameterExpression or ConstantExpression) return value;
        if (value.Items != null) return value with { Items = Array.ConvertAll(value.Items, Keep) };
        if (value.Slot != null) return value;
        var local = Local(value.Type);
        code.Add(Expression.Assign(local, value.Code));
        return value with { Code = local };
    }

    /// <summary>Leave this item to the interpreter unless the condition holds.</summary>
    private void Require(Expression condition) =>
        code.Add(Expression.IfThen(Expression.Not(condition), Expression.Goto(exit)));

    private Value RequireFinite(Value number)
    {
        if (number.Finite) return number;
        number = Keep(number);
        // The difference is NaN for infinity and NaN, and needs no call.
        Require(Expression.Equal(Expression.Subtract(number.Code, number.Code), Expression.Constant(0d)));
        return number with { Finite = true };
    }

    // ---- Expressions ----

    /// <param name="always">The interpreter would evaluate this for every item, whatever its value.</param>
    /// <param name="block">Bindings may hide outer names, as in the body of a lambda.</param>
    private Value? Emit(Expr expr, Place place, bool always, bool block = false)
    {
        if (++nodes > MaxNodes || ++depth > MaxDepth) return null;
        deepest = Math.Max(deepest, depth);
        while (expr is Let binding)
        {
            if (!block && place.Contains(binding.Id)) return null;
            if (Emit(binding.Value, place, always) is not { } value) return null;
            place = place.With(binding.Id, Keep(value));
            expr = binding.Body;
        }
        var result = expr switch
        {
            Number n => Constant(n.Value * runtime.Scale(n.Unit)),
            Text t => new Value(typeof(string), Expression.Constant(t.Value)),
            Name n => Look(n.Id, place),
            Items items => List(items.Values, place, always),
            Lambda lambda => new Value(typeof(Delegate), Expression.Empty()) { Function = new(lambda, place, null) },
            Call call => Call(call, place, always),
            _ => null
        };
        depth--;
        return result;
    }

    private static Value Constant(double n) => new(typeof(double), Expression.Constant(n)) { Finite = double.IsFinite(n) };

    private Value? List(Expr[] expressions, Place place, bool always)
    {
        var items = Emit(expressions, place, always);
        if (items == null || Array.Exists(items, i => i.Function != null)) return null;
        steps += items.Length;
        return new(typeof(object[]), Expression.Empty()) { Items = items };
    }

    private Value[]? Emit(Expr[] expressions, Place place, bool always)
    {
        var result = new Value[expressions.Length];
        for (int i = 0; i < result.Length; i++)
        {
            if (Emit(expressions[i], place, always) is not { } value) return null;
            result[i] = value;
        }
        return result;
    }

    private Value? Look(string name, Place place)
    {
        if (place.Find(name) is { } local) return local;
        if (place.Env.ContainsKey(name)) return Captured(name, place);
        if (!runtime.TryGlobal(name, out var global)) return null;
        return global switch
        {
            double n => Constant(n),
            bool flag => new(typeof(bool), Expression.Constant(flag)),
            Delegate { Target: TypedOp op } => Callable(new Function(null, null, op)),
            Delegate => null,
            _ => Take((null, name, null), index => new Slot.Global(global) { Index = index }, global)
        };
    }

    private static Value Callable(Function function) => new(typeof(Delegate), Expression.Empty()) { Function = function };

    // ---- Values from around the lambda ----

    private Value? Captured(string name, Place place)
    {
        if (known.TryGetValue((place.Home, name, null), out var found)) return found;
        var value = Runtime.Captured(place.Env, name);
        Function Closed(Runtime.Closure c, int index) => new(c.Definition,
            new Place(c.Env, Add(i => new Slot.Callee(name, index, c.Definition) { Index = i, Home = place.Home }, c)), null);
        switch (value)
        {
            case null: return null;
            case Delegate { Target: Runtime.Closure c }: found = Callable(Closed(c, 0)); break;
            case Delegate { Target: Runtime.OverloadSet set }: found = Callable(new Function(null, null, null, set.Cases.Select(Closed).ToArray())); break;
            case Delegate { Target: TypedOp op }:
                Add(i => new Slot.Callee(name, 0, op) { Index = i, Home = place.Home }, op);
                found = Callable(new Function(null, null, op));
                break;
            case Delegate: return null;
            default: return Take((place.Home, name, null), i => new Slot.Captured(name, Kind.Of(value)) { Index = i, Home = place.Home }, value);
        }
        return known[(place.Home, name, null)] = found;
    }

    private Slot Add(Func<int, Slot> create, object sample)
    {
        var slot = create(slots.Count);
        slots.Add(slot);
        samples.Add(sample);
        return slot;
    }

    private Value Take((Slot?, object, Type?) key, Func<int, Slot> create, object sample)
    {
        if (known.TryGetValue(key, out var found) && found != null) return found;
        var slot = Add(create, sample);
        var type = Kind.Of(sample);
        // The list itself. Operations receive a typed array, which is a separate slot.
        var local = Local(type.IsArray ? typeof(object[]) : type);
        loads.Add(slot.Load(local, values));
        var value = new Value(type, local) { Slot = slot, Sample = sample };
        known[key] = value;
        return value;
    }

    private Expression Converted(Value value, Type type, bool convert)
    {
        if (known.TryGetValue((value.Slot, type, type), out var found)) return found!.Code;
        var reader = Reader.Of(type);
        var slot = Add(i => new Slot.Converted(value.Slot!, reader, convert) { Index = i }, reader.Once(value.Sample!, convert)!);
        var local = Local(type);
        loads.Add(slot.Load(local, values));
        known[(value.Slot, type, type)] = new Value(type, local);
        return local;
    }

    /// <summary>Evaluate an expression without parameters once per closure. Only where the interpreter would
    /// evaluate it for the first item too, so nothing is computed that a condition would have skipped.</summary>
    private Value? Hoist(Call call, Place place)
    {
        if (known.TryGetValue((place.Home, call, null), out var found)) return found;
        var value = runtime.Eval(call, place.Env);
        // Every item gets its own Rhino object, as it would from the interpreter.
        return value is Delegate or Tree || Kind.IsDisposable(Kind.Of(value)) ? null
            : Take((place.Home, call, null), i => new Slot.Constant(call, Kind.Of(value)) { Index = i, Home = place.Home }, value);
    }

    private static bool UsesLocals(Expr expr, Place place)
    {
        return Visit(expr, []);

        bool Visit(Expr node, HashSet<string> own)
        {
            while (node is Let let)
            {
                if (Visit(let.Value, own)) return true;
                own = [.. own, let.Id];
                node = let.Body;
            }
            switch (node)
            {
                case Name n: return !own.Contains(n.Id) && place.Find(n.Id) != null;
                case Call call: return Visit(call.Target, own) || Array.Exists(call.Args, a => Visit(a, own));
                case Items items: return Array.Exists(items.Values, v => Visit(v, own));
                case Lambda lambda:
                    for (int i = 0; i < lambda.Parameters.Length; i++)
                    {
                        if (lambda.Defaults[i] is { } value && Visit(value, own)) return true;
                        own = [.. own, lambda.Parameters[i]];
                    }
                    return Visit(lambda.Body, own);
                default: return false;
            }
        }
    }

    // Arithmetic on captured numbers is cheaper inline than as another slot.
    private static bool IsSimple(Expr expr) => expr is Number or Name or Text
        || expr is Call { Target: Name op } call && (!char.IsAsciiLetter(op.Id[0]) && op.Id[0] != '.' || op.Id is "if" or "and" or "or" or "not")
            && Array.TrueForAll(call.Args, IsSimple);

    // ---- Calls ----

    private Value? Call(Call call, Place place, bool always)
    {
        if (always && !IsSimple(call) && !UsesLocals(call, place)) return Hoist(call, place);
        if (call is { IsCache: true, Target: Lambda cached }) return Emit(cached.Body, place, always, block: true);

        Function? function = null;
        if (call.Target is Name name)
        {
            if (!place.Contains(name.Id))
            {
                if (Form(name.Id, call.Args, place, always, out bool handled) is { } value) return value;
                if (handled) return null;
            }
            // Data never hides a function.
            else function = Look(name.Id, place)?.Function;
            if (function == null)
            {
                if (!runtime.TryGlobal(name.Id, out var global) || global is not Delegate { Target: TypedOp op }) return null;
                function = new(null, null, op);
            }
        }
        else if (call.Target is Operation direct) function = new(null, null, direct.Op);
        else function = Emit(call.Target, place, always)?.Function;
        return function != null && Emit(call.Args, place, always) is { } args ? Apply(function, args, always) : null;
    }

    /// <summary>Operators and the forms that decide what to evaluate.</summary>
    /// <param name="handled">The name belongs here, so null means that it is not supported.</param>
    private Value? Form(string name, Expr[] args, Place place, bool always, out bool handled)
    {
        handled = true;
        switch (name, args.Length)
        {
            case ("if", 3):
                return Emit(args[0], place, always) is { IsFlag: true } test
                    ? Choose(test, () => Emit(args[1], place, false), () => Emit(args[2], place, false)) : null;
            case ("and" or "or", 2):
                if (Emit(args[0], place, always) is not { IsFlag: true } first) return null;
                Value? Second() => Emit(args[1], place, false) is { IsFlag: true } second ? second : null;
                Value Known() => new(typeof(bool), Expression.Constant(name == "or"));
                return name == "and" ? Choose(first, Second, Known) : Choose(first, Known, Second);
            case ("not", 1):
                return Emit(args[0], place, always) is { IsFlag: true } flag
                    ? new(typeof(bool), Expression.Not(flag.Code)) : null;
            case ("at", 2):
                return Emit(args, place, always) is { } pair ? At(pair[0], pair[1]) : null;
            case ("len", 1):
                return Emit(args[0], place, always) is { } source ? Length(source) : null;
            case ("-u", 1):
                steps++;
                return Emit(args[0], place, always) is not { Function: null } operand ? null
                    : operand.IsNumber ? new(typeof(double), Expression.Negate(operand.Code)) { Finite = operand.Finite } : Overloaded("neg", [operand]);
            case ("+" or "-" or "*" or "/" or "%" or "==" or "!=" or "<" or ">" or "<=" or ">=", 2):
                steps++;
                return Emit(args, place, always) is { } sides ? Operator(name, sides[0], sides[1]) : null;
            default:
                handled = name is "if" or "and" or "or";
                return null;
        }
    }

    private Value? Operator(string name, Value left, Value right)
    {
        if (left.Function != null || right.Function != null) return null;
        Expression a = left.Code, b = right.Code;
        if (left.IsNumber && right.IsNumber)
        {
            if (name is "/" or "%" && b is not ConstantExpression { Value: not 0d })
            {
                b = Keep(right).Code;
                Require(Expression.NotEqual(b, Expression.Constant(0d)));
            }
            return name switch
            {
                "+" => new(typeof(double), Expression.Add(a, b)),
                "-" => new(typeof(double), Expression.Subtract(a, b)),
                "*" => new(typeof(double), Expression.Multiply(a, b)),
                "/" => new(typeof(double), Expression.Divide(a, b)),
                "%" => new(typeof(double), Expression.Modulo(a, b)),
                _ => Compare(a, b)
            };
        }
        if (left.IsText && right.IsText)
            return name == "+" ? new(typeof(string), Expression.Call(JoinText, a, b))
                : name is "-" or "*" or "/" or "%" ? null
                : Compare(Expression.Call(CompareText, a, b), Expression.Constant(0));
        if (left.IsFlag && right.IsFlag && name is "==" or "!=") return Compare(a, b);
        return Overloaded(name, [left, right]);

        Value Compare(Expression x, Expression y) => new(typeof(bool), name switch
        {
            "==" => Expression.Equal(x, y),
            "!=" => Expression.NotEqual(x, y),
            "<" => Expression.LessThan(x, y),
            ">" => Expression.GreaterThan(x, y),
            "<=" => Expression.LessThanOrEqual(x, y),
            _ => Expression.GreaterThanOrEqual(x, y)
        });
    }

    // Points and vectors bring their own operators.
    private Value? Overloaded(string name, Value[] args) =>
        runtime.HostOperator(name) is { Target: TypedOp op } ? Call(op, args) : null;

    private Value? Choose(Value test, Func<Value?> yes, Func<Value?> no)
    {
        var (first, whenTrue) = Branch(yes);
        var (second, whenFalse) = Branch(no);
        if (first is not { Function: null } || second is not { Function: null }) return null;
        bool finite = first.Finite && second.Finite;
        bool same = first.Type == second.Type && !first.IsList;
        if (same && whenTrue.Count == 0 && whenFalse.Count == 0)
            return new(first.Type, Expression.Condition(test.Code, first.Code, second.Code)) { Finite = finite };
        var type = same ? first.Type : first.IsList && second.IsList ? typeof(object[]) : typeof(object);
        var result = Local(type);
        whenTrue.Add(Expression.Assign(result, same ? first.Code : Expression.Convert(Boxed(first), type)));
        whenFalse.Add(Expression.Assign(result, same ? second.Code : Expression.Convert(Boxed(second), type)));
        code.Add(Expression.IfThenElse(test.Code, Expression.Block(typeof(void), whenTrue), Expression.Block(typeof(void), whenFalse)));
        // Nothing more is known about the items of either list.
        return new(type, result) { Finite = finite };
    }

    private (Value?, List<Expression>) Branch(Func<Value?> emit)
    {
        var outer = code;
        code = [];
        try { return (emit(), code); }
        finally { code = outer; }
    }

    private Value? At(Value list, Value index)
    {
        if (list is not { Slot: not null, IsList: true } || !index.IsNumber || list.Type == typeof(Kind.Nothing[])) return null;
        var type = list.Type.GetElementType()!;
        if (type.IsArray || type == typeof(int)) return null;
        if (Kind.IsDisposable(type)) threads = false;
        steps += 2;
        var items = Converted(list, list.Type, false);
        var i = Whole(index);
        Require(Expression.LessThan(Expression.Convert(i, typeof(uint)), Expression.Convert(Expression.ArrayLength(items), typeof(uint))));
        return Keep(new(type, Expression.ArrayIndex(items, i)) { Finite = true });
    }

    private static Value? Length(Value list) => list.Function != null || list.Type == typeof(object) || list.Type == typeof(Tree) ? null
        : list.Items != null ? Constant(list.Items.Length)
        : list.IsList ? new(typeof(double), Expression.Convert(Expression.ArrayLength(list.Code), typeof(double))) { Finite = true }
        : Constant(1);

    private Value? Apply(Function function, Value[] args, bool always)
    {
        if (function.Op != null) return Call(function.Op, args);
        if (function.Cases == null) return Inline(function, args, always);
        var types = Array.ConvertAll(args, TypeName);
        if (Array.IndexOf(types, null) >= 0) return null;
        var ranked = function.Cases.Select(c => (Case: c, Score: c.Lambda!.Match(types!))).Where(c => c.Score >= 0).ToArray();
        if (ranked.Length == 0) return null;
        int best = ranked.Max(c => c.Score);
        return ranked.Count(c => c.Score == best) == 1 ? Inline(ranked.First(c => c.Score == best).Case, args, always) : null;
    }

    private Value? Inline(Function function, Value[] args, bool always)
    {
        var lambda = function.Lambda!;
        if (args.Length > lambda.Parameters.Length) return null;
        var place = function.Place!;
        for (int i = 0; i < lambda.Parameters.Length; i++)
        {
            var value = i < args.Length ? args[i] : lambda.Defaults[i] is { } standard ? Emit(standard, place, always) : null;
            if (value == null) return null;
            if (lambda.Types[i] is string expected && (TypeName(value) is not { } actual || SlgTypes.Score(actual, expected) < 0)) return null;
            place = place.With(lambda.Parameters[i], Keep(value));
        }
        return Emit(lambda.Body, place, always, block: true);
    }

    /// <summary>The SLG type that a guard sees.</summary>
    private string? TypeName(Value value)
    {
        if (value.Function != null) return "Function";
        if (value.IsList) return "List";
        if (value.Sample != null) return runtime.ArgumentType(value.Sample);
        if (value.Type == typeof(string)) return "Text";
        return Kind.IsExact(value.Type)
            ? runtime.ArgumentType(System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(value.Type)) : null;
    }

    // ---- Operations ----

    // The rule of TypedOp: exact types win over converted ones, across all overloads.
    private Value? Call(TypedOp op, Value[] args)
    {
        if (Array.Exists(args, a => a.Function != null)) return null;
        foreach (bool convert in new[] { false, true })
            foreach (var f in op.Functions)
            {
                if (args.Length < f.Signature.Required || args.Length > f.Parameters.Length) continue;
                bool fits = true;
                for (int i = 0; i < args.Length && fits; i++)
                {
                    if (Fits(args[i], f.Parameters[i].ParameterType, convert) is not { } answer) return null;
                    fits = answer;
                }
                if (fits) return Call(f, op.Units, args, convert);
            }
        return null;
    }

    /// <summary>Whether a parameter accepts a value, or null when only the value itself can tell.</summary>
    private static bool? Fits(Value value, Type type, bool convert)
    {
        if (value.Function != null || type == typeof(Tree) || typeof(Delegate).IsAssignableFrom(type)) return null;
        if (Nullable.GetUnderlyingType(type) is { } inner) return Fits(value, inner, convert);
        if (type == typeof(Slg.Value)) return true;
        if (value.Type == typeof(object)) return null;
        // One item. Lists are matched around it.
        if (type == typeof(object)) return !value.IsList;
        if (type == typeof(object[])) return value.IsList || convert;
        // The code checks that the number is whole.
        if (type == typeof(double) || type == typeof(int)) return value.Type == typeof(int) ? null : value.IsNumber;
        if (value.Slot != null)
        {
            var reader = Reader.Of(type);
            if (reader.Once(value.Sample!, false) != null) return true;
            // A list of fractions today can be one of whole numbers tomorrow, which changes the overload.
            if (type == typeof(int[]) || type == typeof(int[][])) return null;
            if (!convert) return false;
            // A converted curve would need an owner that disposes of it.
            return Kind.IsDisposable(type) ? null : reader.Once(value.Sample!, true) != null;
        }
        if (type.IsArray)
        {
            var item = type.GetElementType()!;
            if (value.IsList && value.Items == null) return null;
            // A single value becomes a list of one.
            if (value.Items == null) return convert ? Fits(value, item, true) : false;
            bool all = true;
            foreach (var v in value.Items)
            {
                if (Fits(v, item, convert) is not { } fits) return null;
                all &= fits;
            }
            return all;
        }
        // A host type that holds a whole list, such as a search tree, belongs outside the loop.
        bool holdsList = Conversions.NameOf(type).EndsWith("[]", StringComparison.Ordinal);
        if (value.IsList) return holdsList ? null : false;
        if (type.IsAssignableFrom(value.Type)) return true;
        if (value.Type.IsAssignableFrom(type)) return null;
        if (!convert) return false;
        if (Conversions.Between(value.Type, type) != null) return true;
        if (Conversions.Score(Conversions.NameOf(value.Type), Conversions.NameOf(type)) < 0) return holdsList ? null : false;
        return holdsList || Kind.IsDisposable(type) || type.IsValueType ? null : true;
    }

    /// <summary>The argument for a parameter that accepts it.</summary>
    private Expression Pass(Value value, Type type, bool convert)
    {
        if (Nullable.GetUnderlyingType(type) is { } inner) return Expression.Convert(Pass(value, inner, convert), type);
        if (type == typeof(object)) return Boxed(value);
        if (type == typeof(Slg.Value)) return Expression.New(type.GetConstructors()[0], Boxed(value));
        if (type == typeof(double)) return RequireFinite(value).Code;
        if (type == typeof(int)) return Whole(value);
        if (value.Type == type && !type.IsArray) return value.Code;
        if (value.Slot != null)
        {
            if (value.IsList) lists.Add(value.Slot.Index);
            return Converted(value, type, convert);
        }
        if (type.IsArray)
        {
            // Only a parameter for any list takes one that was made for this item.
            if (value.IsList && value.Items == null) return value.Code;
            var item = type.GetElementType()!;
            return Expression.NewArrayInit(item, (value.Items ?? [value]).Select(v => Pass(v, item, convert)).ToArray());
        }
        if (type.IsAssignableFrom(value.Type)) return Expression.Convert(value.Code, type);
        if (Conversions.Between(value.Type, type) is { } direct) return Invoke(direct, [value.Code]);
        var converted = Local(type);
        code.Add(Expression.Assign(converted, Expression.TypeAs(
            Expression.Call(Expression.Constant(Reader.Of(type)), ReadOnce, Boxed(value), Expression.Constant(true)), type)));
        Require(Expression.ReferenceNotEqual(converted, Expression.Constant(null)));
        return converted;
    }

    private Expression Whole(Value number)
    {
        number = RequireFinite(number);
        var whole = Local(typeof(int));
        code.Add(Expression.Assign(whole, Expression.Convert(number.Code, typeof(int))));
        Require(Expression.AndAlso(Expression.Equal(Expression.Convert(whole, typeof(double)), number.Code),
            Expression.NotEqual(whole, Expression.Constant(int.MinValue))));
        return whole;
    }

    private static Expression Boxed(Value value) => value.Items != null
        ? Expression.NewArrayInit(typeof(object), value.Items.Select(Boxed))
        : value.Type == typeof(bool) ? Expression.Condition(value.Code, True, False)
        : Expression.Convert(value.Code, typeof(object));

    private static Expression Invoke(Delegate function, IEnumerable<Expression> args) => function.Target == null
        ? Expression.Call(function.Method, args) : Expression.Call(Expression.Constant(function.Target), function.Method, args);

    private Value? Call(TypedFunction f, Units units, Value[] args, bool convert)
    {
        // A number that is not finite is an error even for an overload that does not read it.
        args = Array.ConvertAll(args, a => a.IsNumber ? RequireFinite(a) : a);
        var passed = new List<Expression>();
        int next = 0;
        foreach (var p in f.Function.Method.GetParameters())
        {
            var type = p.ParameterType;
            if (type == typeof(Units)) { passed.Add(Expression.Constant(units)); continue; }
            if (next < args.Length)
            {
                passed.Add(Pass(args[next], type, convert));
                if (Kind.IsDisposable(type) || Kind.IsDisposable(args[next].Type) || IsUnknown(args[next])) threads = false;
            }
            else passed.Add(p.DefaultValue == null ? Expression.Default(type) : Expression.Constant(p.DefaultValue, type));
            next++;
        }
        steps += 10;
        var result = f.Function.Method.ReturnType;
        if (Kind.IsDisposable(result)) threads = false;
        var call = Invoke(f.Function, passed);
        if (result == typeof(double)) return RequireFinite(new(result, call));
        if (result == typeof(int)) return Keep(new(typeof(double), Expression.Convert(call, typeof(double))) { Finite = true });
        var rules = typeof(Result<>).MakeGenericType(result);
        if (result.IsArray || result == typeof(object) || result == typeof(Slg.Value) || Nullable.GetUnderlyingType(result) != null
            || rules.GetProperty(nameof(Result<int>.To), Hidden)!.GetValue(null) != null)
        {
            var boxed = Keep(new(typeof(object), Expression.Call(rules.GetMethod(nameof(Result<int>.Box), Hidden)!, call)));
            return result.IsArray ? Keep(new(typeof(object[]), Expression.Convert(boxed.Code, typeof(object[])))) : boxed;
        }
        var value = Keep(new(result, call));
        if (result != typeof(bool)) Require(Expression.Call(rules.GetMethod(nameof(Result<int>.IsValid), Hidden)!, value.Code));
        return value;
    }

    // Anything can hide in an untyped value, including a Rhino curve.
    private static bool IsUnknown(Value value) => value.Items != null ? Array.Exists(value.Items, IsUnknown)
        : value.Type == typeof(object) || value.Type == typeof(object[]);
}

/// <summary>An operation as a syntax node, so a bare name such as sin can be compiled like a lambda.</summary>
internal sealed record Operation(TypedOp Op) : Expr;
