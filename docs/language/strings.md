# Strings and characters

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

## Escapes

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

## Raw strings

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

## Interpolated strings

- A hole is code between braces: `$"{a + b}"`. It may span lines.
- `:` at the top level of a hole starts a format, up to the closing brace: `{total:N2}`.
- In regular and verbatim interpolated strings, `{{` and `}}` are literal braces, and a single
	`}` in the text is [RQ0012](../diagnostics/RQ0012.md).
- In a raw interpolated string with *n* `$`, a hole opens with *n* braces and closes with *n*.
	Fewer braces are text. A run of *n* to 2*n* − 1 opening braces is text followed by a hole;
	2*n* or more is [RQ0013](../diagnostics/RQ0013.md).
- More than one `$` on a string that is not raw is [RQ0018](../diagnostics/RQ0018.md).
- Interpolated strings nest up to 16 deep ([RQ0017](../diagnostics/RQ0017.md)).

## Suffixes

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
