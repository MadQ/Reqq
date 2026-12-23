# Syntax

How Reqq tokens are put together into clauses, blocks and expressions. This is the reference:
what the parser does. Why it does it is in the
[language design](../design/language-design.md). Tokens are described in
[lexical structure](lexical-structure.md).

## Clauses

A program is a sequence of **clauses**. A clause ends at a newline or `;`, except inside brackets
and before a line that starts with `.` (see [lexical structure](lexical-structure.md)). What a clause is depends on its first one or
two tokens, in this order:

| Starts with | Clause |
|---|---|
| a directive line, `#…` | directive |
| a name and `:` | label |
| a name and `as` | declaration |
| a name and `=` (or `+=`, `-=`, `*=`, `/=`, `%=`, `**=`, `\|\|=`) | assignment |
| a keyword that starts an instruction | that instruction |
| anything else | an expression: an assignment to a member or an indexer, or a call |

Keywords are not reserved. The second token decides first, so `say = 5` assigns to a variable
called `say`, while `say 5` is the instruction.

```rexx
say = 5
say say
```

A keyword in another case (`SAY`) is reported ([RQ0021](../diagnostics/RQ0021.md)) and parsed as
the keyword, unless a glued `(` or a `.` shows that it is a name: `Exit(1)` calls a method.

### Declarations and assignments

```rexx
count as int
rate as decimal = 0.5m
items as List? of string = null
count = 3
count += 1
words = Dictionary of (string, int) default 0
words["ahoy"] += 1
```

- A declaration declares one name: `name as Type [= value]`.
- Without a value, a variable starts at its type's default (`0`, `false`), a `string` as `""`, and
	a sequence empty: `items as List of int` holds an empty list, ready for `items.Add(1)`. A
	collection interface starts as its obvious class (`IList of int` as a `List of int`,
	`IDictionary` as a `Dictionary`, `ISet` as a `HashSet`), and a type with no parameterless
	constructor as its own `Empty`. One that has neither (`IGrouping`, a LINQ result) starts as
	null, which every read of a sequence takes as empty. A type that may be null starts as null:
	`items as List? of int`.
- **`Dictionary of (K, V) default v`** makes a dictionary whose missing keys read as `v`, as a
	Rexx stem's default does: `words["nope"]` is `0` above, where a plain dictionary throws
	`KeyNotFoundException`. Reading a missing key does not add it; writing it does. A declaration
	says the same, and starts empty: `words as Dictionary of (string, int) default 0`. The
	dictionary is a `Reqq.Runtime.DefaultDictionary`, which derives from `Dictionary`: seen as a
	plain `Dictionary` (a variable of that type, or .NET code), it has C#'s indexer. `default`
	takes one operand, as a unary operator does: write `default (limit + 1)` for more. It follows
	a dictionary type with no `?` ([RQ0182](../diagnostics/RQ0182.md)), and a declaration with
	`default` takes no value ([RQ0183](../diagnostics/RQ0183.md)).
- An assignment's target is a name, a member (`a.b`) or an indexer (`a[i]`); anything else is
	[RQ0023](../diagnostics/RQ0023.md). Inside an expression, `=` compares.

### Constants

```rexx
constant MaxRetries = 3
constant Greeting = "hello"
constant Limit as byte = 200
constant Tau = 2 * 3.14159

say retry()            -- try 3 of 3

procedure retry(times as int = MaxRetries) as string
	return "try" times "of" MaxRetries
end retry
```

- `constant Name [as Type] = value` names a value known when the script compiles: literals, enum
	members, other constants, and operators and casts on them. Anything else is
	[RQ0191](../diagnostics/RQ0191.md); the value is required ([RQ0042](../diagnostics/RQ0042.md)).
	`null` needs a type: `constant None as string = null`.
- A use of a constant is its value, as if the literal were written there: `small as byte = Limit`
	converts as `small as byte = 200` does.
- A constant holds for its whole scope, above its line too. Its value sees only the constants
	above it.
- Every procedure sees the script's constants without `expose`, which is
	[RQ0193](../diagnostics/RQ0193.md) for a constant. A constant in a procedure is that
	procedure's, and one in a block lambda (`lam … do … end`) that lambda's.
- Nothing assigns a constant ([RQ0192](../diagnostics/RQ0192.md)), and its name is not declared
	again, as a constant, a variable or a parameter ([RQ0104](../diagnostics/RQ0104.md)).
- `constant` is a keyword only before a name and its `=` or `as`: `constant = 1` assigns a variable
	named `constant`.

### Read-only variables

```rexx
readonly Started = DateTime.Now
readonly Name as string = "report"
readonly Items = List of int()
Items.Add(4)

say Name Items.Count (Started.Year > 2000)    -- report 1 True
say first()                                    -- 4

procedure first as int expose Items
	return Items[0]
end first
```

- `readonly Name [as Type] = value` declares a variable that only this clause sets: any value,
	known only when the script runs, of the type given or the value's own. The value is required
	([RQ0042](../diagnostics/RQ0042.md)).
