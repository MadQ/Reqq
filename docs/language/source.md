# Source text

The text of a script is made of names, keywords, literals, operators and comments. This page says how Reqq reads each of them,
and what the lines that start with `#` set for a whole file. How they add up to a program is on [clauses and blocks](clauses.md).

```rexx
#!/usr/bin/env reqq
-- A comment runs to the end of its line.
/* This one can span lines,
   /* and can hold another one. */ */

name = "Ada"
say "hello" name   // another comment
```

```output
hello Ada
```

- Source is UTF-8. A byte order mark at the start is skipped.
- If the first line starts with `#!`, it is a shebang and is skipped. On any other line, `#!` is an unknown
	[directive](#directives), [RQ0041](../diagnostics/RQ0041.md).

## Whitespace and comments

- Blanks are space, tab, form feed, vertical tab and any other Unicode whitespace except the newlines.
- A newline is `\n`, `\r\n` or `\r`.
- `--` and `//` start a comment that runs to the end of the line.
- `/*` starts a block comment that runs to its matching `*/`. Block comments nest. A newline inside one does not end a
	[clause](clauses.md#where-a-clause-ends). Without its `*/` it is [RQ0007](../diagnostics/RQ0007.md).
- A comment counts as a blank.
- A line comment that starts with exactly three markers, `///` or `---`, is a **doc comment**. It belongs to whatever follows
	it. Four or more markers make an ordinary comment.

```rexx
/// Says hello.
-------------------- an ordinary comment
say "hello" -- a comment /* with a block /* nested */ in it */
say 1/* a comment is a blank */2
```

```output
hello
1 2
```

## Directives

A `#` that is the first thing on its line, outside brackets, starts a **directive**, which runs to the end of the line. A
`#` anywhere else is [RQ0001](../diagnostics/RQ0001.md).

Every directive but `#warn` sets something for the whole file, its procedures and lambdas included. So it comes before the first clause, a `use`
or `requires` too ([RQ0031](../diagnostics/RQ0031.md)); comments may come before it. Reqq has five, and any other is
[RQ0041](../diagnostics/RQ0041.md):

| Directive | What it sets |
|---|---|
| `#abutment on` or `off` | Whether a blank between two terms concatenates ([concatenation](expressions.md#concatenation)). `on` is the default. |
| `#checked on` or `off` | Whether integer arithmetic and numeric conversions throw `OverflowException` or wrap ([overflow](numbers.md#overflow)). `on` is the default. |
| `#culture invariant` or `#culture nl-BE` | The culture `say`, concatenation and interpolation write values in, in place of the host's. |
| `#dijkstra on` or `off` | Whether a [`jump`](instructions.md#jump) without `anyway` is a warning ([RQ0666](../diagnostics/RQ0666.md)). `off` is the default. |
| `#warn off` or `on`, and IDs | Whether those [warnings](#turning-a-warning-off) are reported, from its line on. |

```rexx
#checked off
big = 2147483647
say big + 1
```

```output
-2147483648
```

Without the directive, `big + 1` throws `OverflowException`.

```rexx
#culture nl-BE
price = 1.5
say price
say price.ToString()
```

```output
1,5
1.5
```

- A setting of `#abutment`, `#checked` or `#dijkstra` other than `on` or `off` is [RQ0032](../diagnostics/RQ0032.md). Only a comment may
	follow a setting.
- A culture name that .NET does not know is [RQ0190](../diagnostics/RQ0190.md).
- `#culture` does not reach .NET's own methods: `price.ToString()` keeps the host's culture, which is the invariant one for the
	output shown here.
- A [module](requires.md) has its own `#abutment`, `#checked`, `#dijkstra` and `#warn`, and no `#culture` ([RQ0048](../diagnostics/RQ0048.md)).
- The code of an [`interpret`](interpret.md) takes its script's `#abutment`, `#checked` and `#culture`, unless it has its own.
- In the [REPL](../repl/README.md), a directive holds for its entry and the entries after it. A procedure an earlier entry
	defined keeps that entry's `#abutment` and `#checked`, and the warnings that were off there. The culture is the run's, so the procedure writes in the culture of the
	entry that calls it.

### Turning a warning off

A warning says that code may not do what it seems to. When it does what you mean, `#warn off` and the warning's ID say so:

```rexx
#warn off RQ0049
say "ab""cd"
```

```output
abcd
```

- `#warn off` counts from its line to the end of the file, or to a `#warn on` with the same ID. So it may be anywhere a clause may start, in a
	procedure or a loop too, and it can be put around the one place it is for:

```rexx
xs as array of int = [10, 20]
#warn off RQ0205
say "values" xs [1].Length
#warn on RQ0205
say xs[1]
```

- It goes by lines and not by what runs: one in the branch of an `if` counts for the lines below it, whichever branch is taken.
- Several IDs have a blank between them, `#warn off RQ0205 RQ0224`. With none, or without `on` or `off` first, it is
	[RQ0060](../diagnostics/RQ0060.md). A comment may follow, to say why.
- Hints, whose severity is info, are turned off in the same way. An error is not, and its ID is [RQ0061](../diagnostics/RQ0061.md), as is one that does not exist.
- It can't be between a `then` or an `else` and its clause, nor between that clause and the `else`, nor between the `when`s of a `select`. Put it before the
	whole instruction, or inside a `do`.
- An editor shows no more of a warning that is off than the `reqq` command does. The light bulb at a warning puts the two lines around it.
- `#dijkstra on` is short for `#warn on RQ0666`, the one warning that is off by default, but goes at the top of the file.
- The warnings of the REPL's own, `RQ9004`, can't be turned off.

## Identifiers and keywords

An identifier is the name of a variable, a procedure, a type and so on.

- It starts with a letter (of any script), a letter number or `_`.
- It goes on with those, decimal digits, combining marks, connector punctuation and format characters.
- `$ @ # ! ?` are not identifier characters.
- Identifiers are case-sensitive.

Keywords are lowercase and not reserved: whether an identifier is used as a keyword depends on where it stands
([what a clause is](clauses.md#what-a-clause-is)). They are:

`address and anyway arg as async await by call caseless catch change constant default do dynamic else end exit
expose false finally forever if input interpret is iterate jump lam leave lower nop not null of or
out over parse procedure pull raise readonly ref requires return same say select shl shr then to trace true
try until upper use using ushr value var warn when while with xor`

```rexx
Name = "Ada"
name = "Grace"
say = 5
say Name name say
```

```output
Ada Grace 5
```

Five of them cannot name anything of yours: `true`, `false`, `null`, `not` and `lam`. Where a value starts, they always mean the same,
so a variable of that name could never be read ([RQ0052](../diagnostics/RQ0052.md)).

An identifier that spells a keyword in another case (`SAY`, `Say`) is flagged, so that the parser can suggest the keyword
([RQ0021](../diagnostics/RQ0021.md)). It is still a name where a name can stand: `SAY = 2` assigns a variable.

## Operators and punctuation

| Token | Meaning |
|---|---|
| `( ) [ ]` | grouping, calls, indexing |
| `. , : ?` | member access, separator, label or format, nullable |
| `+ - * / % **` | arithmetic, `**` is power |
| `\|\|` | concatenation |
| `= <> < > <= >=` | comparison |
| `+= -= *= /= %= **= \|\|=` | compound assignment |

What each one does is on [expressions and operators](expressions.md).

- `==` is read so that the parser can report it ([RQ0024](../diagnostics/RQ0024.md)). Reqq compares with `=`.
- `--` always starts a comment, so a double negation needs a blank: `- -x`.
- A single `|`, `&`, `!`, `{` or `}` outside a string is [RQ0001](../diagnostics/RQ0001.md). So is a `$` or `@` that does not
	start a [string](strings.md), and any other character.

## Errors

| Diagnostic | What causes it |
|---|---|
| [RQ0001](../diagnostics/RQ0001.md) | A character that cannot start a token, or a `#` that is not the first thing on its line. |
| [RQ0007](../diagnostics/RQ0007.md) | A `/*` comment without its `*/`. |
| [RQ0021](../diagnostics/RQ0021.md) | A keyword in the wrong case. |
| [RQ0024](../diagnostics/RQ0024.md) | `==`, which is not an operator. |
| [RQ0031](../diagnostics/RQ0031.md) | A directive after the first clause. |
| [RQ0032](../diagnostics/RQ0032.md) | `#abutment`, `#checked` or `#dijkstra` with something other than `on` or `off`. |
| [RQ0041](../diagnostics/RQ0041.md) | A `#` line that is not one of the four directives. |
| [RQ0048](../diagnostics/RQ0048.md) | `#culture` in a module. |
| [RQ0052](../diagnostics/RQ0052.md) | A name that is `true`, `false`, `null`, `not` or `lam`. |
| [RQ0190](../diagnostics/RQ0190.md) | `#culture` with no name, or one that is no culture. |

## See also

- [Clauses and blocks](clauses.md), for what the lines add up to.
- [Strings and characters](strings.md) and [numbers](numbers.md), for the literals.
- [Running scripts](../guide/start/run-scripts.md), for the shebang line in use.
