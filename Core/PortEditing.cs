using System.Collections.Immutable;
using System.Text;

namespace Slg;

/// <summary>Edit source before applying it through the normal wire migration and undo path.</summary>
public static class PortEditing
{
    public static string Change(string source, bool input, string? oldName, string? newName,
        string expression = "0", string module = "", int index = -1, IReadOnlyList<string>? inputs = null) =>
        Edit(source, input, oldName, newName, expression, module, index, inputs, false);

    public static string SetGuard(string source, string name, string? guard, IReadOnlyList<string> inputs,
        string module = "") => Edit(source, true, name, name, guard?.Trim() ?? "", module, -1, inputs, true);

    private static string Edit(string source, bool input, string? oldName, string? newName,
        string expression, string module, int index, IReadOnlyList<string>? inputs, bool setGuard)
    {
        if (oldName == null && newName == null) throw new FormatException("Choose a port to change.");
        if (newName != null && !Identifier(newName))
            throw new FormatException("Use a port name such as width or top_face, starting with a letter or underscore.");
        if (input && newName == "if") throw new FormatException("Reserved input name 'if'.");

        var (program, tokens, resultStart) = Parser.ParseForPorts(source);
        var script = new Script(source, module, program);
        var names = input ? inputs ?? script.InputNames(Editing.KnownOperations, oldName == null ? null : [oldName]) : script.OutputNames;
        string side = input ? "input" : "output";
        if (index < -1 || index > names.Count)
            throw new FormatException($"Choose an {side} position between 0 and {names.Count}.");
        if (input && inputs != null && (!inputs.Take(script.DeclaredInputs.Count).SequenceEqual(script.DeclaredInputs.Select(p => p.Id))
            || inputs.Any(n => !Identifier(n)) || inputs.Distinct().Count() != inputs.Count))
            throw new FormatException("The input list no longer matches the declarations. Refresh the ports and try again.");
        if (oldName != null && !names.Contains(oldName)) throw new FormatException($"Unknown {side} '{oldName}'.");
        if (!setGuard && oldName == newName) return source;
        if (!setGuard && newName != null && names.Contains(newName)) throw new FormatException($"The {side} '{newName}' already exists.");

        var edits = new List<(int Start, int End, string Text)>();
        int Start(int i) => tokens[i].Position;
        int End(int i) => Start(i) + tokens[i].Text.Length;
        void Replace(int i, string text) => edits.Add((Start(i), End(i), text));
        void Insert(int at, string text) => edits.Add((at, at, text));
        // Collapse gaps left by removed fields, without deleting adjacent comments.
        void Delete(int start, int end, bool leading = false)
        {
            int lo = leading ? End(start - 1) : Start(start);
            int hi = leading ? End(end - 1) : Start(end);
            for (int i = start; i <= end; i++)
            {
                int gapStart = i == start ? lo : End(i - 1);
                int gapEnd = i == end ? hi : Start(i);
                if (!source.AsSpan(gapStart, gapEnd - gapStart).Contains("//", StringComparison.Ordinal)) continue;
                if (lo < gapStart) edits.Add((lo, gapStart, ""));
                lo = gapEnd;
            }
            if (lo < hi) edits.Add((lo, hi, ""));
        }

        var root = program is InputBlock header ? header.Body : program;
        var body = root;
        while (body is Let let) body = let.Body;
        var pipes = body is Outputs outputs ? outputs.Pipes : [];
        if (pipes.Any(p => p.InsertAt >= 0))
        {
            // Freeze inferred names before editing the expressions that suggest them.
            var explicitNames = new StringBuilder(source);
            foreach (var p in pipes.Reverse())
                if (p.InsertAt >= 0) explicitNames.Insert(p.InsertAt, p.Label.Id);
            return Edit(explicitNames.ToString(), input, oldName, newName, expression, module, index, inputs, setGuard);
        }
        int last = tokens.Count - 2;
        if (tokens[last].Text == ";") last--;
        if (setGuard)
        {
            if (expression != "") ValidateGuard(expression);
            var port = script.DeclaredInputs.FirstOrDefault(p => p.Id == oldName);
            if (port == null)
            {
                if (expression == "") return source;
                InsertInput(oldName + ": " + expression, names.TakeWhile(n => n != oldName).Count());
            }
            else
            {
                int token = tokens.FindIndex(t => t.Line == port.Site.Line && t.Column == port.Site.Column);
                if (port.Type == null)
                {
                    if (expression == "") return source;
                    Insert(End(token), ": " + expression);
                }
                else if (expression == "") Delete(token + 1, token + 3, leading: true);
                else Replace(token + 2, expression);
            }
        }
        else if (input)
        {
            var positions = tokens.ToDictionary(t => (t.Line, t.Column), t => t.Position);
            // Renaming an input must not rename a same-named output.
            int shorthand = -1;
            if (oldName != null && tokens[resultStart].Text == "out" && tokens[resultStart + 1].Text == "{")
            {
                int depth = 0;
                for (int i = resultStart + 2; i < last; i++)
                {
                    if (depth == 0 && tokens[i].Text == oldName && tokens[i - 1].Text is "{" or ","
                        && tokens[i + 1].Text is "," or "}") shorthand = Start(i);
                    if (tokens[i].Text is "(" or "{" or "[") depth++;
                    if (tokens[i].Text is ")" or "}" or "]") depth--;
                }
            }
            void Reference(Name name, bool captured)
            {
                if (name.Id == newName)
                    throw new FormatException($"{name.Location}: '{newName}' is already used here. Choose another input name.");
                if (name.Id != oldName) return;
                if (newName == null)
                    throw new FormatException($"{name.Location}: Input '{oldName}' is still referenced. Replace its uses before removing it.");
                if (captured)
                    throw new FormatException($"{name.Location}: '{newName}' would be captured by a local name. Choose another input name.");
                int at = positions[(name.Line, name.Column)];
                if (!source.AsSpan(at).StartsWith(oldName, StringComparison.Ordinal))
                    throw new FormatException($"{name.Location}: Cannot safely rename the implicit operation '{oldName}'.");
                edits.Add((at, at + name.Id.Length, at == shorthand ? oldName + ": " + newName : newName));
            }
            Visit(root, script.ModuleExports.ToImmutableHashSet(), newName, Reference);
            var declared = script.DeclaredInputs.FirstOrDefault(p => p.Id == oldName);
            if (declared != null)
                EditRecord(0, tokens.FindIndex(t => t.Text == "}"));
            else
            {
                if (newName == null) throw new FormatException("Only declared, unused inputs can be removed.");
                string field = newName;
                if (oldName != null) field += " from " + oldName;
                else if (expression.Trim() is not ("" or "0"))
                {
                    string type = expression.Trim();
                    ValidateGuard(type);
                    field += ": " + type;
                }
                if (oldName != null && (inputs != null || index >= 0))
                    index = names.TakeWhile(n => n != oldName).Count();
                InsertInput(field, index);
            }
        }
        else
        {
            if (names.Count == 1 && oldName == "R" && newName == null)
                throw new FormatException("Keep at least one output. Rename R or change its expression instead.");
            if (oldName == null)
            {
                expression = expression.Trim();
                if (expression.Length == 0) throw new FormatException("Enter an output expression.");
                // A single expression cannot inject additional fields or port declarations.
                if (Parser.Parse("out { value: " + expression + " }") is not Outputs { Labels.Length: 1 })
                    throw new FormatException("Enter a single output expression.");
            }
            if (pipes.Length > 0)
                EditPipe();
            else if (tokens[resultStart].Text == "out" && tokens[resultStart + 1].Text == "{")
            {
                if (oldName == null) InsertField(resultStart, last, newName + ": " + expression, index);
                else EditRecord(resultStart, last);
            }
            else if (oldName == null && index == 0)
            {
                Insert(Start(resultStart), $"out {{ {newName}: {expression}, R: ");
                Insert(End(last), " }");
            }
            else
            {
                Insert(Start(resultStart), oldName == null ? "out { R: " : $"out {{ {newName} from R: ");
                Insert(End(last), oldName == null ? $", {newName}: {expression} }}" : " }");
            }
        }

        var result = new StringBuilder();
        int cursor = 0;
        foreach (var edit in edits.Distinct().OrderBy(e => e.Start).ThenBy(e => e.End))
        {
            result.Append(source, cursor, edit.Start - cursor).Append(edit.Text);
            cursor = edit.End;
        }
        string changed = result.Append(source, cursor, source.Length - cursor).ToString();
        var checkedScript = Script.Compile(changed, module);
        checkedScript.InputNames(Editing.KnownOperations);
        return changed;

        void EditPipe()
        {
            int at = oldName == null ? (index < 0 ? names.Count : index) : Array.FindIndex(pipes, p => p.Label.Id == oldName);
            if (oldName != null && newName != null)
            {
                if (at < 0) { Insert(End(last), $" |> out({newName} from R)"); return; }
                int label = pipes[at].Pipe + 3;
                Replace(label, newName);
                if (tokens[label + 1].Text != "from") Insert(End(label), " from " + oldName);
                else if (tokens[label + 2].Text == newName) Delete(label + 1, label + 3, leading: true);
                return;
            }
            if (at < 0) at = pipes.Length; // implicit R
            int first = at == 0 ? resultStart : at > pipes.Length ? last + 1 : pipes[at - 1].Close + 1;
            if (oldName != null)
            {
                if (at < pipes.Length && (names.Count == 1 || tokens[pipes[at].Close + 1].Text == "|>"))
                    Delete(pipes[at].Pipe, pipes[at].Close + 1, leading: true);
                else if (at == 0)
                    Delete(first, pipes[0].Close + (tokens[pipes[0].Close + 1].Text == ";" ? 2 : 1));
                else
                    Delete(first, at == pipes.Length ? last + 1 : pipes[at].Close + 1, leading: true);
                return;
            }

            string newline = source.Contains("\r\n") ? "\r\n" : "\n";
            string stage = $"({expression}) |> out({newName})";
            if (at == 0) Insert(Start(first), stage + newline);
            else if (at == names.Count)
                Insert(End(last), (pipes.Length < names.Count ? " |> out(R)" : "") + newline + stage);
            else if (tokens[first].Text != "|>") Insert(End(first - 1), newline + stage);
            else
            {
                // Inserting an independent output between two stages needs a
                // shared local so the original pipeline still evaluates once.
                var used = tokens.Select(t => t.Text).Concat(script.ModuleExports).ToHashSet();
                foreach (var token in Lexer.Tokens(expression)) used.Add(token.Text);
                var prefix = new StringBuilder();
                string? prior = null;
                int start = resultStart;
                for (int i = 0; i < at; i++)
                {
                    string id = "_stage" + (i + 1);
                    while (!used.Add(id)) id += "_";
                    if (tokens[start].Text == ";") start++;
                    Insert(Start(start), (i == 0 ? "" : newline) + $"{id} = " + (tokens[start].Text == "|>" ? prior + " " : ""));
                    prefix.Append(id).Append(' ').Append(source, Start(pipes[i].Pipe), End(pipes[i].Close) - Start(pipes[i].Pipe)).Append(newline);
                    prior = id;
                    start = pipes[i].Close + 1;
                    edits.Add((Start(pipes[i].Pipe), End(pipes[i].Close), ""));
                }
                Insert(Start(first), newline + prefix + stage + newline + prior + " ");
            }
        }

        void InsertInput(string field, int at)
        {
            // Declared ports precede inferred ones. Freeze only the prefix before
            // the new declaration so the remaining free names stay automatic.
            int count = script.DeclaredInputs.Count;
            if (at > count)
                field = string.Join(", ", names.Skip(count).Take(at - count).Append(field));
            if (program is InputBlock)
                InsertField(0, tokens.FindIndex(t => t.Text == "}"), field, Math.Min(at, count));
            else
            {
                string newline = source.Contains("\r\n") ? "\r\n" : source.Contains('\r') ? "\r" : "\n";
                Insert(Start(0), "in { " + field + " }" + newline);
            }
        }

        void InsertField(int open, int close, string field, int at)
        {
            if (at >= 0)
            {
                int level = 0;
                for (int i = open + 2; i < close; i++)
                {
                    if (at == 0) { Insert(Start(i), field + ", "); return; }
                    if (level == 0 && tokens[i].Text == ",") at--;
                    if (tokens[i].Text is "(" or "{" or "[") level++;
                    if (tokens[i].Text is ")" or "}" or "]") level--;
                }
            }
            int previous = close - 1;
            if (tokens[previous].Text == ",") Insert(Start(previous), ", " + field);
            else Insert(End(previous), ", " + field);
        }

        void EditRecord(int open, int close)
        {
            int first = open + 2;
            int level = 0;
            for (int i = first; i <= close; i++)
            {
                if (i == close || level == 0 && tokens[i].Text == ",")
                {
                    if (tokens[first].Text != oldName) { first = i + 1; continue; }
                    int after = first + 1;
                    if (input && tokens[after].Text == ":") after += 2;
                    bool moved = tokens[after].Text == "from";
                    bool bare = !input && after == i;
                    if (newName != null)
                    {
                        Replace(first, newName);
                        if (bare) Insert(End(first), $" from {oldName}: {oldName}");
                        else if (!moved) Insert(End(after - 1), " from " + oldName);
                        else if (tokens[after + 1].Text == newName) Delete(after, after + 2, leading: true);
                    }
                    else if (input && script.DeclaredInputs.Count == 1)
                        Delete(open, close + (tokens[close + 1].Text == ";" ? 2 : 1));
                    else if (!input && names.Count == 1)
                    {
                        Delete(open, bare ? first : after + (moved ? 3 : 1));
                        Delete(i, close + 1, leading: true);
                    }
                    else if (i < close) Delete(first, i + 1);
                    else Delete(first - 1, i, leading: true);
                    return;
                }
                if (tokens[i].Text is "(" or "{" or "[") level++;
                if (tokens[i].Text is ")" or "}" or "]") level--;
            }
            throw new FormatException($"Cannot locate {side} '{oldName}'.");
        }
    }