- Nothing else assigns it ([RQ0203](../diagnostics/RQ0203.md)): not `=`, a compound assignment, a
	loop's variable, a `parse` target, a deconstruction, an `out` or `ref` argument, or a struct's
	field or property through it. The clause run again, in a loop, sets it again.
- It is shallow, as C#'s `readonly`: the list in `Items` can change, the variable cannot.
- Otherwise it is a variable: it exists from its line ([RQ0100](../diagnostics/RQ0100.md) above
	it), its name is declared once ([RQ0104](../diagnostics/RQ0104.md)), a procedure sees it through
	`expose` and a lambda as it sees any variable, both read-only. An `interpret` gives it to its code
	with `using`, not `expose` ([RQ0181](../diagnostics/RQ0181.md)). A REPL entry's stays read-only in
	later entries, until one declares the name again.
- A value known when the script compiles is better a [constant](#constants), which every procedure
	sees without `expose`.
- `readonly` is a keyword only before a name and its `=` or `as`: `readonly = 1` assigns a variable
	named `readonly`.

### Calls and commands

A call is a clause on its own, and its result is discarded. Any other expression is
[RQ0022](../diagnostics/RQ0022.md). Inside a `do address` block, a clause that starts with a
string is a command for the host instead ([host commands](address.md)).

```rexx
names = List of string()
names.Add("Ada")
call log "done"
call log("done")

procedure log(message as string)
	say message
end
```

`call` takes its arguments either without parentheses, separated by commas, or in a glued
argument list.

### Labels

`name:` labels the clause after it, which may follow on the same line. A label names a `do` or a
`select` for `leave`, `iterate` and `end`.

## Instructions

| Instruction | Form |
|---|---|
| `say` | `say [expression]` |
| `warn` | `warn [expression]`: as `say`, to the [error output](#warn) |
| `nop` | `nop` |
| `return`, `exit`, `raise` | `keyword [expression]` |
| `trace` | `trace [[?]off \| labels \| all \| results]`<br>`trace ?`<br>`trace value expression` |
| `leave`, `iterate` | `keyword [name]` |
| `jump` | `jump [anyway] label` |
| `call` | `call callee [arguments]` |
| `address` | `address environment command` |
| `use` | `use type {, type}` |
| `interpret` | `interpret expression [expose names] [using names]` |
| `parse` | `parse [upper \| lower] [caseless] var name [template]`<br>`parse [upper \| lower] [caseless] value [expression] with [template]`<br>`parse [upper \| lower] [caseless] arg [template] {, [template]}`<br>`parse [upper \| lower] [caseless] pull [template]` |
| `if`, `do`, `select`, `procedure` | blocks, below |

Rexx's `arg` and `pull` alone are not Reqq ([RQ0036](../diagnostics/RQ0036.md)); followed by `(`, `[` or
`.` with no blank between, either word is a name, as any keyword is.

### `warn`

`warn` writes a line as `say` does, but to the host's error output (`ReqqEngine.ErrorOutput`), or its output when
it has none. The `reqq` command's is standard error, so a message stays out of what the script says, which may be
piped on. It needs no grant, and it is no error: the script goes on. A script with a procedure called `warn` of
its own calls it with `call`, as `warn("…")` at the start of a clause is the instruction.

```rexx
parse arg name
if name is null then do
	warn "no name given: greeting everybody"
	name = "everybody"
end
say "hello" name
```

### `address`

`address environment command` sends a command to an environment the host registered:
[host commands](address.md) says what it does. Here is what the parser takes.

- The environment is a name, and the command an expression. As a clause it is the instruction;
	in an expression, `address` is the keyword only when a name and a string follow it on the same
	line, and otherwise it is a name. In an expression it takes the rest of the expression:
	`(address db "…") + 1`.
- `with input expression` may follow the command: the text it is given ([input](address.md#input)).
- `address environment` with no command is [RQ0039](../diagnostics/RQ0039.md), except as the
	header of a `do` block, below.

### `use`

`use` states the .NET types and namespaces a script needs ([.NET interop §1](../design/dotnet-interop.md#stating-what-a-script-needs-use)).
It imports nothing: a type the host granted is in scope by its simple name with or without one,
and a type the host did not grant is an error at the `use`
([RQ0177](../diagnostics/RQ0177.md)), before anything runs.

```rexx
-- grant: System.IO.Path
use System.IO.Path, System.Text.StringBuilder

say Path.GetExtension("notes.txt")
```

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

### `requires`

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
	[RQ0198](../diagnostics/RQ0198.md).
- A diagnostic and a run-time error in a module name the module's file and line. A trace line
	for a module's clause names the module before its line, `lib/text.reqq:12 *-* …`: its path
	from the script's folder, made of the `requires` that loaded it, with `/` on every system.
	The script's own lines keep the bare number.

### `interpret`

`interpret code` compiles a string when the statement runs, and runs it
([language design §9](../design/language-design.md#9-interpret)).

```rexx
operation = "*"
interpret "say 6" operation "7"
```

`expose` and `using` give the code some of the script's variables: it may assign the ones
`expose` lists, and only read the ones `using` lists.

```rexx
total = 10
factor = 3
interpret "total = total * factor" expose total using factor
say total              -- 30
```

- The code is a `string`, or a `dynamic` value that holds one, which is checked when the
	`interpret` runs. Any other type is [RQ0102](../diagnostics/RQ0102.md), as a number is not text.
	A null string is empty code, which does nothing.
- The code sees none of the script's variables or procedures, except the variables its lists
	give it. Its other variables and procedures are its own, and are gone when it ends.
- `using` gives the code a constant as its value, which the code reads as a variable; `expose`
	cannot give one ([RQ0193](../diagnostics/RQ0193.md)).
- **The lists.** An `interpret` may have an `expose` list, a `using` list, or both, in either
	order.
	- A listed variable is shared with the code, not copied: what the code assigns is what the
		script reads afterwards, and a lambda the code makes keeps sharing it after the code ends.
	- Assigning a `using` variable in the code, in any way, is [RQ0179](../diagnostics/RQ0179.md).
		Only the variable is read-only: the code may still change the object it holds.
	- Each name must be a variable there ([RQ0100](../diagnostics/RQ0100.md)), listed once
		([RQ0180](../diagnostics/RQ0180.md)). One that may not be assigned there, such as a
		`do using` variable, cannot be `expose`d ([RQ0181](../diagnostics/RQ0181.md)).
	- In the code, a listed variable is a top-level variable: the code's procedures `expose` it to
		see it, and the code's own `interpret` may list it again.
- It is in the script's run: its `say` writes to the script's output, its `parse arg` reads the
	script's arguments, and it has the script's grants and `address` environments. `exit` in it
	ends the script; `return` at its top level ends the code alone.
- It takes the script's `#abutment` and `#checked` modes and its culture, unless it starts
	with directives of its own ([lexical structure](lexical-structure.md#directives)), and may
	start with `use`.
- It runs on the interpreter, whichever tier runs the script, and each `interpret` counts as a
	call: code that interprets itself without end is [RQ1003](../diagnostics/RQ1003.md).
- Code that does not compile is the run-time error [RQ1009](../diagnostics/RQ1009.md), which
	lists its errors with their places in the code; the types it needs that the host did not grant
	are in its `MissingGrants`, and the `reqq` command prints the `--allow` options for them. A run-time error in the code is that error,
	placed at the `interpret`. A `catch` handles either.
- A host can turn `interpret` off (`ReqqEngine.AllowInterpret`); then each one is
	[RQ0178](../diagnostics/RQ0178.md) and the script does not compile.

### `parse`

`parse` splits text into variables by a template, as Rexx's does: [parsing](parsing.md) says how
a template splits. Here is what the parser takes.

- The options `upper`, `lower` and `caseless` come in any order, each once, and `upper` and
	`lower` not together. They and `var`, `value` and `with` are keywords only there.
- `with` ends the expression of `parse value` outside brackets (`WITH` too, reported as
	[RQ0021](../diagnostics/RQ0021.md)), so `parse value (with) with x`
	reads a variable named `with`. `parse value with x` parses `""`.
- A template is a list of targets and patterns:
	- a target is a name, or `.` to drop what it takes. A member, an element or a call is not a
		target ([RQ0037](../diagnostics/RQ0037.md));
	- a string literal is a literal pattern, and `(expression)` a variable pattern;
	- a number, or `=` before a number or `(expression)`, is an absolute column; `+` or `-` before
		one is a relative move.
- A comma between templates is for `parse arg` only ([RQ0038](../diagnostics/RQ0038.md)), where
	each template takes one argument. A template may be empty: `parse arg , b` skips the first.

### `trace`

`trace` shows each clause as it runs, Rexx's way: its line number, `*-*` and its text, and at
`results` what it computed after `>>>`. The [design note](../design/language-design.md#tracing-trace)
has the output in full.

```rexx
trace results
total = 0
do n over [1, 2]
	total = total + n
end
trace off
say total
```

- The setting is a word: `off`, `labels` (labels passed or jumped to, and procedures entered),
	`all` (each clause before it runs) or `results` (each clause and its result). A bare `trace` is
	`off`. A letter, Rexx's `trace r`, or any other word is [RQ0196](../diagnostics/RQ0196.md).
- `trace value expression` takes the word from a string when the script runs; an empty string, or
	null, is `off`, and a string that names no setting is [RQ1013](../diagnostics/RQ1013.md).
- A procedure starts with its caller's setting, and the caller's comes back when it returns, after
	an error too; so does a block lambda. The code of an `interpret` shares its caller's setting: its
	`trace` traces the code after it, and the caller's clauses after the `interpret` only when the
	script has a `trace` of its own that can turn tracing on, or its host started it with a setting.
- Tracing costs nothing while it is off: a script whose only `trace` is `trace off` runs as if it
	had none, and one with a `trace` runs at full speed until tracing is turned on.
- Trace lines go to the host's `ReqqEngine.TraceOutput`, or its output when it has none. The
	`reqq` command writes them to standard error, and starts a script with a setting with
	`--trace results`.
- `trace intermediates`, Rexx's trace of every subexpression, is not there yet.

#### Interactive tracing

`trace ?results` traces as `trace results` does, and *pauses* after each clause it shows, once its
results are written, to read a line from the script's input, the one `parse pull` reads (the
console, for the `reqq` command). An empty line runs on to the next pause. Any other line is Reqq,
which runs right there, then the run pauses again: it may `say` a variable, assign one to mend a
value, or call .NET.

```rexx
-- input: say total
-- input: total = 10
-- input:
total = 1
trace ?results
total = total + 1
say total
```

- `trace ?labels`, `?all` and `?results` set the setting and turn pausing on; a setting without
	`?`, `trace off` and `trace value` included, turns it off. A bare `trace ?` turns pausing on or
	off and keeps the setting, or makes it `all` when it was `off`. `trace ?off` is `trace off`.
- A line typed at a pause sees every variable in reach there, as the code of an `interpret` that
	listed them all would: a `do using` or catch variable it may read but not assign. Not a variable
	first assigned further down, constants or procedures; in a lambda, the lambda's own variables.
	It runs with tracing suspended, as Rexx's debug input does: neither its clauses nor a lambda or
	procedure it calls are traced or pause. A `trace` in it sets the setting from then on: `trace off`
	ends the trace, `trace results` runs on without pausing, and a bare `trace ?` turns pausing off
	and keeps the setting; one that turns pausing on and calls a lambda pauses in it too. A `trace` in
	a procedure or lambda it calls is that procedure's own, given back when it returns. `exit` in it
	ends the script.
- An error in a typed line, at compile time or as it runs, is written to the trace output after
	`+++`, and the run pauses again.
- A loop pauses after the last clause of each pass, before it steps its variable or makes its
	test again. A procedure gives its caller's setting back, pausing included, when it returns: a
	pause due after its last clause is dropped when the caller does not pause.
- At the end of the input pausing turns off, and the trace runs on. A run whose host gives no input
	is [RQ1015](../diagnostics/RQ1015.md) at the `trace ?`. Each typed line is an `interpret`, so a
	host that does not allow `interpret` makes `trace ?` [RQ0178](../diagnostics/RQ0178.md).
- The code of an `interpret` may turn pausing on only in a script with a `trace ?` of its own
	([RQ0200](../diagnostics/RQ0200.md)), and its own clauses do not pause.
- A script with a `trace ?`, or one its host starts pausing (`ReqqEngine.TracePauses`, or the `reqq`
	command's `--trace ?results`), keeps the variables a pause can reach where a typed line can reach
	them: a small cost, which a script without `trace ?` does not pay.
- Only a thread the script's main body runs on pauses. A lambda .NET runs on another thread, or the
	body of an `async` call on a thread of its own, traces at the setting but does not pause; each traced
	line is written whole. Where the host gives no script threads, a body runs on the main body's thread,
	and pauses there.
- Rexx's `=`, which runs the traced clause again, and its skip counts (`trace 5`) are not taken.

## Blocks

A block runs from its keyword to its `end`. A block without its `end` is
[RQ0026](../diagnostics/RQ0026.md), reported at the keyword that opened it. `end name` must name
the block: its label, its loop variable, or the procedure's name
([RQ0027](../diagnostics/RQ0027.md)).

### `if`

`if condition then clause [else clause]`. `then` and `else` may each start a new line, and the
clause after them may too. `else` may follow the `then` clause on the same line. An `else` goes
with the nearest `if`.

```rexx
a = 5
if a > 0 then say "positive"
else say "not positive"

if a > 0
then say "positive"

if a > 0 then do
	say "positive"
end
else say "not positive"
```

### `do`

```rexx
do i = 1 to 10 by 2
	say i
end i

do c as char over "abc"
	say c
end

queue as Queue of int
queue.Enqueue(1)
do while queue.Count > 0
	queue.Dequeue()
end

do forever
	leave
end

do
	more = false
end until not more
```

- The header is one of: nothing, `forever`, `while condition`, `name = start [to limit] [by
	step]`, `name over collection`, or `address environment`. The loop variable may be declared
	with a type: `do i as long = 1 to n`.
- `end while condition` and `end until condition` test at the bottom of any loop, a plain `do`
	or one with a header: after every pass (after an `iterate` too), before the loop variable
	steps, so `do i = 1 to 5 … end until i = 2` runs two passes and leaves `i` at 2. After `end`,
	`while` and `until` always start a condition ([RQ0044](../diagnostics/RQ0044.md) when none
	follows). `do until` at the top is
	[RQ0033](../diagnostics/RQ0033.md); `do using` and `do address` are no loops
	([RQ0043](../diagnostics/RQ0043.md)).

### `try`, `catch` and `finally`

A `try` block ends with `catch` clauses, a `finally` clause, or both, before its `end`. It needs
at least one ([RQ0035](../diagnostics/RQ0035.md)). Nothing else takes them: on a plain `do`, a
loop or a `do using` they are [RQ0028](../diagnostics/RQ0028.md).

```rexx
try
	n = int.Parse("12x")
catch e as FormatException
	say "not a number:" e.Message
catch as OverflowException
	say "too big"
catch e when e.Message.Length > 0
	say e.Message
catch
	raise
finally
	say "done"
end
```

`catch [name] [as Type] [when condition]`: a `catch` with no type takes any exception, and
one with `when` runs only when the condition is true. A type needs no name, as in
`catch as OverflowException`: at the start of a clause of a `try`'s own (its block, its `catch`
bodies and its `finally`), `catch` is always the keyword, not a variable named `catch`. In a block
nested in the `try`, and outside any `try`, it is an ordinary name. The rules for which `catch` runs,
`raise` and what a `finally` may do are in
[language design §7](../design/language-design.md#errors).

`raise value` throws an exception; `raise` alone, inside a `catch`, throws again what it caught.

### `select`

```rexx
n = 3
select
	when n < 0 then say "negative"
	when n = 0
	then say "zero"
	otherwise
		say "positive"
end
```

### `procedure`

```rexx
total = 0
say greet("Ada")

procedure greet(name as string, punctuation = "!") as string expose total
	total += 1
	return "Hello," name || punctuation
end greet
```

`procedure name[(parameters)] [as Type] [expose names]`, then its clauses and `end`. A parameter
is `name [as Type] [= default]`.

#### Nested procedures

```rexx
say tally(3)

procedure tally(n as int) as int
	total = 0
	do i = 1 to n
		add(i)
	end
	return total

	procedure add(k as int) expose total
		total += k
	end add
end tally
```

A procedure declared in another's body, directly and not inside a block, is that procedure's own
([language design §7](../design/language-design.md#procedures)):

- It sees no variable of the procedure around it but the ones its `expose` lists, which it shares:
	it reads and writes them in place. It can expose what that procedure exposes in turn. Constants
	are seen without `expose`. Exposing a name the procedure around it never assigns is
	[RQ0117](../diagnostics/RQ0117.md).
- It is called only inside the procedure around it, in itself, and in the procedures nested beside
	it, and it can be called before its declaration. Its name cannot be one of a procedure it sees
	([RQ0112](../diagnostics/RQ0112.md)).
- Named as a value it is a delegate, which keeps the variables it exposes alive after the call
	around it has returned.
- Otherwise it is a procedure: parameters, defaults, named arguments, its return type, its own
	nested procedures, and `async` (below).

#### `async procedure`

```rexx
async procedure twice(x as int)
	say "twice of" x
	return x * 2
end

t = twice(21)
say "called"
say await t
```

`async procedure` declares a procedure whose call runs its body at once, on a thread of its own, and
gives a `Task` of what the body returns (a `Task` when it returns nothing): `as Type`, and its
`return`s, are the body's. The caller goes on when the body finishes or first waits for a task that
is not done, and from then on the two run at once
([.NET interop §3, slice 5b](../design/dotnet-interop.md#3-slices)). The arguments are evaluated by
the caller, before the body starts.

- What the body gives, the error it ends with, or its `exit`, goes into the task, and an `await` of
	the task gives it back there.
- A run waits for its calls that nobody awaited before it ends. When its main body ended without
	an error or an `exit` of its own, the first such call to end with one ends the run with it, so a
	forgotten `await` does not lose an error; otherwise the main body's ending stands. A cancellation
	stops the calls too, each at its next check, and the run ends with RQ1010 once they have.
- A body waits only for a task that is not done, which a script gets only from what its host
	granted: without such grants every body has finished before its caller goes on.
- `async` is a keyword only right before `procedure`; elsewhere it is a name.
- No more than 10,000 calls of a run may be unfinished at once:
	[RQ1016](../diagnostics/RQ1016.md).
- Without script threads (a browser, WASI, or a host that turns them off), a body runs to its end
	on its caller's thread, and an `await` of a task that is not done is
	[RQ1017](../diagnostics/RQ1017.md), as nothing else runs to complete it.
- An async procedure's name converts to a delegate that returns a `Task`, not to one that returns
	nothing: [RQ0201](../diagnostics/RQ0201.md).
- A [nested procedure](#nested-procedures) can be `async` too. A call of it that waits goes on after
	the procedure around it has returned, and keeps the variables it exposes alive. They are shared
	while both run, and so are the top-level variables any async procedure exposes: nothing locks
	them, so `await` a call before relying on what it changes.

```rexx
say await total(3)

async procedure total(n as int) as int
	sum = 0
	do i = 1 to n
		await add(i)
	end
	return sum

	async procedure add(k as int) expose sum
		sum += k
	end add
end total
```

## Expressions

Operators from tightest to loosest:

| Level | Operators |
|---|---|
| 1 | member access `.`, call `f()`, index `[ ]`, generic type `of`, nullable `?`, `default` |
| 2 | unary `-` `+` `not`, `await` |
| 3 | `**` (right-associative) |
| 4 | `* / %` |
| 5 | `+ -` |
| 6 | `shl shr ushr` |
| 7 | concatenation: a blank, abuttal, `\|\|` |
| 8 | `< > <= >= = <>`, `is`, `is same as` |
| 9 | `and` |
| 10 | `xor` |
| 11 | `or` |
| 12 | `otherwise` |

All binary operators but `**` are left-associative.

`await value` blocks until a task, or any value with C#'s awaitable pattern, is done, and gives
its result ([.NET interop §2](../design/dotnet-interop.md#awaiting)). It can also stand as a clause
of its own. It is the operator only where a value follows it on the line; elsewhere `await` is a
name. A `(` starts a value, so `await(t)` awaits `t`, as in C#, and is never a call of something
named `await`. A run its host cancels while it waits stops at the `await`, with RQ1010; the task
goes on.

### Concatenation

With `#abutment on` (the default), two terms with a blank between them and no operator
concatenate with a blank, and two glued terms concatenate without one. A call needs a glued
`(`: `f (x)` is `f` concatenated with `(x)`. An index needs a glued `[` the same way: `xs[1]`
indexes `xs`, and `xs [1]` is `xs` concatenated with the array literal `[1]`, which the binder
warns about where `xs` is a value a script would index ([RQ0205](../diagnostics/RQ0205.md)). With
`#abutment off`, blanks are only whitespace: `f (x)` is a call and `xs [1]` an index. `#abutment`
must come before the first clause ([RQ0031](../diagnostics/RQ0031.md)).

```rexx
name = "Ada"
say "Hello," name || "!"
say name"!"
say "count:" [2, 3, 5].Length
```

A word that separates the parts of a clause (`then`, `else`, `to`, `by`, `over`, `while`,
`until`, `when`, `expose`, `using`, `as`, `catch`, `finally`, `end`) or that is an operator never
starts a concatenated term, so it ends the expression before it. Where it starts an expression,
it is an ordinary name.

### Patterns after `is`

`x is T` asks whether a value is of a type, and `x is null` whether it is null. More can follow the `is`: a comparison with its
left side left out, a literal, a [constant](#constants) or an [enum's member](#enum-members), joined with `not`, `and` and `or`:

```rexx
do n over [1, 5, 25, 27, 33]
	if n is >= 2 and < 10 or > 22 and < 30 and not 27 or 33 then say n    -- 5, 25 and 33
end

try
	raise InvalidOperationException("no such file")
catch e when e is ArgumentException or InvalidOperationException
	say e.Message
end

day = DayOfWeek.Sunday
say (day is Saturday or Sunday)    -- True
say (day is not (Saturday or Sunday))    -- False
```

- **`not` binds first, then `and`, then `or`,** as everywhere. Brackets group.
- **The value is evaluated once,** and each part means what it would written out: `n is >= 2 and < 10` is
	`n >= 2 and n < 10`, and `n is 33` is `n = 33`.
- **After `and`, the value has the type before it:** `x is int and > 3` compares an `int`, whatever the type of `x`.
- **For a `dynamic` value or an object,** a value that cannot be compared with the constant is not it: `x is 33` is
	`False` for a text, where `x = 33` is an error.
- **A condition of its own ends the pattern:** in `x is int and y > 3` and `x is int and ready`, with a variable `ready`, the
	`and` joins two conditions. Values are constants for that reason
	([RQ0213](../diagnostics/RQ0213.md)). Where an `or` in the pattern meets an `and` outside it, brackets have to say what belongs
	together ([RQ0211](../diagnostics/RQ0211.md)): `a is (1 or 2) and b = 3`.
- **A part that changes no answer** is a warning ([RQ0214](../diagnostics/RQ0214.md)), as in `x is not string or int`, and so
	is a pattern that gives one answer to every value ([RQ0215](../diagnostics/RQ0215.md)).

### Same object

`a is same as b` asks whether two values are one object, and `a is not same as b` the opposite
([numeric model §5](../design/numeric-model.md#same-object-is-same-as)). It is C#'s
`object.ReferenceEquals`: it never calls an `operator ==`, as `=` does when a type defines one. Two
nulls are the same object, and null is not the same as any object.

```rexx
first = List of int()
second = first
say (second is same as first) (List of int() is same as first)    -- True False
```

A value type or a string has no identity to compare, so either is
[RQ0204](../diagnostics/RQ0204.md): use `=`. Where a side's type could hold one (`dynamic`,
`object`, an interface, `Enum`, `ValueType`), it is checked as the line runs, and a value type or a
string there is [RQ1018](../diagnostics/RQ1018.md). `same` is a keyword only after `is` and before
`as`; elsewhere it is an ordinary name.

### Enum members

Where an enum is expected, its members can be written without its name. Case counts.

```rexx
day as DayOfWeek = Monday
if day < Friday then say "not yet"
say "ABC".Equals("abc", OrdinalIgnoreCase)
parts = "a,, b".Split(",", RemoveEmptyEntries or TrimEntries)
hours as Dictionary of (DayOfWeek, int) = [Monday: 8, Friday: 6]
say parts.Length hours[Friday]
```

- **An enum is expected** of a value given to something whose type is known (a variable declared or
	already assigned, a member, a parameter, `return` in a procedure declared with `as`, an element of a
	typed literal), beside an enum (`=`, `<>`, `<` and the like, `and`, `or`, `xor`, `-`), and after
	`otherwise`. `and`, `or`, `xor`, `not` and parentheses pass it on to the names inside them.
- **Anywhere else** the name is not declared ([RQ0100](../diagnostics/RQ0100.md)): `x = Monday` for a
	new `x`, `say Monday`, an `object` or `dynamic` target, an element of a tuple value.
- **Several members beside a comparison** take parentheses: `if style = (Bold or Italic)`.
- **A variable, constant, procedure or exposed name** that has the member's name is an error there
	([RQ0208](../diagnostics/RQ0208.md)); write `DayOfWeek.Monday`.

### Types in expressions

`of` makes a generic type, `?` before `of` makes the generic type nullable, and `default` gives a
collection its default value.

```rexx
lookup = Dictionary of (string, List of int) default null
empty = List of int()
known = lookup is not null and empty is List of int
```

- **A tuple type** is its element types in parentheses: `pair as (int, string)`. After `of`, a
	parenthesized list counts against the type's parameters: `Dictionary of (string, int)` gives
	both of `Dictionary`'s, and `List of (int, int)` is a list of pairs, since `List` takes one.
	`List of ((int, int))` is always a tuple. The rule goes by simple names; after a qualified one
	(`System.Collections.Generic.List`), write the double parentheses. A generic method's type
	arguments count the same way: `Enumerable.Empty of (int, int)()`. One type in parentheses only
	groups it: `(int)` is an `int`.
- **An array type** is `array of T`: `array of byte`, `array of array of int`, `array? of int`.
	Calling it with a length makes one: `array of int(5)`. `array 2d of int` has two dimensions, up to
	`32d`: `array 2d of int(3, 4)` takes a length for each, and `grid[1, 2]` an index for each. It is
	C#'s `int[,]`, and `array? 2d of int` a nullable one. `array` means this only before `of` or
	such a number.
- **An array literal** is its elements in brackets: `[2, 3, 5]` is an `array of int`, of the type
	every element converts to (`[1, 2.5]` is an `array of double`). A declared array type gives it
	its own element type, element by element: `wide as array of long = [1, 2]`,
	`parts as array of string = []`. Other collection types take one too, as C# makes a
	collection expression of them: `names as List of string = ["a", "b"]`,
	`seen as HashSet of int = [1, 2]`, `IList of T`, `IEnumerable of T`, `ImmutableArray of T`,
	`FrozenSet of T`. A `dynamic` element makes an `array of dynamic`. A `[` glued to a term indexes it; after a blank it starts a literal
	([concatenation](#concatenation)). RQ0188 and RQ0189 say when a literal has no type.
- **A spread**, `..xs` in a literal, stands for every item of `xs`, which is anything `do over` takes;
	a null one gives nothing. Each item converts as an element does: `[..xs, 4]`, `[0, ..xs, ..ys]`.
- **A dictionary literal** has a `key: value` for each entry: `["Ann": 41, "Bob": 7]` is a
	`Dictionary of (string, int)`, of the keys' and the values' common types. A declared dictionary
	type gives its own: `SortedDictionary`, `IReadOnlyDictionary`, `FrozenDictionary` and the like, and
	`[]` is an empty one there. A key is an expression, so `[name: 1]` uses the variable `name`. The
	last entry of a key wins, and `..` takes in another dictionary: `[..defaults, "x": 1]`. Anything
	else in one is [RQ0206](../diagnostics/RQ0206.md).
- Messages name types as they are written here: `array of byte`, `(int, string)`.

```rexx
pairs as List of (int, int)
cells = array of (int, int)(3)
names as array of string = "a b".Split(' ')
primes = [2, 3, 5, 7]
wide as array of long = [1, 2]
letters as List of string = ["a", "b"]
say primes.Length wide[1] ([5, 6][0]) letters.Count

more = [0, ..primes, ..wide]
defaults = ["width": 80, "height": 25]
size = [..defaults, "width": 132]
say more.Length size["width"] size["height"]

grid = array 2d of int(3, 4)
grid[1, 2] = 7
say grid.Length grid[1, 2]
```

- **A tuple value** is its elements in parentheses: `(1, "a")` is an `(int, string)`, whose
	elements are `Item1`, `Item2`, …. It converts to another tuple type element by element, so
	`wide as (long, string) = (1, "a")` takes it, and so does a variable of a tuple type. A nullable
	tuple, `(int, int)?`, converts to another nullable one, a null staying null. `=` and
	`<>` compare two tuples of as many elements element by element; of nullable ones, two nulls are
	equal, and a null equals no tuple. Parentheses around one expression only group it.
	Elements can have names: `(x as int, y as int)` in a type, `(x: 1, y: 2)` in a value, and a
	variable or member names the element it gives after itself. A name reads like a member, `p.x`.
	An element of `null` is RQ0119: pass a variable that has a type, `none as int? = null`. A
	`dynamic` element reads as `dynamic`: `(d, 1)` is a `(dynamic, int)`, whose first element's
	members are looked up when the line runs.
- **Names and `dynamic` after `of`** come back with the elements: those of a
	`List of (x as int, y as int)` have an `x` and a `y`, in a loop, in a lambda and in what a
	generic method makes of them, and those of a `List of dynamic` are `dynamic`. The type itself is
	.NET's `List of (int, int)` or `List of object`, and either is assigned to the other.

```rexx
points as List of (x as int, y as int) = [(1, 2), (5, 6)]
do p over points
	say p.x + p.y
end
say points.Where(lam q to q.x > 1).First().y
mixed as List of dynamic = ["ahoy", 41]
say mixed[0].Length mixed[1] + 1
```

- **`grid[x, y]` on a tuple key** is `grid[(x, y)]`: where no indexer takes the arguments as
	written and some take a single tuple of that many elements, the arguments are made into one,
	and overload resolution chooses among those indexers as it would for `grid[(x, y)]`.
	It is Rexx's stem `grid.x.y`, and with `default` the cells never written read as the default.

```rexx
grid = Dictionary of ((int, int), char) default '.'
grid[1, 2] = '#'
say grid[1, 2] grid[2, 1] grid[(1, 2)]
```

- **Deconstruction** gives each element of a tuple to a target of its own: `(n, s) = pair`. A new
	name takes its element's type, `name as Type` declares one of that type (the element converts
	to it implicitly; RQ0194 elsewhere in parentheses), an existing variable, member or element is
	assigned as `=` assigns it, and `.` throws an element away. Targets nest, `(a, (b, c)) = …`. The right side is
	evaluated whole before any target is assigned, so `(x, y) = (y, x)` swaps. A value that is not
	a tuple is taken apart by its type's own `Deconstruct` method (`KeyValuePair`, `DateOnly`), and
	a `dynamic` value when the line runs, giving `dynamic` names. Each target needs its element:
	RQ0184 for a tuple with another number of elements, RQ0185 for a value that cannot be taken
	apart.
- **`do (key, value) over items`** takes each item apart at the top of each pass.

```rexx
(n, s) = (1, "a")
(n, .) = (2, "b")
(big as long, label as string) = (3, null)
counts = Dictionary of (string, int)()
counts["a"] = 1
do (key, value) over counts
	say key value n s
end
```

### Lambdas

```rexx
xs as List of int = [1, 2, 3]
squares = xs.Select(lam x to x * x)
shifted = xs.Select(lam (x, index) to x + index)
logIt = lam (message as string) do
	say message
end
xs.ForEach(lam x do
	say x
end)
```

A block lambda inside brackets ends its clauses at line starts, since the brackets keep the
lexer from ending them.

```rexx
next = lam async (n as int) to n + 1
say await next(4)
```

`lam async` makes a lambda whose body runs as an `async procedure`'s does: called, it gives a `Task`
of what the body gives, and its natural type is a `Func` of that. Given a delegate type, the type's
result must be a `Task` ([RQ0201](../diagnostics/RQ0201.md)). `async` is the keyword only before a
parameter list or a parameter's name: `lam async to async * 2` has a parameter named `async`, and an
async lambda with no parameters is `lam async () to …`. `Task` as a type argument, as in such a
lambda's `Func`, needs no grant; `Task` written as a type, and its members, do.

#### Terse lambdas

In an argument, a name that starts with a dot is a member of the item, and makes the whole argument a lambda:

```rexx
files = [(name: "b.txt", size: 20), (name: "a.txt", size: 5), (name: "c.txt", size: 40)]
shown = files
	.Where(.size > 10 and .name <> "c.txt")
	.OrderBy(.name)
	.Select($"{.name}: {.size}")
say shown.First()    -- b.txt: 20
```

`.Where(.size > 10)` is `.Where(lam f to f.size > 10)`.

- **Where:** in an argument that the call can take a lambda with one parameter for, be it of a .NET method or of a procedure of the
	script. Elsewhere, a dot with nothing before it is an error ([RQ0216](../diagnostics/RQ0216.md)).
- **Whose item:** the innermost lambda's. A call that takes no lambda there makes none: in
	`paths.Select(Path.GetFileName(.path))`, the `.path` is of the item of `Select`. When a method has several
	overloads, one that takes a lambda is enough.
- **To reach past the innermost,** name the item: `rows.Where(lam r to r.tags.Any(.Length = r.size))`. A lambda left with no dot of its
	own is an error ([RQ0217](../diagnostics/RQ0217.md)).
- **`lam` stays** for the item itself (`lam f to look(f)`), for more parameters or none, for a block, and for `async`.
- **Two side by side,** `.first .last`, is an error ([RQ0029](../diagnostics/RQ0029.md)), as any blank before a dot is: write
	`$"{.first} {.last}"`.

### Arguments passed by reference

An argument of a call (also of `call`) that is `out` or `ref`, a blank, then a name passes that
variable by reference. A line break between the word and the name is a blank inside brackets, as
anywhere in them; one that ends the clause, as among a `call` instruction's arguments, leaves the
word on its own. Followed by anything else, the word is an ordinary name: `f(out)` and `f(out + 1)` read
a variable called `out`.

```rexx
quotient = Math.DivRem(17, 5, out remainder)
words = "a b".Split(" ")
Array.Resize(ref words, 3)
```

What may follow the word, and where an argument passed by reference may go, is the binder's to
say ([.NET interop §2](../design/dotnet-interop.md#ref-and-out-arguments)).

## Errors and recovery

The parser always produces a tree, and it reports the first problem in a clause only. A missing
token is a missing node; tokens it cannot use are kept as skipped tokens, so the tree still
covers every token. Text that ends inside a block, or right after `then`, `else` or
`when … then`, is *incomplete*: the REPL then asks for another line.
