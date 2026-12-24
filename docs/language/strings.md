# Strings and characters

A string is .NET's `string`, written between double quotes; a single character between single quotes is a `char`. This page
covers every way to write one.

```rexx
name = "Ada"
say "tab:\tand a quote: \""
say @"C:\temp\"
say $"hello {name}, {1 + 1} times"
```

```output
tab:	and a quote: "
C:\temp\
hello Ada, 2 times
```

| Form | Example | Notes |
|---|---|---|
| Regular | `"tab:\t"` | C# escapes, one line |
| Verbatim | `@"C:\temp\"` | `\` is literal, `""` is a quote, may span lines |
| Raw | `"""say "hi" """` | no escapes, [see below](#raw-strings) |
| Interpolated | `$"{name}: {total:N2}"` | holes hold code |
| Interpolated verbatim | `$@"C:\{dir}\"` or `@$"…"` | |
| Interpolated raw | `$$"""{"total": {{total}}}"""` | |

A regular string ends at the end of its line. Without its closing quote it is [RQ0002](../diagnostics/RQ0002.md).

## Escapes

In regular strings, regular interpolated strings and char literals:

| Escape | Meaning |
|---|---|
| `\'` `\"` `\\` | quote, double quote, backslash |
| `\0` `\a` `\b` `\e` `\f` `\n` `\r` `\t` `\v` | NUL, bell, backspace, escape, form feed, newline, return, tab, vertical tab |
| `\xH`, `\xHH`, `\xHHH`, `\xHHHH` | UTF-16 code unit, 1 to 4 hex digits |
| `\uHHHH` | UTF-16 code unit |
| `\UHHHHHHHH` | Unicode scalar, up to `\U0010FFFF` |

```rexx
say "\x41\u0042\U00000043"
say "one\ntwo"
```

```output
ABC
one
two
```

Any other escape is [RQ0006](../diagnostics/RQ0006.md). For a path, use a verbatim string, where `\` is an ordinary character.

## Raw strings

A raw string takes its text as it is. It opens with three or more quotes and closes with the same number, so it can hold any
shorter run of quotes.

- **Single-line:** the content is on the same line as both quote runs: `"""a "quoted" word"""`.
- **Multi-line:** nothing but blanks follow the opening quotes on their line, and the closing quotes are alone on theirs. The
	blanks before the closing quotes are removed from the start of every line. The line breaks next to the quotes are not part of
	the text.

```rexx
say """a "quoted" word"""
say """"three quotes: """ inside""""
text = """
	first
		second
	"""
say text
```

```output
a "quoted" word
three quotes: """ inside
first
	second
```

- Every line starts with the same blanks as the line of the closing quotes, tabs and spaces alike
	([RQ0050](../diagnostics/RQ0050.md)). A line of blanks only may be shorter, and becomes empty.
- Text after the opening quotes of a multi-line string is [RQ0015](../diagnostics/RQ0015.md).
- Text before the closing quotes is [RQ0016](../diagnostics/RQ0016.md).
- More closing quotes than opening ones is [RQ0014](../diagnostics/RQ0014.md).

## Interpolated strings

A `$` before the string lets it hold **holes**: code between braces, whose value goes into the text.

```rexx
item = "tea"
total = 1234.5
say $"[{item,-6}] [{total,10:N1}] {total:N2}"
say $"{{braces}} and a sum: {[1, 2, 3].Sum()}"
```

```output
[tea   ] [   1,234.5] 1,234.50
{braces} and a sum: 6
```

- A hole may span lines.
- `,` and a constant number sets the width of the field ([RQ0128](../diagnostics/RQ0128.md) if it is a variable). A positive number puts the value at the right, a negative one at the left.
- `:` at the top level of a hole starts a format, which runs to the closing brace: `{total:N2}`.
- In regular and verbatim interpolated strings, `{{` and `}}` are literal braces. A single `}` in the text is
	[RQ0012](../diagnostics/RQ0012.md).
- More than one `$` on a string that is not raw is [RQ0018](../diagnostics/RQ0018.md).
- Interpolated strings nest up to 16 deep ([RQ0017](../diagnostics/RQ0017.md)).

In a raw interpolated string with *n* `$`, a hole opens with *n* braces and closes with *n*.

```rexx
total = 3
say $$"""{"total": {{total}}}"""
say $$"""{{{total}}}"""
```

```output
{"total": 3}
{3}
```

- Fewer than *n* braces are text. So pick more `$` than the longest run of braces in the text.
- A run of *n* to 2*n* − 1 opening braces is text followed by a hole.
- A run of 2*n* or more opening braces is [RQ0013](../diagnostics/RQ0013.md), and so is a run of *n* or more closing braces in
	the text. With one `$`, a single `}` in the text is [RQ0012](../diagnostics/RQ0012.md).

## Suffixes

Letters glued to the closing quote are a suffix. With a blank in between, they are a separate name.

| Suffix | Allowed on | Meaning |
|---|---|---|
| `u8` or `U8` | any string | UTF-8 bytes |
| `x` | regular strings | hex string: `"48 65 6C"x` |
| `b` | regular strings | binary string: `"0100 1000"b` |

Each of the three gives a `byte` array. On an interpolated string, `u8` gives the bytes of the text its holes make.

```rexx
text = "Hi"u8
hex = "48 69"x
bits = "0100 1000"b
say text.Length hex[0] hex[1] bits[0]
say $"{1 + 1}!"u8[0]
say "abc"x[0] "abc"x[1]
```

```output
2 72 105 72
50
10 188
```

Hex and binary strings hold digits in groups separated by blanks, with no blank at either end. Every group after the first is
whole bytes (an even number of hex digits) or whole nibbles (a multiple of four binary digits). The first group may be shorter
and is padded on the left: `"abc"x` is the bytes `0A BC`.

Any other suffix is [RQ0009](../diagnostics/RQ0009.md). A badly grouped hex string is [RQ0010](../diagnostics/RQ0010.md); a
badly grouped binary string is [RQ0011](../diagnostics/RQ0011.md).

## Characters

`'a'` is a `char`: one character or one [escape](#escapes) between single quotes, as in C#. A character above U+FFFF, such as
most emoji, does not fit a UTF-16 `char`.

```rexx
letter = 'a'
tab = '\t'
say letter $"[{tab}]"
```

```output
a [	]
```

`''`, `'ab'` and `'hello world'` are errors: for text, use double quotes.

## Two strings that touch

In some languages `""` inside a string is one quote. In a regular string it is not: it ends one string and starts another, the
two are joined, and the quote is lost. That is a warning, [RQ0049](../diagnostics/RQ0049.md). Write `\"` for a quote, or `||`
to join two strings.