    private static void ValidateGuard(string type)
    {
        if (!Identifier(type) || !SlgTypes.Names.Contains(SlgTypes.Canonical(type)))
            throw new FormatException($"Unknown input type '{type}'. Try Number, Curve or Geometry.");
    }

    private static bool Identifier(string text) => text.Length > 0 && !char.IsAsciiDigit(text[0])
        && text.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    // Parameters enter scope after their defaults and local names after their initializer.
    private static void Visit(Expr node, ImmutableHashSet<string> scope, string? target, Action<Name, bool> reference)
    {
        void Walk(Expr value) => Visit(value, scope, target, reference);
        while (node is Let let)
        {
            Visit(let.Value, let.Recursive && !Editing.IsFunction(let.Id) ? scope.Add(let.Id) : scope, target, reference);
            scope = scope.Add(let.Id);
            node = let.Body;
        }
        switch (node)
        {
            case Name name when !scope.Contains(name.Id):
                reference(name, target != null && scope.Contains(target));
                break;
            case Lambda lambda:
                for (int i = 0; i < lambda.Parameters.Length; i++)
                {
                    if (lambda.Defaults[i] is Expr value) Walk(value);
                    scope = scope.Add(lambda.Parameters[i]);
                }
                Walk(lambda.Body);
                break;
            case Call call:
                // Geometry functions can share a name with a data socket in callable slots.
                bool builtin = call.Target is Name op && !scope.Contains(op.Id);
                static bool Shared(Expr expr) => expr is Name name && Editing.IsFunction(name.Id);
                if (!Shared(call.Target)) Walk(call.Target);
                for (int i = 0; i < call.Args.Length; i++)
                    if (!(builtin && call.IsCallback(i) && Shared(call.Args[i]))) Walk(call.Args[i]);
                break;
            case Items items:
                foreach (var item in items.Values) Walk(item);
                break;
            case Outputs outputs:
                foreach (var value in outputs.Values) Walk(value);
                break;
        }
    }
}
