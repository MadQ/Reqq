# Stating what a script needs: `use`

`use` states, at the top of a script, the .NET types and namespaces the script needs. A reader sees them there, and a
script that may not have one stops before anything runs.

```rexx
-- grant: System.IO.Path
use System.IO.Path, System.Text.StringBuilder

say Path.GetExtension("notes.txt")
```

```output
.txt
```

> [!TIP]
> **`use` is mostly optional.**
>
> A script without one runs just the same, once it has its grants. With one, `reqq` can ask for everything in one question:
> answer `a` and it does not ask about that again. Too strict for you? [Turn the sandbox off](command.md#no-sandbox); only
> then do a few names need a `use`, such as those of types outside `System`.

## Forms

A `use` is written `use name {, name}`. Each name is a type's or a namespace's, in full.

In the sandbox, `use` imports nothing. A type the host granted is in scope by its simple name with or without
one. A type the host did not grant is an error at the `use` ([RQ0177](../diagnostics/RQ0177.md))
([.NET interop §1](../design/dotnet-interop.md#stating-what-a-script-needs-use)).

```rexx
use System.Collections.Generic.Dictionary.KeyCollection
use System.Text.StringBuilder

text = StringBuilder("ahoy")
say text.Length
```

```output
4
```

## Types

- Name a type by its qualified name. A simple name is [RQ0019](../diagnostics/RQ0019.md), since `File` says nothing to
	a host that has not granted the type.
- A nested type takes dots too: `use System.Environment.SpecialFolder`. The script then writes `Environment.SpecialFolder`, as
	`SpecialFolder` alone is not in scope.
- A type nested in a generic type is named without type arguments,
	`use System.Collections.Generic.Dictionary.KeyCollection`, or [as code names it](types.md#generic-types-of), with placeholders:
	`use System.Collections.Generic.Dictionary.KeyCollection of (K, V)`.
- A generic type is named by its definition, with placeholders for its type parameters:
	`use System.Collections.Concurrent.ConcurrentDictionary of (K, V)`. Only their number counts.
- There is no `?`: a `use` names the type itself.
- A type that does not exist is [RQ0101](../diagnostics/RQ0101.md).

After a `use` has reported a type the host did not grant, the script's other uses of that type report nothing more. A
type of the same simple name in another namespace is reported as usual.

## Namespaces

`use System.IO` asks for the whole namespace, but for none below it, such as `System.IO.Compression`. It is met only when
the host granted the namespace as one, or an assembly with types in it. Types of it granted one by one do not meet it.

A name without a dot, such as `use Dapper`, is the namespace of one of the script's [libraries](libraries.md), or of what its
[project](projects.md) references. Where none of them has it, it is [RQ0019](../diagnostics/RQ0019.md), as `System` alone is.

An unmet namespace is [RQ0177](../diagnostics/RQ0177.md), and the uses of its types report nothing more.

## Where `use` goes

`use` clauses come first, together with [`requires`](requires.md) clauses. Only comments and directives may come before
them. A `use` anywhere else, after a constant or a procedure or inside a block, is
[RQ0040](../diagnostics/RQ0040.md). A module and the code of an `interpret` may start with their own.

`use` is the keyword only before a type's or a namespace's name. Assigned, declared or called, it is a name: `use = 1`
assigns a variable. `USE A.B` is the instruction in the wrong case ([RQ0021](../diagnostics/RQ0021.md)).

## With the sandbox off

With the [sandbox off](command.md#no-sandbox), every `use` of a type or a namespace that exists is met, unless
the host took the type away (`ReqqEngine.Deny`). There, a `use` also
does what granting what it names would do:

- It settles which type a simple name means. `Timer` is `System.Threading.Timer`, and after `use System.Timers.Timer`, or
	`use System.Timers`, it is that one. A name that two libraries have, with no `use` to choose, is
	[RQ0132](../diagnostics/RQ0132.md).
- It brings a type outside `System` into scope by its simple name. Without one, write the full name.
- It brings the extension methods of a static class, as `use System.Collections.Immutable.ImmutableArray` does for
	`ToImmutableArray`.

In the REPL, it holds for the entries after it.

## In an editor

The light bulb at a type that is not granted, or that is in one of the script's libraries and named by no `use`, adds the `use` at the top. With several missing, it can add all of
them at once.

## Grants

The `reqq` command prints the `--allow` options that grant what is missing. A host that embeds Reqq learns what to grant
from `RunResult.MissingGrants` and `RunResult.MissingNamespaces`.

## Errors

| Diagnostic | Cause |
|---|---|
| [RQ0019](../diagnostics/RQ0019.md) | a name without a dot that is no namespace of a library's |
| [RQ0021](../diagnostics/RQ0021.md) | `use` written with capitals |
| [RQ0040](../diagnostics/RQ0040.md) | a `use` that does not come first |
| [RQ0101](../diagnostics/RQ0101.md) | a type that does not exist |
| [RQ0132](../diagnostics/RQ0132.md) | with the sandbox off, a simple name two libraries have |
| [RQ0177](../diagnostics/RQ0177.md) | a type or namespace the host did not grant |

## See also

- [The `reqq` command](command.md#grants-a-script-asks-for): how it asks for grants.
- [Types](types.md): the types a script has without asking.
- [Modules](requires.md): `requires`, which loads other scripts.
- [Libraries](libraries.md) and [packages](packages.md): `requires library` and `requires package`, whose types need a `use` and no other grant.
- [Install, and a first script](../guide/start/first-script.md#read-a-file): a grant in use.
