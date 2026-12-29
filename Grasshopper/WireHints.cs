using Grasshopper.Kernel;
using Grasshopper.Kernel.Data;
using Grasshopper.Kernel.Parameters;
using Grasshopper.Kernel.Types;
using Rhino.Geometry;

namespace Slg;

public sealed partial class BlockComponent
{
    // A per-editor snapshot only. Never call CollectData, run user functions or
    // keep a document reference in the language service.
    private IReadOnlyDictionary<string, string> EditorTypes() => new WireHints().Inputs(this);

    private sealed class WireHints
    {
        private readonly Dictionary<BlockComponent, IReadOnlyDictionary<string, string>> cache = [];
        private readonly HashSet<BlockComponent> visiting = [];
        private int remaining = 128;

        public Dictionary<string, string> Inputs(BlockComponent block)
        {
            var types = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var input in block.DataInputs)
            {
                if (input.HasProxySources) continue;
                string? hint;
                if (input.VolatileDataCount > 0) hint = Inspect(input.VolatileData);
                else if (input.SourceCount == 0 && input is Param_GenericObject stored)
                    hint = Inspect(stored.PersistentData);
                else
                {
                    hint = null;
                    foreach (var port in input.Sources)
                    {
                        string? next = Output(port);
                        if (next == null || hint != null && next != hint)
                        {
                            hint = null;
                            break;
                        }
                        hint = next;
                    }
                }
                if (hint != null) types[input.NickName] = hint;
            }
            return types;
        }

        private string? Output(IGH_Param port)
        {
            if (port.VolatileDataCount > 0) return Inspect(port.VolatileData);
            if (port.Attributes?.Parent?.DocObject is not BlockComponent upstream)
                return ItemType(port.Type);

            if (!cache.TryGetValue(upstream, out var outputs))
            {
                if (remaining-- <= 0 || visiting.Count >= 32 || !visiting.Add(upstream)) return null;
                try
                {
                    outputs = Editing.InferOutputs(upstream.source, Inputs(upstream));
                    cache[upstream] = outputs;
                }
                catch (FormatException) { return null; }
                finally { visiting.Remove(upstream); }
            }
            return outputs.GetValueOrDefault(upstream.legacy ? "R" : port.NickName);
        }

        private static string? Inspect(IGH_Structure data)
        {
            // A generic wire may carry arbitrary mixtures. Avoid guessing from
            // its first value, and cap inspection time on large definitions.
            if (data.DataCount is 0 or > 4096) return null;
            string? type = null;
            foreach (var goo in data.AllData(true))
            {
                var next = ItemType(goo is GH_ObjectWrapper wrapper ? wrapper.Value?.GetType() : goo.GetType());
                if (next == null || type != null && type != next) return null;
                type = next;
            }
            if (type == null) return null;
            if (data.PathCount != 1 || data.Paths[0].Indices is not [0]) return $"Tree<{type}>";
            return data.DataCount > 1 ? type + "[]" : type;
        }

        private static string? ItemType(Type? type)
        {
            if (type == typeof(GH_Point) || type == typeof(Point3d)) return "Point";
            if (type == typeof(GH_Vector) || type == typeof(Vector3d)) return "Vector";
            if (type == typeof(GH_Line) || type == typeof(Line)) return "Line";
            if (type == typeof(GH_Circle) || type == typeof(Circle)) return "Circle";
            if (type == typeof(GH_Rectangle) || type == typeof(Rectangle3d)) return "Rectangle";
            if (type == typeof(GH_Curve) || typeof(Curve).IsAssignableFrom(type)) return "Curve";
            if (type == typeof(GH_Surface) || typeof(Surface).IsAssignableFrom(type)) return "Surface";
            if (type == typeof(GH_Boolean) || type == typeof(bool)) return "Boolean";
            if (type == typeof(GH_Number) || type == typeof(GH_Integer) || type == typeof(double)
                || type == typeof(int) || type == typeof(float)) return "Number";
            return null;
        }
    }
}