```rexx
-- warning: RQ0049
say "he said ""hi"""
say "he said \"hi\""
```

```output
he said hi
he said "hi"
```

## Equal literals are one object

A string literal is interned, as C#'s are: two equal literals are one object, and so is a folded concatenation of literals
(`"a" || "b"`) or a [`constant`](variables.md). A string the script makes as it runs is not.

```rexx
b = "b"
say object.ReferenceEquals("ab", "a" || "b")
say object.ReferenceEquals("ab", "a" || b)
```

```output
True
False
```

## Errors

| Diagnostic | What causes it |
|---|---|
| [RQ0002](../diagnostics/RQ0002.md) | A string without its closing quote. |
| [RQ0003](../diagnostics/RQ0003.md) | A char literal without its closing `'`, as `'a` at the end of a line. |
| [RQ0004](../diagnostics/RQ0004.md) | `''`, a char literal with nothing in it. |
| [RQ0005](../diagnostics/RQ0005.md) | More than one `char` between single quotes: `'ab'`, `'😀'`. |
| [RQ0006](../diagnostics/RQ0006.md) | An escape that C# does not have. |
| [RQ0009](../diagnostics/RQ0009.md) | A suffix that is not `u8`, `x` or `b`, or `x` or `b` on a string that is not regular. |
| [RQ0010](../diagnostics/RQ0010.md) | A badly grouped hex string. |
| [RQ0011](../diagnostics/RQ0011.md) | A badly grouped binary string. |
| [RQ0012](../diagnostics/RQ0012.md) | A single `}` in the text of an interpolated string. |
| [RQ0013](../diagnostics/RQ0013.md) | Too many braces in a row in a raw interpolated string. |
| [RQ0014](../diagnostics/RQ0014.md) | More closing quotes than opening ones. |
| [RQ0015](../diagnostics/RQ0015.md) | Text after the opening quotes of a multi-line raw string. |
| [RQ0016](../diagnostics/RQ0016.md) | Text before the closing quotes of a multi-line raw string. |
| [RQ0017](../diagnostics/RQ0017.md) | Interpolated strings nested more than 16 deep. |
| [RQ0018](../diagnostics/RQ0018.md) | More than one `$` on a string that is not raw. |
| [RQ0049](../diagnostics/RQ0049.md) | Two strings that touch (a warning). |
| [RQ0050](../diagnostics/RQ0050.md) | A line of a multi-line raw string that does not start with the blanks of its closing quotes. |
| [RQ0128](../diagnostics/RQ0128.md) | A width in a hole that is not a constant. |

## See also

- [Concatenation](expressions.md#concatenation), for joining strings and values.
- [Parsing text](parsing.md), for taking a string apart.
- [Conversions and casts](conversions.md), for turning text into a number and back.
- [Read a log](../guide/tutorials/read-a-log.md), a tutorial that uses them.
