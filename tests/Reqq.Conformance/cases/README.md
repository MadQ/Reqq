# Conformance cases

Reqq programs with their expected results. The conformance suite runs every case on
every execution tier, and a case passes only when each tier gives the expected result.
A case that can be built into a program (`reqq --build`) is also built, and the program must give that result too
(`BuiltPrograms.cs`).

It also runs the samples of the documentation: those of the run-time diagnostics' pages
(`docs/diagnostics/RQ1*.md`), which must fail as the page says, and those of the language
reference (`docs/language/`), the guides (`docs/guide/`, `hosting/`, `repl/`) and of the top-level
`README.md`, which must compile and run without an error or a warning, warn as a `-- warning:` marker says, or fail exactly as an `-- invalid:` marker
says, and write the same on every tier. An ` ```output ` fence below a sample, before the next one, must be exactly
what it writes; without one, what it writes is not checked against the page. A sample takes the lines a case takes (below). One whose
setup would distract a reader may hide it in an HTML comment directly above its fence, which a
rendered page does not show, as the README's sample hides its grants and its argument:

````
<!--
-- grant: System.IO.Directory System.IO.File
-- argument: .
-->
```rexx
…
```
````

A page that shows a piece of a script in `samples/` puts `<!-- from: samples/rename.reqq -->` right above
the fence. The piece is not run; the script must have it, word for word (`DocumentationTests.cs`, which also
checks every link in `docs/` and that `docs/toc.json` has every page).

The scripts of `samples/` are not cases: `SampleTests.cs` runs them, on every tier too, with files and
programs' answers of the test's own.

## Format

A case is a `.reqq` file, in a folder per area (`cases/loops/`, `cases/numbers/`, …), with
what it should do next to it:

- **`<name>.out`** holds the output the program must write, exactly. Lines end with LF. A case
	with no `.out` file must write nothing.
- **A run-time error** is the last line of the `.out` file: `!! RQ1000` for one of Reqq's own
	errors (its ID), `!! OverflowException` for a .NET exception (the type's name). The output
	written before the error comes first.
- **The value a run ends with**, when it is not null (an `exit 2`, say), is the last line of
	the `.out` file: `=> 2`. It is there so that each tier is seen to hand the host the same value.
- **Compile-time errors** are a first line of the `.reqq` file of the form
	`-- invalid: RQ0102 RQ0100`: the IDs of every diagnostic the program must report, in source
	order. Such a case does not run, so it has no `.out` file. It is the marker the pages in
	`docs/diagnostics/` use.
- **Warnings** are a first line `-- warning: RQ0205`, or `-- info: RQ0224` for a hint: the IDs of every diagnostic the program
	must report, in source order, all of them warnings. Unlike an invalid case, it runs, and its
	output is checked against the `.out` file. A warning's page marks its samples the same way.

- **Grants** are lines of the form `-- grant: System.Threading.Tasks.Task System.Threading.Tasks.ValueTask`1`,
	anywhere in the `.reqq` file: the types the host grants the case on top of the safe core, by
	the full names `Type.GetType` takes (a generic type by its definition, with its backtick and
	arity). Names are separated by white space, so a type that needs its assembly named is written
	`System.Timers.Timer,System.ComponentModel.TypeConverter`, with no space after the comma. A name
	that is no type is a namespace, granted as `ReqqEngine.AllowNamespace` grants it. A case without
	one runs with the safe core alone. The binder's diagnostic pages use the same line, which the
	Semantics tests read when they bind those pages' samples.

- **Denials** are lines of the form `-- deny: System.IO.File`, anywhere in the `.reqq` file: the
	types the host takes away (`ReqqEngine.Deny`), whatever granted them, by full name.

- **Arguments** are lines of the form `-- argument: two words`, anywhere in the `.reqq` file: one
	argument each, in order, which the host passes to the run for `parse arg`. The argument is the
	rest of the line after the one blank, so it may hold blanks; `-- argument:` alone is an empty
	one. A case without one runs with no arguments.

