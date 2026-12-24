# Modules: `requires`

```rexx
requires "lib/strings.reqq"

say shout("ahoy")
```

with `lib/strings.reqq` beside the script:

```rexx
-- module: lib/strings.reqq
procedure shout(text as string) as string
	return text.ToUpper() || "!"
end shout
```

- `requires "path"` loads a module: a file of procedures and constants, which the script calls
	and reads as its own. The script and every module it loads, directly or through another
	module, are one program; a module loads once however many files require it.
- `requires` comes first, with the `use` clauses, before the file's first instruction; anywhere
	else is [RQ0045](../diagnostics/RQ0045.md). A module may require others.
- `requires` is the keyword only before a string. Assigned or called, it is a name.
- The host finds the file. A host that loads no modules, the default, makes every `requires`
	[RQ0046](../diagnostics/RQ0046.md); a module the host does not find is
	[RQ0047](../diagnostics/RQ0047.md). The `reqq` command loads modules from disk, relative to the
	file that requires them.
- In the REPL, an entry may `requires` a module, relative to the folder `reqq` started in. The
	module stays for the entries after it and is read again with each, so an edit to it is in the
	next entry. It replaces what earlier entries defined of its names; an entry that defines one
	of them is [RQ0198](../diagnostics/RQ0198.md). A script `#load` runs keeps its modules in the
	session too.
- The code of an `interpret` may `requires` its own modules, relative to the file the
	`interpret` is in. It sees only those, not the script's.
- A module holds procedures, constants, `use`, `requires` and its directives. Any other clause is
	[RQ0197](../diagnostics/RQ0197.md); `expose` on a module's procedure is
	[RQ0199](../diagnostics/RQ0199.md); `#culture` in a module is
	[RQ0048](../diagnostics/RQ0048.md). Its `#abutment` and `#checked` are its own.
- A module's names join the script's: a procedure or constant of one name in two files is
	[RQ0198](../diagnostics/RQ0198.md). Its [`main`](parsing.md#main) does not: that is what the file does when it is run itself.
- A diagnostic and a run-time error in a module name the module's file and line. A trace line
	for a module's clause names the module before its line, `lib/text.reqq:12 *-* …`: its path
	from the script's folder, made of the `requires` that loaded it, with `/` on every system.
	The script's own lines keep the bare number.
