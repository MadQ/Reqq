# Source text

- Source is UTF-8. A byte order mark at the start is skipped.
- If the first line starts with `#!`, it is a shebang and is skipped:

	```rexx
	#!/usr/bin/env reqq
	say "hello"
	```

## Whitespace and comments

- Blanks are space, tab, form feed, vertical tab and any other Unicode whitespace except the
	newlines `\n`, `\r\n` and `\r`.
- `--` and `//` start a comment that runs to the end of the line.
- `/*` starts a block comment that runs to its matching `*/`. Block comments nest. A newline
	inside one does not end a clause. Without its `*/` it is [RQ0007](../diagnostics/RQ0007.md).
- A line comment that starts with exactly three markers, `///` or `---`, is a **doc comment**.
	It belongs to whatever follows it. Four or more markers make an ordinary comment.

	```rexx
	/// Says hello.
	-------------------- an ordinary comment
	say "hello" -- a comment /* block /* nested */ */
	```

A comment counts as a blank.

## Directives

A `#` that is the first token on its line, outside brackets, starts a **directive**, which
runs to the end of the line: `#checked off`. A `#` anywhere else is
[RQ0001](../diagnostics/RQ0001.md).

A directive sets something for the whole file, its procedures and lambdas included, so it comes
before the first clause ([RQ0031](../diagnostics/RQ0031.md)); comments may come before it. Reqq
has three, and any other is [RQ0041](../diagnostics/RQ0041.md):

| Directive | What it sets |
|---|---|
| `#abutment on` or `off` | Whether a blank between two terms concatenates ([concatenation](expressions.md#concatenation)). `on` is the default. |
| `#checked on` or `off` | Whether integer arithmetic and numeric conversions throw `OverflowException` or wrap, as C#'s `checked` and `unchecked` ([numeric model §6](../design/numeric-model.md#6-overflow-division-and-formatting)). `on` is the default. |
| `#culture invariant` or `#culture nl-BE` | The culture `say`, concatenation and interpolation write values in, in place of the host's ([numeric model §6](../design/numeric-model.md#6-overflow-division-and-formatting)). A name .NET does not know is [RQ0190](../diagnostics/RQ0190.md). .NET's own methods, such as `x.ToString()`, keep the host's culture. |

A setting other than `on` or `off` is [RQ0032](../diagnostics/RQ0032.md); only a comment may
follow a directive's setting or name. The code of an
`interpret` takes its script's settings unless it has its own directives, and in the REPL a
directive holds for the entry and the ones after it. A procedure an earlier entry defined keeps
that entry's `#abutment` and `#checked`; the culture is the run's, so it writes in the culture of
the entry that calls it.

```rexx
#checked off
big = 2147483647
say big + 1
```

This says `-2147483648`. Without the directive, `big + 1` throws `OverflowException`.

## Identifiers and keywords

- An identifier starts with a letter (any script), a letter number or `_`, and continues with
	those, decimal digits, combining marks, connector punctuation and format characters.
	`$ @ # ! ?` are not identifier characters.
- Identifiers are case-sensitive.
- Keywords are lowercase and not reserved: whether an identifier is used as a keyword is
	decided by the parser. They are:

	`address and anyway arg as await by call caseless catch constant default do dynamic else end exit
	expose false finally forever if input interpret is iterate jump lam leave lower nop not null of or
	otherwise out over parse procedure pull raise readonly ref requires return same say select shl shr then to trace true
	try until upper use using ushr value var warn when while with xor`

- An identifier that spells a keyword in another case (`SAY`, `Say`) is flagged, so the
	parser can suggest the keyword.

## Operators and punctuation

| Token | Meaning |
|---|---|
| `( ) [ ]` | grouping, calls, indexing |
| `. , : ?` | member access, separator, label or format, nullable |
| `+ - * / % **` | arithmetic, `**` is power |
| `\|\|` | concatenation |
| `= <> < > <= >=` | comparison |
| `+= -= *= /= %= **= \|\|=` | compound assignment |

- `==` is lexed so the parser can report it; Reqq compares with `=`.
- `--` always starts a comment, so a double negation needs a blank: `- -x`.
- A single `|`, `&`, `!`, `{`, `}` outside a string, `$` or `@` not starting a string, and any
	other character are [RQ0001](../diagnostics/RQ0001.md).
