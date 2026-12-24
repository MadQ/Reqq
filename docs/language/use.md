# Stating what a script needs: `use`

`use` states the .NET types and namespaces a script needs ([.NET interop §1](../design/dotnet-interop.md#stating-what-a-script-needs-use)).
It imports nothing: a type the host granted is in scope by its simple name with or without one,
and a type the host did not grant is an error at the `use`
([RQ0177](../diagnostics/RQ0177.md)), before anything runs.

```rexx
-- grant: System.IO.Path
use System.IO.Path, System.Text.StringBuilder

say Path.GetExtension("notes.txt")
```

> [!TIP]
> **`use` is mostly optional.**
>
> A script without one runs just the same, once it has its grants. With one, `reqq` can ask for everything in one question.
> Too strict for you? [Turn the sandbox off](command.md#no-sandbox); only then do a few names need a `use`, such as those of types
> outside `System`.

- A type is named by its qualified name: a simple name is
	[RQ0019](../diagnostics/RQ0019.md), since `File` says nothing to a host that has not granted the
	type. A nested type takes dots too: `use System.Environment.SpecialFolder`, and one nested in a
	generic type is named without type arguments: `use System.Collections.Generic.Dictionary.KeyCollection`.
- A generic type is named by its definition, with placeholders for its type parameters:
	`use System.Collections.Concurrent.ConcurrentDictionary of (K, V)`. Only their number counts.
	No `?`: a `use` names the type itself.
- `use` clauses come first, before the script's first instruction; comments and directives may
	come before them. A `use` anywhere else, in a block or a procedure too, is
	[RQ0040](../diagnostics/RQ0040.md).
- `use` is the keyword only before a type's or a namespace's name. Assigned, declared or called, it is a name:
	`use = 1` is a variable. `USE A.B` is the instruction in the wrong case,
	[RQ0021](../diagnostics/RQ0021.md).
- A type that does not exist is [RQ0101](../diagnostics/RQ0101.md). Once a `use` has reported a
	type the host did not grant, the script's uses of that type report nothing more; a type of the
	same simple name in another namespace is reported as before.
- `use` names a namespace too: `use System.IO` asks for all of it, and is met only when the host
	granted the namespace as one; its types granted one by one do not meet it. Unmet, it is
	[RQ0177](../diagnostics/RQ0177.md), and the uses of the namespace's types report nothing more.
- A host learns what to grant from `RunResult.MissingGrants` and `RunResult.MissingNamespaces`,
	and the `reqq` command prints the `--allow` options that grant it.