- **Input** is lines of the form `-- input: a line`, anywhere in the `.reqq` file: the lines the
	host gives the run for `parse pull`, in order, each the rest of the line after the one blank;
	`-- input:` alone is an empty line. A case without one runs with no input, so its `parse pull`
	is RQ1014. A sample on a run-time diagnostic's page takes the same lines.

- **Modules** a case `requires` are files beside it, found as the `reqq` command finds them:
	relative to the file that requires them. They go in a `lib/` folder, which holds no cases
	(`cases/modules/lib/`), so a module is not run as a case of its own. On a page of
	`docs/`, which has no files beside it, a module is a sample whose first line is
	`-- module: lib/text.reqq`: it is not run, and the page's other samples may require it by that
	name. A line `-- modules: off`, in a case or a sample, is a host that loads no modules.

- **Libraries** a case names with `requires library` are found the same way. The two there are, `Acme.Widgets` and `Acme.Gears`, are
	projects in `tests/libraries/`, which the build copies to `cases/libraries/lib/`. A page of `docs/` requires them as `lib/Acme.Widgets.dll`.

- **Packages** a case names with `requires package` are `Acme.Widgets` 1.2.0, which needs `Acme.Gears`, and `Acme.Gears` 1.0.0, made of the same
	libraries (`ConformanceRunner.Packages`). Nothing is fetched: that is what `Reqq.Packages.Tests` are for.

- **No script threads:** a line `-- threads: off`, in a case or a sample, is a host that gives the
	script none (`ReqqEngine.ScriptThreads`), as a browser or WASI has none: it runs on the test's
	thread, each async body to its end on its caller's, and an `await` of a task that is not done is
	RQ1017.

- **Environments** are lines of the form `-- address: echo log`, anywhere in the `.reqq` file:
	the `address` environments the host registers, from the suite's own (`RegisterEnvironment` in `ConformanceRunner.cs` lists them all), each showing another
	part of what a handler gets. `echo` returns the command's format and each argument's type and
	text (`select {0} <- [Int32 5]`); `count` returns its number of arguments, an `int` (`db` is the same handler, under the name the
language reference's samples give the database they talk to); `log`
	writes it formatted to the output as `log: …` and returns nothing; `fail` throws an
	`InvalidOperationException`; `feed` returns the format and the command's input (`x <- [a\n]`, or `x <- no input`),
	and `sort` the input's lines, sorted. A case without one has no environments.

- **Exposed names** are lines of the form `-- expose: greeting = "ahoy"` or `-- property: total =
	0`, anywhere in the `.reqq` file: a value the host exposes (`ReqqEngine.Expose`), or a property
	with a getter and a setter over a value of the run's own (`ReqqEngine.ExposeProperty`), so a
	case that assigns it reads back what it gave. The value is a string in double quotes or an
	`int`. The binder's tests and the IL tier's take the same lines, as the type is all binding
	needs.

- **REPL transcripts** are `.repl` files in `cases/repl/`: each line is typed into the REPL's
	loop (language design §13), comments included, and the `.out` file holds what the entries
	write, with each error as `!! (1,5) RQ0100` (its place in the entry and its ID) or `!! RQ0100`
	when it has no place, and `=> 3` when an entry ends the session with `exit 3`. A transcript runs
	once, on the interpreter, as every REPL entry does. `-- grant:` lines work as in a case, and
	`#allow` grants as the `reqq` command's does. `#address echo` adds an environment `echo`, whose
	command gives its own text, as the command's `#address shell` adds `shell`; it also allows
	`!`, whose commands write themselves (`!fail` gives exit code 3, `!halt` is stopped). `#cd` goes to a
	folder for the transcript alone. A `#load` path is taken from the transcript's
	folder: the scripts transcripts load are in `cases/repl/loaded/`, as `.rq` files, which the
	script cases (`.reqq`) leave alone. An entry's `requires` counts from the transcript's folder
	too; the modules transcripts require are in `cases/repl/lib/`.

Cases run with the invariant culture (`Culture` on the engine), so `1.5` is written `1.5`
everywhere.

Keep a case to one subject, and say in a comment at its top what it checks and why the
expected output is what it is.
