# Modules: `requires`

A module is a file of procedures and constants that scripts share. `requires` loads one.

```rexx
requires "lib/strings.reqq"

say shout("ahoy")
```

```output
AHOY!
```

with `lib/strings.reqq` beside the script:

```rexx
-- module: lib/strings.reqq
procedure shout(text as string) as string
	return text.ToUpper() || "!"
end shout
```

## Loading modules

A `requires` is written `requires "path"`. The script calls the module's procedures and reads its constants as its own.

The script and every module it loads, directly or through another module, are one program. A module loads once, however
many files require it. A module may require others.

`requires` comes first, with the [`use`](use.md) clauses. Only comments and directives may come before them. Anywhere else,
after a constant or a procedure too, it is [RQ0045](../diagnostics/RQ0045.md).

`requires` is the keyword only before a string, or before `library` ([libraries](libraries.md)) or `package` ([packages](packages.md)) and a string. Assigned or called, it is a name.

## Where the file is found

The host finds the file. The `reqq` command loads modules from disk, relative to the file that requires them. A
script read from standard input counts from the current folder.

A host that loads no modules, which is the default, makes every `requires` [RQ0046](../diagnostics/RQ0046.md). A module
the host does not find is [RQ0047](../diagnostics/RQ0047.md), and one it refuses is [RQ0051](../diagnostics/RQ0051.md).

The `reqq` command refuses a module on a network share, unless the file that requires it is on that share too.

## What a module holds

A module holds procedures, constants, `use`, `requires` and its directives. It is loaded, not run.

- It may [require a library](libraries.md) or [a package](packages.md) too. What it requires and uses, the script has.
- Any other clause is [RQ0197](../diagnostics/RQ0197.md).
- `expose` on a module's procedure is [RQ0199](../diagnostics/RQ0199.md): the module does not know which script loads it.
	A [nested procedure](procedures.md#nested-procedures) in one may expose that procedure's variables.
- `#culture` in a module is [RQ0048](../diagnostics/RQ0048.md).
- A module's `#abutment` and `#checked` are its own ([directives](source.md#directives)).

## Names and places

A module's names join the script's. A procedure or constant of one name in two files is
[RQ0198](../diagnostics/RQ0198.md).

A module does not see the script's names. A call of one of the script's procedures in a module is
[RQ0110](../diagnostics/RQ0110.md), and a use of one of its constants [RQ0100](../diagnostics/RQ0100.md), so a module never needs one
script in particular. Give it what it needs as an argument. It does see every module the program loads: let it `requires` those it
uses, so that it works with any script. When a module requires the script itself back, the script is a module too, and seen.

[`main`](parsing.md#main) does not join: it is what the file does when it is run itself.

In a module, `script.path` and `script.folder` are the module's own ([script arguments](parsing.md#script-arguments)), so
a module finds the files that lie beside it. In a [built program](command.md#building-a-program) they are the program's, for the script and its modules alike.

A diagnostic and a run-time error in a module name the module's file and line. A [trace](trace.md) line for a module's
clause names the module before its line, as in `lib/text.reqq:12 *-* …`. That is its path from the script's folder, made
of the `requires` that loaded it, with `/` on every system. The script's own lines keep the bare number.

## In the REPL and in `interpret`

- In the [REPL](../repl/README.md), an entry may `requires` a module, relative to the folder you are in: the one `reqq` started in, until a
	[`#cd`](../repl/README.md#the-folder-you-are-in). It stays the one of that folder when you leave.
- The module stays for the entries after it, and is read again with each. So an edit to it is in the next entry. A
	module that is not found is left out of that entry only.
- It replaces what earlier entries defined of its names. An entry that defines one of them is
	[RQ0198](../diagnostics/RQ0198.md). To change a module's procedure, edit the module.
- When a module that was not found is back, it replaces what an entry defined of its names meanwhile, with the warning
	[RQ9004](../diagnostics/RQ9004.md).
- A script that `#load` runs keeps its modules in the session too.
- The code of an [`interpret`](interpret.md) may `requires` its own modules, relative to the file the `interpret` is in.
	It sees only those, not the script's. The `reqq` command loads them from the script's folder and the folders in it only
	([RQ0051](../diagnostics/RQ0051.md)); in the REPL, from those you have been in.

## Errors

| Diagnostic | Cause |
|---|---|
| [RQ0045](../diagnostics/RQ0045.md) | a `requires` that does not come first |
| [RQ0046](../diagnostics/RQ0046.md) | a host that loads no modules |
| [RQ0047](../diagnostics/RQ0047.md) | a module the host does not find |
| [RQ0048](../diagnostics/RQ0048.md) | `#culture` in a module |
| [RQ0051](../diagnostics/RQ0051.md) | a module the host refuses to load |
| [RQ0100](../diagnostics/RQ0100.md), [RQ0110](../diagnostics/RQ0110.md) | a constant or a procedure of the script used in a module |
| [RQ0197](../diagnostics/RQ0197.md) | a clause a module cannot hold |
| [RQ0198](../diagnostics/RQ0198.md) | one name declared in two files |
| [RQ0199](../diagnostics/RQ0199.md) | `expose` on a module's procedure |
| [RQ9004](../diagnostics/RQ9004.md) | a warning: a module found again replaced what an entry defined |

## See also

- [Procedures](procedures.md): what a module is made of.
- [Stating what a script needs](use.md): `use`, in a script and in a module.
- [Libraries](libraries.md): `requires library`, for a .NET library.
- [Packages](packages.md): `requires package`, for a NuGet package.
- [`parse`: script arguments](parsing.md#main): `main`, for a file that is both a script and a module.
