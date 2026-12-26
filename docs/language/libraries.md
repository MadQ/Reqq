# Libraries: `requires library`

A script can use a .NET library of your own, or one you downloaded, that is not part of .NET. `requires library` names its file, and
[`use`](use.md) what the script uses of it.

```rexx
requires library "lib/Acme.Widgets.dll"
use Acme.Widgets

w = Widget("left", 3)
say w.Name "has size" w.Size
say Widget.Largest(w, Widget("right", 9))
```

```output
left has size 3
right (9)
```

A library's types then work as .NET's own do ([types](types.md)): the script is checked against them before it runs.

## Naming its types

A type of the library is in scope once a `use` names it, `use Acme.Widgets.Widget`, or its namespace, as above. Without one it is
[RQ0225](../diagnostics/RQ0225.md), which says where the type is:

```rexx
-- invalid: RQ0225
requires library "lib/Acme.Widgets.dll"
say Widget("left")
```

So a library cannot change what a name in your script means by having a type of that name.

- The `use` needs no other grant: allowing the library allowed its types.
- A type in no namespace, which a `use` cannot name, is in scope at once.
- A library may have types in one of .NET's namespaces, such as `System.IO`. A `use` of that namespace asks for .NET's types in it too,
	as ever ([RQ0177](../diagnostics/RQ0177.md)); name the library's type itself instead.
- Two libraries may each have a type of the same full name. Naming it is [RQ0228](../diagnostics/RQ0228.md); the rest of both works.

## Where the file is found

The path counts from the folder of the file that has the `requires library`, as a [module](requires.md)'s does. In a script from standard
input it counts from the current folder. A file that is not there is [RQ0054](../diagnostics/RQ0054.md).

`requires library` comes first, with `use` and `requires` ([RQ0045](../diagnostics/RQ0045.md)). `library` is a word like any other
everywhere else.

**What the library needs** is loaded with it, from the same folder. Those are not the script's to use: a member of a type
in one of them is [RQ0226](../diagnostics/RQ0226.md) until the script requires that library as well:

```rexx
requires library "lib/Acme.Widgets.dll"
requires library "lib/Acme.Gears.dll"
use Acme.Widgets, Acme.Gears

say Widget("left", 2).Gear.Teeth
```

```output
16
```

**To share a library** between scripts, write a module that requires it. Scripts that require the module have what it requires and uses.

## Allowing it

A library's code is not in the sandbox: it can do anything you can. So `reqq` asks before it loads one, for each script:

```text
> reqq widgets.reqq
reqq: C:\Scripts\widgets.reqq asks for more than a script may use by default:
  to load the library C:\Scripts\lib\Acme.Widgets.dll, whose code can do anything you can
Allow it? [o]nce, [a]lways for this script, until the library changes, [N]o:
```

- **`a` ends when the file changes.** After an update of the library `reqq` asks again, and says that it changed. It does not watch the
	libraries that this one needs.
- **Without asking:** `reqq --allow lib/Acme.Widgets.dll widgets.reqq`, whatever the file holds. The path there counts from the current folder.
- **As an administrator** you can allow a library for one run only. Keep it, and those it needs, where only an administrator can write.
- **With [no sandbox](command.md#no-sandbox)** every library is loaded.
- **In an [`interpret`](interpret.md)** the code can load only the libraries you allowed to the script.

- **In the REPL** there is no question. Type `#allow lib/Acme.Widgets.dll`, as the error says, and the entry again. It holds until you leave the REPL.
- **In Visual Studio Code and Visual Studio** a script is checked against a library with no question, as none of its code runs: the language
	server reads the types from a copy in memory whose methods are empty.

Until it is allowed, a library is [RQ0055](../diagnostics/RQ0055.md). A program that embeds Reqq loads none unless it
[says how](../hosting/permissions.md#libraries) ([RQ0053](../diagnostics/RQ0053.md)).

## What does not work

- **A library with native code of its own in the file,** as C++/CLI makes, works in `reqq`, but the editors mark it RQ0055: what
	runs as such a file loads can't be taken out.
- **NuGet packages** are not fetched. A package's DLL works when it is one file of plain .NET code: take the one for the newest .NET it has from its
	`lib` folder, and those of the packages it needs. One with native code in a `runtimes` folder does not.
- **Two versions** of one library cannot be loaded at once. The second is RQ0055.

## Errors

| Diagnostic | Cause |
|---|---|
| [RQ0045](../diagnostics/RQ0045.md) | a `requires library` that does not come first |
| [RQ0053](../diagnostics/RQ0053.md) | a host that loads no libraries |
| [RQ0054](../diagnostics/RQ0054.md) | a library the host does not find |
| [RQ0055](../diagnostics/RQ0055.md) | a library that is not allowed, or cannot be loaded |
| [RQ0225](../diagnostics/RQ0225.md) | a type of the library that no `use` names |
| [RQ0226](../diagnostics/RQ0226.md) | a type of a library that this one needs |
| [RQ0228](../diagnostics/RQ0228.md) | a type that two of the libraries have |

## See also

- [Modules](requires.md): `requires`, for files of Reqq.
- [Stating what a script needs](use.md): `use`.
- [Projects](projects.md): NuGet packages, and C# projects, for a program that is built.
- [.NET interop](../design/dotnet-interop.md#libraries-of-a-scripts-own-requires-library): why it works this way.
