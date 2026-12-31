using Grasshopper.Kernel;
using Grasshopper.Kernel.Data;
using Grasshopper.Kernel.Parameters;
using Grasshopper.Kernel.Types;

namespace Slg;

public sealed partial class BlockComponent
{
    // A per-editor snapshot only. Never call CollectData, run user functions or
    // keep a document reference in the language service.
    private IReadOnlyDictionary<string, string> EditorTypes() => new WireHints().Inputs(this);

    private sealed class WireHints
    {
        private const int MaxItems = 4096;
        private readonly Dictionary<BlockComponent, IReadOnlyDictionary<string, string>> cache = [];
        private readonly HashSet<BlockComponent> visiting = [];
        private int remaining = 128;

        public Dictionary<string, string> Inputs(BlockComponent block)
        {
            var types = new Dictionary<string, string>(StringComparer.Ordinal);
            var script = block.compiled;
            if (script == null && HasDeclaration(block.source))
            {
                try { script = Script.Compile(block.source, block.module); }
                catch (FormatException) { /* The draft editor reports invalid source. */ }
            }
            for (int i = 0; i < block.Params.Input.Count - 1; i++)
            {
                var input = block.Params.Input[i];
                if (input.HasProxySources) continue;
                var type = SocketType(script, i, input.NickName);
                bool preserveText = type == "Text";
                string? hint;
                if (input.VolatileDataCount > 0) hint = Inspect(input.VolatileData, preserveText);
                else if (input.SourceCount == 0 && input is Param_GenericObject stored)
                    hint = Inspect(stored.PersistentData, preserveText);
                else
                {
                    hint = null;
                    foreach (var port in input.Sources)
                    {
                        string? next = Output(port, preserveText);
                        if (next == null || hint != null && next != hint)
                        {
                            hint = null;
                            break;
                        }
                        hint = next;
                    }
                }
                if (hint == null) continue;
                if ((type == "Tree" || block.treeInputs.Contains(input.NickName)) && !hint.StartsWith("Tree<", StringComparison.Ordinal))
                {
                    if (hint.EndsWith("[]", StringComparison.Ordinal)) hint = hint[..^2];
                    if (hint.StartsWith("List<", StringComparison.Ordinal)) hint = hint[5..^1];
                    hint = $"Tree<{hint}>";
                }
                else if (type == "List" && !hint.EndsWith("[]", StringComparison.Ordinal) && !hint.Contains('<'))
                    hint += "[]";
                types[input.NickName] = hint;
            }
            return types;
        }

        // An unsolved upstream block has no compiled script yet. Skip an extra
        // parse for ordinary expressions, including names like point and origin.
        private static bool HasDeclaration(ReadOnlySpan<char> source)
        {
            source = source.TrimStart();
            while (source.StartsWith("//"))
            {
                int end = source.IndexOfAny('\r', '\n');
                if (end < 0) return false;
                source = source[end..].TrimStart();
            }
            return source.StartsWith("in") && source.Length > 2 &&
                (source[2] is '{' or '/' || char.IsWhiteSpace(source[2]));
        }

        internal string? Guard(IGH_Param port)
        {
            // SLG validates item guards recursively, without flattening lists or trees.
            var hint = Output(port, preserveText: false);
            if (hint == null && port.VolatileDataCount > MaxItems) hint = ItemType(port.Type);
            if (hint == null) return null;
            if (hint.StartsWith("Tree<", StringComparison.Ordinal) || hint.StartsWith("List<", StringComparison.Ordinal))
                hint = hint[5..^1];
            while (hint.EndsWith("[]", StringComparison.Ordinal)) hint = hint[..^2];
            return SlgTypes.GuardNames.Contains(hint) ? hint : null;
        }

        private string? Output(IGH_Param port, bool preserveText)
        {
            if (port.VolatileDataCount > 0) return Inspect(port.VolatileData, preserveText);
            if (port.Attributes?.Parent?.DocObject is not BlockComponent upstream)
                return ItemType(port.Type);

            if (!cache.TryGetValue(upstream, out var outputs))
            {
                if (remaining-- <= 0 || visiting.Count >= 32 || !visiting.Add(upstream)) return null;
                try
                {
                    outputs = Editing.InferOutputs(upstream.source, Inputs(upstream),
                        string.IsNullOrWhiteSpace(upstream.module) ? null : new Editing.ModuleInfo(upstream.module));
                    cache[upstream] = outputs;
                }
                catch (FormatException) { return null; }
                finally { visiting.Remove(upstream); }
            }
            return outputs.GetValueOrDefault(upstream.legacy ? "R" : port.NickName);
        }

        private static string? Inspect(IGH_Structure data, bool preserveText)
        {
            // A generic wire may carry arbitrary mixtures. Avoid guessing from
            // its first value, and cap inspection time on large definitions.
            if (data.DataCount is 0 or > MaxItems) return null;
            string? type = null;
            foreach (var goo in data.AllData(false))
            {
                if (goo == null) return null;
                var next = OriginalValues.TryGetValue(goo, out var original) ? ItemType(original.GetType())
                    : goo is GH_String or GH_ObjectWrapper { Value: string } ? ItemType(Unwrap(goo, preserveText)?.GetType())
                    : ItemType(goo is GH_ObjectWrapper wrapper ? wrapper.Value?.GetType() : goo.GetType());
                if (next == null || type != null && type != next) return null;
                type = next;
            }
            if (type == null) return null;
            if (data.PathCount != 1 || data.Paths[0].Indices is not [0]) return $"Tree<{type}>";
            return data.DataCount > 1 ? type + "[]" : type;
        }

        private static string? ItemType(Type? type)
        {
            if (type == typeof(GH_Plane)) return "Plane";
            if (type == typeof(GH_Box)) return "Box";
            if (type == typeof(GH_Arc)) return "Arc";
            if (type == typeof(GH_Interval)) return "Interval";
            if (type == typeof(GH_Transform)) return "Transform";
            if (type == typeof(GH_Colour)) return "Color";
            if (type == typeof(GH_String)) return "Text";
            if (type == typeof(GH_Mesh)) return "Mesh";
            if (type == typeof(GH_Brep)) return "Brep";
            if (type == typeof(GH_Point)) return "Point";
            if (type == typeof(GH_Vector)) return "Vector";
            if (type == typeof(GH_Line)) return "Line";
            if (type == typeof(GH_Circle)) return "Circle";
            if (type == typeof(GH_Rectangle)) return "Rectangle";
            if (type == typeof(GH_Curve)) return "Curve";
            // GH_Surface.ScriptVariable() returns a single-face Brep. Direct SLG
            // surfaces have already been recovered from OriginalValues in Inspect.
            if (type == typeof(GH_Surface)) return "Brep";
            if (type == typeof(GH_Boolean)) return "Boolean";
            if (type == typeof(GH_Number) || type == typeof(GH_Integer)) return "Number";
            return Geometry.TypeName(type);
        }
    }
}
