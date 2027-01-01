namespace Slg;

/// <summary>Keeps the Booleans of SolidOps.cs reachable beside the ones for outlines. Delete this file once the
/// surface kit declares them for solids.</summary>
internal static class SolidBooleans
{
    internal static readonly Op[] All = Array.ConvertAll(new[] { "union", "difference", "intersection" }, name =>
        new Op(name, "Combine two closed solids.", $"{name}(box(2m, 2m, 2m), sphere(1m))",
            (Shape a, Shape b, double? tolerance = null, Units units = default) =>
            {
                var older = new Dictionary<string, object> { ["meter"] = units.Meter, [".volume"] = (Native)(_ => "") };
                SolidOps.Register(older);
                return (object[])((Native)older[name])(tolerance is { } t ? [a.Value, b.Value, t] : [a.Value, b.Value]);
            }) { Shows = ["(a: Brep, b: Brep, [tolerance]) → Brep[]"], NeedsRhino = true });
}
