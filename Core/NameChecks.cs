using System.Collections.Immutable;

namespace Slg;

public sealed partial class Script
{
    // Editor and CLI lint only. Compiling or loading an existing script must
    // still allow deferred evaluation and host-specific operations.
    public void CheckNames(IEnumerable<string>? hostNames = null)
    {
        var known = Builtins.Union(hostNames ?? Editing.KnownOperations).Union(["if", "and", "or"]);
        if (module is Let) Check(module, ImmutableHashSet<string>.Empty, true);
        Check(program, ModuleExports.ToImmutableHashSet().Union(DeclaredInputs.Select(p => p.Id)), false);

        void Check(Expr expr, ImmutableHashSet<string> scope, bool library, bool callable = false)
        {
            while (expr is Let binding)
            {
                Check(binding.Value, scope, library);
                scope = scope.Add(binding.Id);
                expr = binding.Body;
            }
            switch (expr)
            {
                case Name { Id: "if" or "and" or "or" } n when !scope.Contains(n.Id):
                    throw new FormatException(Runtime.BareConditional(n));
                case Name n when !scope.Contains(n.Id) && !known.Contains(n.Id)
                    && (library || callable || n.Id.StartsWith('.')) && !n.Id.StartsWith(':'):
                    var message = Runtime.UnknownMessage(n, known.Concat(scope));
                    if (callable && !library && !n.Id.StartsWith('.'))
                        message += " Define the function above or supply it through lib.";
                    throw new FormatException(message);
                case Call call:
                    if (call is { IsPipe: true, Target: Name { Id: "out" } tap } && !scope.Contains("out") && !known.Contains("out"))
                        throw new FormatException($"{tap.Location}: Use |> out(name) in a result pipeline after the local bindings.");
                    if (call.Target is not Name { Id: "if" or "and" or "or" })
                        Check(call.Target, scope, library, true);
                    bool builtin = call.Target is Name target && !scope.Contains(target.Id);
                    if (builtin && call.Target is Name { Id: "rec" } rec && call.Args.Length is not (2 or 3))
                        throw new FormatException($"{rec.Location}: Use rec(width, height) or rec(plane, width, height).");
                    for (int i = 0; i < call.Args.Length; i++)
                        Check(call.Args[i], scope, library, builtin && call.IsCallback(i));
                    break;
                case Lambda lambda:
                    for (int i = 0; i < lambda.Parameters.Length; i++)
                    {
                        if (lambda.Defaults[i] is Expr value) Check(value, scope, library);
                        scope = scope.Add(lambda.Parameters[i]);
                    }
                    Check(lambda.Body, scope, library);
                    break;
                case Items items:
                    foreach (var item in items.Values) Check(item, scope, library);
                    break;
                case Outputs outputs:
                    foreach (var value in outputs.Values) Check(value, scope, library);
                    break;
            }
        }
    }
}

public static partial class Editing
{
    internal static readonly Lazy<string[]> CatalogNames = new(() => Signatures.Select(s => s.Name)
        .Concat(Members.Values.SelectMany(v => v.Split(' ')).Select(x => "." + x))
        .Concat(["origin", "x", "y", "z", "world_xy", "world_yz", "world_zx", "meter"]).Distinct().ToArray());
    internal static string[] KnownOperations => CatalogNames.Value;
}
