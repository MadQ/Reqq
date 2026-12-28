# Parsing text

`parse` splits text into variables by a template, as Rexx's `parse` does. The
[language design](../design/language-design.md#parsing-text-parse) says why it works as it does.

```rexx
entry = "2026-12-15 ERROR disk full"
parse var entry day level message
say level              -- ERROR
say message            -- disk full

parse value "user=ada" with key "=" name
say name               -- ada
```

## Sources and options

- `parse var name` parses the value of a variable; `parse value expression with` the value of any
	expression. Either must be a `string` (or convert to one implicitly). A null source parses as
	`""`.
- `upper` and `lower` change the text to upper or lower case, with the invariant culture's rules
	whatever the run's culture, before it is split. `caseless` makes literal and variable patterns,
	and an enum target's names, match without regard to case; the targets still get the text as it
	is.
- `parse arg` parses the script's arguments ([below](#script-arguments)), and `parse pull` a line
	of input ([below](#input-lines)).

## Script arguments

A script's arguments are the words after its path on the [`reqq` command](command.md) line, or the list a host gives
`ReqqEngine.Run`. There are three ways to read them: `args` has them as an array, `parse arg` puts them into variables by
name, and a [`main`](#main) procedure takes them as its parameter.

### `args`

`args` is an array of strings, counted from 0. It is empty when no arguments were passed.

```rexx
-- reqq show.reqq src "two words"
say args.Length "arguments"
do arg over args
	say arg
end
```

- An argument that holds blanks stays whole, and an empty one is there.
- `args[2]` is an `IndexOutOfRangeException` when there are only two, so look at `args.Length` first.
- It is there in a procedure, a lambda and the code of an `interpret` too.
- A variable, constant or procedure of your own called `args` comes first. A script that assigns `args = …` has its own
	variable from there on, and a procedure that does not [`expose`](expose.md) it has no `args` at all
	([RQ0100](../diagnostics/RQ0100.md)).

### The script's own file: `script`

`script.path` is the full path of the script's file, and `script.folder` the folder it is in, so a script finds what lies
beside it from whatever folder it is run:

```rexx
-- grant: System.IO.Path
settings = Path.Join(script.folder, "settings.json")
```

- In a [module](requires.md) they are the module's own.
- In a [built program](command.md#building-a-program) they are the program's file and folder, in its modules too.
- Both are null where there is no file: a script read from standard input, a REPL entry, or a script a host runs
	without a full path. Null reads as empty.
- `script` alone is no value. A variable, constant or name of your own called `script` comes first, as for `args`.

### `main`

A script that has no instructions outside its procedures starts with its procedure `main`:

```rexx
procedure main(args as array of string) as int
	say args.Length "arguments"
	return 0
end
```

- It has no parameters, or one `array of string`. It returns nothing, or an `int`, which becomes the
	[exit code](command.md#exit-code). Anything else is [RQ0219](../diagnostics/RQ0219.md).
- Its `return` ends the script as one at the top level does: when an `async` call that nobody awaited failed, the script still
	[ends with that error](../guide/concepts/async.md#errors-in-a-call-nobody-awaits). An `exit` in it wins over the error.
- It can be an `async procedure`, which the script waits for. `Main`, as C# spells it, does as well.
- A `constant`, a `use`, a `requires`, a `trace` and a directive are no instructions. Anything else is, an assignment too:
	the script then starts there, and a `main` nothing calls is the warning [RQ0220](../diagnostics/RQ0220.md).
- A [module](requires.md)'s `main` runs only when that file is run itself, so one file can be both a tool and
	a module.
- In a REPL session, `main` is a procedure like any other: call it.

### `parse arg`

`parse arg` reads the arguments into variables by name. It reads the
same arguments anywhere in the script, in a procedure or a lambda too; a procedure's own
parameters are its parameters.

- **One template** parses the arguments joined with single blanks, as Rexx's one argument string.
- **Templates separated by commas** take one argument each, in order, so an argument that holds
	blanks stays whole. An empty template skips its argument, and every target of a
	template past the last argument is null.
- **An argument that was not passed is null**, which reads as empty, so `if dir = ""` finds it as it finds
	an empty one. `dir is null` tells the two apart, and [`parse arg dir or "."`](#defaults) gives either a value. With one
	template, that is when there are no arguments at all. A typed target takes null when its type is nullable
	(`count as int?`), and is [RQ1012](../diagnostics/RQ1012.md) otherwise.
- The options apply as to any source: `parse upper arg` is what Rexx's `arg` did. Rexx's short
	forms `arg` and `pull` alone are [RQ0036](../diagnostics/RQ0036.md).

```rexx
-- reqq find.reqq src "*.cs" "two words"
parse arg dir pattern .
say dir pattern        -- src *.cs
parse arg , , phrase
say phrase             -- two words
parse arg , , , missing or "none"
say missing            -- none
```

## Input lines

`parse pull` reads the next line of the host's input and parses it with one template, as
`parse var` parses a variable. The line comes without its line break, so a script reads a file
piped to the [`reqq` command](command.md) a line at a time; a host gives the input as a
`TextReader`, `ReqqEngine.Input`. Every `parse pull` reads the next line, in a procedure, in a
lambda and in the code an `interpret` runs too, and so do a REPL session's entries.

- **An empty line** parses `""`, as an empty string does.
- **At the end of the input**, every target is null, which reads as empty, so a script that does
	not look still sees `""`, and a loop can stop on it with `is null`. A typed target takes null
	when its type is nullable (`count as int?`); one that is not is
	[RQ1012](../diagnostics/RQ1012.md), as when no word is left for it.
- **A host that gives no input** makes `parse pull` [RQ1014](../diagnostics/RQ1014.md) when it
	runs. The `reqq` command gives its standard input; a script it reads from standard input with
	`-` has used that up, so its `parse pull` reads the end at once.
- A read waits until a line comes or the input ends, and cancelling the run does not stop it: the
	run stops as soon as the read returns, before it uses the line.

```rexx
-- input: three
-- input:
-- input: lines
count = 0
do forever
	parse pull line
	if line is null then leave
	count += 1
end
say count   -- 3
```

## Templates

A template is read from left to right. A **pattern** says where the text is split; the **targets**
before it share the piece between the previous split and this one, their *segment*. The targets
after the last pattern share the rest of the text.

**Targets.** In a segment, each target but the last takes the next word: blanks (spaces and tabs)
before it are skipped, it ends at the next blank, and that one blank is dropped. The last target
takes what is left of the segment as it is, blanks included, so a segment with one target is
assigned unchanged. A target nothing is left for gets `""`, never null. `.` is a target that
drops what it takes.

```rexx
parse value "  Fred     Flintstone   " with first last
-- first is "Fred", last is "    Flintstone   "
parse value "a b c d" with . second .
say second             -- b
```

**Literal patterns.** A string, or `(expression)` for a `string` value, is looked for from the end
of the previous match. Found, the segment ends where it starts, and the next one starts after it.
Not found (or empty), the segment runs to the end of the text, and the targets after it get `""`
unless a positional pattern moves back.

```rexx
sep = ","
parse value "1,2,3" with one (sep) two (sep) three
say one two three      -- 1 2 3
parse value "a,b" with x ";" y
-- x is "a,b", y is ""
```

**Positional patterns.** A number, or `=` before a number or `(expression)`, is an absolute column,
counted from 0, as `Substring` and `IndexOf` count (Rexx counts from 1). `+` and `-` before one move from where the previous match started. An expression
must be an `int`. A column at or before where the previous match started gives the targets before
it everything to the end of the text, which is how a template reads the same text twice. A column
past the end is the end.

```rexx
entry = "2026-12-15 ERROR disk full"
parse var entry 0 stamp +10 .
say stamp              -- 2026-12-15
parse value "abcdef" with a 3 b 0 c
say a b c              -- abc def abcdef
```

## Targets are strings, unless typed

A new target is declared a `string`. An existing variable must take a string implicitly
(`string`, `object`, `dynamic`); one that does not is [RQ0174](../diagnostics/RQ0174.md): a plain
target's word is never converted to a number.

A typed target, `name as Type`, declares its variable and reads its word with the type's own
parser, in the run's culture (`#culture`). The word is trimmed of blanks first. The type is
`string`, `object` or `dynamic`, which take the word as it is, or one .NET parses from text: the
numeric types, `bool`, `char`, `DateTime`, `DateOnly`, `TimeSpan`, `Guid` and others, or an enum,
which reads a member's name (not a number), its case matched unless the parse is `caseless`;
`upper` and `lower` change a name's case too, so with an enum target they want `caseless`.
The value must start the word: a word splits at blanks only, so in `"x \n3"` the second word is
`"\n3"`, which no typed target reads. White space after the value, as a CRLF line's `\r`, is
ignored. Anything else is [RQ0195](../diagnostics/RQ0195.md). No word left, or a word the type cannot read, is
[RQ1012](../diagnostics/RQ1012.md) when the script runs, except that a nullable type takes null
when no word is left.

```rexx
line = "3 4.5 widgets"
parse var line count as int price as decimal name
say count * price name     -- 13.5 widgets
parse value "took 12.5 ms" with . ms as double? .
parse value "took" with . missing as double? .
say ms (missing is null)    -- 12.5 True
parse caseless value "friday" with day as DayOfWeek
say day                     -- Friday
```

`as` after a target's name is the keyword, so `parse var x a as b` declares `a` as a `b`.

## Defaults

`or` after a target gives the value to use when nothing is left for it:

```rexx
parse value "src" with dir or "." pattern or "*.cs" count as int or 10
say dir pattern count
```

```output
src *.cs 10
```

- **Nothing** is a word that isn't there, an argument that wasn't passed or is empty, the end of the input, or blanks alone. Without a
	default, a last target keeps those blanks.
- **After `or` comes one thing:** a string, a number (`-1` too) or another literal, a name, or anything in brackets. The next target or
	pattern starts right after it. A member or a call needs the brackets: `or (script.folder)`.
- **It must fit the target,** as an assigned value must: `count as int or "ten"` is [RQ0102](../diagnostics/RQ0102.md). An enum's member
	needs no enum name: `day as DayOfWeek or Friday`.
- **A word that is there but can't be read is an error,** default or not: `abc` for that `count` is
	[RQ1012](../diagnostics/RQ1012.md), and not 10.
- **It is evaluated only when it is used,** and the targets are assigned from left to right, so an earlier one can be the default of a
	later one. `upper` and `lower` leave it as it is.
- **[`otherwise`](null.md#otherwise) is for null alone.** `or` in a template is for an empty text too. In an expression, `or` joins conditions.

```rexx
parse value "notes.txt" with source target or source
say source target
```

```output
notes.txt notes.txt
```

## What the parser takes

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
	- after a target, `or` and a value are its [default](#defaults). `.` takes none, and where no target is before it, `or` is a name;
	- a string literal is a literal pattern, and `(expression)` a variable pattern;
	- a number, or `=` before a number or `(expression)`, is an absolute column; `+` or `-` before
		one is a relative move.
- A comma between templates is for `parse arg` only ([RQ0038](../diagnostics/RQ0038.md)), where
	each template takes one argument. A template may be empty: `parse arg , b` skips the first.
