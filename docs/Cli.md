# SLG from the command line

Use the .NET 8 CLI to try pure SLG expressions, test a shared library, inspect sockets or check formatting before a commit. It runs on Windows, macOS and Linux without Rhino. Geometry and Grasshopper-specific operations require the plug-in.

From the repository root, build the CLI with the .NET 8 SDK or newer.

```powershell
dotnet build Cli -c Release
$slg = 'Cli/bin/Release/net8.0/Slg.Cli.dll'
'range(5) |> map(i -> i * i)' | dotnet $slg run
```

For a packaged CLI, set `$slg` to the path to `Slg.Cli.dll` in the extracted CLI folder. Keep its companion files together. The example prints `{"R":[0,1,4,9,16]}`.

## Commands

| Command | Behavior |
| --- | --- |
| `check [file] [--lib module]` | Parse and discover Core inputs, outputs and public module exports. Prints JSON. |
| `format [file]` | Print the formatted block using the same formatter as the Grasshopper editor. Leaves files untouched. |
| `format [file] --check` | Exit 1 if the block needs formatting. Ignores line endings and trailing newlines. |
| `run [file] [--lib module] [--inputs values.json]` | Run the block and print a JSON object of results. A plain expression returns the key `R`. |

Omit the block file or pass `-` for standard input. Only one of the block, module or JSON data may read standard input. Use `--help` for usage or `--version` for the Core version. Errors go to standard error. Exit codes are 0 for success, 1 for a failed check, file or program, and 2 for invalid arguments.

Checking does not execute functions or validate their argument types. Geometry syntax can be parsed and formatted, but names supplied by Grasshopper such as `origin` may appear as free inputs offline. The Core runtime uses meters for lengths and radians for angles.

## Pass a library and wire values

These commands create two example files in the current directory. Use a scratch directory or choose unused names.

```powershell
'scale = (n: Number, factor = 3) -> n * factor' | Set-Content shared.slg
'out { values: nums |> map(scale), label: name }' | Set-Content block.slg
dotnet $slg check block.slg --lib shared.slg
'{"nums":[2,3],"name":"001"}' | dotnet $slg run block.slg --lib shared.slg --inputs -
```

The output is `{"values":[6,9],"label":"001"}`. Inputs accept finite numbers, booleans, text and arrays, including nested arrays. Input names are case-sensitive. Extra or duplicate keys and nulls are errors. A missing input is an error only when evaluated, so lazy branches work as they do on the canvas.

Use a `$tree` object to preserve full numeric paths and empty branches.

```json
{"nums":{"$tree":{"2;7":[1,2],"8":[]}},"name":"sample"}
```

The same block returns `{"values":{"$tree":{"2;7":[3,6],"8":[]}},"label":"sample"}`. Each branch must contain an array. The CLI preserves lists separately from trees, so a list returned by one block stays a JSON array.
