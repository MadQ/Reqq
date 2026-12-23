# Lexical structure

How Reqq source text is split into tokens. This is the reference: what the lexer does. Why it
does it is in the [language design](../design/language-design.md#3-lexical-structure).

## Source text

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

## Clauses

A clause ends at:

- a newline, except while a `(` or `[` is open, inside an interpolation hole, or before a line that
	starts with `.` and a name;
- a `;`;
- the end of the text.

Blank lines and repeated `;` make no empty clauses.

```rexx
say "one"; say "two"
say Math.Max(1,
	2)
say "  a chain has a line for each call  "
	.Trim()
	.ToUpper()
```

A line that starts with `.` goes on with the last value of the line before, as if it stood right after it:
in `say a || b` and `.Trim()`, only `b` is trimmed. Blank lines and comments may come between. In the
[REPL](../repl/README.md), end a line that goes on with Shift+Enter, as Enter runs an entry that is whole.

## Directives

A `#` that is the first token on its line, outside brackets, starts a **directive**, which
runs to the end of the line: `#checked off`. A `#` anywhere else is
[RQ0001](../diagnostics/RQ0001.md).

A directive sets something for the whole file, its procedures and lambdas included, so it comes
before the first clause ([RQ0031](../diagnostics/RQ0031.md)); comments may come before it. Reqq
has three, and any other is [RQ0041](../diagnostics/RQ0041.md):

| Directive | What it sets |
|---|---|
| `#abutment on` or `off` | Whether a blank between two terms concatenates ([syntax](syntax.md#concatenation)). `on` is the default. |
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

## Numbers

As in C#:

| Form | Examples |
|---|---|
| Decimal integer | `0`, `42`, `1_000_000` |
| Real | `3.14`, `.5`, `1e10`, `1.5E-3` |
| Hexadecimal | `0xFF`, `0x_FF_FF` |
| Binary | `0b1010_0101` |

- `_` may separate digits, but not end a number. After `0x` or `0b` it may also come first.
- Suffixes, in either case: `u`, `l`, `ul`, `lu` on integers; `f`, `d`, `m` on decimal
	numbers. A hexadecimal or binary number takes only integer suffixes, and a real only
	`f`, `d`, `m`.
- Any other letters glued to a number are [RQ0008](../diagnostics/RQ0008.md): `10px` is an
	error, not a concatenation.
- A `.` after an integer is a number only when a digit follows it: `1.ToString()` calls a
	method on `1`.

## Strings

| Form | Example | Notes |
|---|---|---|
| Regular | `"tab:\t"` | C# escapes, one line |
| Verbatim | `@"C:\temp\"` | `\` is literal, `""` is a quote, may span lines |
| Raw | `"""say "hi" """` | no escapes, see below |
| Interpolated | `$"{name}: {total:N2}"` | holes hold code |
| Interpolated verbatim | `$@"C:\{dir}\"` or `@$"…"` | |
| Interpolated raw | `$$"""{"total": {{total}}}"""` | |

A string literal is interned, as C#'s are: two equal literals are one object, on either tier, and
so is a folded concatenation of literals (`"a" || "b"`) or a `constant`. A string the script makes as
it runs is not ([numeric model §3](../design/numeric-model.md#string-literals-are-interned)).

### Escapes

In regular strings, regular interpolated strings and char literals:

| Escape | Meaning |
|---|---|
| `\'` `\"` `\\` | quote, double quote, backslash |
| `\0` `\a` `\b` `\e` `\f` `\n` `\r` `\t` `\v` | NUL, bell, backspace, escape, form feed, newline, return, tab, vertical tab |
| `\xH`, `\xHH`, `\xHHH`, `\xHHHH` | UTF-16 code unit, 1 to 4 hex digits |
| `\uHHHH` | UTF-16 code unit |
| `\UHHHHHHHH` | Unicode scalar, up to `\U0010FFFF` |

Any other escape is [RQ0006](../diagnostics/RQ0006.md).

A regular string ends at the end of its line; without its closing quote it is
[RQ0002](../diagnostics/RQ0002.md).

### Raw strings

A raw string opens with three or more quotes and closes with the same number.

- **Single-line:** the content is on the same line as both quote runs: `"""a "quoted" word"""`.
- **Multi-line:** nothing but blanks follow the opening quotes on their line, and the closing
	quotes are alone on theirs:

	```rexx
	text = """
		first line
		second line
		"""
	```

- Text after the opening quotes of a multi-line string is [RQ0015](../diagnostics/RQ0015.md);
	text before the closing quotes is [RQ0016](../diagnostics/RQ0016.md); more closing quotes
	than opening ones is [RQ0014](../diagnostics/RQ0014.md).

### Interpolated strings

- A hole is code between braces: `$"{a + b}"`. It may span lines.
- `:` at the top level of a hole starts a format, up to the closing brace: `{total:N2}`.
- In regular and verbatim interpolated strings, `{{` and `}}` are literal braces, and a single
	`}` in the text is [RQ0012](../diagnostics/RQ0012.md).
- In a raw interpolated string with *n* `$`, a hole opens with *n* braces and closes with *n*.
	Fewer braces are text. A run of *n* to 2*n* − 1 opening braces is text followed by a hole;
	2*n* or more is [RQ0013](../diagnostics/RQ0013.md).
- More than one `$` on a string that is not raw is [RQ0018](../diagnostics/RQ0018.md).
- Interpolated strings nest up to 16 deep ([RQ0017](../diagnostics/RQ0017.md)).

### Suffixes

Letters glued to the closing quote are a suffix. With a blank in between, they are a separate
name.

| Suffix | Allowed on | Meaning |
|---|---|---|
| `u8` or `U8` | any string | UTF-8 bytes, as in C# |
| `x` | regular strings | hex string: `"48 65 6C"x` |
| `b` | regular strings | binary string: `"0100 1000"b` |

Hex and binary strings hold digits in groups separated by blanks, with no blank at either end.
Every group after the first is whole bytes (an even number of hex digits) or whole nibbles
(a multiple of four binary digits). The first group may be shorter and is padded on the left:
`"abc"x` is the bytes `0A BC`.

Any other suffix is [RQ0009](../diagnostics/RQ0009.md). A badly grouped hex string is
[RQ0010](../diagnostics/RQ0010.md); a badly grouped binary string is
[RQ0011](../diagnostics/RQ0011.md).

## Characters

`'a'` is a `char`: one character or one escape between single quotes, as in C#. A character
above U+FFFF does not fit a UTF-16 `char`.

| Error | Diagnostic |
|---|---|
| `''` | [RQ0004](../diagnostics/RQ0004.md) |
| `'ab'`, `'hello world'`, `'😀'` | [RQ0005](../diagnostics/RQ0005.md) |
| `'a` at the end of the line | [RQ0003](../diagnostics/RQ0003.md) |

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
