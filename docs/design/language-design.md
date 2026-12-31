# Reqq language design

Status: **draft**, living document. Breaking changes are expected; this file records the
current decisions and why they were made. When a decision changes, update it here and add a
line to the [change log](#change-log).

Related design notes:

- [Numeric model](numeric-model.md)
- [.NET interop](dotnet-interop.md): naming types, making objects, members, the sandbox's grants
- [Dumb ideas](dumb-ideas.md): candidates that are not decided yet

## Contents

1. [Goals](#1-goals)
2. [Guiding principles](#2-guiding-principles)
3. [Lexical structure](#3-lexical-structure)
4. [Types and values](#4-types-and-values)
5. [Null and absence](#5-null-and-absence)
6. [Expressions](#6-expressions)
7. [Control flow](#7-control-flow)
8. [Host commands: `address`](#8-host-commands-address)
9. [`interpret`](#9-interpret)
10. [Lambdas](#10-lambdas)
11. [Execution architecture](#11-execution-architecture)
12. [Embedding](#12-embedding)
13. [REPL](#13-repl)
14. [Solution structure](#14-solution-structure)
15. [Documentation](#15-documentation)
16. [Open questions](#16-open-questions)
17. [Change log](#change-log)

---

## 1. Goals

Reqq (suggested pronunciation: **"reck"**, rhymes with *check*) is an interpreted .NET
language inspired by Rexx and ARexx.

- **Rexx-inspired, not Rexx-compatible.** We keep what made Rexx pleasant (terse, readable,
	keyword-driven, brace-free) and break whatever conflicts with .NET or with good sense.
- **An embeddable script host for .NET applications**, in the spirit of ARexx: applications
	expose objects and command environments, and Reqq scripts glue them together.
- **A built-in REPL** as a first-class way to use the language.
- **A showcase for modern, high-performance .NET**: the latest C# and .NET preview features,
	spans, SIMD, `unsafe` where it pays off, and an IL-compiling execution tier.

Non-goals: running existing Rexx programs unchanged; ANSI Rexx conformance.

## 2. Guiding principles

1. **Words over symbols.** A symbol is allowed only where it carries structure that a word
	would express worse. Today that is: `( )` calls, grouping and tuples; `[ ]` indexing and array
	literals, `..` a spread in one and `:` an entry's key; `.`
	member access; quotes; arithmetic and comparison operators. Blocks, generics, lambdas,
	types and conditions are spelled with keywords. No `{ }` for structure.
2. **C# semantics where .NET is involved.** Types, conversions, overload resolution and
	numeric rules follow C#. Reqq differs in syntax, not in what a .NET call means.
3. **No silent coercion.** Strings never become numbers on their own. See the
	[numeric model](numeric-model.md).
4. **Absence reads as empty.** A null string reads as `""`, a null sequence reads as empty,
	a declared sequence starts empty, and a missing key reads as the default where the script
	asked for one. Writes never invent values. See [§5](#5-null-and-absence).
5. **Errors early and specific.** Prefer a targeted diagnostic ("did you mean `say`?") to a
	permissive rule that guesses.
6. **Design for the IL tier from day one.** Every feature must have a static compilation
	story, even if the first implementation only interprets it.
7. **Humor is allowed.** In moderation, and never in a way that makes a diagnostic less useful.
8. **Stay close to Rexx and ARexx,** within reason. Where nothing speaks against it, Reqq does what they do; where it differs, the
	design says why. (Added 2026-12-29.)

## 3. Lexical structure

### Source files

- UTF-8, with or without BOM. The lexer works on UTF-8 bytes directly.
- A **shebang line** is allowed as the very first line and ignored:
	`#!/usr/bin/env reqq`. Classic Rexx's "first line must be a comment" rule is dropped.
- File extension: `.reqq` (*decided 2026-12-20*, as the conformance cases, modules and samples
	already had it).

### Case

- **Case-sensitive**, like C#.
- **Keywords are lowercase only**: `say`, `do`, `end`, `if`, `parse`, …
- Keywords are **not reserved**: they are recognized by position (start of a clause, or a
	known keyword slot inside a clause), so any .NET name can be used as an identifier.
	Five cannot name anything a script makes (*decided and built 2026-12-24*): `true`, `false`, `null`, `not` and `lam` are never read as a name
	where a value starts, so `true = 3` was lost without a word. It is RQ0052.
- Writing a keyword in another case is an error with a targeted diagnostic:
	`'SAY' is not a keyword; did you mean 'say'?`
- **All-caps identifiers are discouraged**: declaring one (variable, procedure, type, label)
	produces a warning. Using a .NET name such as `IO` or `UTF8` does not. Names of two
	characters or fewer are exempt, and the warning is configurable. Constants follow the C#
	convention (PascalCase), so SCREAMING_CASE is never needed.

### Identifiers

- C#'s rules, Unicode included: a letter (any script), a letter number or `_` starts one;
	digits, combining marks, connector punctuation and format characters may follow.
- Classic Rexx also allowed `$ @ # ! ?` in symbols. Reqq does **not**: those characters are
	needed for string prefixes, directives and nullable types.

### Comments

- Line comments: `--` (ooRexx) and `//` (C#), to the end of the line.
- Block comments: `/* … */`, and they **nest**, so commenting out code that holds a comment
	works. As in Rexx, a newline inside a block comment does not end the clause.
- Doc comments: a line comment with exactly three markers, `///` or `---`. Four or more
	(`------`) are an ordinary comment, since rules like that are common. The lexer records doc
	comments and flags the next token. *Decided 2026-12-20:* both spellings stay, as Reqq has both
	`//` and `--` comments, and a doc comment holds **Markdown**, not C#'s XML: it reads well in
	the source (words over symbols), as Reqq's own documentation does. Nothing reads them yet.
	*Decided 2026-12-30, not built:* the text up to the first blank line or list is the summary, and a list item that starts with an argument's name and a colon, `- name: the text`, describes that argument.
- Consequence: `--` is never an operator, so a double negation needs a blank: `- -x`.

### Clauses and lines

- A clause ends at a newline or `;`.
- A newline does **not** end a clause while a `(` or `[` is open (Python's rule), nor inside
	an interpolation hole.
- **A line that starts with `.` goes on with the one before** (*decided and built 2026-12-23*), so a chain of calls
	may have a line for each, as C# code often has. No clause starts with a `.`, so nothing is ambiguous: it was
	always an error. It goes on with the last value, as on one line. A `;` still ends the clause, and in a `parse`
	template it is an error, as the `.` would be a placeholder and the name another target.
	- *Its price:* in the REPL the first line is whole, so Enter runs it, and Shift+Enter goes on.
- **A line that ends with an operator goes on with the next one** (*decided and built 2026-12-24*,
	[#34](https://github.com/MadQ/Reqq/issues/34)): any binary operator, symbol or word, `not` and a sign. It was always an error, and it is what
	C# and PowerShell do. The parser does it where it takes an operator, so `say or`, with a variable `or`, is whole.
	- *Not before an instruction:* `total = 1 +` and then `say total` is a missing operand (RQ0019), rather than a variable `say`.
	- *Not after an assignment's `=`:* `x =` with `y = 3` below it, as a line is while it is typed, would quietly be `x = (y = 3)`.
		For the same reason a next line that starts with a name and `=` is no operand of `+` and the like; after `and`, `or` and `xor`, it is a comparison.
	- *In the REPL* such a line is not whole, so Enter goes on, as after an open bracket.
	- *Rejected:* an operator that starts the next line, as `-` and `+` start an expression and a line would not say that it is whole.
- Blank lines make no empty clauses.
- Rexx's trailing-comma line continuation is dropped; it fought with argument lists.

### Directives

Lines starting with `#` are directives (C#-style), scoped to the file. `#` is free for this
because it is not an identifier character.

- `#abutment on|off`: see [§6](#blank-concatenation-and-abutment).
- `#checked on|off`: `off` for wrapping integer arithmetic; see the [numeric model](numeric-model.md#overflow-checked-by-default).
- `#culture <name>`: pin the culture; see the [numeric model](numeric-model.md#culture).
- `#dijkstra on|off`: `on` for the warning about every `jump`; see [§7](#labels-leave-iterate-jump). Short for `#warn on|off RQ0666`.
- `#warn off|on RQ0205 RQ0224`: warnings and hints by their ID, off by default for RQ0666 alone. *Decided and built 2026-12-29.*
	The setting comes first, as in the other directives, and then one ID or more. It counts from its line to the end of its file, or to
	the next that names the ID, as C#'s `#pragma warning` does, so it may be anywhere a clause starts: a warning is most often
	meant to be ignored in one place. It goes by position, not by what runs. A bare `#warn off` is RQ0060: it would silence warnings
	that did not exist when it was written. An error's ID, or one that is no diagnostic's, is RQ0061, so a typo does not
	quietly leave the warning on. Between a `then` and its clause it is RQ0019, as the directive would be
	the clause and the real one would run unconditionally. Not reported means not in the diagnostics at all (`ParseResult.Reports`), so
	an editor, the `reqq` command and a host's `Warned` follow it without knowing of it. The code of an
	`interpret` needs no setting: only its errors are ever told.
- REPL meta-commands share the same syntax (`#load`, `#r`, …): see [§13](#13-repl).
- Every directive but `#warn` comes before the file's first clause (RQ0031). Any other is RQ0041: a misspelt
	`#cheked off` that did nothing would hide the very overflow it was meant to allow. *Decided
	2026-12-16;* until then other directives were ignored. A REPL meta-command is handled
	before the entry is read, so it is not one of them. Only a comment may follow a directive's
	setting or name: `#checked off, please` is RQ0032, and `#culture nl BE` is RQ0190 for the
	whole name, not a quiet `nl`.

### String literals

- **Strings and chars are exactly C#'s**, a deliberate break from Rexx: `"…"` is a string,
	`'c'` is a `char`. Regular strings take C#'s escapes (`\" \\ \0 \a \b \e \f \n \r \t \v`,
	`\xH…`, `\uHHHH`, `\UHHHHHHHH`); an unknown escape is an error, not a literal backslash.
	In a verbatim string `@"…"` a backslash is just a backslash and `""` is a quote.
	*Why:* escapes are needed, and two quote characters for one kind of literal left no clean
	place for them. A Rexx habit like `'hello'` gets a specific error (RQ0005) that says to
	use double quotes.
- A `char` is one UTF-16 code unit, exactly as in C#. A character above U+FFFF (`'😀'`,
	`'\U0001F600'`, `'😀'`) is two code units and is "too many characters" (RQ0005);
	in a string it is fine (`"😀".Length` is 2). A lone surrogate (`'\ud83d'`) is a valid
	`char`. There is no separate `Rune` literal; `Rune` is a .NET type like any other.
- All C# string forms: interpolated `$"…"`, verbatim `@"…"`, `$@"…"` (or `@$"…"`), raw
	`"""…"""`, interpolated raw `$$"""…"""`, with C#'s rules for raw strings (closing quotes
	on their own line, every line at least as far in as they are (RQ0050), `$` count = braces per hole). Braces inside interpolated strings are
	string content and do not violate the no-braces rule. A hole may span lines.
- **Suffix rule:** letters glued to a closing quote are a literal suffix, not an abutted
	variable. Known suffixes: `x` (hex string, `"ff"x`) and `b` (binary string, `"0101"b`) on
	regular strings, and `u8` (UTF-8 bytes) on any. A blank turns it back into
	concatenation: `"ff" x`. Rexx's `'a'c` char suffix is gone; `'a'` is the char.
- Hex and binary strings keep Rexx's grouping: digits in groups separated by blanks, no
	blank at either end; every group after the first is whole bytes (hex: an even count) or
	nibbles (binary: a multiple of four), while the first may be short and is padded on the
	left: `"abc"x` is `0A BC`.
- **Hex, binary and UTF-8 strings are `byte[]`**, a fresh array each time one is evaluated.
	C#'s `u8` gives a `ReadOnlySpan<byte>`, but a span cannot live in a `ReqqValue`, a field or
	a lambda's closure, and Reqq values go to all three. A deliberate break from C#; Rexx's
	`string` would be a silent text/bytes confusion.
- The exact rules are in [source text](../language/source.md).

### Numeric literals

C# literals: `0x1F`, `0b1010`, `1_000_000`, `1e3`, `.5`, and suffixes `u`, `l`, `ul`, `f`,
`d`, `m`. Letters glued to a number that are not a suffix are an error (`10px`, RQ0008), not
an abutment. Details in the [numeric model](numeric-model.md#2-literals).

## 4. Types and values

### Type syntax

- Generics use `of`: `List of string`, `Dictionary of (string, int)`.
	`of` is right-associative: `List of List of int`.
- **Nullable** types use `?` placed directly after the type name it applies to, including a
	generic type's name before `of`:

	| Reqq | C# |
	|---|---|
	| `int?` | `int?` |
	| `List of int?` | `List<int?>` |
	| `List? of int` | `List<int>?` |
	| `List? of int?` | `List<int?>?` |
	| `Dictionary? of (string, int?)` | `Dictionary<string, int?>?` |

	No parentheses are needed, and it reads left to right.

- **Tuple types** are their elements in parentheses: `pair as (int, string)` is C#'s
	`(int, string)`, a `ValueTuple`. *Decided 2026-12-15.*
	- After `of`, a parenthesized list is counted against the generic type's type parameters:
		`Dictionary of (string, int)` gives `Dictionary` its two, while `List of (int, int)` is a
		list of pairs, since `List` takes one. Where a name has generic types of both counts, the
		count as written wins. `List of ((int, int))` is always a tuple, for anyone who wants to say
		so.
	- Messages name a tuple type as written, `(int, string)`.
	- **A tuple value** is its elements in parentheses, as principle 1 allows: `(1, "a")` is a
		`(int, string)`, and converts to a declared tuple type element by element, as in C#
		(`pair as (long, string) = (1, "a")`). Its elements are `Item1`, `Item2`, …, past the
		seventh too (`t.Item9`), and the names below. An element of `null` has no type to give
		the tuple, so it is RQ0119, as in C# with no target type; Reqq has no target-typed tuple
		value, so the element is a variable that has a type (`none as int? = null`).
	- **A `dynamic` element** (*decided and built 2026-12-16*) reads as `dynamic`, as in C#:
		`(d, 1)` is a `(dynamic, int)`, so `t.Item1.Length` is looked up when the line runs, and a
		deconstruction gives a `dynamic` variable. A tuple type says it with `dynamic` among its
		elements. Its .NET type is `(object, int)`, which it is the same type as.
	- **Element names** (*decided and built 2026-12-16*), as in C#:
		- A tuple type names an element with `as`, as a declaration does: `(x as int, y as int)`.
			A tuple value names one with `:`, as a named argument does: `(x: 1, y: 2)`. A variable or
			a member written as an element names it after itself, `(a, p.Count)` giving `a` and
			`Count`.
		- A name reads and writes the element, as its `ItemN` still does: `p.x`, `p.x = 9`. An
			element of an element is written in place too, `n.outer.a = 5`, and so is one past the
			seventh, `t.Item9 = 90`, which lives in `t.Rest`: a value-type field of a variable is a
			variable, as in C#.
		- A .NET member keeps the names C# gave its tuple: `Math.DivRem(7, 2).Quotient`.
		- Names never change the type: `(x as int, y as int)` is `(int, int)`, so either is
			assigned from, passed as, and compared with the other, and messages name the tuple type
			with its names.
		- A written name is RQ0186 when another element has it, when it is `ItemN` for another
			position (`Item2` for the first), when every tuple has a member of that name (`Rest`,
			`ToString`, `Equals`, `GetHashCode`, `CompareTo`, `Deconstruct`), or on one type in
			parentheses, `(x as int)`, or one value, `(x: 1)`, which only groups it, or in a list
			after `of` that is not one tuple, `Dictionary of (k as int, v as int)`. A name taken from a variable or a
			member that would break one of these rules is dropped without a word, as C# drops it.
		- **On a type argument, an array's element and a nullable tuple** (*decided and built
			2026-12-21*), `List of (x as int, y as int)`, `array of dynamic`, `(x as int, y as int)?`:
			the type is .NET's, `List of (int, int)` or `array of object`, and what it gives has the
			names and is `dynamic`, as in C#: an indexer, a loop, a property, a method's result, an
			`out` variable, a lambda's parameter, and what a generic method infers from it, so
			`points.Where(lam p to p.x > 1).First().y` works. Overload resolution and inference still
			choose by the .NET types alone, and the names follow. Where two arguments of a generic
			method name an element differently, the result does not name it, and `dynamic` wins over
			`object`. A list written after `of` names elements only when it is one tuple type, as
			for `List`; for `Dictionary` it is RQ0186.
		- *Why the symbol keeps them and the .NET type does not:* identity goes by the .NET type, so
			names cannot change a conversion or an overload, and neither tier sees them.
		- A `dynamic` value's tuple has no names when the line runs: `p.x` is RQ1005. In the REPL a
			variable has its value's type (§13), so `p = (x: 1, y: 2)` keeps them.
	- **Conversions between tuple types** (*decided and built 2026-12-16*): any expression of a
		tuple type, a variable as well as a tuple value, converts implicitly to another tuple type
		of as many elements when each element does, and to a nullable one, as in C#:
		`wide as (long, long) = pair`. Overload resolution ranks two tuple targets as it ranks any
		two types, by which converts to the other, so a pair of ints prefers `(long, long)` to
		`(double, double)`. A nullable tuple converts to another nullable one the same way, a null
		staying null (C#'s lifted conversion; *decided and built 2026-12-21*), and never
		implicitly to one that is not nullable.
	- **`=` and `<>` on two tuples** of as many elements compare them element by element, each with
		Reqq's own `=` (so a null string still reads as `""`), and stop at the first element that
		settles it, as C#'s tuple equality does. Both tuples are evaluated first. Tuples of other
		sizes, or elements with no `=` between them, are RQ0105. Two `dynamic` tuples compare the
		same way when the line runs. *Decided and built 2026-12-16.* Either side may be a nullable
		tuple (*decided and built 2026-12-21*): two nulls are equal, and a null equals no tuple.
	- **Deconstruction** gives each element to a target of its own, as C#'s does: `(n, s) = pair`.
		*Decided and built 2026-12-16.*
		- A target is a name, a member or an element (`items[0]`), `.` to throw the element away, or
			a tuple of targets in turn: `(a, (b, c)) = (1, (2, 3))`. A new name is declared with its
			element's type, as `x = 5` declares one; an existing target is assigned as `=` assigns it,
			converting the element. *Decided and built 2026-12-16.*
		- **A typed target** declares its variable, as a declaration does: `(n as long, s) = t`.
			The element converts to the type implicitly (no silent coercion), so a written `null` has a
			type to take: `(n as long, s as string) = (1, null)`. Typed and plain targets mix, as in
			C#. The variable is declared when it is assigned, after the right side, which cannot see
			it; a name the scope has is RQ0104, as for any declaration. `name as Type` elsewhere in
			parentheses declares nothing (RQ0194). `do (word as string, count as long) over counts`
			types a loop's targets the same way. *Decided and built 2026-12-16.*
		- *Why `.` and not C#'s `_`:* `.` is already a `parse` template's placeholder, and `_` is an
			ordinary name in Reqq.
		- C#'s order: the receivers and indexes of member and element targets are evaluated first,
			then the right side, whole, then the targets are assigned from left to right, so
			`(x, y) = (y, x)` swaps. A tuple value written on the right of a tuple of as many targets
			gives each target its element directly, so `(a, b) = (null, 1)` converts the `null` to
			the type of an existing `a`.
		- What can be taken apart: a tuple of as many elements (RQ0184 otherwise), or a value whose
			type has a single `Deconstruct` method with that many `out` parameters, such as
			`KeyValuePair` and `DateOnly` (RQ0185 otherwise). An extension method called
			`Deconstruct` is not looked for, as `await` does not look for an extension `GetAwaiter`
			(.NET interop §4).
		- A `dynamic` value is taken apart when the line runs, by the same rules applied to its
			run-time type, as the sandbox shows its members (RQ1011 when it cannot be); the names it
			declares are `dynamic`.
		- `do (key, value) over items` takes each item apart at the top of each pass, so a
			dictionary's entries read as `do (key, value) over counts`. Such a loop has no one
			control variable, so its targets do not name it: a label does, `pairs: do (key, value)
			over counts` … `iterate pairs`.
		- *As built:* the binder lowers it, as it lowers `parse`, to temporaries, a tuple's fields,
			a `Deconstruct` call with `out` temporaries, or a run-time site, and assignments, so the
			two tiers run nothing new.
	- *Rejected:* always the double parentheses, which is simpler to explain but makes the common
		case, `List of ((int, int))`, ugly.
- **A type's dots have no blanks around them**: `System.Text.Rune`. A `.` with a blank before
	it ends the type, so in a `parse` template `count as int .` is a typed target and the
	placeholder (§7). *Decided 2026-12-16.*
- **Array types** are `array of T`: `parts as array of string` is C#'s `string[]`, an array of
	arrays is `array of array of int`, and a nullable one `array? of int`. *Decided 2026-12-15.*
	- `array` is a type keyword only before `of`, in a type, so `Array` (.NET's class) and a
		variable named `array` are unaffected.
	- Calling the type with a length makes one: `array of int(5)` holds five zeros, as calling a type
		makes an object.
	- Messages name an array type as written, `array of byte`.
	- **Array literals** (*decided and built 2026-12-16*) are the elements in brackets, as C#'s
		collection expressions are: `primes = [2, 3, 5, 7]`.
		- Its type is an array of its elements' common type, as C# finds one for `new[] { … }`:
			the type of an element that every other element's type converts to, and that every
			element converts to. `[1, 2.5]` is an `array of double`, `["a", null]` an `array of
			string`. *A deliberate difference:* C# gives a collection expression no type of its own
			yet, but a script often has no declaration to take one from. *Why an array and not a
			`List`:* it is cheaper, matches `array of T`, and is what a `params` method takes; a list
			is one declaration away: `names as List of string = ["a", "b"]`.
		- A declared array type makes the literal of its own element type, element by element, as
			C# converts a collection expression: `wide as array of long = [1, 2]` holds longs, and
			`objs as array of object = [1, "a"]` needs no common type of its own. Lambdas and inner
			literals take the element type: `grid as array of array of long = [[1], []]`. An
			argument goes to its parameter the same way, and overload resolution prefers the
			collection type whose element type the elements convert to better, as C# does, so
			`String.Join(",", [1, 2, 3])` takes `IEnumerable of int` over `array of object`. With
			the same element type, it prefers the type that converts to the other (`List of int`
			over `IEnumerable of int`); between two that do not (`array of int`, `List of int`) a
			literal is ambiguous (RQ0131), as in C#: its own array type counts for nothing, so `[1]`
			is as ambiguous there as `[]`, which has none.
		- With no declared type, `[]` and `[null]` are RQ0189 (no element has a type), `[1, "a"]`
			and `[1, null]` RQ0188 (no type every element converts to). A `dynamic` element makes an
			`array of dynamic`, as in C#: `[d, 1]` (*built 2026-12-21*).
		- *Why `[ ]`, against principle 1:* the words read worse. `array(2, 3, 5)` collides with a
			procedure or variable named `array`, and `array of int(2, 3, 5)` with
			`array of int(5)`, five zeros. `[ ]` already means "elements" in Reqq, by indexing.
		- A `[` where a term starts begins a literal; after a term it indexes that term, a blank
			between or not, so a literal after another term of a `say` goes in parentheses:
			`say total ([5, 6][1])`. A comma may follow the last element, and a literal may span
			lines.
		- A declared collection type that is not an array gets what C# makes for it:
			- `IEnumerable of T`, `IReadOnlyCollection of T` and `IReadOnlyList of T` an array,
				which is all three;
			- `ICollection of T` and `IList of T` a `List of T`, which can be changed as they can;
			- a type with .NET's collection builder (`ImmutableArray of T`) its builder's method,
				and the nullable type of such a struct (`ImmutableArray? of T`) the same, made
				nullable;
				granting the type grants that method, which is how the type is made. C# calls the
				overload that takes a span, which no Reqq value can hold; Reqq calls the one that
				takes an array, and where there is none (`FrozenSet of T`, `ReadOnlyCollection of T`;
				*built 2026-12-21*) gives C#'s an array's span;
			- a class that can be walked over, with a public constructor that takes nothing and a
				public `Add` that takes one element (`List of T`, `HashSet of T`), is made, then
				given each element in turn: each is evaluated and added before the next. Its
				element type is the one walking over it gives, as in C#;
			- a dictionary, below.
			A type that is none of these (`LinkedList of T`, which has `AddLast` but no `Add`), or
			one with two `Add` methods that take an element equally well, is RQ0102, and so is a variable holding an array: only a literal becomes a list.
		- *As built:* a literal for an array or a read-only interface is the array creation a
			`params` argument already makes, and one for a builder a method call, so neither tier
			runs anything new for them. `ICollection of T` and `IList of T` get a `List of T`, made
			like any class below. A class given its elements by `Add` is a node of its own, which
			both tiers run.
		- **A spread**, `[..xs, 4]`, puts every item of `xs` there (*decided and built 2026-12-21*).
			`xs` is anything `do over` takes, walked the same way: a null one gives nothing, a
			`dynamic` one is walked when the line runs, and a host's cancellation stops it. Its item
			type counts as an element's for the common type, and each item converts to the literal's
			element type. Any target takes one. Elements and walks run in the order written.
			- *Why C#'s `..`, against principle 1:* the owner's exception, for now. `[over xs, 4]` was
				proposed (`over` walks a collection already), `all` and `each` weighed. To be looked at
				again (§16).
			- *As built:* the binder lowers a literal with a spread to calls that gather its items; an
				array or a list whose items need no conversion is copied whole, anything else is walked
				by a lambda the binder makes, whose body is the `do over`. A literal without one is
				made as before.
	- **Dictionary literals** (*decided and built 2026-12-21*) are entries in brackets:
		`ages = ["Ann": 41, "Bob": 7]`.
		- Its type is `Dictionary of (K, V)`, of the keys' common type and the values', each found as
			an array literal's is. A declared type gives its own: `Dictionary`, `IDictionary`,
			`IReadOnlyDictionary`, any class that is an `IDictionary of (K, V)` with a constructor that
			takes nothing (`SortedDictionary`), the immutable and the frozen ones by their collection
			builder. `[]` goes to each of them.
		- **Keys are expressions:** `[name: 1]` has the value of `name` as its key, where `(name: 1)`
			names a tuple's element. The brackets tell the two apart, and a key is data.
		- **The last entry of a key wins**, as setting them in turn does, so `[..defaults, "x": 1]`
			overrides. *Rejected:* an error, as `Add` gives, which would make that a merge by hand.
		- A spread takes in another dictionary's entries, converting key and value on their own. Any
			other element must be a `KeyValuePair` (RQ0206). A literal of spreads alone is an array of
			the pairs unless its declared type is a dictionary: `copy as Dictionary of (string, int) =
			[..ages]`.
		- An entry is a `KeyValuePair` where that is the element type: `List of KeyValuePair of
			(string, int)` takes the same literal.
		- A declaration with `default` still takes no value (RQ0183).
		- *Why `:`:* it is what a name in a tuple and an argument has already, and C#'s own proposal.
	- **Multi-dimensional arrays** are `array 2d of T`, C#'s `T[,]` (*decided and built 2026-12-21*):
		`grid = array 2d of int(3, 4)`, then `grid[1, 2]`. A length is given for each dimension, 1 to
		32 of them; `array? 2d of int` is the nullable one, and a declared one starts with no elements.
		`array 1d of T` is `array of T`.
		- *Why not `array 2 of int`:* it reads as an array of two ints. It is RQ0207, which says so.
		- No literal makes one, as in C#: `[[1, 2], [3, 4]]` is an array of arrays.
	- *Why not `byte[]`:* principle 1 keeps `[ ]` for indexing, and generics are already words
		(`of`). `byte[]` is shorter, and C#'s.

### Declarations and initialization

A declaration is **`name as Type`**, with an optional initial value. *Decided 2026-12-20:* the
`as` stays, having been looked at again in real code (the reference, the conformance cases):

```rexx
count as int                    -- 0
name as string                  -- ""
rate as decimal = 0.5m
items as List? of Customer      -- null
anything as dynamic = 42
anything = "now a string"       -- fine: anything is dynamic

do i as long = 1 to 10
	say i
end i
```

- The same form binds a name everywhere: locals, loop variables (`do c as Customer over
	customers`), lambda parameters (`lam (x as int) to …`) and, once procedures are designed,
	their arguments.
- **No introducer keyword** (`var`, `let`, `dim`): `x = 5` already declares an inferred
	local, and `as` in second position is unambiguous. A clause that is an identifier followed
	by `as` is a declaration, the same two-token lookahead that tells `x = …` is an assignment.
- **One declaration per clause.** `a, b as int` would leave it unclear whether `a` is an
	`int`; use separate clauses.
- **Declaring a name that already exists in the same scope is an error.** A procedure is one
	scope ([§7](#scope)), so there is no shadowing inside it.
- **Constants** are `constant Name = value`, and variables set once are `readonly Name = value`,
	below.
- `as` is provisional. It is words over symbols, but VB shows where a keyword per declaration
	part can lead (`ByRef name As String`), so the spelling may be revisited once there is real
	code to read.

Rejected:

- **`int x`** (C#): with blank concatenation it reads as `int`, a blank, then `x`, and
	`List of int x` is worse. The parser would need to know what a type is, which only the
	binder knows.
- **`x = int 0`**: mixes the type into the value, next to the functional cast `int(x)`.
- **`dim x as int` / `var x as int`**: an extra keyword that buys nothing, beside a plain
	`x = 5` that declares without one.

Initialization:

- Every declared variable is initialized; there is no "use of unassigned variable" error and
	no definite-assignment analysis.
	- Default is `default(T)`, **except `string`, which starts as `""`**.
	- **Declared sequences start empty** (see [§5](#5-null-and-absence)). *Decided 2026-12-15.* A
		declaration with no value, of a class type that is a sequence (§5's list, `string` aside),
		gets an empty one, made the first of these ways that works:
		- a class with a public parameterless constructor is constructed: `items as List of int` is
			`items as List of int = List of int()`;
		- an array is empty: `parts as array of string` holds no elements;
		- a collection interface gets the obvious class: `IEnumerable`, `ICollection`, `IList` and
			their `IReadOnly…` forms a `List`, `IDictionary` and `IReadOnlyDictionary` a `Dictionary`,
			`ISet` and `IReadOnlySet` a `HashSet` (all in the safe core);
		- otherwise a public static `Empty` field or property of the type itself, of that type
			(`ImmutableList of int`);
		- otherwise it starts as null, as `T?` does: a type with no empty value to make, mostly a
			LINQ result (`IGrouping`, `ILookup`, `IOrderedEnumerable`) or an `IAsyncEnumerable`,
			which §5 reads as empty anyway. *Rejected (review):* an error, which made a declaration
			that is legal for `IEnumerable` an error for `IGrouping`, and broke scripts that
			declare a LINQ result before the loop that assigns it.
	- **A granted type's constructor runs at the declaration:** a host type that is a sequence
		with a public parameterless constructor is constructed by `rows as ResultSet`, even when
		the next clause assigns `rows` (§12).
	- **`T?` keeps null:** `items as List? of int` starts as null, as before, and `name as string?` too (*decided 2026-12-23,
		breaking:* it started as `""`, the one type whose `?` changed nothing). The binder goes by the
		declaration's own type syntax, so this needs no nullable reference types.
	- Value types keep `default(T)` (an `ImmutableArray` included), and so does every variable that
		is not a declaration (a loop variable, a lambda's parameter, the binder's hidden variables).
	- *Why:* `items as List of int` then `items.Add(1)` is the obvious way to write it, and §5's
		reads cover only reads: the add was RQ1004. A declaration making a value is not a read
		inventing one, so "writes never invent values" holds. *Breaking:* such a variable is no
		longer null (`items is null` was true).
- Reading a variable that was never declared or assigned is an error. Rexx's rule that an
	uninitialized variable evaluates to its own name in uppercase is dropped.

### Constants

*Decided 2026-12-16. Built ([reference](../language/variables.md#constants)).* A constant names a value
the script knows when it compiles:

```rexx
constant MaxRetries = 3
constant Greeting = "hello"
constant Limit as byte = 200

say retry()

procedure retry(times as int = MaxRetries) as string
	return "try" times "of" MaxRetries Greeting
end retry
```

- **The spelling is `constant Name [as Type] = value`**, a whole word at the start of a clause, as
	`procedure` and `interpret` are, with the declaration's `as Type`. Keywords stay unreserved:
	`constant` is the keyword only before a name and its `=` or `as`, so `constant = 1` still
	assigns a variable named `constant`. A constant with no value is RQ0042. *Rejected:* `const`,
	C#'s, which is an abbreviation; `name as constant int = 5`, which puts what the name is where
	its type goes.
- **The value is known when the script compiles**, as a C# `const`'s: literals, enum members,
	other constants, and operators and casts on them, of a number, `bool`, `char`, `string`, an
	enum, or `null` with a type. Anything else is RQ0191; a value known only when the script runs
	goes in a variable. `null` alone has no type (RQ0119): `constant None as string = null`.
- **A use is the value itself**, folded where it stands: nothing is stored, and neither tier
	knows constants exist. So a constant converts as its literal would (`small as byte = Limit`),
	overflow in its value is RQ0108, and it can be a parameter's default.
- **A constant holds for its whole scope**, above its line too, as a label does: the constants
	of a body are bound before the rest of it. A constant's value sees only the constants above
	it, so they cannot refer to each other in a circle (RQ0100 for one below).
- **Every procedure sees the script's constants without `expose`** (§7): they cannot change, so
	sharing them is safe, and this is most of what they are for. A constant in a procedure is that
	procedure's. A lambda sees the constants of the body it is written in, and one in a block
	lambda (`lam … do … end`) is that lambda's; it hides nothing the lambda sees (RQ0104). `expose`
	of a constant is RQ0193.
- **Nothing assigns a constant** (RQ0192): not `=`, a compound assignment, a loop's variable, a
	`parse` target, a deconstruction or an `out` argument. Declaring its name again, as a constant,
	a variable or a parameter, is RQ0104, as a procedure is one scope; a procedure cannot hide a
	constant of the script.
- `interpret` gives its code a constant with `using` (§9), and the REPL keeps an entry's
	constants for the entries after it (§13).

### Read-only variables

*Decided and built 2026-12-19 ([reference](../language/variables.md#read-only-variables)).* A read-only variable holds a value the script gets when it
runs, set where it is declared and never again:

```rexx
readonly Started = DateTime.Now
readonly Name as string = "report"

say Name (Started.Year > 2000)
```

- **The spelling is `readonly Name [as Type] = value`**, a whole word at the start of a clause,
	as `constant` is, and a keyword only before a name and its `=` or `as`: `readonly = 1` assigns
	a variable named `readonly`. Without a value it is RQ0042, as a constant is: nothing could set
	it later. *Why a word of its own:* a constant is folded when the script compiles, holds above
	its line and is seen by every procedure; a value known only when the script runs can do none
	of that, so one word for both would change what the word means with its value. *Rejected:*
	`constant` for both, for that reason; `let`, which is JavaScript's mutable one; `final`,
	Java's, foreign to .NET. `readonly` is C#'s word for the same thing on a field.
- **It is a variable in every other way:** any value, of any type; it exists from its line, as
	a variable does, so a use above it is RQ0100; declaring its name again is RQ0104. The value is
	stored, so neither tier needs anything new: the binder alone keeps it read-only.
- **Nothing assigns it but its own declaration** (RQ0203): not `=`, a compound assignment, a
	loop's variable, a `parse` target, a deconstruction, or an `out` or `ref` argument. A
	declaration that runs again, in a loop, sets it again: that is its declaration, not an
	assignment.
- **Shallow, as C#'s `readonly`:** `readonly Items = List of int()` then `Items.Add(1)` is fine,
	as the list is not the variable. A struct's field, property or indexer is not assigned
	through it (RQ0203), as through a `do using` variable, since that would change the variable.
	A method of the struct is called on the variable itself, as through a `do using` variable and
	as on a C# local: `readonly E = list.GetEnumerator()` then `E.MoveNext()` advances `E`. Only
	assignments are refused. *Why not C#'s defensive copy*, which a `readonly` field gets: the call
	would then change a copy and be lost without a word, which is worse than a change the script
	asked for.
- **A procedure sees it only through `expose`,** as any top-level variable, and it stays
	read-only there: assigning it in the procedure is RQ0203. *Why:* a constant exists before
	the script runs, but a read-only variable only once its line has run, so a procedure called
	before that line would read its default; `expose` has the same rule for every variable and
	needs no new one. In a procedure, a read-only variable is that procedure's.
- A lambda sees it as it sees a variable, read-only.
- *As built:* a `readonly` without a value (RQ0042) still declares the variable, so its uses report
	nothing more. The binder finds the top level's `readonly` names before it binds any body, so a
	procedure bound before the top level reaches the line (one called above it) still shares the
	variable read-only. An `interpret` gives it to its code with `using`, where assigning it is RQ0203, as is a line
	typed at a trace pause that assigns it; `expose` is RQ0181, as for a `do using` variable. A REPL entry's stays read-only in later entries until one declares the
	name again, as a kept constant does (§13).

### Stems are replaced by indexed collections

Rexx stems did three jobs. Records are now .NET records, tuples and classes. Associative and
sparse multi-dimensional arrays use `[ ]` and keep the stem's default value:

```rexx
count = Dictionary of (string, int) default 0
do word over text.Split(' ')
	count[word] = count[word] + 1
end

grid = Dictionary of ((int, int), char) default ' '
grid[3, 4] = '#'
```

*Decided 2026-12-15* (the missing-key half of principle 4): **a missing key reads as the default
only where the script asked for one.**

- `Dictionary of (K, V) default v` makes a dictionary whose indexer reads a missing key as `v`.
	A declaration says the same: `count as Dictionary of (string, int) default 0`, which starts
	empty (§4, *Initialization*) with that default.
- Reading a missing key **returns** the default; it does not add it (writes never invent values).
	`count[word] = count[word] + 1` writes, so it adds the key.
- It is a `Dictionary`: `Reqq.Runtime.DefaultDictionary`, which derives from
	`Dictionary of (K, V)` and hides its indexer with one that reads the default; the binder calls
	it when the script's static type is that type, and a `dynamic` value finds it by its run-time
	type. Passed to .NET, it is an ordinary dictionary, with C#'s indexer. It is in the safe core.
	`default` after anything but a `Dictionary of (K, V)` type is RQ0182, `Dictionary? of (K, V)`
	included (it would say the variable may be null, where `default` always makes a dictionary); a
	declaration with `default` starts empty with it, so it takes no `= value` (RQ0183).
- **`default` takes one operand**, as a unary operator does and as `of` takes one type:
	`default 0`, `default -1`, `default List of int()`. Anything more is parenthesized:
	`default (limit + 1)`. Unparenthesized, `… default 1 + 1` is a dictionary plus one in an
	expression, and a stray `+` in a declaration. A variable declared with the plain type
	(`d as Dictionary of (string, int) = … default 0`) has C#'s indexer too: the declaration form
	is what keeps the default.
- The default is one value, read for every missing key: `default List of int()` gives each
	missing key the same list.
- Every other dictionary keeps C#'s indexer: a missing key is `KeyNotFoundException`, placed at
	the read. *Why not read every missing key as the default:* it changes what .NET code does, which
	"C# semantics where .NET is involved" rules out, it turns a mistyped key into a quiet default,
	and a dictionary's own indexer may mean something. A one-off read has
	`d.TryGetValue(k) default v` (.NET interop, *Try-calls*).
- **`grid[x, y]` on a tuple key is `grid[(x, y)]`** (*decided 2026-12-15*): where no indexer
	takes the arguments as written and some take a single tuple of that many elements, they are
	made into a tuple value, which overload resolution passes to one of those indexers as for
	`grid[(x, y)]`, as a try-call leaves out an `out` argument only when no overload takes the
	call as written. Indexers only, not method calls: it is the stem's `grid.x.y`. A receiver
	typed `dynamic` follows the same rule when the indexer is found, at run time.

### Untyped locals

Untyped locals get an **inferred static type**, like C# `var`: the first assignment fixes it.
Holding values of any type needs an explicit `dynamic` declaration. A REPL
session's variables may take another type in a later entry, unless declared with one (§13).

### Runtime values

Statically typed code uses .NET types directly. Dynamic values use a 16-byte tagged struct,
`ReqqValue`: see the [numeric model](numeric-model.md#7-runtime-representation-reqqvalue).

## 5. Null and absence

**Absence reads as empty. Writes never invent values.**

| Operation | On `null` |
|---|---|
| Read a `string`: write it, concatenate it, call its methods (`s.ToUpper()`), compare it (`s = ""`) | `""` |
| `do x over items` | zero iterations |
| Enumerable extensions: `items.Where(…)`, `.Count()`, `.Any()`, … | treated as empty |
| Collection `Count` / `Length` | `0` |
| Indexer read `items[k]`, array element `parts[0]` | the element default; the index is not evaluated |
| `items.Add(x)`, `items[k] = v`, `items[k] += 1` | **error** RQ1004: `'items' is null; cannot call .Add` |
| `items is null` | `true` (the value is still null) |
| Member access on a plain object: `customer.Name` | **error** RQ1004: `'customer' is null; cannot read .Name` |

- The value itself is **never replaced**: coalescing happens where the value is *read as a
	sequence or string*. Writing a value back (`obj.Tags = obj.Tags`) stays exact, and `is null` still sees it,
	which matters for APIs where null and empty differ (EF navigation properties, options,
	serializers).
- Applies to `IEnumerable`, `IEnumerable<T>`, `IAsyncEnumerable<T>`, the collection
	interfaces, arrays and `string`.
- Only `Count` and `Length` read a null collection as empty. They are the members whose default,
	`0`, is what an empty collection answers; any other member's default is not (`IsEmpty` would
	read `false`), so a null collection's other members are RQ1004, as a plain object's are.
- Implementation (.NET interop slice 2b): in statically typed code the binder rewrites each
	read, so both tiers run the same tree. A string read as text becomes `s default ""`. A
	`Count`, `Length`, indexer or array element read on a null receiver gives the element default
	where it would otherwise be RQ1004, its arguments not evaluated, as with RQ1004. Writing,
	assigning and passing the value stay exact. A comparison with a `dynamic` operand reads a null
	as `""` when the other side holds a string at run time (`s = d`, `d` holding `""`, is true),
	so it agrees with a comparison of two declared strings. A declared string *ordered* against a
	`dynamic` is read as `""` by the binder first, since a null keeps no run-time type, so `s < n`
	with both null is false, as `s < t` is. `=` and `<>` are left to the run time, where a null
	still equals only null against a value that is not a string (`s = d`, `d` holding `5`, is
	false). Two `dynamic` nulls are equal, as before, and ordering them has no string to go by,
	so it stays an error; a null against a non-string value is compared as before. `do over`
	works even on fully dynamic values. A member of a null `dynamic` value is RQ1004, `Count` and
	`Length` included, since a null has no run-time type to say it is a collection (interop slice
	3a). An extension method on a receiver whose static type is a sequence gets the receiver as
	`receiver default <an empty array>` when its `this` parameter is `IEnumerable`,
	`IEnumerable<T>` or an array (`Reverse` has an overload for arrays), so `items.Where(…)` and
	`items.Count()` on a null `items` are empty and `0`;
	any other `this` parameter is given the null, as in C# (interop slice 4b). A `dynamic` value,
	null or not, has no static type to find an extension method by (`x.Count()`): RQ1005 says to
	declare its type.
- **A string passed to a method stays exact** (*decided 2026-12-15*): only the receiver of a call
	reads as text. `"abc".StartsWith(s)` with a null `s` gets the null, as .NET's own code expects:
	some methods treat null and `""` apart on purpose (`"a b".Split(null)` splits on white space,
	`string.IsNullOrEmpty(s)` must see the null). The same goes for `s.Equals(t)`, which is false
	for two null strings; `s = t` compares as text and is true.
- `a default b` is the null-coalescing operator (C# `??`), of the lowest precedence. *Decided 2026-12-28:* `default` is the word, here, in `select` and
	`change` (§7) and after a dictionary type (§4). Until then `otherwise` was, from Rexx, except after the type.
	- *Why:* `otherwise` is long to type for something written so often. All three uses say one thing: the value or the clause for when there is nothing
		else. C#'s `switch` has the word already.
	- *Not mixed up with the dictionary's:* that one comes right after a type, `Dictionary of (K, V) default v`, and a type is never null. The parser tells
		by the `of`. It takes one operand, where the operator takes the rest of the expression.
	- *One spelling.* Not `def`, which defines a function in Python, Ruby, Scala and Groovy; not `ow`, which nobody can guess; not `else`, which could be
		that of an `if`; not `or`, which is taken. Two words for one thing would only have to be explained. Typing less is completion's job (§13).
	- *`otherwise` is an error that names `default`:* RQ0019 in a block, and RQ0100 after a value, where it is a name like any other.
- There is no `?.`: null member access is a targeted error instead.
- Null tests are written `x is null` / `x is not null`. `x = null` is an error, because
	`=` may call an overloaded `operator ==` (see the [numeric model](numeric-model.md#null-tests-is-null-never--null)).

## 6. Expressions

### Blank concatenation and abutment

By default (`#abutment on`), Rexx rules apply:

- A blank between two terms with no operator concatenates them with a single blank:
	`say "Total:" total`.
- Abuttal (no blank) concatenates without a blank, except where the
	[suffix rule](#string-literals) applies. `||` concatenates explicitly.
- **Two strings that touch are a warning,** RQ0049 (*decided and built 2026-12-23*): `"he said ""hi"""` is a quote in the string in Rexx, SQL and
	PowerShell, and here three strings joined, without the quotes. The result stays, as abuttal is what it says it is. *Rejected:* reading `""` as a quote,
	as an escape is `\"` and a verbatim or raw string takes quotes already; an error, as nothing is wrong with the program itself.
- **A comparison after a joined text draws a hint,** RQ0224 (*decided and built 2026-12-24*): `say "same:" name = "Ada"` compares the
	joined text, as `=` binds looser. It is an information, the language's first, not a warning, as the comparison can be meant; and
	only where the text starts with a string, which reads as a label. Parentheses around the text say that it is meant.
- A call needs an abutted parenthesis: `f(x)` is a call, `f (x)` is `f` concatenated with
	`(x)`.
- An index needs an abutted bracket too (*decided and built 2026-12-20,*
	[#17](https://github.com/MadQ/Reqq/issues/17)): `total[5]` indexes, and `say "Items:" [1, 2]`
	concatenates an array literal. One rule for both brackets. It broke scripts that wrote
	`total [5]`, which a `[` indexed with or without a blank before it; so where the term before
	the blank is a value a script indexes (an array, a type with an indexer, `dynamic`), the
	binder warns, RQ0205, the language's first warning. A string or a number before the literal
	draws none: that is what the literal after a blank is for.
- Whitespace around `.` is an error, so `a .b` is never ambiguous.
- Words that separate the parts of a clause (`then`, `else`, `to`, `by`, `over`, `while`,
	`until`, `when`, `expose`, `using`, `as`, `catch`, `finally`, `end`) and word operators never
	start a concatenated term, so an expression ends before them: `if x then`, `do i = 1 to n`.
	Where such a word *starts* an expression it is an ordinary name, so keywords stay unreserved.

`#abutment off` switches a file to C#-like spacing: blanks are only whitespace, `f (x)` is a
call, and concatenation needs `||`. The mode is per file and recorded in the syntax tree;
code run by `interpret` inherits its caller's mode unless it declares its own.

Concatenation always produces a string and is the **only** implicit conversion to string.
`+` is never concatenation (see the [numeric model](numeric-model.md#5-operators)).

### Operators

See the [numeric model](numeric-model.md#5-operators) for the operator table.

### Patterns after `is`

*Agreed and built 2026-12-23* ([dumb idea 8](dumb-ideas.md#8-allow-pattern-matching--short-forms-for-when)).
The reference is [Patterns after `is`](../language/patterns.md).

`n is >= 2 and < 10 or > 22 and < 30 and not 27 or 33`: C#'s patterns, less those with braces. *Why:* it reads as it is said,
where the long form names `n` seven times and has to be worked out.

- **A part is** a type, `null`, a literal, a constant, an enum's member, or a comparison without its left side. *Rejected:* property
	patterns (`{ Length: > 5 }`), which are symbols where a comparison reads well.
- **The tree is that of the `and`s and `or`s,** as for any condition: only the first part is under the `is`, and the binder gives
	the others its value. So the precedence is the usual one by construction, and what a script meant before, it means still.
- **The tiers see the long form,** with the value in a temporary.
- **What ends a pattern:** C# has `and` for inside and `&&` for after; Reqq has one word. So an operand that can be a condition
	is one: a comparison with a left side, a variable, a `bool` constant. A variable is never a value to compare with, or
	`x is int and ready` would be a guess (RQ0213).
- **An `or` inside with an `and` outside is an error,** RQ0211: `a is 1 or 2 and b = 3`, and its mirror image `b = 3 and a is 1 or 2`. An error
	can be relaxed later; a meaning cannot be changed.
- **A name that is both a type and a variable** is the variable after `and` and `or`, as it was, and the type right after `is`, as it
	was. An enum's member that is a variable too is RQ0208, as beside `=`.
- **The equality is that of `=`,** so `x is 33` and `x = 33` agree, but for one thing: where the type is known only at run
	time, a value of a kind that `=` cannot compare is `False`, not RQ1002. `is` asks what a value is, and another kind of
	value is an answer. A number equals a number of another type there, so an object that holds the `long` 5 `is 5`. *That is not C#'s way,*
	where the type has to be the constant's own; for `dynamic` that would make `d is 5` and `d = 5` disagree.
- **Warnings for what does nothing,** RQ0214 and RQ0215, and none for style. They are found by asking the pattern about
	sample values, with each part and without it: each constant, one between each two and one past the ends, and `null`, each of
	every mix of types that can occur. That is exact for what patterns say, and needs no rule for each slip. Where a sample
	may not stand for all (a comparison with a text, a number no `decimal` holds), there is no warning.
- `true` and `false` after `and` or `or` are a part only where the value may be a `bool`, so `x is int and true` is what it
	was. **Breaking,** for a `dynamic` value or an object only: `x is int or true` asks now whether `x` is `true`.

## 7. Control flow

### Blocks

`do … end`, `try … end`, `if … then … else …`, `select / when / default / end`. No braces.

A `select` runs the first `when` whose condition is true, else its `default`. When no `when`
matches and there is no `default`, it **raises** a run-time error, as in Rexx and as C#'s
`switch` expression throws: an unhandled case is usually a bug, and doing nothing would hide it.
To do nothing on purpose, say so with an empty `default`:

```rexx
n = 0
select
	when n < 0 then say "negative"
	when n > 0 then say "positive"
	default
end
```

A `select` that is a value raises the same way (RQ1000).

*Agreed and built 2026-12-27* ([dumb idea 26](dumb-ideas.md#what-came-of-it)): **a value after `select`,** which each `when` tests, and
**`select` as a value**. The reference is [Conditions](../language/conditions.md#testing-one-value).

```rexx
n = 5
select n
	when 1 or 2 then say "low"
	default say "high"
end
size = select n
	when < 10 to "small"
	default "big"
end
```

- **A `when` of a value is that of a [`change`](#changing-a-value-change):** a pattern, a condition that starts with a dot, or both. With no value each `when` has a
	whole condition, as before. The value is read once, and the dot is the value in the clauses and the new values too.
- **`then` runs a clause, and `to` gives a value.** The wrong one is an error that names the right one, and what follows it is skipped.
- **The type is found as an array literal's:** the common type of the values, else RQ0229. Where a type is expected, each value converts to it by itself, so a
	`byte` takes `200`, and names of an enum's members and lambdas work.
- **A call resolved when it runs sees a value of the select's type,** not which constant it was: nothing tells then.
- **There is no form for one line.** `;` between the parts makes one. *The trap:* `default` after a value on its line is the operator, as everywhere, so
	`to name default "none"` is one value. A rule by place would have it mean two things in one expression.
- **`default raise …` is left out:** with no `default`, RQ1000 says that a case was missed. A procedure that raises does for the rest.
- **It is part of its clause,** to a debugger and in a trace: a debugger stops at the clause. A trace shows each test made below it.
- **`select` starts a value only before a `when`, or after a blank and before a value on its line.** **Breaking,** a little: a variable called `select` no longer joins with a
	value after it, `say select n`. In the REPL, `x = select` asks for more unless there is such a variable.
- **The tiers** have an expression of their own for it. In an async procedure the IL tier runs it into a local ahead of the rest of its clause when something in it
	awaits, as it does a `default`.

*Agreed and built 2026-12-28* ([dumb idea 27](dumb-ideas.md#27-if-as-a-value)): **`if` as a value**, C#'s `a ? b : c`. The reference is
[Conditions](../language/conditions.md#if-as-a-value).

```rexx
n = 5
size = if n < 10 to "small" else "big"
grade = if n >= 9 to "A" else if n >= 5 to "B" else "C"
```

- **`to`, not `then`,** by the rule above. After a `then` the parser reports it and reads on as after a `to`, so that the mistake is the only error.
- **The `else` is required.** Without it a false condition gives nothing, and a silent null would only show up later. It is also what says which `if` an
	`else` belongs to: the first completes the value.
- **It has no `end`, so the last value goes on to the end of the expression,** as in C#. *The trap:* `say if n = 1 to "file" else "files" "found"` joins
	`"found"` to the second value only. Brackets end it. No message says so, as both can be meant.
- **`to` and `else` may start a line,** as `then` and `else` may. A `;` ends the clause.
- **`if` starts a value only after a blank and before a value on its line.** **Breaking,** a little: a variable called `if` no longer joins with a value after it. Where a
	clause starts, it is the instruction.
- **A missing `then`** in `if a if b then …` is still the one error, though the second `if` starts like a value: when that one has a `then` and no operator before it, it is
	read again as an instruction.
- **It is bound as a `select` with one `when`,** so its type, the tiers, `await`, traces and debuggers are those of a `select`.

### Changing a value: `change`

*Agreed and built 2026-12-27* ([dumb idea 26](dumb-ideas.md#what-came-of-it)). The reference is [Changing a value](../language/change.md).

`change pattern when "" to "*.cs"` is `if pattern = "" then pattern = "*.cs"`, and a block takes a line for each `when … to …`. *Why:* a default, a limit
and a spelling put right are most of what a script does with its input, and each named its variable twice or more.

- **`to` gives a value, and `then` does something.** The wrong one is an error that names the right one.
- **After `when` comes a pattern, as after `is`, or a condition that starts with a dot.** The two mix: `when "" or .Length > 20`. The parser puts the value
	and the `is` before a pattern, so the rules and the errors are those of `is`.
- **No match assigns nothing,** so a property's setter doesn't run, and it is no error: leaving a value alone is the usual case, where a `select` that finds
	nothing is a bug. So `default` is allowed in the block and not required.
- **The target is whatever can be assigned to.** Its object and its index are evaluated once, before the tests, as for `+=`. Its type stays.
- **The dot is the value,** after `to` too. In an argument that can be a terse lambda it is the lambda's item, the innermost, as everywhere. *Left out for
	now:* a dot alone, and `.[..2]`; the variable's own name says it.
- **`change` is a keyword only before a name on its line.** **Breaking,** a little: `change x` in the REPL joined two variables.
- **The tiers see nothing new:** the value goes to a hidden variable, and a `select` tests it. A lambda in a new value may keep that variable.

### Loops

```rexx
do while queue.Count > 0 … end       -- test first
do … end while more                  -- test last (C# do { } while)
do … end until done                  -- test last, inverted
do i = 1 to 10 by 2 … end i
do item over items … end
do forever … end
```

Classic Rexx's `do until x` (tested at the bottom but written at the top) is replaced by
`end until x`, so the condition sits where it is evaluated.

Any loop may end with `while x` or `until x`, a loop with a header too, as Rexx's
`do i = 1 to 5 until x` did (decided 2026-12-17):

```rexx
do i = 1 to 5
	say i
end until i = 2
say i
```

- The test runs after every pass, after an `iterate` too, and **before** the loop variable
	steps, as in Rexx: it sees the pass just run. So the loop above says 1 and 2, and `i` stays 2.
	Testing after the step would have the condition see a value no pass ran with.
- A loop with a test at both ends (`do while a … end until b`) runs while both let it.
- **`do i = 1 to 10 while x`, and `do x over items while y`** (*decided and built 2026-12-23*, from the owner), as Rexx has it: a
	test before each pass, made when the variable has the pass's value. The variable keeps the value the test failed for.
	- *Not `until` there* (RQ0033): Rexx writes it at the top and tests it at the bottom, the surprise `end until` is there to avoid.
	- *As built:* the binder puts `if not x then leave` at the top of the pass, so neither tier has code of its own for it.
- After `end`, `while` and `until` always start a condition, though keywords are not reserved:
	a loop variable or a label called `while` or `until` cannot be named at its `end`. A rule
	by what follows (nothing after the word: a name) would read the same two words two ways.
	The word with nothing after it is RQ0044, which says so, not a bare "expected an expression".
- **A step of 0 is an error** (decided 2026-12-23): it would loop forever, and nobody writes it on purpose, as
	`do forever` says that. A constant one is RQ0218; any other is looked at once, before the first pass, limit or not
	(RQ1020). A `dynamic` variable's step, which may be no number, is looked at only where there is a limit, which needs its sign.
- **A loop to its type's end ends there** (decided 2026-12-23): `do i as byte = 1 to 255` runs its last pass and stops,
	where it used to step past the limit and fail. When the next step would not fit the type, no limit of that type can be
	past it, so the loop is over; the step is not made and `i` keeps its last value, 255, where any other loop is one step
	past its limit. *Rejected:* the error, which made the obvious loop over every byte wrong, and a wrapped value, which
	would be neither. With `#checked off` such a loop used to start over and never end.
	- *Not without a limit:* there the script asked for steps without end, and the overflow is a real error.
	- *Not on a `dynamic` variable*, whose type each step may change: it still overflows.
	- *As built:* a test after each pass, after the bottom test and before the step, against the type's end less the step,
		worked out once. It costs compiled code 0.1 to 0.2 ns a pass and the interpreter up to 3 ns (a million passes of
		`total += i * 3 % 7`: 1.82 to 1.91 ms, and 15.7 to 18.7 ms). Leaving it out where the limit is far from the end
		would need proof that nothing else moves the variable, in the body or in what it calls.
- `do using` and `do address` run their block once and are no loops, so their `end` takes no
	condition (RQ0043).

### Labels, `leave`, `iterate`, `jump`

- One label syntax, `name:`. What it means depends on the verb that uses it.
- A loop's control variable also names the loop (Rexx): `leave i`, `iterate i`, `end i`. A loop
	that deconstructs, `do (key, value) over`, has none, so only a label names it.
- `end name` is checked against the block it closes.

```rexx
rows: do r over table.Rows
	do c over r.Cells
		if c.IsEmpty then iterate rows
		if c.Value = "stop" then leave rows
	end
end rows
```

- `leave` = C# `break`, `iterate` = C# `continue`.
- **`jump label`** is `goto`:
	- may leave blocks, never enter one; `finally`/`using` cleanup runs (IL `leave`);
	- targets are static (Rexx's computed `signal value` is dropped);
	- never to a label that names a block (RQ0121, *decided 2026-12-20*): going back to a block's
		start is a loop, which `do forever` and `iterate` say more plainly, and the tiers keep one
		fewer kind of jump;
	- an opt-in warning, `RQ0666: jump considered harmful (Dijkstra, 1968)`, suppressible per
		statement with `jump anyway label`. *Built 2026-12-23,* opted into with the directive `#dijkstra on`.

### Procedures

```rexx
total = 0
say greet("Ada")
call log "done"

procedure greet(name as string, punctuation = "!") as string expose total
	total += 1
	return "Hello," name || punctuation
end greet

procedure log(message as string)
	say "log:" message
end log
```

- **`procedure name(params) [as Type] [expose names] … end [name]` is a block**, not Rexx's
	`label: procedure`. The signature is static, as the IL tier needs.
- Procedures are **hoisted**: they can be called before they appear, and the main code skips
	over them. Rexx's `exit` before the routines is not needed.
- **Parameters use the declaration form** of [§4](#declarations-and-initialization), in the
	header rather than in a Rexx `arg` instruction, so the signature is known without running
	the body. A parameter without `as Type` takes the type of its default value. `parse arg`
	remains for the script's own arguments.
- **A parameter needs a type or a default.** `procedure log(message)` is an error (RQ0103)
	that suggests `as Type` or `as dynamic`. Making it `dynamic` silently would be slow and
	invisible; making the procedure generic would surprise. `dynamic` stays a word you can see.
- **The return type** is `as Type` after the parameters. Left out, it is inferred from the
	`return` statements; a procedure with no `return value` returns nothing (`void`).
	The `return` values must share one type: the type of the first, which the others must
	convert to implicitly (one direction only, as for a declaration). The first `return`
	fixes the type, so recursion after a base case works (`if n <= 1 then return 1` before
	`return n * fact(n - 1)`). A call that needs the type before any `return` has given it
	is an error asking for `as Type` (RQ0114), like C#'s rule for a lambda that uses itself.
	A procedure without a `return value` in its text returns nothing, so its recursive calls need no type.
- **`return` a void call.** In a procedure that returns nothing, `return foo()` is allowed
	when `foo` returns nothing too: it calls `foo`, then returns. C# allows this only in
	expression-bodied form (`void Bar() => Foo();`); Reqq allows it as a statement. Returning
	a *value* from such a procedure stays an error: `return meh()` reads as returning what
	`meh` returns, so it is never silently discarded (see
	[dumb idea 3](dumb-ideas.md#3-return-a-void-call)).

	```rexx
	procedure save(path as string)
		if path = "" then return complain("no path")
		File.WriteAllText(path, "data")
	end save

	procedure complain(message as string)
		say "warning:" message
	end complain
	```
- **Calls as clauses.** A clause that is a call (it ends in an abutted argument list:
	`greet("Ada")`, `list.Add(x)`) is an instruction, and its result, if any, is discarded.
	Any other bare expression is still an error.
- **`call`** stays for Rexx-style calls without parentheses: `call log "done"`,
	`call log "a", "b"`. It is the same call; only the spelling differs. Partly for ARexx
	nostalgia, and that is reason enough.
- **Named arguments**, as in C#: `greet(punctuation: "?", name: "Ann")`, and after `call` too.
	A name picks the parameter, so one can skip the defaults before it; arguments still run in the
	order they are written. The rules are .NET's, shared with .NET calls
	([.NET interop §2](dotnet-interop.md#named-arguments)).
- **Nested procedures**, a procedure declared inside another (*decided, designed and built
	2026-12-20,* [#25](https://github.com/MadQ/Reqq/issues/25);
	[reference](../language/procedures.md#nested-procedures)):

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

	- **It sees only what it exposes.** `expose` in a nested procedure names variables of the
		procedure around it, the same word and rule a procedure has for the top level: shared
		storage, read and written in place. What the procedure around it exposes in turn can be
		exposed again, so a top-level variable reaches any depth one level at a time. Constants are
		seen without `expose`, as everywhere. *Why not a lambda's rule (everything, captured
		silently):* a procedure's header then says all it touches, at every level alike.
	- **It is called only inside the procedure around it**: in that body, in itself, and in the
		procedures nested beside it. It is hoisted there, as a script's procedures are in the script.
		Its name cannot be one a procedure it can see already has (RQ0112): nothing shadows.
	- **Directly in the procedure's body**, not inside a `do`, an `if` or a lambda, as a
		script's procedures are at its top level.
	- **As a value** it is a delegate like any procedure's (.NET interop §2, *Method groups*),
		and keeps its exposed variables alive after the call around it returns, as a lambda keeps
		what it captures.
	- **Otherwise it is a procedure:** parameters, defaults, named arguments, the return type and
		its inference, `async`, the call limit (RQ1003, each call counts), and labels of its own.
		In a module's procedure it may expose that procedure's variables: RQ0199 is about the
		top level, which a module cannot know.
	- **Built as a lambda, in the binder.** The procedure around it holds its delegate in a hidden
		variable, made when that procedure starts (which is what hoists it), and a call is a call
		of that delegate, bound against its own parameters; what it exposes it captures as a lambda
		captures. Neither tier has code of its own for it, so they cannot differ. *The cost:* a
		closure and a delegate per nested procedure each time the procedure around it is called,
		and a delegate call per call of it, where C#'s local functions pay neither. And under
		`Tiered`, a hot loop in one cannot move to the IL tier in the middle of a call, as one in a
		lambda cannot: only the script's own procedures and its top level have loops that move.
		A direct call can come later if a benchmark shows it matters.
	- **An `async` one** (*built 2026-12-21,* [#29](https://github.com/MadQ/Reqq/issues/29)) is both: a
		call starts its body and gives a `Task` (.NET interop §3, slice 5b). The delegate is then a
		lambda that takes the parameters and returns the body started, as a `lam async` does. *Why not
		wrap each call, as a call of a script's async procedure is:* the body would be behind a
		delegate, where the IL tier cannot make it a state machine, so each waiting call would hold a
		thread. Its body counts one call against RQ1003 on its own thread, as a `lam async`'s does.
		What it exposes is shared while both bodies run, with nothing to lock it, as what an async
		procedure exposes of the top level is.

	Procedures in other files are modules (below).

### Scope

- **A procedure is one scope** (as in Rexx and Python), not one per block, so the common
	Rexx pattern works:

	```rexx
	procedure sign(n as int) as string
		if n < 0 then s = "negative"
		else s = "not negative"
		return s
	end sign
	```

- Because there is one scope, a name cannot shadow another inside a procedure.
- **Two variables live in a block instead:** a catch variable in its `catch` clause
	([Errors](#errors)) and the variable of a `do using` header in its block
	([Resources](#resources-do-using)). Their name is free again after the block, and cannot be one
	the procedure already has.
- A procedure does **not** see the script's top-level variables unless it lists them with
	`expose`, the same word and meaning as for [`interpret`](#9-interpret).
- An exposed variable is **shared storage**, not a copy: the procedure reads and writes the
	top-level variable itself. Only exposed variables are hoisted out of the top level's local
	slots (the same hoisting `interpret` needs, §9); the rest stay fast locals. Exposing a
	name the top level never declares or assigns is an error.
- **An exposed variable is declared or assigned above the first call** of a procedure that uses it, or that use is RQ0100. A
	procedure's body is bound at its first call, whether or not it says its return type. *Decided 2026-12-23, breaking:* with `as Type`
	the body was bound last, so the same mistake compiled and read the type's starting value.
- A procedure **sees the script's constants** without `expose` ([§4](#constants)): they cannot
	change, so there is nothing to share.

### Modules: `requires`

```rexx
requires "strings.reqq"

say shout("ahoy")
```

with `strings.reqq` beside the script (a sample in the docs marks a module with a first line
`-- module: strings.reqq`; the tests that check a page's samples load it for the page's others):

```rexx
-- module: strings.reqq
constant Mark = "!"

procedure shout(text as string) as string
	return text.ToUpper() || Mark
end shout
```

- **`requires "path"` loads a module**: a file of procedures and constants, which the script then
	calls as its own. The word is ooRexx's (`::requires`); a string, not a name, as the file is
	named, not a type. It goes at the top, before the first instruction, as `use` does (RQ0045).
	*Rejected:* `#load`, which in the REPL runs a script in the session, and a module is not run;
	`use "file"`, which would mix files into what a host grants.
	`requires library "path"` is for a .NET library ([.NET interop §1](dotnet-interop.md#libraries-of-a-scripts-own-requires-library)).
- **Names are flat**, as Rexx finds an external routine by its name: a module's procedures and
	constants join the script's, and the same name in two files is an error that names both
	(RQ0198). Qualified names (`strings.shout`) or an alias (`requires "x" as x`) can come later
	without breaking a script.
- **A module does not see the script's names,** only its own and those of modules (RQ0110, RQ0100, with a hint). *Decided 2026-12-23,
	breaking:* the names joined both ways, so a module could come to depend on the one script it was written beside. A module that
	requires the script back sees it, since it is then loaded wherever the module is. A module still sees one that only another file
	requires; an error for that would need a program per module, for a mistake that shows as soon as the module is used elsewhere.
- **A module holds procedures and constants only**, and the `use`, `requires` and directives at
	its top. Any other clause is RQ0197: a module is a library, not run, so there is no order
	in which modules run to define. A module's procedure has no `expose` (RQ0199): it does not
	know which script will load it, or what that script's variables are. Variables shared at a
	module's level would be a design of their own.
- **One program.** The script and every module it requires, directly or through another module,
	are bound together and run as one, on both tiers: a call into a module costs what any call
	costs. A module loads once however many files require it, so two modules may require each
	other. A file's directives (`#abutment`, `#checked`, `#warn`) are its own; `#culture` sets the run's
	culture, which is the script's to set, so in a module it is RQ0048. A diagnostic and a
	run-time error name the file and line they are in; a `trace` line gives its line in its own
	file, and (*decided and built 2026-12-20,* [#20](https://github.com/MadQ/Reqq/issues/20))
	names the file when it is not the main script's, `lib/text.reqq:12 *-* …`: the line number
	alone reads as the script's. The main script's lines keep Rexx's bare number. The name is the
	module's path from the script's folder, with `/` on every system, so a trace reads the same on
	every machine. *Why made of the `requires`, not of the path the host's resolver gives:* a
	`requires` counts from the folder of the file it is in, so joining them gives that path
	without knowing the resolver's root, which need not be the current folder, nor the script's
	(a host, the REPL); `"text.reqq"` in `lib/numbers.reqq` is `lib/text.reqq`, in the code of
	an `interpret` there too.
- **What it costs.** Each file is lexed on its own and the tokens joined, so a file that ends
	inside a block, a string or a comment does not take the next file into it. Measured
	2026-12-17 (Debug build, cold process, median of 15): a script that requires two modules
	starts in 190 ms, the same procedures written in the script itself in 193; a script without a
	`requires` does what it did before, but for a scan of its tokens.
- **The host finds the files** (§12): `requires` names a module, and the host's resolver says
	which text that is. A host that loads none, the default, makes every `requires` RQ0046, so a
	sandboxed script cannot read the host's files by asking. The `reqq` command loads them from
	disk, relative to the file whose `requires` names them. A name the resolver does not find is
	RQ0047.
- **In the REPL (§13)** an entry may `requires` a module, relative to the folder the REPL started
	in, as an entry has no file. The session keeps the module, whole and with its own path, for the
	entries after it, as it keeps procedures and constants, and asks the host for it again at each
	entry, so an edited module is picked up without requiring it again. One the host does not find
	is left out of that entry only, so a file an editor holds while it saves is not lost. If an
	entry defined one of its names meanwhile, the module found again replaces it, with the warning
	RQ9004, as no entry asked for it; an error would leave the session stuck. A module that a later entry
	requires replaces what earlier entries defined of its names; an entry that defines a name a
	module holds is RQ0198, as in a script: to change a module's procedure, edit the module. A
	script `#load` runs keeps its modules in the session too. *Decided 2026-12-17.*
- **`interpret` code may `requires`** its own modules, relative to the file the `interpret` is
	in, through the host's resolver (§9). It still sees only what it is given and what it loads,
	not the script's modules: *rejected*, giving it the script's modules, which would break that
	rule for a convenience. A module starts in Reqq's default modes, whatever the code's. *Decided
	2026-12-17.*

### Parsing text: `parse`

*Decided 2026-12-15, `parse pull` 2026-12-18. Built ([reference](../language/parsing.md)).* Rexx's
`parse` instruction, with its classic templates.

```rexx
entry = "2026-12-15 ERROR disk full"
parse var entry day level message
say level              -- ERROR
say message            -- disk full

parse value "user=ada" with key "=" name
say name               -- ada

parse var day year "-" month "-" .
parse var entry 0 stamp +10 .
parse caseless var entry . "error " what
say what               -- disk full
```

- **Sources:** `parse var name` splits a variable; `parse value expr with` any expression (`with`
	is a keyword there only); `parse arg` the script's arguments (below); `parse pull` the next
	line of the host's input (below). Rexx's `parse source`, `parse version` and `parse linein`
	are not planned.
- **Options**, after `parse`: `upper` and `lower` change the case of the text before it is
	split; `caseless` matches literal patterns, and an enum target's names, without regard to case.
	- *`upper` and `lower` use the invariant culture's rules*, whatever the run's culture: a
		script then splits text the same way on every machine, Turkish `i` included, as Rexx's
		case change knows no culture. *Why not the run's culture, as a typed target reads with:*
		a number is read in the culture it is written in, so that a script reads back what it
		prints; a case change has no such round trip. *Decided 2026-12-16.*
- **Templates are Rexx's classic set:**
	- *words:* each target but the last takes the next blank-delimited word; the last takes
		what is left, by Rexx's rule for the blanks around it (ANSI X3.274), which conformance
		cases pin;
	- *`.`* takes a word, or the rest, and drops it;
	- *literal patterns:* a string literal, `","`, splits where it is found;
	- *variable patterns:* `(expr)`, a `string` expression, splits where its value is found.
		Rexx allows a variable only; Reqq's parentheses group any expression;
	- *positional patterns:* `10` or `=10` splits at a column (from 0), `+5` and `-3` move from
		the last split, and `=(expr)`, `+(expr)`, `-(expr)` take an `int` expression. *From 0, not
		Rexx's 1* (decided 2026-12-23): arrays, `Substring` and `IndexOf` count from 0, and a
		column found with one of them must not be off by one in the next line. The cost is that a
		template copied from Rexx splits one character late, which nothing can warn of;
	- Rexx's rules for a pattern that is not found and for a column past the end of the text.
- **Targets are strings, unless typed.** A new name is declared `string`, as an assignment of a
	string would declare it; an existing variable must take a `string` implicitly (`string`,
	`object`, `dynamic`), otherwise it is a compile-time error. A plain target's word is never
	converted to a number (principle 3). Targets are plain variables, not members or elements.
- **A typed target**, `count as int`, declares its variable, as a declaration does (RQ0104 for a
	name the scope has), and its word is read by the type's own parser: the type is written where
	the word lands, so it is no silent coercion. *Decided and built 2026-12-16*, from
	[dumb idea 6](dumb-ideas.md#6-typed-targets-in-a-parse-template).
	- *Which types:* `string`, `object` and `dynamic` take the word as it is; any other type .NET
		parses from text (`ISpanParsable`: the numeric types, `bool`, `char`, `DateTime`,
		`DateOnly`, `TimeSpan`, `Guid`, …) reads it, and a nullable one too, of a value type or a
		reference type (`address as IPAddress?`), and an enum (below). Anything else is RQ0195.
	- *An enum* (`day as DayOfWeek`) reads a member's name, case and all, or without regard to
		case in a `caseless` parse. A name only: a number is RQ1012 even when a member has it, as
		.NET's `Enum.Parse` would let any number in; one that is meant reads into an `int` and
		converts. One name per word: a `[Flags]` value's names joined by commas are RQ1012, as .NET
		writes them with a blank after the comma, which no word holds. `upper` and `lower` change a
		name's case too, so with an enum target they want `caseless`: `parse upper caseless`. A
		name must start the word, after its blanks; white space after it (a CRLF line's `\r`) is
		ignored, as a number's is.
		*Decided and built 2026-12-16.*
	- *A number*, and any other type .NET parses, reads its word as an enum does: the value must
		start the word, after its blanks, and white space after it is ignored; anything else is
		RQ1012. *Decided and built 2026-12-20* ([#19](https://github.com/MadQ/Reqq/issues/19)):
		a word ends at blanks only, so `parse value "x \n3" with a b as int` gives `b` the word
		`"\n3"`, which .NET's parsers read as 3 where the enum refuses it. Reqq trims the white
		space after the value itself, so it is ignored for every type, a `char` too, whose parser
		would refuse `"x\r"`. *Why not end a word at a line break too:* that changes Rexx's word
		rule for every template, to fix only the typed ones.
	- *The culture* is the run's, which formatting uses and `#culture` sets: a script that
		prints a number reads it back the same way, and one that must read the same input on every
		machine says `#culture invariant`.
	- *The word* is trimmed of blanks first, so a typed last target, which takes the rest, reads
		`"42 "` as 42.
	- *No word left* is RQ1012 for a plain type, and null for a nullable one: `ms as double?`
		says that the value may be missing. A word the type cannot read is RQ1012 too, naming the
		target and the word. *Why not the type's default:* a missing number that reads as 0 hides
		the mistake. *Why Reqq's error and not the type's `FormatException`:* it names the target,
		and Reqq's run-time errors are all `ReqqException`s with an ID.
	- *As built:* `TemplateCursor.Word<T>` and its kin read the word straight from the text
		with `TryParse`, without making a string of it; both tiers call them.
	- `as` after a target name is the keyword, so a target named `as` is no longer written so:
		`parse var x a as b` declares `a` of type `b`.
- **A target can have a default,** `or value` after it: `parse arg dir or "." count as int or 10 .` It is used when nothing is left for the
	target. *Decided and built 2026-12-27*, from [dumb idea 26](dumb-ideas.md#what-came-of-it).
	- *Why `or`, not `default`:* `default` means null alone, where a missing word is mostly `""`. `else` could belong to an `if` before
		the `parse`. In an expression `or` is taken, for `bool`s and for bits, so it means this in a template only.
	- *Nothing* is no word, null (an argument that was not passed, the end of the input), or blanks alone: `"src  "` leaves a blank for the last of
		two targets, which would hide the default. A typed target trims its blanks anyway.
	- *A word the type cannot read* stays RQ1012, or a typing mistake would quietly be the default.
	- *One term follows:* a literal, a signed number, a name or brackets, so that the next target or pattern is plain to see. `f(x)` without
		brackets is RQ0019, as its `(x)` could be a pattern.
	- *Evaluated when it is used,* in the order of the targets, so an earlier one can be a later one's default.
	- *`or` is a keyword after a target only:* `parse arg or` still names a variable. `. or x` is an error, as `.` drops what it takes.
	- *As built:* the target is read as null when nothing is left, and the bound tree has the `default` there is, so neither tier knows of it.
- **Absence reads as empty** (§5): a null source of `parse var` or `parse value` parses as `""`, and a target that
	nothing is left for gets `""`, never null, as in Rexx.
- **Both tiers run one plan.** The binder turns a template into a fixed list of steps, and a
	cursor in `Reqq.Runtime` carries them out over a span, so the IL tier emits plain calls to
	it (principle 6) and nothing is allocated but the strings assigned.
- *Why the classic templates:* they are what made text handling in Rexx pleasant, and they
	compile statically. *Why not regex captures:* .NET's `Regex` is in the safe core for those.
- **Script arguments: `parse arg`.**
	- `parse arg dir pattern` parses the arguments joined with single blanks, as Rexx's one
		argument string.
	- `parse arg dir, pattern` (commas) parses each argument with its own template, in order, as
		Rexx's `parse arg` in a routine called with several arguments, so an argument that holds
		blanks stays whole. Every target of a template past the last argument is null.
	- **An argument that was not passed is null** (*decided and built 2026-12-23*), as a line past the end of the input
		is: it reads as empty (§5), so a script that does not look sees `""`, and `is null` and `default` tell a
		forgotten one from an empty one. *Rejected:* a count, as Rexx's `arg()`, which says the same with more words.
	- In a procedure or a lambda, `parse arg` still reads the script's arguments ([Procedures](#procedures)),
		even a lambda the host calls after the run: they are part of the run, copied when it starts.
	- The host passes the arguments to `ReqqEngine.Run`, and `reqq script.reqq a b c` passes the
		words after the script's path (§12).
- **The arguments as a list: `args`** (*decided and built 2026-12-23*): an `array of string`, from 0, as in C#'s top-level
	programs, for a script that takes any number of them. bash's `"$@"` is `args`, `$#` is `args.Length`. *Rejected:* bash's
	`$1`, a second spelling that counts from 1.
	- *Not a keyword:* a name that anything of the script's own comes before, so no script changes its meaning. A script
		that assigns `args` has its own variable, and then a procedure's or a lambda's `args` that does not see it is RQ0100, as
		for any variable: quietly reading the arguments there would hide a forgotten `expose`.
	- A module's `args` is the script's arguments, whatever the script calls its own variables.
	- It is there wherever `parse arg` is, and it is the run's own copy of the array.
- **The script's own file: `script.path` and `script.folder`** (*decided and built 2026-12-23*), for a script that needs what
	lies beside it. In a module they are the module's own, as PowerShell's `$PSScriptRoot` and Python's `__file__` are.
	- *Not a keyword,* and hidden by a name of the script's own, as `args` is. `script` alone is no value: it has these two parts.
	- *Null where there is no file,* rather than a guess from the current folder: standard input, a REPL entry (a procedure of a loaded script keeps its own file), and a host's
		script whose path is not full. A host tells a script no more than the path it gave.
	- *As built:* a constant, known when the script is bound: the path itself when it is full, else the one the module resolver
		answers for the script (§12). So the `reqq` command shows the path as it was typed in its messages, and the script has the full one,
		also after it changes the current folder. *Rejected:* a property on the engine, as an engine runs many scripts.
	- *In a program built from the script* (*decided and built 2026-12-25*), the program's own file, `main.dll`, and its folder, in its modules too: what lies beside
		the program is what it can find on another machine. *Rejected:* the script's path as it was built, which may not be there, and tells the program's users about its author's folders.
- **A script may start with `main`** (*decided and built 2026-12-23*), for those who come from C# and like it: a script with no
	instructions outside its procedures, which did nothing before, calls `main(args)` and ends with the `int` it returns.
	- *Forms:* no parameters or one `array of string`; nothing or an `int`; `async` too, which is waited for; `main` or
		`Main`. Any other shape is RQ0219, and so are both spellings at once.
	- *Only without instructions:* a script with some starts there, as ever, and one that calls its `main` itself runs it once.
		A `main` that nothing calls is then the warning RQ0220, C#'s CS7022. `constant`, `use`, `requires`, `trace` and
		directives are no instructions; an assignment is.
	- *A module's `main` is not shared* (**Breaking**, for a module that had one to be called): it is what the file does when it
		is run itself, as Python's `if __name__ == "__main__"`, so one file can be a tool and a module, and two of them
		do not clash. It is not bound, so the module's own procedures cannot call it either.
	- *Not in the REPL or an `interpret`'s code,* where a `main` is a procedure to call.
	- *As built:* the binder adds the call, `return main(args)`, so neither tier has code of its own for it. It was `exit main(args)` until
		2026-12-24, which hid the error of an `async` call nobody awaited behind a `return 0`; a `return` at the top level does not.
- **`arg` and `pull` alone are dropped.** Rexx's short forms uppercase what they read (`arg` is
	`parse upper arg`), a surprise in a case-sensitive language. Each is an error that says to
	write `parse arg`, or `parse upper arg` for Rexx's meaning.
- **`parse pull` reads a line of input**, its line break dropped, from `ReqqEngine.Input`, a
	`TextReader` (§12), with one template. Each one reads the next line, at the top, in a
	procedure or a lambda, in the code of an `interpret` (which shares its run's input) and in a
	REPL session's entries (§13). Rexx's `pull` reads the external data queue first; Reqq has no
	queue, so it is the input alone.
	- *At the end of the input every target is null*, which reads as empty (§5), so a script
		that does not look sees `""`, and a loop stops on it: `if line is null then leave`. A typed
		target takes null when it is nullable, and is RQ1012 when it is not, as when no word is
		left for it. *Rejected:* `""`, Rexx's answer, which leaves a loop no way to tell an empty
		line from the end; and a run-time error, which makes every loop catch it.
	- *A host that sets no `Input` gives none*, and `parse pull` is RQ1014 when it runs.
		*Rejected:* `Console.In` by default, as `Output` is `Console.Out`: a service or a window
		has no console, and a script there would wait for ever on a read or read nothing without
		saying so (principle 6, errors early and specific). The `reqq` command gives its standard
		input, read as UTF-8 when it is piped in, as a script's source is.
	- *A read is not cancelled:* `TextReader.ReadLine` cannot be stopped, so a cancelled run stops
		as soon as the read returns, before it acts on the line: at a Windows console, Ctrl+C ends the
		read with null, which must not read as the end of the input. A host that must stop a waiting script gives an
		input it can end.
- **Built in slices:** templates with `parse var` and `parse value`; then `parse arg`, the
	hosting API and the `reqq` command; then `parse pull`, with `ReqqEngine.Input`.

### Errors

```rexx
try
	text = File.ReadAllText(path)
catch e as FileNotFoundException
	say "missing:" path
catch e as HttpRequestException when e.StatusCode = 404
	say "not there"
catch e
	say "failed:" e.Message
	raise
finally
	say "done"
end
```

- **`catch` and `finally` belong to a `try … end` block**, which says at its top that it
	catches; a `do` at the top of a long block would not say so until the first `catch` scrolled
	into view. `try` is a block, not a loop, and nothing else takes `catch` or `finally`: not a
	plain `do`, not a loop (whether one pass or the whole loop is protected would be unclear), and
	not `do using`. A `try` needs at least one `catch` or a `finally`.
- **`catch [name] [as Type] [when condition]`** uses the declaration form of
	[§4](#declarations-and-initialization). `catch as FormatException`, a type with no name as C#'s
	`catch (FormatException)`, would read as the declaration of a variable named `catch`, as
	keywords are not reserved; so `catch` at the start of a clause of a `try`'s own (its block, its
	`catch` bodies and its `finally`) is always the keyword, the one place `catch` cannot be
	declared (*decided 2026-12-20, built,* [#18](https://github.com/MadQ/Reqq/issues/18)). Only
	there: in a block nested in the `try`, a `do` or a `select`, no `catch` clause can start, and
	`catch` is an ordinary name, as it is outside any `try`. `when` is C#'s exception filter: it runs before any
	`finally` further in, and an error in it counts as false, as in C#. A `catch` without a type
	catches any `Exception`, and its variable is an `Exception`.
- **The type must be an exception type**, and a `catch` that an earlier one of the same block
	already covers (a subtype after its base, anything after a `catch` with no type) is an error,
	as in C#. A `catch` with `when` covers nothing.
- **The catch variable is scoped to its `catch` clause**, an exception to one scope per
	procedure ([Scope](#scope)), as a `do using` variable is. Otherwise two `catch e` clauses with
	different types would redeclare `e`. It can be assigned, as in C#.
- **`raise expr`** throws (from Object Rexx; C# says `throw`). The value must be an exception:
	`raise "bad input"` is an error ([dumb idea 5](dumb-ideas.md#5-raise-a-text)). A null value
	is a run-time error. **`raise`** alone rethrows what its `catch` caught, keeping its stack
	trace, even when the catch variable has been assigned since; it must be inside a `catch` and
	not inside a lambda or a `finally` there, as in C#. Objects are made by calling the type, so
	`raise ArgumentException("bad")` ([.NET interop](dotnet-interop.md#making-an-object-call-the-type)).
- **A `catch` never catches `exit`**, which unwinds through calls as an exception on both tiers
	(§11), wrapped by .NET code or not: a script that catches everything still ends when it says
	so. Reqq's own run-time errors are `ReqqException`s and are caught like any other. The one
	place `exit` does not end the script is a `when`: a procedure the condition calls that says
	`exit` makes the condition false, as any error there does, since a .NET exception filter
	swallows whatever escapes it and compiled code cannot do otherwise.
- **A `catch` body runs once the frames further in are gone**, not in a .NET handler, which
	runs on top of the frames it is unwinding until it ends. A `raise` in a handler would throw
	from up there, so a `catch` that raises again at every level of a recursion took some 8.5 KB
	of stack a level, and a hundred levels could end the process on a 1 MB thread
	([#14](https://github.com/MadQ/Reqq/issues/14)). Both tiers let the .NET handler only note
	which `catch` was chosen, and run its body after it. A script sees no difference: the `when`
	filters have chosen, and the `finally` blocks further in have run, before the body either way,
	and the `try`'s own `finally` runs after it.
- **A `finally` with an `await` in it runs after its block, as C# runs one**: an error from the
	block waits while the `finally` runs and is thrown again after it, with its place and stack
	trace. So a `when` further out tests that error after such a `finally` ran, where it tests
	one before a `finally` without an `await` runs (.NET's two passes). Both tiers do it; the IL
	tier needs it to give up the thread at the `await` ([.NET interop §3](dotnet-interop.md),
	slice 5c2).
- **A Reqq error that .NET code wrapped** on its way out of a lambda (`List.Sort` makes it an
	`InvalidOperationException`) is caught as the `ReqqException` it is, not as the wrapper, so a
	script sees the error the host would see (the run unwraps it the same way, .NET interop
	slice 4a). Other exceptions .NET wraps stay wrapped, as in C#.
	- **Only the run's own errors** ([#7](https://github.com/MadQ/Reqq/issues/7)). A Reqq error
		carries the last run it went through as itself, which the filters that place it record, and
		a run unwraps only its own. A host method that runs a second script, catches that script's
		error and throws its own exception with the error inside is seen as the host's exception, as
		C# would see it: the script ends with it, and `catch e as InvalidOperationException` catches
		it. The inner error never reached the outer script's filters as itself. One the host lets
		through as it is did, so it is the outer script's, wrapped by `List.Sort` or not.
		*Why not a list of wrapper types* (`InvalidOperationException`, `AggregateException`,
		`TargetInvocationException`): it misses every other wrapper, and still unwraps a host's own
		`InvalidOperationException`.
	- *What it cannot tell apart:* a host method that wraps an error of the same script's lambda
		in an exception of its own looks exactly like `List.Sort`, so that error is unwrapped too.
- **A lambda kept past its run** belongs to its run wherever it is called
	([#12](https://github.com/MadQ/Reqq/issues/12)). Handing a host a callback is what an
	embedded script is for, so a call from another script's run, or after the lambda's own run
	has ended, is not refused.
	- *Its `exit` ends its own run.* An `exit` records the run that threw it, and a run catches
		only its own, at its top or unwrapped from .NET code, as it does its own errors. Called from
		another run, the lambda's `exit` passes through that run as through a `catch`, uncaught, and
		ends the lambda's run when it unwinds into it: when the lambda's script called the host
		method that ran the other script. Before, the run that called the lambda took the `exit` as
		its own and ended.
	- *Where its run is going but not waiting on the call* (another script's run on a thread of the
		host's own, a task nobody awaits), the `exit` cannot unwind into it. So an `exit` also tells
		its run to end (decided 2026-12-18, built): at the next check on a thread where the run's
		main body runs, with the `exit`'s value, as cancellation stops it; the first `exit` to ask
		wins, and none asks once the run is ending with an `exit` of its own (its main body's, or
		one its top level caught), so its `finally` blocks run to their ends
		(`cases/lambdas/exit-after-exit`). It still unwinds as before, so where it does reach its run (`Parallel.For`, a task's
		`Wait`, which rethrow into it) the run ends at once, and its top level takes the ask back as
		it catches the `exit`, before any `finally` of the run runs, so a loop in a `finally` is not
		cut short by its own `exit`. An `exit` on a thread where the run's main body or one of its
		`async` bodies runs unwinds into the run and asks nothing. Lambdas of the run called on other
		threads go on: only its main body ends. A host that called the lambda gets the `exit` as an
		exception (`ScriptExit`), documented as the script's run ending (`cases/lambdas/exit-elsewhere`,
		`exit-waited-finally`).
		*Why:* the run ends as its author meant, wherever the `exit` was; and a thread that will
		rethrow into the run cannot be told from one that will not, so making the `exit` RQ1008
		everywhere but the run's own thread would break `exit` in a `Parallel.For` lambda.
		*A main body waiting in an `await` wakes for it* (decided 2026-12-18, built): the wait ends,
		as cancellation ends it, and the run ends there with the `exit`'s value
		(`cases/lambdas/exit-wakes-await`); so do its wait for an `async` call to hand back and its
		wait for its calls at its end, unless the main body ended with an error of its own, which
		wins. In a REPL session, a lambda an earlier entry made that waits in the running entry's
		main body wakes for that entry's asks too. An `async` body's wait does not: the ask ends
		only the main body, so the body goes on waiting, and the run, at its end, waits for it as it
		waits for every call; a body awaiting a task that never ends still holds the run, until its
		host cancels it. A
		blocking .NET call is not interrupted, by this or by cancellation. *Why:* "at the next
		check" would otherwise mean never for a main body awaiting a task that never ends, and its
		author said to end it.
	- *After its run, `exit` is RQ1008*, placed at the `exit`: there is no run left to end. The
		lambda still runs and returns; only `exit` has nothing to do. *Why not end quietly with the
		value:* the host called a function and would get a value back as if it had returned, from a
		lambda whose author meant to stop everything. *Why not refuse the call:* a lambda that only
		returns is a fine callback, and most kept lambdas are that.
	- *Its call limit is counted before its filter on both tiers.* RQ1003 for a lambda's own call
		is recorded as the lambda's run's error with no place, as compiled code always did (`Enter`),
		so the statement that called out places it if that run's filters see it. The interpreter
		counted it inside the lambda, and placed it at the statement its run had last run, wherever
		the lambda was called from.
- **A `do using` inside a `try`** is disposed before the `catch` or `finally` runs, as in C#'s
	`try { using (…) { … } } catch`, and its variable is out of scope there.
- **Rexx's `signal on` is dropped.** It is a computed jump to a label when a condition fires:
	unstructured, and nothing the IL tier can compile sensibly. Its conditions map elsewhere:
	`syntax` → an exception, `novalue` → a compile-time error (§4), `halt` → the host's
	cancellation ([Cancellation](#cancellation)), and `error`/`failure` (a failed `address` command) → an exception the
	environment's handler throws (§8).
- **As in C#:** `leave`, `iterate`, `jump` and `return` cannot leave a `finally` (`exit` and
	`raise` can), and leaving a protected block runs its `finally` first.

### Resources: `do using`

```rexx
numbers = List of int()
numbers.Add(5)
do using e = numbers.GetEnumerator()
	if e.MoveNext() then say e.Current
end
```

- **`do using name [as Type] = value`, or `do using value`,** disposes the value when the block
	ends, however it ends: normally, by `leave`, `iterate`, `jump`, `return`, `exit`, or an error.
	It is C#'s `using` statement as a block header, and not a loop.
	Several resources go in one header, `do using a = x, b = y`, disposed in the reverse order, as
	C# does; when one fails to open, the ones before it are disposed (built 2026-12-19).
- **The variable lives only in its block and is read-only there** (RQ0162), as in C#; the value
	must be disposable (RQ0161). Nothing is assigned through it into a struct it holds either (a
	field, property or indexer), as C#'s CS1654 (built 2026-12-19).
- The rules in full are in [.NET interop §2](dotnet-interop.md#disposing-do-using).

### Run-time errors

- **A .NET exception stays a .NET exception.** Overflow is `OverflowException`, an integer
	division by zero `DivideByZeroException`, a `dynamic` value that does not convert
	`InvalidCastException`: what C# would throw, so `catch e as OverflowException` works.
- **Reqq's own run-time errors** throw `ReqqException`, which carries an ID like a diagnostic
	and the place in the script. Run-time IDs start at **RQ1000**, so the compile-time ranges
	(RQ0001–RQ0099 lexer and parser, RQ0100–RQ0999 binder) can grow without colliding. Each has
	a page in `docs/diagnostics/`. The first ones:
	- RQ1000: a `select` with no matching `when` and no `default`.
	- RQ1001: a power the numeric type cannot give (an integer to a negative power).
	- RQ1002: an operator not defined for the run-time types of `dynamic` values.
	- RQ1003: a procedure call more than 1,000 deep.
- **At most 1,000 nested procedure calls**, on every tier: the next call is RQ1003. A limit,
	rather than whatever the stack allows, because the tiers use very different amounts of
	stack per call (the interpreter some 0.4 to 1.4 KB, compiled code under 100 bytes; §12), so "as deep
	as the stack goes" would end a deep recursion at a different depth on each. Each run gets a
	stack with room for 1,000 calls on both (§12).
- **Every run-time error knows where it happened** (decided for
	[#1](https://github.com/MadQ/Reqq/issues/1)). A `ReqqException` carries its
	place in `SourcePath`, `Line` and `Column`. A .NET exception stays the exception it was (its
	type, message and stack trace), and the place goes into its `Exception.Data`, under the key
	`Reqq.Place`, so a host's `catch (OverflowException)` around `Run` and a script's
	`catch e as OverflowException` both work as before. An exception thrown in .NET code is placed
	at the script statement that called that code. A host reads the place of either kind with
	`ScriptPlace.Of(exception)`, null when it has none.
	- *Why not wrap it* in a `ReqqException`: it would break "a .NET exception stays a .NET
		exception" for every host that catches one by type. *Why not report it on the engine*: an
		engine can run scripts on several threads, and a place kept apart from the exception is
		lost when the host passes the exception on or logs it.
	- **An error keeps the first place it was given.** A script that catches an error and raises
		the same object again elsewhere raises it with the place where it first happened, as C#'s
		`throw;` keeps a stack trace. The same rule for both kinds.
	- **A script cannot make up a place.** It sees `Exception.Data` and can write to it, so the
		place there is a value only the runtime makes, tied to the exception it was made for. A
		script that overwrites it loses the place, and the exception is placed where it is raised
		again; one that writes its own line, or copies another error's place, changes nothing. The
		same reason keeps `ReqqException`'s constructor internal.
	- Both tiers place an error in the same exception filters, so they agree on every place, and
		a filter costs nothing until something throws.

### Cancellation

*Decided and built 2026-12-15.* A host stops a script with a `CancellationToken`: Rexx's `halt`,
which a host raises and a script does not handle.

- **A host passes a token** to `ReqqEngine.Run`, `ReqqSession.Run` or `ReqqSession.RunScript`.
	Once it is cancelled, the run stops at its next **check** and the host gets
	`ReqqCanceledException`, **RQ1010**, placed where the run stopped, so a runaway loop says which
	loop it was. A token already cancelled stops the run before its first statement, with no place.
- **A run checks at every loop pass** (`do` with or without a header, `do forever`, `do over`),
	**every `jump`** (a `jump` back is a loop), **every procedure and lambda call**, and **every
	`interpret`**: every way a script can run without end. **And every `exit`:** an `exit` in a
	`finally` replaces the error that is unwinding, so without its check a cancelled run whose
	`finally` exits would end as if it had not been cancelled, and its host would never know. A loop's check is placed at the loop, a
	`jump`'s at the `jump`, a call's at the statement that makes the call. `do over` checks once the
	pass's element is stored, so a `finally` that reads it agrees on both tiers.
	- *How:* the run (`ScriptRun`, shared by both tiers and by the code of its `interpret`s) has a
		flag the token's callback sets (`RunCancellation`), which each tier keeps in a field once the
		run starts, so a check is one load and a branch; both tiers read the same flag, so they stop
		at the same places. A run without a token that can be cancelled allocates nothing for it.
	- *Not interrupted:* a .NET call the script is waiting in (`Thread.Sleep`, reading the console).
		The run stops at its next check after the call returns.
	- *An `await` is interrupted* (.NET interop §2, *Awaiting*): a run waiting for a task stops at
		once, at the `await`, and the task goes on. An `await` whose task is done already does not
		check.
- **No `catch` of the run it stops catches it**, whatever type it names, `catch e as Exception`
	included: a script cannot keep its host from stopping it. A nested run's cancellation, which a
	host method lets out into the script that called it, is an exception like any other there: that
	script's host did not cancel it, so it may catch it (`catch e as OperationCanceledException`). It unwinds as `exit` does, so `finally` blocks run and
	`do using` disposes. The run stays cancelled, so a loop in a `finally` is stopped at its next
	check too, and that RQ1010 replaces the first, as a C# `finally`'s exception does. Wrapped by .NET
	code (a comparison lambda in `List.Sort`), it is unwrapped as `exit` and the run's own errors are.
	- *Nor does it catch the cancellation when .NET code saw it first* (*built 2026-12-24*,
		[#33](https://github.com/MadQ/Reqq/issues/33)): once the run's token is cancelled, any
		`OperationCanceledException` in the run is its cancellation, and the host gets
		`ReqqCanceledException`, with that one inside when it is what ended the run. A handler given the run's token, or a task that
		is awaited, may learn of it before the run does, by chance: a `catch` took it in most runs.
		*Whatever token it carries*, as a handler may link the run's with a time limit of its own. Not in a
		lambda kept past its run: its `catch` does not catch it either, but its host gets the exception as it is.
	- *Why not catchable:* a `catch` with no type, or of `Exception`, would make a script impossible
		to stop, which is the one thing a host needs cancellation for.
- **`ReqqCanceledException` is an `OperationCanceledException`** with the host's token, as .NET
	code expects of a cancelled call: `catch (OperationCanceledException e) when (e.CancellationToken
	== token)` takes it. Not a `ReqqException`, which a script may catch.
- **A lambda a host keeps is not cancelled by its run's token once that run has ended**, as its
	`exit` has nothing to end then (RQ1008): the run stops watching its token when it ends.
	- *Except in a REPL session:* its entries share what stops them, so a lambda an earlier entry
		made is stopped with the entry that calls it, placed at its own lines. Otherwise `spin()` on a
		lambda made one entry before could not be stopped by Ctrl+C at all.
	- *A host stops one with a scope of its own* (decided 2026-12-18, built): it wraps its calls in
		a scope that carries its token, held in an `AsyncLocal`,
		`using (ReqqEngine.CancelKeptCalls(token)) handler(x);`, and a lambda kept past its run, called
		within it, stops at its next check once the token is cancelled, with RQ1010 carrying that
		token, which no `catch` of the lambda catches, as a run does; an `await` in it waits on the
		token too. The scope reaches the calls of its flow of control, and the `async` calls they
		start, until it is disposed, which puts back the scope outside it. It does not touch a lambda
		whose run is going (that run's token stops it), or a REPL session's while an entry runs (the
		entry's does); between entries it does (*built 2026-12-24*, #33). *Why a scope:* a host holds a plain delegate (`Func`,
		`Action`), which has no place for a token per call; and a game's per-frame handler that loops
		for ever must not hang its host. *Why not one token on the engine:* it would stop every kept
		lambda at once, which a host serving several callers cannot use. *Cost:* none for a run that
		is going. When a run ends, its cancellation flag is left set, so each check in a lambda kept
		past it takes a slower path, which reads the scope's token and goes on when there is none or
		it is not cancelled.
	- *A lambda checks its own run's cancellation, not its caller's* (decided 2026-12-18). Script A
		runs a nested script B through a host method, and B calls a lambda of A's: when B's host
		cancels B and not A, the lambda runs to its return, and B stops at its next check after it.
		*Why:* a host that runs B for A usually passes it A's token, so A is cancelled too and the
		lambda stops with it, and a REPL session shares one cancellation among its entries already.
		Checking the caller as well would cost every check a thread-local read, or every call from
		run to run a link set up and torn down, for a case that rare.
- **The `reqq` command:** the first Ctrl+C cancels a script's run, which reports RQ1010 and exits
	with **130** (128 plus SIGINT's 2, as shells report an interrupted command). A second Ctrl+C,
	for a run stuck in a .NET call, ends `reqq` at once. In the REPL, Ctrl+C stops the running entry
	alone (§13).

### Warnings: `warn`

*Decided and built 2026-12-23.* `warn [expression]` writes a line as `say` does, to the host's error output:
`ReqqEngine.ErrorOutput`, which is standard error for the `reqq` command and its REPL. A script whose output is piped
on can so say what went wrong, or how it is used, without a grant.

- **It is not an error.** The run goes on, and the exit code is the script's to give.
- **A host that sets no `ErrorOutput` gets warnings in its `Output`**, as it gets trace lines, so none is lost.
- *Why a keyword of its own:* it is the shortest thing to write, and a message on the wrong stream is a common
	mistake that a word prevents. Keywords are not reserved, so a variable `warn` stays possible,
	and so does a procedure, but a clause `warn("x")` is the instruction, as `say("x")` is: `call warn "x"` calls it. *Rejected:*
	`say to error "…"`, longer for the same, and Rexx's `lineout stderr`, a function with a file's name.
- *Why no grant:* a script may write to its output without one, and this is the same power.

### Tracing: `trace`

*Decided and slice 1 built 2026-12-17; interactive tracing decided and built 2026-12-18.* Rexx's `trace`: a script,
a host or the REPL asks for each clause to be shown as it runs, with what it computed. Slice 1 is the instruction and
its output on both tiers; interactive tracing (`trace ?results`, a step debugger, below) came next; `trace
intermediates` (every subexpression) is a slice of its own.

```rexx
trace results
total = 0
do n over [1, 2, 3]
	total = total + n
end
say total
```

```
     2 *-* total = 0
       >>>   0
     3 *-* do n over [1, 2, 3]
       >>>   1
     4 *-*   total = total + n
       >>>   1
     ...
     6 *-* say total
       >>>   6
6
```

- **Settings are words:** `trace off`, `trace all` (each clause before it runs), `trace results`
	(each clause, and what it computed), `trace labels` (each label passed or jumped to, and each
	procedure entered). A bare `trace` goes back to `off`, as Rexx's goes back to its default.
	Rexx's one-letter forms (`trace r`) and any other word are RQ0196, which names the settings.
	*Why:* words over symbols; a letter saves two keystrokes and costs every reader.
- **`trace value expr`** sets it from a string at run time, as Rexx's does; a string that names no
	setting is **RQ1013**, at the `trace`.
- **Interactive tracing**, Rexx's `trace ?results`: the run *pauses* after each clause it shows, and reads a
	line from its user, from the same input as `parse pull` (`ReqqEngine.Input`, §12). An empty line runs on to
	the next pause; a line of Reqq runs right there and the run pauses again.
	- *The instruction:* `trace ?labels`, `?all` and `?results` set the setting and turn pausing on. A bare
		`trace ?` toggles pausing and keeps the setting, as Rexx's does; turned on at `off`, the setting is `all`.
		A setting without `?`, `trace off` included, turns pausing off, so a `trace` says all of what it does.
		`trace value` takes no `?` (RQ1013): any program with a `trace value` would otherwise have to be ready to
		pause, which costs it (below). `trace ?off` is `trace off`. The pausing goes with the setting: a procedure
		gives its caller's back.
	- *Where it pauses:* after a clause and its results, as Rexx does. The run holds the pause and takes it
		before it shows the next clause, so a trace reads as Rexx's: the clause, its `>>>` lines, the pause.
		A pause comes before a procedure's first clause too, in the procedure. At `?labels` it pauses after
		each label and each procedure entered. A loop pauses after the last clause of each pass, before it
		steps its variable or makes its test again, so a typed line sees the pass as it ended; after an
		`iterate`, at the next pass's first clause. A test made again (`do while`, `end until`, `when`) is
		shown, then pauses at the clause it leads to. A pause due when a procedure returns is dropped when its
		caller does not pause: the caller's untraced code has nowhere to take it. The first pause of a run
		says once what the keys do.
	- *A typed line* runs as the code of an `interpret` that lists every variable in reach there, a
		`do using` or catch variable among them: it reads and assigns them (`total = 0` mends a value),
		`say`s, calls .NET, and `exit` ends the script. A variable declared further down, constants and
		procedures it does not see, as `interpret`'s code does not; in a lambda, the variables it declares
		and its parameters, not the ones it shares with the body around it. It runs with tracing suspended,
		as Rexx's debug input does: neither its clauses nor a lambda or procedure of the script's it calls
		are traced or pause, so a call does not start a pause inside a pause. A `trace` in it sets the
		setting from then on, as an `interpret`'s does: `trace off` ends the trace, `trace results` runs on
		without pausing, and a bare `trace ?` turns off the pausing it was suspended from. A `trace` in a
		procedure or lambda it calls is given back when that returns, as ever, and does not count as the
		line's own. An error in it, at compile time or when it
		runs, is written to the trace output as `+++ ID: message`, and the run pauses again.
	- *At the end of the input* pausing turns off and the trace runs on. A run that turns pausing on with no
		input at all (`ReqqEngine.Input` unset) is RQ1015, at the `trace`: it would otherwise trace without
		the pauses its script asked for, or wait for ever on nothing (principle 6). A Ctrl+C during a pause
		stops the run, as during `parse pull`.
	- *Only a thread a main body runs on pauses* (async slice 5b, [.NET interop §3](dotnet-interop.md#3-slices)):
		a lambda .NET runs on another thread, or the body of an `async` procedure on its script thread, is traced
		at the setting but does not pause, and its clauses make no pause due on the main body's thread; a body that
		a run without script threads runs inline is on the main body's thread, and pauses there. A lambda
		an earlier REPL entry made pauses in the entry that calls it, on whichever thread that entry runs. *Why:*
		a pause reads the run's input, which the main body's thread may be reading at a pause or a `parse pull`;
		two readers of one console would each get half the lines. A traced line from another thread is written
		whole, never mixed with another's.
	- *What it costs:* nothing for a program with no `trace ?`. In one with a `trace ?`, or whose host asks for
		pauses, the variables a pause can reach live in cells, as an `interpret`'s listed ones do, and every body
		keeps its caller's setting, as one with an `interpret` does. The run is waiting for a person, so the cost
		is of no account there; it is kept off every other program.
	- *The code of an `interpret`* is traced at a pausing run's setting, but does not pause: its clauses are not
		the script's, and a pause in it would see only what its lists give it. It may turn pausing on only in a
		script that can pause (RQ0200 elsewhere, inside RQ1009): any other has nowhere to pause, and would trace
		without the pauses asked for.
	- *A host that does not allow `interpret`* (§12): a typed line is an `interpret`, so `trace ?` is RQ0178
		there, and so is a host asking for pauses.
	- *Not taken from Rexx:* `=`, which runs the clause just traced again: the IL tier has no way back into a
		clause it has left. The skip counts, `trace 5` and `trace -5`: numbers where Reqq uses words.
- **The output, Rexx's form:** a clause's first line as `line *-* text` (the line number right
	aligned in six columns), its other lines as `*,*`; a result as `>>>` and the value as the REPL
	echoes it. What has a result: an assignment (the value assigned), `say` (what it says), an echoed
	expression, the condition of `if`, `when`, `while` and `until`, the value of `return` and
	`exit`, and a loop's header, which is traced again at each pass with its variable's new value.
- **Where it goes:** `ReqqEngine.TraceOutput`, or the engine's `Output` when that is null, so trace
	lines and what the script says come in the order they happened. The `reqq` command writes them
	to standard error, and the REPL dims them.
- **Whose setting:** a procedure starts with its caller's setting, and the caller's comes back
	when it returns, an error included, as in Rexx. So does a block lambda's: a lambda with a
	`trace` gives its caller's setting back when it returns. The code of an `interpret` does not:
	its setting is its caller's from then on, as in Rexx. A host starts a run with one
	(`ReqqEngine.Trace`, of the hosting API's own `ScriptTrace` enum, so an embedder does not
	depend on the runtime's), the `reqq` command with `--trace results`; in the REPL a setting carries
	on to the entries after it. A session starts with the engine's setting as it is when the
	session is made; a script it runs with `#load` keeps its setting to itself, as its directives.
	Code running at the same time has a setting of its own: an `async` call, or a lambda .NET runs on
	another thread, starts with the setting of the code that started it, and what it sets stays with it
	and the calls it starts, as a procedure's comes back to its caller, from the moment it first waits.
	*Why:* one setting for all of a run's threads let an async body change what the main body traced
	while both ran, and its return put back the setting it had saved, undoing a `trace` the main body
	ran meanwhile; the output depended on timing. *As built:* the setting is held per flow of control
	in an `AsyncLocal`, which both tiers already carry across every wait; a body that sets the
	setting gets a copy of its caller's as it starts and gives the caller's back as it returns, and an
	async call's body gets a copy of its starter's. Only a program that can trace reads it, and
	until a flow is first made it reads the main body's without the `AsyncLocal`: a compiled,
	call-heavy program that can trace, with tracing off, runs some 7% slower (TraceBenchmarks, Calls:
	1.71 → 1.83 ms; 2.03 ms reading the `AsyncLocal` at every call). Each call of a body that sets the
	setting now makes a flow, an object and a change of the execution context, which only such bodies
	pay (`cases/trace/async-own.reqq`, `parallel-own.reqq`; `async-steps.reqq` now goes on traced).
- **Indentation:** the clauses in a block are indented two blanks under it, as Rexx indents them;
	so are a `select`'s `when` and `default`. The clause after `then` or `else` is not: it is on
	the same level as its `if`, as in Rexx.
- **What it costs while off: nothing.** A program can trace only when it has a `trace` that can
	turn tracing on (`trace off` and a bare `trace` cannot, so a program whose only `trace` is one
	of them compiles as if it had none, and they do nothing) or when its host asks for a setting.
	Any other program is the code it was before tracing existed. In one that can trace, a body (a
	procedure's, a lambda's or the top level's) that has a `trace` or an `interpret` *sets the
	setting*: it always runs traced, keeps its caller's setting, and gives it back when it returns.
	Every other body is compiled twice, with tracing and without, and a call runs the copy without
	while the setting is `off`. That copy does what the traced one would: nothing in it can turn
	tracing on, and what it calls gives the setting back. So tracing that is off costs a test per
	call, not per clause. On the IL tier the copies are two methods, the one callers call starting
	with "if the setting is not `off`, call the traced one" (a tail call, so a traced call takes one
	frame); in one method the JIT's code for the untraced copy ran some 30% slower, as the copies
	share their locals. On the interpreter a call picks one of the two compiled bodies. Measured
	with `TraceBenchmarks` (a million passes of a loop, and 75,000 recursive calls; the program
	that can trace runs with the setting `off`), the difference is within the noise on both tiers:
	the IL tier 1.93 against 1.91 ms and 1.75 against 1.77 ms, the interpreter 18.8 against 19.1 ms
	and 3.92 against 3.91 ms. Slice 1, which checked the setting at every clause, took 1.4 times as
	long on the IL tier and 1.7 to 2 times on the interpreter.
	*`interpret`, a break from Rexx:* an `interpret` alone does not make a program traceable. Its
	code traces itself, with a tracer the run makes when it has none, so `interpret "trace
	results"` traces the code after it in the `interpret`, but its caller's clauses only when the
	caller can trace for a reason of its own. In Rexx it traces the caller too; that would put the
	cost on every program with an `interpret`, for a rare use. The host's trace writer and the
	REPL's setting carry on through such a tracer as through the program's own. Such a program has
	no trace points, but it still keeps the setting its code makes as Rexx does: its own
	`trace off` turns it off, and a procedure or block lambda whose `interpret` changes it gives its
	caller's back. Only the program's own clauses go untraced.
- *Not in slice 1:* `trace intermediates`; Rexx's `commands`, `errors` and `failure`, which trace
	host commands and belong with `address` (§8).

## 8. Host commands: `address`

- There are **no implicit commands** at the top level: a clause that is not a keyword
	instruction, an assignment or a call ([§7](#procedures)) is an error, not a command for
	the host.
*Decided and built 2026-12-15* (reference: `docs/language/address.md`).

- Commands go to a named environment:

	```rexx
	address db $"delete from session where id = {id}"
	rows = address db $"select count(*) from session where user = {user}"

	do address db
		$"insert into log values ({user}, {when})"
		$"update stats set runs = runs + 1"
		SAY "done"          -- still an error: did you mean 'say'?
	end
	```

- **`address env command` is an expression**: its value is what the environment's handler
	returned. As a clause it is discarded, as a call's value is. In an expression it takes the
	rest of the expression as its command, as `lam` takes its body, so a value computed from a
	command brackets it: `(address db "…") + 1`. *Why:* the command is an expression, and taking
	all of it is what lets `address db "select " || n` be reported as glued text (below) rather
	than run as a command whose value is then glued to `n`. Elsewhere `address` stays a name: it
	is the keyword in an expression only before a name and a string on the same line. *Why not Rexx's `rc` and
	`result`:* they are variables a command sets behind the script's back, and `result` is a
	common name for a script's own variable; a value goes where the script puts it, and a
	handler that has nothing to give is a call that gives nothing.
- **Inside `do address env … end`, only clauses starting with a string literal** are commands
	for `env`, and their values are discarded. Everything else is ordinary Reqq; a command whose
	value is wanted is written out, `n = address env "…"`, inside the block too. A procedure
	called from the block is not in it, and an inner `do address` wins over an outer one.
- **Rexx's `address env` alone**, which made every later string clause a command, is an error
	(RQ0039) that points to `do address env`. Rexx's `address value expr`, an environment chosen at run
	time, is not planned: the environment is a name, checked when the script is compiled.
- **A command is a string literal or an interpolated string**, nothing else. Text built any
	other way (`||`, abutment, a variable, a call) is a compile-time error (RQ0176) that suggests
	`$"…{x}"`. *Why:* this is what rules injection out by design. An interpolated string
	reaches the handler as **format plus arguments**, so an environment such as `db` makes them
	parameters; a command glued together from values would reach it as trusted text.
- **The handler gets a `FormattableString`**, .NET's own format-plus-arguments type, which EF
	Core's `ExecuteSql` and `FromSql` and other libraries already turn into parameterized
	queries. A literal command is a `FormattableString` with no arguments (its braces escaped).
	The alignment and format of a hole (`{n,8:N2}`) stay in the format; what culture formats
	the arguments is the handler's choice.
- **A failure is an exception the handler throws**, which a script catches as any .NET
	exception (§7, *Errors*), and which has the command's place. There is no return code that
	fails by itself: a handler that runs a process and treats a nonzero exit as a failure
	throws, one that treats it as data returns it. This answers what remains of Rexx's
	`signal on error` and `failure` (§7).
- **`with input` gives a command a text beside what it says** (*decided and built 2026-12-23*): `address shell "clip"
	with input report`, for a program's standard input, or whatever a host's environment does with one.
	- *What it takes:* a string as it is, or a sequence as a line for each value, each ended by `\n` on every
		platform, as programs that read lines expect. A number is an error (RQ0210), as nothing is made text silently, and
		so are bytes, which leaves room for giving them as they are. `dynamic` is looked at as it runs (RQ1019).
	- *Who takes it:* the host decides, by a handler with a third parameter, `(command, input, token)`; for any other,
		`with input` is an error (RQ0209), not a text that is lost. Null is a command without an input, so an empty one
		is told from none.
	- *Why on the command and not an environment of its own:* it is wanted for `shell` and `capture` alike, and for
		other hosts' too. *Why `with input`:* it is close to standard Rexx's `address … with input`, and leaves room for more
		after `with`. `parse value address db "…" with a b` keeps its meaning: the `with` there is `parse`'s.
- **The host registers environments**, and only those exist (sandboxed by default, §12):
	`ReqqEngine.Address<TResult>(string name, Func<FormattableString, TResult> handler)`, so the
	binder knows a command's type statically (`rows` above is whatever `TResult` is, and the IL
	tier calls the delegate with no `dynamic`), and `Address(string name,
	Action<FormattableString> handler)` for an environment that gives nothing, whose command
	used as a value is RQ0118. An environment that is not registered is a compile-time error
	(RQ0175). Registering a name again replaces its environment; a script compiled with the old
	one is compiled again on its next run, since a command's type comes from the handler's. A
	`TResult` the script may not use (not granted, or not public) is seen as its nearest granted
	base class, `object` at the last, as a `dynamic` value is ([.NET interop §2](dotnet-interop.md#members-of-dynamic-values)): the script can pass the
	value on, not reach its members. A public one of which nothing is granted is itself, as an exposed
	value is, so that a use of its members is RQ0133 and lists the grant it needs (2026-12-24). *Why:* registering an environment is not a grant, and a
	host's private result type is one the IL tier's assembly could not even name.
- **Tuple element names and `dynamic` reach the script** (*built 2026-12-21*,
	[#28](https://github.com/MadQ/Reqq/issues/28)): a handler that returns a `(int code, string output)`,
	or a task of one, gives a value with `.code` and `.output`. `TResult` does not say them, so they
	are read from the method behind the handler, a lambda's included.
- **A handler that returns a task is waited for** (decided 2026-12-18, built): when
	`TResult` is awaitable, as `await` takes it (`Task<T>`, `ValueTask<T>`, `Task`, `ValueTask`, or
	a type with `GetAwaiter`, its own or an extension method's, #16), the command waits for it as
	`await` does and gives `T`, or nothing for `Task` and `ValueTask` (used as a value, RQ0118,
	as an `Action` handler's is); a result whose `GetAwaiter()` `await` would refuse is RQ0168
	here too, as it is there. So a
	command is done when its clause ends, in a `do address` block too, and its error is the
	command's, at its place. The wait is an `await`'s in all else: a host's cancellation and an
	`exit`'s ask end it (§7), a run without script threads cannot wait (RQ1017), and in an `async`
	procedure a command is a place where the body hands back to its caller (.NET interop §3).
	*Why:* Rexx's command is done before the next clause, and a clause or a `do address` block
	that dropped the task would run on before the command ended and lose its error; and a host
	may make a handler asynchronous without changing a script. *Why not C#'s `await address db
	…`:* it puts on every script what is the host's choice, and a forgotten `await` is a silent
	fire-and-forget.
- **A handler may take the token that stops the run** (decided 2026-12-18, built):
	`Address<TResult>(string name, Func<FormattableString, CancellationToken, TResult> handler)`
	and `Address(string name, Action<FormattableString, CancellationToken> handler)` give it the
	host's token for the run (in a lambda kept past its run, the token of its host's scope,
	§7), so a host's cancellation stops the query or process a command started, not only the
	script's wait for it. An `exit`'s ask ends the script's wait but does not cancel the command:
	it ends the script, and is no failure of the command. *Why:* otherwise a cancelled run leaves
	its command running with no way for the host to tell it.
- **As built**, a command is lowered by the binder to a call of the handler's `Invoke` with
	`FormattableStringFactory.Create(format, arguments)`, the format made when the script is
	compiled, so neither tier has code of its own for commands beyond loading the handler. A run
	is given the handlers of the environments it uses when it starts, as it is given its output:
	a lambda kept past its run sends its commands to that run's handlers. A handler whose result
	is awaitable has the call wrapped in the same lowering as `await`, so the tiers, and a
	compiled `async` body's state machine, wait for a command as they wait for an `await`; a task
	whose type the IL tier cannot name (a `Task` of the host's private type) is awaited as a
	`dynamic` value is, its result seen as its nearest granted base class. A handler's token is
	the run's `CommandToken`. `ReqqEngine` refuses a task-like value type that is not public, which
	compiled code could only box, and so never wait for.

## 9. `interpret`

Kept, because evaluating code at run time is a real advantage of a REPL-centered language.
It is explicit about what the code can see:

```rexx
interpret code expose total, names   -- may read and write total, names
interpret code using factor          -- may read factor
interpret code                       -- sees no locals
```

- Listed variables are hoisted into a heap environment, exactly as C# hoists variables
	captured by a lambda. Every other local stays in a fast slot.
- Variables created by the interpreted code live in their own scope, discarded afterwards
	(optionally returned as a dictionary).
- The **REPL top level is a dynamic scope**, so `interpret` there sees everything.
- A host can disable `interpret` entirely.
- **A constant** is given with `using`, as its value, in a variable the code can read and not
	assign; to the code, compiled when it runs, the name is a variable. `expose` of a constant is
	RQ0193. *Decided 2026-12-16* ([§4](#constants)).

*Decided 2026-12-15. Built: slice 1, `interpret code` with no list, and slice 2, its `expose` and
`using` lists ([reference](../language/interpret.md)).*

- **The interpreter runs interpreted code, on both tiers.** The text is parsed, bound and
	compiled by the closure interpreter when the `interpret` runs, whatever tier runs the script.
	*Why:* it is cheap to compile, needs no dynamic assembly per string, and both tiers agree
	because one engine runs the code. A string run often can move to IL with tiering
	([#3](https://github.com/MadQ/Reqq/issues/3)).
- **`exit` in interpreted code ends the run**, as it does from anywhere. `return` at the code's
	top level ends the interpreted code only; `leave`, `iterate` and `jump` cannot reach outside
	it. *Rejected:* Rexx's `return` from the procedure around the `interpret`, which would make the
	code act as if pasted in place, at the cost of a control-flow signal across the boundary.
- **On by default.** Interpreted code gets the script's own grants and `address` environments,
	so it can do nothing the script could not. `ReqqEngine.AllowInterpret = false` turns it off,
	and `interpret` is then a compile-time error at each use (RQ0178).
- **It sees only what it is given:** the variables its `expose` or `using` list names, and its
	own procedures, not the script's. Procedures may get a list of their own later. Its own
	procedures may come from modules it `requires` (§7, *Modules*).
- *As built (slice 1):*
	- The code is a `string`; anything else is RQ0102, as no conversion to text is silent. A null
		string is empty code.
	- The runtime defines the hook, `InterpretCode`, and the host gives one to each tier: the
		binder and the interpreter are not the runtime's to reach, and the IL tier may not
		reference the interpreter (§14). Both tiers call it the same way, with the code, the
		script's `#abutment` and `#checked` modes and the run (its output, culture, arguments and
		call depth).
	- The code runs in the script's run (`ScriptRun`, shared): its `exit` is the run's and ends
		the script on both tiers, and a `catch` of the script sees its errors as the script's own.
	- An `interpret` counts as a call, on both tiers, and the code's calls count on from it, so
		code that interprets itself without end is RQ1003, not a stack overflow. It reaches the
		limit on the script thread's 16 MB stack on both tiers (a conformance case runs it).
	- Code with compile-time errors is the run-time error RQ1009 at the `interpret`, listing the
		code's errors with their places in the code; `catch` can handle it. Its missing grants,
		found only now, are on the error (`ReqqException.MissingGrants`), where a host finds them
		as it finds a script's in `RunResult.MissingGrants`; `reqq` prints its `--allow` line for them. Warnings in code that
		compiles are dropped: a run has nowhere to show them. A run-time error in the code is
		itself, recorded as the run's with no place, so the `interpret` gives it its place.
	- The code inherits the caller's `#abutment` and `#checked` modes and culture unless it
		declares its own (§3), its arguments (`parse arg`), output, grants and environments. `use`
		may come at its top.
	- The engine keeps the last 64 pieces of code it compiled, by text and `#abutment` and
		`#checked` modes, apart
		from its 16 scripts, so a loop that interprets a few strings does not push the scripts out.
		Both caches drop the programs bound with an older scope as soon as a program is bound with
		a newer one: a scope is replaced, never restored, so they could not match again.
- *As built (slice 2), the lists:*
	- `interpret code [expose …] [using …]`: either list, or both in either order, so the code
		can assign some variables and only read others. A name must be a variable there (RQ0100),
		listed once (RQ0180); one the script may not assign (a `do using` variable) cannot be
		`expose`d (RQ0181). Assigning a `using` variable in the code, in any way, is RQ0179, inside
		RQ1009 as the code compiles when it runs. Only the variable is read-only, not its object.
	- **Shared storage, not copies.** A listed variable lives in a cell, as one a lambda captures
		does, and the code gets the cell: what it assigns is the script's, and a lambda the code
		makes keeps sharing the variable after the code ends. Only listed variables pay for a cell.
	- The runtime defines the cell, `VariableCell`, which reads and writes a value in the
		interpreter's form (`ReqqValue`). The IL tier's boxes for captured variables are
		`VariableCell<T>` (C#'s `StrongBox<T>` before), read and written as fields, at the same cost;
		the interpreter's `Cell` derives from it too. A listed top-level variable is the one new
		case: its cell is in its global slot on the interpreter and in its field on the IL tier,
		made when the top level starts (*rejected:* a field read through generated accessors, more
		code for each listed variable, and no cell to hand over).
	- A struct the code changes in place (`v.X = 5`, a method that changes it) keeps the change, as
		in C#: the IL tier's cell holds the struct itself and gives the interpreter a boxed copy, which
		the interpreter stores back after the member.
	- In the code, a listed variable is a top-level variable whose cell is the one handed over,
		in the code's first slots: its procedures `expose` it as any top-level variable, its lambdas
		capture it, and its own `interpret` may list it again (not a `using` one with `expose`).
	- The code is bound with the list's names, types and which it may assign
		(`GivenVariables`), which is part of the cache key: the same text with another list is
		compiled again, and two `interpret`s with equal lists share one compiled program. The hook
		gets the list's index and the cells; the host looks the list up in the program that
		interprets, and code that interprets further code gets a hook of its own program.
- Not yet: returning the code's own variables as a dictionary, and the REPL's dynamic scope
	(no REPL yet).

## 10. Lambdas

`lam` introduces a lambda; `to` reads as "goes to" (after Anders Hejlsberg's reading of `=>`).

```rexx
squares = xs.Select(lam x to x * x)
pairs   = xs.Select(lam (x, i) to x + i)
typed   = lam (x as int) to x * 2
logIt   = lam (msg as string) do
	say now() msg
end
```

- A lambda is a .NET delegate. It takes the delegate type it goes to (a parameter's, a typed
	variable's), or, when all its parameters have types, `Func` or `Action`. A parameter with no
	type and nothing to take one from is an error, as for a procedure (RQ0103). How lambdas
	capture variables and are called: [.NET interop §2](dotnet-interop.md#lambdas-and-delegates).
- More than one parameter needs parentheses (the comma would clash with argument lists).
- A lambda inside a `do` header needs parentheses, because `to` is also a `do` keyword.
- A block lambda inside brackets (`xs.ForEach(lam x do … end)`) ends its clauses at line
	starts. The lexer keeps a clause open while a bracket is, so it gives no clause ends there;
	the parser, which knows it is in a lambda body, uses the line starts instead.

### Terse lambdas

*Agreed and built 2026-12-23* ([dumb idea 11](dumb-ideas.md#11-for-simple-lams-optionally-tersify-by-inference)). The reference is
[Terse lambdas](../language/lambdas.md#terse-lambdas).

`.Where(.changes.Count > 0)` is `.Where(lam r to r.changes.Count > 0)`. *Why:* most lambdas in a script name an item only to
say its name again. The dot says where the name comes from, so a new variable `changes` can't change what the line means.

- **The argument is the lambda,** the whole of it, where a call may take a delegate with one parameter there. A value that started with
	`.name` was an error, so nothing breaks.
- **A dot is of the innermost lambda's item,** and only the binder knows which that is: it asks the methods a call may be of, those that take as many
	arguments, before it binds them. **One that takes such a delegate is enough,** though another takes something else there
	(`Max`, with a comparer or a lambda): what the dot means then doesn't hang on types that are not known yet, and a reader can tell from the method.
- **A lambda left with no dot is an error,** RQ0217, as it ignores its item: `rows.Where(names.Any(.Length > 3))`.
- **It is an ordinary lambda** from there on, bound on trial for each overload like any other; its parameter has a name no script can write. The tiers
	see no difference.
- **No word for the item itself** (`it`, or a dot alone): an item that needs a name is worth a good one, so `lam`.
- **Arguments only, at first.** `byName as Func of (Row, string) = .name` could follow without breaking anything.
- **`do with`,** should it ever come, can share the dot, "of the thing at hand": a lambda in its block takes its own dots first.

## 11. Execution architecture

```
source ─► lex ─► parse ─► bind ─► lower ─┬─► interpret (closures, typed where the tree is)
                                          └─► emit IL (PersistedAssemblyBuilder / collectible ALC)
```

- The **bound tree** (names resolved, slots assigned, types known where possible) is the
	contract between front end and both back ends.
- Both back ends must give identical results; the conformance suite runs every test on both.
- The interpreter is not a throwaway: it serves `interpret`, cold code, and Native AOT hosts
	where `Reflection.Emit` is unavailable.
- Dynamic operations go through call-site caches shared by both tiers.
- **The interpreter compiles the bound tree into closures** before it runs it, once per
	program, kept as long as the program. Each closure has made its node's decisions (which
	operator, on what type, checked or not, a top-level variable or a local one), so running it
	is the work alone; walking the tree instead decided them again on every evaluation, and
	took about 70% of the time doing so. The closures hold nothing of a run: a `Machine` passed
	to each does, so runs on several threads share them.
- **Typed where the tree is typed:** an operator, negation or conversion on numeric types that
	are not nullable evaluates to its own .NET type (`int`, `double`, …), generic over the type
	with C#'s operators, as `Arithmetic` and `NumericConversions` are, so the results are theirs;
	comparisons, the `bool` operators and conditions evaluate to a `bool`. Everything else, and
	every variable, is a `ReqqValue` (primitives inline, so typed code allocates nothing). Only
	`dynamic` operations look at the values' type tags.
- **A call's variables are a frame of one stack per run**, taken before the arguments run and
	cleared when given back, so a call allocates nothing. The stack grows by copying: a store
	into it evaluates its value first.
- Against the tree walker, on the tier benchmarks (Release, back to back): a typed loop of
	arithmetic 7.5 times faster (130 to 17 ms), calls 3 times (12.2 to 3.9 ms, and no
	allocation per call), `dynamic` code 2.4 times, text 1.7 times; the stack per Reqq call is
	about a third (2.3 KB to 0.7 KB on code the JIT has not optimized yet). Compiled code is
	still 8 times faster on typed arithmetic and 2.3 times on calls, and about even on text,
	where both run the same runtime code.
- **Hidden variables are cleared when their statement is done**
	([#11](https://github.com/MadQ/Reqq/issues/11)). The binder lowers some constructs with
	variables of their own: `await`'s awaiter, named arguments evaluated out of order, an `out`
	argument nobody declared, a loop's limit and step, `do over`'s element, `do using`'s copy, a
	`catch`'s exception. A statement that made one is followed by an assignment of its default, so
	what it refers to does not stay reachable until the procedure returns, or for the whole run at
	the top level, where they are globals. A loop or a `try` also clears those of every statement
	inside it, since a `leave` or a caught `raise` skips their own clearing; a statement that ends
	the flow is followed by nothing (a `return` frees its frame). Only types that can hold a
	reference are cleared, so an `int` or `double` limit and step of a loop cost nothing. *Why the binder:* the tiers then run
	ordinary assignments and cannot disagree, where clearing after each value's last use would be
	two implementations of liveness. *Limits:* a value is held until its statement ends, so
	`if await t then …` holds the awaiter through the body; and an `iterate` or a `jump` out of a
	statement skips its clearing until an enclosing loop or `try` is done, or the statement runs
	again, which for a `do forever` that never ends is its next pass.
- **The IL tier clears its own hidden locals by the same rule**
	([#13](https://github.com/MadQ/Reqq/issues/13)). Besides the binder's variables, it makes
	locals for itself: `do over`'s collection and enumerator, the exception a `catch` is testing,
	and its pooled temporaries (a struct copied for a call, an operand of a lifted operator, a
	`??` result), which kept their value after they went back to the pool. A script's method
	usually runs once and unoptimized, where a local holds its value until the method returns, so
	these kept what they held as the binder's variables did. After each statement the tier clears
	the ones that statement used, and a loop or `try` those of the statements inside it, with the
	binder's limits. The interpreter needs nothing: it holds such values in locals of each node's
	own code, which are gone when the node is. Whether a type can hold a reference is .NET's own
	answer (`RuntimeHelpers.IsReferenceOrContainsReferences`), for the binder and the tier alike.
	The binder and the tier also share the bookkeeping (`HiddenClearing`), which sharpens the loop
	part: a loop clears again only what a statement inside it used when a `leave`, `iterate` or
	`jump` leaves that statement (a branch resolved by an inner loop is settled there); a `try`
	still clears again all of it, since any statement can throw. And a `try` that a branch leaves
	settles nothing inside it: an error it caught may have skipped an inner statement's clearing,
	and a branch out of its `catch` then skips the `try`'s own, so the loop must clear it.
- In the interpreter, control flow (`leave`, `iterate`, `jump`, `return`) is a status a
	statement returns, not an exception. `exit` from inside a procedure call is the one
	exception-based exit, on both tiers (`ScriptExit`, caught at the top level of its own run, §7).
- The **IL tier**'s first slice compiles the whole program to one sealed class, `ReqqScript`,
	derived from the runtime's `CompiledScript`. The top level is its `Run()`; each procedure is
	an instance method with real, typed parameters; the variables of a method are IL locals,
	except the top-level variables a procedure exposes, which are fields (shared storage, §7).
- **Typed code is typed IL**, the IL C# would produce: an `int` variable is an `int` local and
	`a + b` on it is `add.ovf` (`.un` for unsigned types), a narrowing conversion is
	`conv.ovf.*`, a shift masks its count to the type's width, `decimal` calls its operator
	methods, lifted operators test `HasValue`, and `and`/`or` are branches (three-valued on
	`bool?`). Only `dynamic` values are `ReqqValue`s, and their operations are the runtime's
	(`DynamicOperations`), the same code the interpreter runs. Text (`say`, concatenation,
	interpolation) turns the value into a `ReqqValue` first and formats it with `ReqqText`, so
	both tiers write a value alike.
- Control flow in the IL tier is branches. A method's body is one `try`, so `return` is a
	`leave` to the method's end, and `exit` at the top level is one too.
- The assembly is built with `PersistedAssemblyBuilder` and saved to bytes, then loaded into a
	**collectible `AssemblyLoadContext`**. The bytes are also what the tests verify with
	ILVerify. The context hands the script the host's own Reqq.Runtime, whose type tags are
	compared by reference.
- **A loaded script stays loaded while its program is kept** (the engine keeps its last 16,
	§12), and each run is a new instance of `ReqqScript`, which holds that run's state (output,
	culture, call depth, exposed variables). Loading the assembly and JIT-compiling its methods
	cost about 0.9 ms, which a script run again does not pay a second time
	([#3](https://github.com/MadQ/Reqq/issues/3)). Once its program has left the cache and no
	run uses it, nothing refers to the context, and the collector unloads it; unloading it
	explicitly would only start that one collection sooner, at the price of counting runs. A
	program run outside the engine is loaded and unloaded around its one run.
- **Tiering** (`ExecutionTier.Tiered`, the default, §12): a run starts on the interpreter, and
	a run that gets hot moves to the IL tier, so a short script never pays for IL at all.
	- *Why mid-run:* measured on 2026-12-17, a cached program runs faster compiled on every
		workload, `dynamic` code included, but a first compile costs 1 to 2.5 ms in a warm process,
		and in a cold `reqq` process using the IL tier at all costs about 60 ms (the JIT of the
		emitter), which a million-pass loop only just pays back. The CLI runs a script once, and
		its hot spot is usually a loop at the top level, so switching only between runs would
		never help it.
	- **Heat comes from the polls the interpreter already has.** Every loop pass, `jump`, call,
		lambda call and `interpret` checks for cancellation; a budget per run is folded into that
		one check, so a script that never gets hot pays nothing for it. Measured 2026-12-17 on the
		tier benchmarks, interpreted and not bound to move: the heat (slice 1, against `dev`) and the
		check for a compiled script at every call with the call count in a box (slice 2, against
		slice 1) left every workload within noise, calls 4.0 → 3.9 → 4.1 ms. The threshold is about a
		millisecond or two of interpreted work, calibrated by benchmark; it has no public setting.
	- **The whole program is compiled, off the script's thread**, into the image the IL tier
		makes today, cached with the program. The interpreter keeps running meanwhile and moves
		at its next safe point once the image is ready. A run that has moved never comes back: its
		calls and loops go to compiled code from then on, though the interpreted body a loop moved
		from takes up again after that loop (slice 3). `interpret` code stays on the interpreter, as
		on the IL tier.
	- **Safe points**, built in three slices:
		1. *The next run:* a run that gets hot compiles its program, and later runs of it start
			compiled. This alone helps a host that runs a script many times.
		2. *Calls (built 2026-12-17):* an interpreted call to a procedure goes to compiled code
			once the image is ready. Once hot, the run asks for the image every 4,096 safe points,
			about 0.1 ms of work. Then:
			- *A program that may move is bound for it.* A tiered engine binds with
				`Binder.BindTiered`, which keeps every top-level variable that a procedure or a
				lambda shares in a cell, as an `interpret`'s list does. On both tiers the cell is the
				IL tier's own `VariableCell<T>`, of the type compiled code holds the variable as. So
				the compiled script takes the interpreter's cells over as they are, field by field,
				and no value is copied or converted at the move. The price, measured 2026-12-17 on a
				procedure that adds to an exposed variable 100,000 times: 26% on the interpreter
				(4.9 → 6.2 ms, a virtual call and a conversion per access), 3% compiled. It is paid
				only until the run moves, which a run long enough to notice does.
			- *The run state is the interpreter's:* the compiled script, made with the run's
				output, culture, arguments, environments and `interpret`, adopts the run's identity
				(so an `exit`, an error or a `catch` belongs to one run on either tier), its
				cancellation, its tracer, and its call count. That is one box per thread, which the
				interpreter's machine keeps and both tiers count in, so RQ1003 comes at the same call
				however the run moved.
			- *A bridge per script, not per procedure:* the compiled script overrides
				`Call(procedure, stack, frame)`, a `switch` on the procedure's number that converts
				each argument from its slot in the interpreter's frame to the parameter's type, calls
				the procedure's method (traced or not, as compiled code chooses), and gives back its
				value as a `ReqqValue`. The interpreter checks its limit and polls before calling it,
				as it does before an interpreted body, and the compiled method counts the call itself.
			- *What stays interpreted:* a body already running when the run moves (only the calls
				it makes and its loops move) and `interpret` code. Each still gives the same results; it is only not faster.
			- *Lambdas the interpreter made* (*built 2026-12-24*, [#36](https://github.com/MadQ/Reqq/issues/36)), nested procedures and
				procedures turned into delegates among them, move at their next call. The delegate stays the one it was, as the script and
				.NET hold it. At its first call after the move, the object it is bound to asks the compiled script for the lambda's
				compiled delegate, `Lambda(number, cells)`, a `switch` like `Call`'s, which gives a new closure over the cells the interpreter made the lambda with.
				From then on a call from .NET or from compiled code goes straight there, and one from the interpreter by one virtual call.
				- *Every captured variable is in the IL tier's cell* in a program bound to move, a lambda's own too. So a lambda's own shared
					variable costs what a procedure's does until the move, some 15 to 30% of a loop that does little else.
				- *Numbers when first asked for.* The binder binds some lambdas on trial and drops them, and lambdas are in expressions, so it has no
					list of those that are left. `BoundProgram.Movable` gives a lambda and its loops their numbers when the first of the tiers compiles it,
					and the same to the other.
				- *Not moved:* the hidden lambda that only starts an `async` procedure, which has nothing to gain; the procedure it calls moves.
			- *Every thread of a run moves by itself* (*built 2026-12-24*, [#35](https://github.com/MadQ/Reqq/issues/35)). An `async` call's body, and a
				lambda .NET calls on another thread, run on a machine of their own, which until then counted no heat, so their work was never
				compiled. Now each counts its own, with the check it had, and moves at its own next call or pass: the main body makes no
				safe point while it waits at an `await`. The first that is hot starts the one compile, and all share the one
				compiled script, which takes over the run once. Asking for it and that takeover are under a lock, which only a hot
				machine takes. A thread that joins once the compile has started asks at its first check.
				- *Heat is not summed over the threads:* a thread that never gets hot has a millisecond or two of work to save, and a
					shared count would cost every pass. Script threads are used again, so many short calls do add up.
				- *Lambdas on other threads* are not kept out, though they had been: the procedures they call move with no code of their own.
				- *Measured 2026-12-24*, a first run in a warm process: three million passes in an awaited call 46 → 15 ms (compiled 10),
					300,000 calls from one 12 → 7 ms (compiled 7), four calls at once 46 → 13 ms (compiled 11). Loops, calls and lambdas
					on the interpreter are the same within the noise.
		3. *Loop passes (on-stack replacement, built 2026-12-17):* a loop that can move checks, at
			the top of each pass, after the pass's poll, whether the run has moved, and if so hands
			the rest of the loop to compiled code. This is what moves a script whose hot spot is a
			loop at the top level, the CLI's usual case, with no call to move at. Then:
			- *One table for both tiers.* `Binder.BindTiered` numbers the loops that can move in
				`BoundProgram.Loops`, each with the procedure it is in and its exits: the loops
				around it that a `leave` or `iterate` in it names, and the labels outside it that a
				`jump` in it goes to.
			- *A compiled entry per loop:* a method of the script that takes the frame's variables
				from the interpreter's slots, converted to their types (as a call's arguments are),
				runs the loop from the test of the pass it moved at (the initializer, and this pass's
				poll, already ran), and writes every variable it took back, converted to slots. It
				returns how the loop ended: normally, by a `return` with its value, or by a branch
				to one of its exits, by number, which the interpreter then takes as the interpreted
				loop would have. An `exit` throws, as in a procedure; an error is placed by the
				same filter as any compiled method's. A top-level variable that a procedure or a
				lambda shares is in a cell, which the compiled script already took over (slice 2),
				so it is not copied. The compiled script overrides `Resume(loop, slots, frame, out
				returned)`, a `switch` on the loop's number, as `Call` is for procedures.
			- *Only the loop moves.* The code after it, in the same body, runs on the interpreter
				again, and moves at its next loop pass or call. Moving a whole body would take a
				compiled entry at every statement; a loop is where the time is.
			- *Measured 2026-12-17*, a cold `reqq` process (Release build, not published), a
				top-level loop of typed arithmetic, median of 5 to 11 runs. With 10,000,000 passes,
				`--tier tiered` went from 605 ms (it stayed interpreted, as slice 2 has no call to
				move at; the interpreter alone takes 530 to 600 ms) to 350 ms, against 330 ms on
				`--tier compiled`. With 1,000,000 passes nothing changed (321 → 324 ms, the
				interpreter and the IL tier both 306): the loop is some 25 ms of interpreted work,
				less than the IL tier costs to start in a cold process. The check at each pass, on the
				tier benchmarks interpreted and bound to move, was within the noise of a short job.
			- *Nested loops are compiled again in each entry around them:* a loop's entry holds its
				whole body, so a loop that can move, with d loops around it that can, is emitted d + 2
				times: in the body it is in, in each entry around it, and in its own (twice that when
				the script traces and that body does not set the trace itself). Measured 2026-12-17 on
				five nested loops, a first run on the IL tier: 1.15 → 1.26 ms, 199 → 297 KB allocated,
				when bound to move. An entry that called the inner
				loop's entry instead would share it, at the price of a frame handed across per call.
			- *Walks over an array or a string (slice 3b, built 2026-12-17)* move too. In a program
				bound to move, the binder gives such a `do over` two hidden variables, the collection
				and the next element's index (`BoundForEach.Items` and `Index`). The IL tier keeps the
				walk in them, as locals like any other; the interpreter walks by index in C# locals,
				and writes both only when it hands the walk over, after a pass's element is stored
				and its check made, so a walk that never moves pays nothing for them. The compiled
				entry takes them as it takes any variable, and starts at that pass's body.
			- *Procedures whose variables a lambda shares (slice 3b)* move at a loop's pass too. In a
				program bound to move, the interpreter keeps such a variable of a procedure in the IL
				tier's cell (`VariableCell<T>`) from the start of each call, as it keeps the top
				level's since slice 2, and reads and writes it through the cell's virtual `Load` and
				`Store`. A loop's compiled entry takes each of those cells from its slot as it is, so
				a lambda the interpreter made before the move and the compiled loop share the
				variable. A struct in such a cell is held as itself, so a member that changes it in
				place gives the changed struct back to the cell, as the top level's does.
			- *Loops in lambdas* (*built 2026-12-24*, [#36](https://github.com/MadQ/Reqq/issues/36)), and so in nested procedures and in the bodies of
				`lam async`, move as a procedure's do. The entry takes the cells the lambda was made with from the last slot of its frame.
				- *Measured 2026-12-24*, a first run in a warm process, tiered, before → after (`LambdaTieringBenchmarks`): three million passes in a lambda 58 → 7 ms,
					in a nested procedure 58 → 12 ms (compiled 5); a million calls of a lambda 31 to 35 → 12 to 15 ms, of a nested procedure 31 to 34 → 18 to 23 ms (compiled 7);
					two LINQ lambdas over a million numbers 36 → 10 ms; 100,000 numbers sorted by a lambda 135 → 21 ms.
				- *What it costs:* the compile of a script with one loop in a lambda 0.48 → 0.55 ms, ten of them 0.94 → 1.19 ms, four nested
					loops in one 0.48 → 0.72 ms, each only once a run is hot. Lambda calls on the interpreter are the same within the noise.
			- *Measured 2026-12-17 (slice 3b)*, a cold `reqq` process (Release, median of 7 runs):
				a top-level walk over an array of 10,000,000 `int`s went from 660 ms on `--tier
				tiered` (it stayed interpreted; the interpreter alone takes 677) to 466 ms, against
				369 ms compiled; a procedure called once, whose loop of 10,000,000 passes is beside a
				lambda that shares a variable, went from 638 ms to 443 ms, against 414 ms compiled.
				The price, on the tier benchmarks (short job): a procedure loop of 100,000 passes
				that reads and writes a shared variable takes 4.89 ms interpreted when bound to move,
				against 3.76 to 3.89 ms otherwise, some 30%, as the top level's cells cost in slice 2;
				it is paid only until the run moves. The interpreted walk itself (500,000 passes over
				an `int` array) is unchanged within the noise.
			- *What waits:* IL cannot branch into a `try`, so a loop inside a `try`, `catch`,
				`finally` or `do using` waits for a loop around it or the next call. So does a
				`do over` that an enumerator walks (a list, a dictionary, a `dynamic` value), and a
				loop inside one: the enumerator lives in the interpreter, and walking on by index
				instead would lose the check a list makes that it was not changed while walked.
				`interpret` code never moves.
	- **Under Native AOT** `Tiered` runs on the interpreter: it promises results, not speed.
		`Compiled` still throws there.
	- **Conformance:** the suite runs each case on the three tiers as a host would, and the
		hosting tests (`MovedConformanceTests`) also run every case that has safe points moved at
		its first one and, with four or more, again halfway, so the tiers are checked to agree
		across a move, not only apart. A tiered run that never moves counts the case's safe
		points, and a moved run waits for its compile when it gets hot, so it moves at exactly
		the safe point picked, every time. Picking that point takes the engine's internals, which is why the moved runs are in
		`Reqq.Hosting.Tests`, with the conformance suite's own case runner linked in.
- **Where a run-time error happened**, on the IL tier: each method keeps the number of the
	statement it is running in a local; its `try` has an exception filter that gives a
	`ReqqException` the place of that statement from a table of (line, column) pairs and never
	catches, so the error is thrown once, however deep, rather than rethrown at every level.
	The tiers agree on every place, which the conformance runner checks: a loop's test, run
	again after the body, is the loop's statement on both, not the body's last one.
- **Call depth** (§7): both tiers count procedure calls the same way, and the 1,001st is
	RQ1003, placed at the calling statement on both, and counted after the call's arguments
	are evaluated, as in C#. A compiled procedure counts in a `try` /
	`finally` around its body. Both still call `EnsureSufficientExecutionStack`, as a net for a
	host that runs a tier on a small stack of its own: a stack overflow ends the process, an
	`InsufficientExecutionStackException` can be caught.
- **Nesting** (2026-12-23): a syntax tree is at most 1,000 levels deep, more is RQ0034, and is not
	bound. The parser recurses over the text, and the binder and the tiers over the tree, each with
	more stack for a level than the one before; the parser's own stack check therefore let through
	code that ended the process in the binder, which no host can catch. *Why a fixed limit:* a
	script compiles on every machine or on none, and the time to compile code nested in itself,
	which for some kinds (`try` in `try`) grows much faster than the code, has an end too. 1,000
	fits on a script thread's 16 MB for every kind tried, in a debug build. A chain counts, as its
	parts nest: 1,000 operators in one expression, 500 calls in one chain of members.
	- On a host's own small stack the binder checks as it goes down, and reports RQ0034 as well. The engine
		does not keep a program refused with it: the next thread may have the room (#33).
	- At run time the interpreter's closures call each other as deep as the code nests, so it
		checks the stack at every 64th level of an expression or a block, beside the check at a call. A
		recursion through a very deep expression can so run out of stack on the interpreter, an
		`InsufficientExecutionStackException`, where compiled code, which needs one frame for the
		whole expression, reaches its end.
- **Whether arithmetic is checked** is on each bound operator and conversion, set by the
	binder (always checked until `#checked` exists); both tiers read it there, so they cannot
	disagree on overflow.
- **No IL tier without dynamic code.** Under Native AOT, `Tier = Compiled` throws
	`PlatformNotSupportedException` rather than falling back to the interpreter in silence
	(errors early and specific): a host that wants the interpreter there says so.

Front-end performance techniques (planned): lexing over `ReadOnlySpan<byte>`,
`SearchValues<byte>`, explicit SIMD where it measurably helps, struct tokens with offsets
instead of strings, source-generated keyword matching, an index-based arena AST, and
`unsafe` only where a benchmark justifies it.

The syntax tree is that arena: a flat array of 12-byte nodes in postorder (children before their
parent), each node holding its token and the size of its subtree, after Carbon's parse tree.
Building it needs no fix-ups, since a parent is written once its children are done, and every
token but the clause ends belongs to exactly one node, so no text is lost. Roslyn-style red-green
trees were considered: their strength is incremental reparsing, which a REPL line or a file
reparsed in a few milliseconds does not need yet.

## 12. Embedding

The hosting API is a product surface and is designed alongside the language.

- Sketch: `engine.Expose("app", obj)`, `engine.Address("db", handler)`,
	`engine.Run(source)`.
- What exists (slice 1): `new ReqqEngine { Output = writer, Culture = …, Tier = … }` and
	`engine.Run(source)`, which returns a `RunResult` with the diagnostics (`ScriptDiagnostic`,
	each with its place) and the script's `exit` value. A script with compile-time errors does not run. A run-time error is thrown to
	the host as it is, and `ScriptPlace.Of(error)` says where it happened (§7, run-time errors).
- `engine.Run(source, path, arguments)` gives the script its arguments, which it reads with
	`parse arg` (§7, [Parsing text](#parsing-text-parse)). They are a parameter of the run, not a
	property of the engine, because they belong to one run as its source does: an engine that
	runs many scripts, on several threads, needs no lock to give each its own. They are copied
	when the run starts; null is none, and a null argument reads as `""`.
- `Tier` picks the execution tier: `ExecutionTier.Tiered` (the default: the interpreter, moving
	to IL when a run gets hot, §11), `ExecutionTier.Interpreter` or `ExecutionTier.Compiled`, the
	IL tier, each forced for the whole run. It is a real option, not a test hook: Native AOT
	hosts have no `Reflection.Emit`, `Tiered` runs on the interpreter there, and `Compiled`
	throws `PlatformNotSupportedException`. The `reqq` command takes the same three
	(`--tier tiered`, the default). `Culture` is the default culture of the
	scripts the engine runs (numeric model §6); unset, it is the current culture.
- **Sandboxed by default**: a host grants the assemblies, types and `address` environments a
	script may use. Scripts do not get unrestricted reflection. Without grants a script gets a
	safe core of .NET, and every granted type is in scope by its simple name
	([.NET interop](dotnet-interop.md#1-decided)).
	- A granted type that is a sequence and has a public parameterless constructor is constructed
		by a declaration with no value (`rows as ResultSet`, §4 *Initialization*), even when the
		script assigns the variable at once. A host whose type's constructor does real work (opens
		a connection, takes a lock) should give it none that is public, or a static `Empty`, which
		a declaration uses only when there is no constructor.
- **`Expose` gives scripts a value of the host's, by name** (decided and built 2026-12-19;
	[reference](../language/expose.md)).
	The host's `engine.Expose("app", app)` makes `app` a name its scripts can use.
	- **A value or a property.** The host gives a value, which scripts read and cannot assign, or a
		property: a getter called on each read and, if the host gives one, a setter called on each
		assignment. Without a setter, assigning the name is an error. *Why:* a value covers an app
		object or a configuration; a property covers what changes on its own or does something when
		set (the clipboard of [dumb ideas §7](dumb-ideas.md#7-the-clipboard-as-a-property-clip)),
		and a value of its own for each thread or request, which the host's getter finds.
		*Rejected:* a name scripts may assign with no setter, which would be one slot shared by
		every run of the engine, for concurrent runs to race on.
	- **Exposing is not a grant.** The name has the static type the host gives it (`Expose<T>`),
		and a script uses the members of `T` only when `T` is granted: until then a use of one is an
		error that lists `T` in `MissingGrants`. (The decision first had a `T` not granted seen as
		its base, as an `address` result is; the *As built* note below says why it was not.) So a host may grant an interface and expose an object that
		implements it. *Why:* exposing one object should not let scripts make more of them, or reach
		what `T`'s static members reach, as granting `T` would.
	- **The name is the host's everywhere.** Every procedure sees it without `expose`, as it sees
		a constant (§4), and a script that declares the name (as a variable, a parameter or a
		constant) is an error, as declaring a constant's name again is (RQ0104). *Why:* the error
		comes early, and a name means one thing in every body. *The cost, accepted:* a host that
		exposes a new name breaks the scripts that already use it for something of their own.
	- **The word is `Expose`**, though a script's `expose` (§7, *Scope*) shares a top-level
		variable with a procedure: in both, code gets to see what it otherwise would not. The rules
		differ, and the reference says so: a script's `expose` shares storage that is read and
		written, the host's gives a value that is read, or a property.
	- *As built:* `ReqqEngine.Expose<T>(name, value)` and `ExposeProperty<T>(name, get, set)`, a
		method of its own so that a value of a delegate type is never taken for a getter. The getter
		and setter are kept with the `address` handlers, under keys no script can write after
		`address` (`get app`, `set app`), and a read or an assignment is lowered to a call of one, as
		a command is (§8): neither tier has code of its own for them, and a run is given them when it
		starts, as it is given its handlers. A property with a setter is assigned by `=`, a compound
		assignment, a deconstruction and a `parse` template; a loop's variable and `ref` and `out`
		want a variable, as in C# (RQ0202, which is also the error for a name with no setter). A
		public `T` that is not granted stays `T`, unlike an `address` result: the script may hold
		the value, and a use of a member is RQ0133, which lists `T` in `MissingGrants`, as decided.
		Only a `T` that is not public, which compiled code could not name, is seen as its nearest
		public granted base class, the engine boxing a struct of one; a setter for such a `T` is
		refused. An error a getter or setter throws has the place of its clause, as a command's has.
		The REPL's completion offers an exposed name as a variable, with its type (§13). An exposed
		delegate is called by its name, as a delegate variable is. A procedure's `expose` of an
		exposed name is RQ0117, as it sees the name anyway; an `interpret`'s `using` of one gives
		nothing more and is allowed, and its `expose` is RQ0202, as it gives a variable to assign.
		Exposing again recompiles every script, so a value that changes per run belongs in a getter.
- Compiled scripts load into a **collectible `AssemblyLoadContext`**, kept while the engine
	keeps the program and unloaded when the program leaves its cache (§11), so a host that runs
	many scripts keeps the code of its recent 16 only.
	- *An exception that came out of a compiled script keeps the script's code loaded for as long as
		the exception lives*, its program long gone from the cache or not: .NET keeps every
		collectible assembly a stack trace passed through, so the trace can still be read. A host
		that stores a script's errors, or the exceptions it gets from
		`TaskScheduler.UnobservedTaskException` (a `ScriptExit` from a lambda's `exit` in a task
		nobody awaited, §7), keeps those scripts too; one that keeps the message, the ID and the
		place (`ReqqException.Id`, `Line`) keeps nothing. Found chasing
		[#15](https://github.com/MadQ/Reqq/issues/15), where a test framework kept them: no leak of
		Reqq's own.
- **`Run` runs the script on a script thread** with a 16 MB stack, and waits for it. Both
	tiers then reach the 1,000-call limit (§7) whatever thread the host calls from, so a deep
	recursion is RQ1003 on both rather than a stack error on one. The run takes the caller's
	culture and execution context (its `AsyncLocal` values), the thread is a background thread
	(a runaway script does not keep the process alive), and an exception comes back to the
	caller with its stack trace. In a browser or under WASI, where there may be no thread to
	start, the script runs on the caller's thread instead. A host may ask for that anywhere with
	`ReqqEngine.ScriptThreads = false` (its sessions too): a tiered run is then interpreted, each
	async body runs to its end on its caller's thread, and an `await` of a task that is not done is
	RQ1017 ([.NET interop §3](dotnet-interop.md#3-slices), slice 5c). *Why:* to try a script as it
	will run in a browser, and for the conformance suite to run it so.
- **16 MB is chosen for headroom, not left over** ([#2](https://github.com/MadQ/Reqq/issues/2)).
	A thread's stack is reserved address space; the system commits only the pages a run touches,
	so a script that never recurses deeply costs the same on 16 MB as on 1. A smaller stack would
	save nothing but make deep programs fail sooner. Measured with the stack probe (`--stack` in
	`bench/`), per call on the interpreter: a procedure 0.4 KB warmed up and 0.9 KB while the
	JIT has not optimized it yet; a call eight levels deep in an expression 1.4 KB; a lambda,
	made and called at each level, 1.1 KB (compiled code: 60 to 90 bytes for each). So the 1,000
	calls of §7 take at most some 1.5 MB of the kinds measured, and 16 MB holds them ten times
	over. The rest is for what a level of a real program adds: a deeper expression, more frames
	between the calls. An error on its way out takes nothing more a level, whatever a level does
	with it (§7: a `catch` body runs after the frames further in are gone,
	[#14](https://github.com/MadQ/Reqq/issues/14)). One test runs each kind to the limit on a
	quarter of the stack, so a change that makes frames much larger fails it, and the size is
	decided again with numbers; another measures the stack while an error unwinds, so nothing on
	the way out comes to take stack a level again.
- **`RunAsync`** (`ReqqEngine.RunAsync`, `ReqqSession.RunAsync` and `RunScriptAsync`, async slice
	5a, [.NET interop §3](dotnet-interop.md#3-slices)) runs as `Run` does but gives a `Task of RunResult`
	instead of waiting: the script thread completes it, and what awaits it goes on where it chose to,
	never on the script thread. *Why:* a host on a UI thread that waits in `Run` blocks that thread,
	and a task the script awaits that needs it never ends. The script's own `await` still blocks its
	script thread: `RunAsync` frees the host's thread, not the script's.
	- What `Run` would throw, the task holds: a script's error with its place, and a cancellation as
		a *cancelled* task, as an `async` method gives, whose `await` throws the run's own
		`ReqqCanceledException`. Only a null argument, an ended session, or a session entry that is
		still running is thrown at once.
	- The engine's properties are read, and a session's entry bound, when the method is called.
	- **A session runs one entry at a time**, `Run` and `RunAsync` alike: a second while one runs is
		`InvalidOperationException`, at once. Entries share variables and what stops them, so two at
		once would corrupt both, and a host that forgets to await one would start a second by mistake.
		Completion is not an entry: `Complete` works while one runs, offering what the entries before it
		kept; the running entry keeps what it defined, as it ends, under the same lock. *Why:* a REPL
		that awaits `RunAsync` on its UI thread is free to complete what the user types meanwhile.
	- In a browser or under WASI, where `Run` runs on the caller's thread, so does `RunAsync`, and
		its task is done when it returns.
- **Script threads are reused**, by every engine in the process: starting a thread with that
	stack costs about 0.75 ms, which a run that finds one idle does not pay
	([#4](https://github.com/MadQ/Reqq/issues/4)). A thread idle for 30 seconds ends. There is
	no limit on their number: a run that finds none idle starts one, so runs from several host
	threads at once never wait for one another, and a run started from inside a run (a host
	callback, once scripts can call the host) cannot deadlock waiting for its caller's thread.
- The engine **keeps the last 16 programs** it compiled, by source and path, so a script run
	again is not parsed or bound again; on the IL tier it is not emitted, loaded or JIT-compiled
	again either.
- **Modules** (§7, *Modules*): `Modules` is the engine's resolver, which turns the name in a
	`requires`, and the path of the file it is in, into the module's path and text, or null for
	none. Unset, a script cannot load modules (RQ0046): reading files is the host's to allow, as
	granting types is. `ModuleResolvers.Files` reads them from disk, relative to the requiring
	file; the `reqq` command uses it. It refuses a file on a network share to a file that is not on it (RQ0051): opening one tells
	another computer who the user is. The engine's cache of programs reads each module again
	when a script is run again, so an edited module is not run from an old program.
	- **The code of an `interpret` loads from the script's folder only** (decided by the owner, 2026-12-24), in the `reqq` command: its
		`InterpretModules` is `ModuleResolvers.FilesWithin` that folder. A script's own `requires` are there to be read before it runs,
		but such code can make a name as it runs, with the script's data in it, or ask which files there are. The refusal
		is RQ0051, the same whether there is a file or not. With the sandbox off, both rules are. *Rejected:* no modules
		in an `interpret` at all, which breaks more than it protects.
- **What the sandbox does not do** (decided 2026-12-24, from [#32](https://github.com/MadQ/Reqq/issues/32)):
	- **It does not keep a script from ending the process.** The safe core alone can overflow the stack (`e = e.Where(…)` 200,000
		times, then `e.Count()`): .NET runs those calls, so Reqq's own checks of the stack see none of them, and nothing can catch it.
		A host that must outlive its scripts runs them in a process of their own.
	- **An interface does not hide the object behind it.** A value is what it is at run time, so a script can use it as any granted
		type it has. The host that wants less wraps the object. *Rejected:* remembering for each value by which type it was
		exposed, as it would have to follow the value through every list, field and `dynamic` one.
	- **`say` writes what it is given,** escape sequences too, so a script can color, clear or retitle the terminal, as in any other
		language. Words for them are [idea 2](dumb-ideas.md).
- **`Input`** is what `parse pull` reads lines from (§7, [Parsing text](#parsing-text-parse)), a
	`TextReader`; unset, scripts get none, and `parse pull` is RQ1014. Not `Console.In` by default,
	as `Output` is `Console.Out`: a host with no console would leave a script waiting. The code of
	a script's `interpret`s and a session's entries read the same input.
- **`Debug`** (off unless set) compiles scripts for a .NET debugger, whatever `Tier` says, with their debug
	information in memory; the `reqq` command's `--debug` ([how](visual-studio.md#running-and-debugging)).
- **`TracePauses`** (off unless set) starts a run pausing after each clause it shows, as `trace ?results`
	does (§7, *Tracing*), with `Trace` the setting; the `reqq` command's `--trace ?results`. It needs an
	`Input` (RQ1015 otherwise) and `AllowInterpret` (RQ0178 otherwise), and a run asked for it is bound
	ready to pause.
- `AllowInterpret` (on unless set) says whether scripts may `interpret` code (§9). Off, an
	`interpret` does not compile (RQ0178). The engine keeps the code it interpreted lately apart
	from its scripts, the last 64 pieces.
- The public API is tracked (public API analyzers) so changes are deliberate.
- **A diagnostic reaches the host with its place**: the script's path and the line and column
	(from 1) it starts at, beside its ID, severity and message, so a host can print
	`hello.reqq(3,5): error RQ0101: …` without knowing how the compiler keeps spans.

### The `reqq` command

`Reqq.Cli` is the first host: `reqq script.reqq` runs a file, and `reqq` with no script starts
the REPL at a console (§13). With no script and input piped in, it runs the input as a script, as
`reqq -` does: piped input is a script, not entries typed one by one.

- **The script's `exit` value is the process's exit code** when it is an integer that fits an
	`int`, as a C# `Main`'s return value is, and as Rexx's `exit` hands its value to the shell. No
	value is 0. Any other value (`exit "done"`) is written to standard output as `say` would
	write it, and the code is 0.
- **An error is exit code 1**: compile-time errors (the script does not run), a run-time error,
	or a command line it cannot use. A script's own `exit 1` reads the same; telling them apart is
	what the messages on standard error are for.
- **Warnings are written before the script runs** (*decided and built 2026-12-23*), so one that fails shows them too, above its
	error. A host does the same with `ReqqEngine.Warned`; `RunResult.Diagnostics` still has them. The REPL writes an entry's after it, as before.
- **An error that the end of the script drops is a line on standard error** (*decided and built 2026-12-24*): that of an `async` call nobody
	awaited, when an `exit`, an error of the script's own or an earlier such error ends the run ([.NET interop](dotnet-interop.md)). The exit
	code stays the script's. A host hears of each with `ReqqEngine.AsyncErrorDropped`.
- **`reqq --build main.reqq --output bin`** (*decided and built 2026-12-25*) makes a program of a script, which `dotnet` runs without `reqq`: [Compiling to disk](compiler.md). It has no
	sandbox, and building runs nothing and asks nothing. Without `--output` it goes to `bin` beside the script, whatever folder `reqq` runs in, so that
	no DLL lands among the scripts. Options may come after the script too, as it gets no arguments here. `--sandbox` and `--trace` are RQ9005 with it rather than ignored.
- **Input:** a script's `parse pull` reads standard input, as UTF-8 when it is piped in, opened
	at the first read so a script that reads none pays nothing for it. A script the command read
	from standard input (`-`) has used it up: its `parse pull` reads the end.
- **Output:** what the script says goes to standard output; diagnostics, warnings included, and
	run-time errors go to standard error, in the form compilers use
	(`path(line,column): error ID: message`), so editors and build logs can link to the place.
	*Decided and built 2026-12-20* ([#22](https://github.com/MadQ/Reqq/issues/22)): output that
	is redirected (a file, a pipe) is UTF-8 without a BOM, standard output and standard error
	alike, the encoding scripts are read in; a console is left to the platform, as changing its
	code page would outlast the command in the shell. *Why not the console's code page:* a script's
	`say "😀"` then wrote `?` to a file on Windows, where the console is rarely UTF-8, and what
	the code page did keep was not the UTF-8 that the next script reading the file expects.
- **The command's own errors** (`reqq: error RQ9005: no option '--frob'`) have IDs, with a page
	each, as compilers number theirs (csc's CS2001). *Decided and built 2026-12-20*
	([#21](https://github.com/MadQ/Reqq/issues/21)): RQ9005 for an option written wrong; an
	error the REPL reports for the same reason has its ID, so `--allow` refusing a type is
	`#allow`'s RQ9002, and a script that cannot be read is `#load`'s RQ9003. They share
	RQ9000 and up with the REPL's (RQ9001–RQ9004): both are the tools around a script, reporting
	on what is not Reqq (a command line, a meta-command). *Why not a range of their own:*
	RQ1000–RQ8999 is the run-time errors', and splitting RQ9xxx would say the two tools differ
	where they do not.
- **A `shell` environment** for `address`, which runs operating-system commands as Rexx's
	`address system` does: off by default, granted with `--address shell`, as running processes
	is the user's choice like every other grant. *Decided and built 2026-12-20*
	([#23](https://github.com/MadQ/Reqq/issues/23); reference: [running programs](../language/command.md#running-programs)):
	- **A command runs its program directly**, not through the platform's shell: its text is split
		into words at blanks, a word in double quotes keeping its blanks, the first word is the
		program and the others its arguments, passed one by one. A hole of `$"…"` is part of one
		word, never split or read for quotes, so its value is never a second argument, a pipe or a
		`;`. *Why not `cmd /c` or `/bin/sh -c`:* each hole would have to be quoted for that shell,
		and cmd.exe cannot be quoted safely (`%VAR%`, `^`, `!`), which would give back the
		injection §8 rules out by design. The cost is no pipes, redirects or globs, and on Windows
		no cmd built-ins (`dir`) or `.cmd` files (`npm`): a script that wants them writes
		`cmd /c …` or `sh -c …` itself, and with it the quoting.
	- **A list in a command is an argument for each of its values** (*decided and built 2026-12-23*), so `$"git {args}"` hands a
		script's arguments on, as bash's `"$@"` does. It was the text `System.String[]`. A list with text or a quote around it is an error, as
		`x{args}` could mean three things.
	- **A bare program name is found on `PATH` alone**, as a POSIX shell finds it (on Windows an
		`.exe` or `.com`), and **a batch file is refused** on Windows. *Why:* `Process.Start` looks
		in the command's own folder and the current one first, so a cloned repository's own `git`
		would run in place of the system's; and cmd.exe runs a `.bat` or `.cmd`, reading its
		arguments as its own text, which would give a hole's value back the injection the first
		point rules out. A value can still be read as an option by the program it reaches
		(`--upload-pack=…`): that is the program's reading, which `--` before the value ends, and the
		reference says so.
	- **Its value is the program's exit code**, an `int`, and a nonzero one is no failure by
		itself (§8: a handler that treats it as data returns it). The program's output and errors
		go to the command's own standard output and error, in order with the script's `say`, as
		Rexx's `address system` does. *Capturing the output as text* is `capture`'s, below.
	- **`address capture` gives the output too** (*decided and built 2026-12-21*,
		[#28](https://github.com/MadQ/Reqq/issues/28)): `(code, output) = address capture "git status"`.
		It runs what `shell` runs, the same way, and its value is a `(code as int, output as string)`.
		The one option grants both, as they give a script the same power.
		- *Why an environment of its own:* a `shell` that captured would hold a long build's output
			until its end, break interactive programs, and change what `code = address shell …` means.
			A keyword on the command would be syntax for one host's environment.
		- **The program's errors still go to the command's own standard error**, as in a POSIX
			shell's `$(…)`: a failure shows even when the script ignores `code`. *Rejected:* a third
			element, which hides them from a script that does not look.
		- **One line break at the end is removed**, the last line's own; `$(…)` removes them all, and
			so loses blank lines the program meant.
		- **The text is UTF-8, or in the console's code page** when the bytes are not valid UTF-8: on
			Windows `git` writes the one, and many older programs the other. It is decided for the
			whole output, which is held in memory with no limit.
	- **The REPL grants it with `#address shell`**, as `#allow` grants a type, or is started with
		`--address shell`. Another name is RQ9001 there, and RQ9005 for the option.
- **Sandboxed as every host is** (above): a script gets the safe core, and `--allow Type`
	(repeatable, a type's full name, or a namespace's) grants more. Owning the machine is no reason for a script to
	reach all of it unasked.
	When a script needs more, by its `use` or by using a type, the command's last line is the
	`--allow` options that grant it ([.NET interop §1](dotnet-interop.md#stating-what-a-script-needs-use)).
- **At a console, `reqq` asks for the grants a script needs** (*decided and built 2026-12-23*): this once,
	always, or no. *Always* is remembered for the user, for that script's path and those grants, so a script
	that starts to need more asks again. `address shell` is asked for in the same way. With no console to ask
	on, it fails as above. *Why:* a script run by its name has no place for an `--allow`
	([dumb idea 9](dumb-ideas.md#9-run-a-script-by-its-name-register-reqq-with-windows)). *Rejected:* running
	such a script with everything granted, as a `.cmd` file is: one double-click would pass over the sandbox.
	- **It asks after a compile that failed for missing grants alone,** and then runs the script again: nothing
		of it has run by then. A script with other errors too is not asked about, as a yes would not run it.
		What `interpret` misses is found midway through a run, which cannot start over, so it stays RQ1009.
	- **An edited script keeps its answer** until it needs something new. *Why:* asking after every edit would
		teach its author to say yes without reading. The price is that another file put at the path has it too.
	- **An elevated run has answers of its own** (*decided and built 2026-12-23*): any program of the user's can
		write the user's, and would get an administrator's rights by it. They are in `HKLM\Software\Reqq` on
		Windows, and in root's `/var/lib/reqq` or `/var/db/reqq` (macOS) elsewhere. *Rejected:* a file in
		`%ProgramData%`, where any user may make the folder first and then owns it.
		- **Its *always* ends when the script or a module of it changes,** as other programs can edit those
			too. The SHA-256 of each is kept with the answer, and taken of the very text the engine gets (the
			command wraps the module resolver), so no file can be swapped between the check and the run.
		- **A module not seen at the answer is RQ9006,** as an `interpret` may load one when it is too late to
			ask. After *once* it may load, but one that was seen may not change.
		- **What the script runs or reads is not watched,** as for any program run as an administrator.
	- **Only a path that names one script is remembered:** not standard input, a pipe, or bash's `<(…)`, which
		is `/dev/fd/63` for the next script too.
	- **The answers are not protected from the scripts themselves:** one that was given file access, even
		once, can write itself any grant. *Rejected:* signing the lines, as such a script can read the key too,
		or put a program where the system starts it. So file access is full access, and the question says so.
	- **`--no-ask`** is for a scheduled task or a build that has a console and nobody at it, and
		**`--forget <script>`** takes the answers back. Only `o`, `once`, `a` and `always` are a yes; keys typed
		before the question was there are dropped.
- **`reqq --register` makes Windows run a script by its name** (*decided and built 2026-12-23*,
	[dumb idea 9](dumb-ideas.md#9-run-a-script-by-its-name-register-reqq-with-windows)), and `--unregister` takes it
	back. For the current user only, so it needs no administrator.
	- **`.REQQ` goes into the user's `PATHEXT` as `%PATHEXT%;.REQQ`,** which Windows expands to the machine's list.
		*Why:* a user's value takes the place of the machine's, and a copy of the list would go stale.
	- **One command line for a terminal and for Explorer,** as Windows has only one: so it is run with
		**`--pause`**, which waits for a key only when no other process shares the console, and never in a hidden window or a
		session without a desktop. *Rejected:* waiting
		whenever that is so, as a scheduled task's `reqq` has a console to itself and nobody to press a key.
		On Linux and macOS (*2026-12-25*) it waits when `reqq` leads the terminal's session, as in one that an editor starts; a shell leads it otherwise.
	- **The user's own choice in `Open with` stands,** as Windows signs it. `--register` says so, and how to change
		it. *Rejected:* deleting it, which overrides what the user said.
	- **The `reqq` that registers is the one that runs scripts,** the last one when there are several.
	- **The preview pane has a previewer of our own, in color** (*agreed and built 2026-12-23*), `Reqq.Preview`. The colors are
		the parser's, as the REPL's are (§13), light or dark as Windows' apps are, and Windows' own in a contrast theme.
		- *Native code* (Native AOT): Windows' preview process loads it without a .NET runtime, 1.8 MB, and a preview
			shows in about 30 ms, or 600 ms when Windows has to start that process first. It references `Reqq.Syntax` alone, so nothing that could run a script is in it.
		- *It draws nothing itself:* it hands rich text to Windows' own text control, which scrolls, selects and copies.
		- *The build does not need it:* publishing it takes Visual Studio's C++ tools, which not every machine has. `reqq` uses
			it when it is there.
		- *An elevated program does not see it,* as Windows ignores a user's own COM classes there. Explorer is not elevated.
	- **Without it the preview pane** has PowerToys' previewer of source code when it is registered, else Windows' of plain text.
		Either is set on the extension itself, so it holds when another program opens the files. PowerToys shows an extension it does
		not know as plain text, and changes no extension outside its own list (read in its source, 2026-12-23).
	- **The REPL has `#register` and `#unregister` from its host** (`ReplLoop.Register`), as an embedded one has no
		program to register.
- **`--dangerously-grant-all` runs a script with no sandbox** (*agreed and built 2026-12-23*,
	[dumb idea 10](dumb-ideas.md#10---dangerously-grant-all)): every .NET type ([.NET interop §1](dotnet-interop.md#granting-everything-reqqenginealloweverything)),
	`address shell`, and no question. *Why:* a default this strict needs a way out, or it is not used. The user is
	warned, loudly, and then has their way.
	- **For one run,** remembered nowhere. Typing its name is the consent, so there is no prompt. *Rejected:* a UAC prompt for each
		run, as it also gives the script an administrator's rights, and a scheduled task has nobody to answer it.
	- **Footgun mode is the same for every run:** `--footgun-mode on`, kept for the user, or in an elevated run for the
		machine. An elevated run believes the machine's alone, by the rule below. The user's has no UAC prompt, as whoever can write it
		can do all that a script could. The machine's is under `/etc` outside Windows, as root's answers under `/var` are for root to read.
	- **Every run without a sandbox says so** on standard error, before the script starts, as whoever runs it may not be who set
		the mode.
	- **`--sandbox`** overrules the mode for a run. The command's own tests need it, and so does an author who wants to
		see what a script asks for.
	- **The REPL** takes the switch and the mode when it starts, and has no `#` command for them, as a pasted line could hold it.
- **A check belongs where there is a boundary** (*agreed 2026-12-23*). The sandbox stands between a script and
	what its user can do, and an elevated run's own answers between the user's programs and an administrator's
	rights. A program that can write the user's files already is on the other side of this airtight hatchway
	(Raymond Chen's phrase, after Douglas Adams): that a script could then do the same is not the problem, and
	Reqq does not try to solve it. A measure that only makes such a thing harder costs its users and stops nobody.
- **Script arguments:** everything after the script's path goes to the script, word for word,
	and it reads them with `parse arg` (§7, [Parsing text](#parsing-text-parse)). The command
	stops reading options at the script, so `reqq s.reqq --tier x` passes `--tier` on: a script's
	arguments are its own business, and a word that happens to look like an option must not change
	how the command runs it.
- **Start-up** (measured 2026-12-17, Release, cold process, median of 25): `exit 1` took 157 ms,
	of which an empty .NET console app takes 85 to 90; the rest is the JIT (418 methods before the
	script runs), the safe core (built once per process, [.NET interop §1](dotnet-interop.md#what-a-script-may-use-by-default-a-safe-core))
	and the first bind and run. Listing the safe core's types instead of reflecting CoreLib's
	brought it to 147 ms. A publish for one runtime (`dotnet publish -r win-x64`) is ReadyToRun:
	123 methods are JIT-compiled, `exit 1` takes 129 ms instead of 147, and a million-pass loop
	177 ms instead of 222 (233 before the listing). The dotnet tool package stays portable. *Rejected:* a tool package per runtime, ReadyToRun inside: on Windows
	it installs behind a `.cmd` shim, which costs about 50 ms, more than ReadyToRun saves. What is
	left is mostly the JIT of .NET's generics over Reqq's own value types, which ReadyToRun cannot
	compile outside a self-contained image; only Native AOT, interpreter-only, would remove it.

## 13. REPL

*Decided 2026-12-15. Slice 1 is built: entries that keep their variables and procedures, echo,
continuation lines, and `reqq` with no script ([REPL](../repl/README.md)). Slice 2 is the line
editor and the meta-commands `#allow`, `#load`, `#help` and `#address`. Highlighting, completion and `trace`
(§7, *Tracing*) are built too, interactive tracing included.*

- **A session runs entries**, each a piece of Reqq, one after another
	(`ReqqSession` in the hosting API, so any host can embed a REPL; `Reqq.Repl`'s loop reads
	the lines). An entry runs on the interpreter, whatever the engine's tier, as `interpret`'s code
	does: compiling each entry to IL would cost more than it runs. It has the engine's output,
	culture, grants and environments as they are when it starts.
- **Variables live in cells the session keeps**, as `interpret`'s lists keep them (§9): each entry
	is bound with the session's variables given to it, and each top-level variable it defines gets
	a cell, which the session keeps for the entries after it. One declared with a type
	(`n as int = 1`) keeps it, as a declaration says what the user wants checked. Declaring a session
	variable again, with any type, replaces it (in a script that is RQ0104), so a mistyped
	declaration can be fixed without starting over.
- **A variable no entry declared has the type of its value,** and a later entry that gives it a value of
	another type makes a new variable in its place, as declaring it again does. *Decided and built 2026-12-25*
	([dumb idea 18](dumb-ideas.md)).
	- *Why not `dynamic`,* as it was until then: `b = File.ReadAllLines("a.txt")` then `b.Count()` was an error, as an
		extension method, a lambda's parameter, an `out` argument and a tuple's names all need a type. So people had
		to write types at a prompt, where a script needs none.
	- *Only where the assignment is certain to run:* an entry's own clause, or the header of its loop. After it, the entry is
		bound with the new type, which would be wrong after a branch not taken. There it is RQ0102, as in a script, and so is a second type
		in one entry. A loop inside a block, and an `out` argument, may change a type too, where the entry has not named the variable
		before: people use the same few names for their loops.
		Where it then assigns nothing, as over an empty list, the session keeps the old variable; the rest of the entry sees the new type's
		default.
	- *An `object` makes the variable `dynamic`,* as `object` says nothing about what it is.
	- *`null`, `[]` and an enum member's name* have no type of their own, and take the variable's. So does what may
		have several, a method's name or a lambda whose parameters have no types, where it fits.
	- *`+=` and the like* never change a type, as in a script.
	- *An entry that fails first leaves the variable alone:* `b = File.ReadAllLines("typo")` does not cost what `b` held. The
		same now goes for one declared again. The cell of such a variable knows whether it was assigned.
	- *Shared variables:* a lambda made before goes on with the old variable. A procedure is bound anew with each entry, so a type its
		body can't take is an error in it, and the entry is refused. In an entry that has called the procedure already, the type
		can't change at all: the body was checked with the old one, and every later entry would fail in it.
	- *`#load` and a host's `ReqqSession` do the same.* A script that changes a type is an error when loaded, as when it is run.
	- *Rejected:* finding extension methods of a `dynamic` value when the line runs. A lambda among the arguments still
		has no type then, and C# has neither.
- **Procedures are kept as text** and bound again after each later entry's own text, so they see
	the session's variables as they are now and the entry's lines keep their numbers. Defining one
	again replaces it. *Rejected:* binding a call to a procedure of an earlier entry's program, which
	both tiers would have to call across programs, for no gain at a REPL's size. An error in a kept
	procedure (one that uses a session variable declared again with another type) is placed in it,
	by its name and its own line, `<procedure q>(2,5)`, at compile time and at run time alike: the
	appended text is a part of the source with a path of its own (`SourceText.GetPlace`). An error in
	a lambda an earlier entry made is placed in the lines of that entry.
- **Constants are kept as text** too, as procedures are, appended after the entry and before the
	procedures, in the order they were defined; an error in one is placed in it by its name,
	`<constant Rate>`, as a procedure's is. Each is a part of its own, and a constant's value sees
	those of other parts wherever they are placed: they were defined in an earlier entry, so they
	count as above it. An entry's constant can use a kept one (`constant B = A * 3`), and a kept one
	uses the value an entry gives its name again, as a kept procedure does. Assigning one is RQ0192, but declaring it again
	replaces it: as a constant, or as a variable with `as`. A constant also replaces a session
	variable of its name. A script `#load` runs adds its constants to the session's. A kept
	procedure or constant that uses a constant still needs it: an entry that makes the name a
	variable fails in that procedure (RQ0100 in `<procedure scaled>`), and the constant stays until
	the entry defines the procedure again too. *Decided 2026-12-16* ([§4](#constants)).
- **`trace ?results` pauses at the console** (§7, *Tracing*): an entry's pauses read the engine's
	`Input`, the console in the `reqq` REPL, and pausing goes on to the entries after it, as the setting
	does. *Decided 2026-12-18.*
- **Modules stay** (§7, *Modules*): an entry may `requires` one, relative to the folder its user
	is in (`#cd`), and the session asks for it again with each entry after it, so an edit to the file
	is in the next entry. *Decided 2026-12-17.*
- **`parse pull` reads the REPL's input** (§7, [Parsing text](#parsing-text-parse)): the session's
	entries read the engine's `Input`, and the `reqq` REPL gives it the console, so an entry's pull
	takes the next line its user types, as data, not as an entry. *Decided 2026-12-18.*
- **Directives last.** First in an entry, as in a file, `#abutment`, `#checked` and `#culture` (and anywhere in one, `#warn`)
	set the mode for that entry and the ones after it, until an entry sets it again; an entry that
	does not compile sets nothing. A kept procedure is parsed in the `#abutment` and `#checked`
	modes of the entry that defined it, and with the warnings off that were off there, whatever they are now (`Parser.ParseEntry` turns the modes
	at the start of each appended procedure), so turning a mode back does not change what a
	procedure means. The culture is the run's: a kept procedure writes in the culture of the entry
	that calls it.
- **An expression says its value.** An entry's clause that is an expression, or a call with a
	value, is an echo (`NodeKind.Echo`): the REPL says the value as `say` would, each time it runs,
	at the top level and in blocks and branches alike (`do i = 1 to 3; i * i; end` says three
	values), as in Python's REPL. In the body of a procedure or a lambda it is RQ0022, as in a script:
	that code runs when it is called, not as the entry. A script has no such clause (an expression
	alone is RQ0022), so echo takes nothing away. A null value says
	nothing, as Python's REPL says nothing for `None`: a call on a `dynamic` session variable to a
	method with no value gives null, which the binder cannot tell from a value.
- **Errors.** An entry with compile-time errors runs nothing and changes nothing. A run-time error
	ends the entry; what it assigned and defined before the error stays, as in Python. Places are
	in the entry.
- **Continuation** comes from the parser's `IsIncomplete`, built for this: an open block, bracket,
	`/*` comment, raw string or interpolation hole, or a `then` or `else` with nothing after it,
	asks for another line. Any other error is reported when the entry runs. Input that ends inside
	an entry runs it, which reports only what it leaves open: the kept procedures are not appended
	inside an open block.
- **The banner and the prompts go to standard error**, as Python's do, so `reqq > log` keeps only
	what the entries say. The line editor draws on the console only when neither standard input nor
	standard output is redirected; otherwise the REPL reads plain lines. So it does in a terminal without a size (0 lines or
	columns), as a build or a container may make, where the editor fails.
- **The line editor is PrettyPrompt** (a NuGet package, MPL-2.0, in `Reqq.Repl` alone), decided
	2026-12-15: a `Console.ReadLine` replacement with multi-line input, history, and callbacks for
	highlighting, completion and overloads, so slices to come feed it Reqq's lexer and binder
	instead of building an editor. *Rejected:* an editor of our own on `Console.ReadKey`, some 500
	lines whose hard parts (wrapping, wide characters, terminals) PrettyPrompt has solved.
	- **An entry is edited whole.** Enter runs it when `ReqqSession.IsComplete` says it is whole and
		adds a line otherwise; Shift+Enter always adds one. The history recalls whole entries, not
		their lines one by one as Python's does, and is kept between sessions in
		`%LOCALAPPDATA%\.reqq\history` on Windows and `$XDG_STATE_HOME/reqq/history` elsewhere
		(`~/.local/state` when it is not set); PrettyPrompt keeps the last 500. With no such folder
		(an account with no profile) no history is kept, rather than a folder made where `reqq` was
		started.
	- Ctrl+C at the prompt clears the entry; Ctrl+D, or Ctrl+Z on Windows, at an empty prompt ends
		the session. What Ctrl+C does while an entry runs is the host's: PrettyPrompt cancels it and
		keeps its handler for the life of the process, so `ReplEditor` leaves it alone. The `reqq`
		command adds a handler after the editor's: Ctrl+C stops the running entry or `#load`
		(`ReplLoop.CancelEntry`, [Cancellation](#cancellation)), which reports RQ1010 and keeps what
		it assigned, as a run-time error does, and the REPL reads the next entry. A second Ctrl+C, for
		an entry stuck in a .NET call, gives the console back and ends `reqq`.
- **Meta-commands** are lines that start with `#` and a meta-command's name. `Reqq.Repl`'s loop
	runs them; they are not Reqq, so a session (`ReqqSession`) never sees one, and `#abutment` stays
	the language's directive. Their errors are `RQ9001` and up, a range of the REPL's own.
	- `#allow System.IO.File …` grants .NET types or namespaces as the command's `--allow` does, by the same
		names. Whether a REPL may grant at all is its host's to say (`ReplLoop.Allow`): the `reqq`
		command lets its user, who could start it with `--allow` anyway; a host that embeds a REPL
		grants nothing unless it says so. When an entry needs a type, the command's hint names
		`#allow`.
	- `#load path` runs a script in the session: its variables and procedures are the session's
		afterwards, as an entry's are, and so a top-level variable it assigns without a declaration
		is `dynamic`, as an entry's is: a type error a script would report before it runs is a
		run-time error here. Otherwise it is a script: an expression alone is RQ0022, its places name
		its path, its directives are its own (`#abutment` and `#checked` on unless it says
		otherwise) and do not change the session's, and its `exit` ends the script, not the session.
	- `#address name` adds an address environment the host offers (`ReplLoop.Address`), as the
		`reqq` command's `#address shell` adds `shell` (§12, *decided and built 2026-12-20*,
		[#23](https://github.com/MadQ/Reqq/issues/23)). A host that offers none has no
		`#address`: the line goes to the session as Reqq, and `#help` does not list it. A missing
		name, two names, or one the host does not offer is RQ9001. *Why not a grant ID of its own,
		as `#allow`'s RQ9002:* the `reqq` command has one name to offer, so a refused one is a
		meta-command written wrong, as `--address frob` is an option written wrong (RQ9005).
	- `#cd path` goes to a folder, and says which that is; alone it only says it (*decided and built 2026-12-29*).
		- *No grant:* it runs and reads nothing, and its user could have started `reqq` there. One that can't be gone to is RQ9012.
		- *One folder, the process's.* The loop asks for it before each entry (`ReplLoop.Folder`), so an entry's own `SetCurrentDirectory` counts too, and tells the session
			(`ReqqSession.Folder`).
		- *A module stays the one it was:* the session asks for it again with each entry, by its name and the folder it was required in. Asked from the folder
			the user is in now, it would be gone, or silently another of that name.
		- *A script `#load`ed after a `#cd`* is known by its full path, as its `requires` go by that. Before one it is as typed, as ever.
		- *Packages stay the first folder's,* as its `nuget.config` says where those the session has come from.
		- *The code of an `interpret`* may load modules from every folder the user has been in (§9), or a loaded script would lose its own.
		- *Only when the host lets it* (`ReplLoop.ChangeFolder`): the folder is all of a process's, not the REPL's alone.
	- `#help` lists the meta-commands, and the editor's keys when there is an editor.
- **`!git status` runs a command in the platform's shell** (*decided and built 2026-12-29*, [dumb idea 29](dumb-ideas.md)): `cmd /d /s /c` on Windows, `/bin/sh -c`
	elsewhere, once `#address shell` or `--address shell` allows it (RQ9011 before).
	- *Not in a script,* nor in a `#load`: there `address shell` says it in words (§2).
	- *A real shell, unlike `address shell`* (§12): that has none so that a value can't become a command. Here the user typed the whole line, there are no holes, and
		`dir` and pipes are what one types it for. It gives no power that `address shell` hasn't, which can start `sh`.
	- *Ctrl+C is the command's:* the console gives it the key, and `reqq` waits. To kill it would end a Python for the key that stops one line of it. A command that ended by it
		has an exit code that says so (-1073741510 on Windows, 130 elsewhere), which is not said.
	- *The host runs it* (`ReplLoop.Shell`), as with `#address`. One that doesn't has no `!`.
	- *In the editor* such a line is not colored, completed or given its closing brackets, and Enter always runs it.
- **`use` does not last past its entry**, and need not: it states what code needs, and grants
	nothing (.NET interop §1). A granted type is in scope in every entry with or without one.
- **`exit` ends the session**, with its value as the command's exit code; `return` at the top level
	ends only the entry. The end of the input ends the session with 0.
- **Highlighting** colors the entry as it is typed, through PrettyPrompt's highlight callback.
	*Decided and built 2026-12-16.*
	- *From the parser, not the lexer.* `ReqqSession.Classify` parses the entry, as `IsComplete`
		does, and says what each piece is: a keyword, a name, a type, a number, a string, a comment,
		a directive or an operator. A word is a keyword only where the parser read it as one, as
		keywords are not reserved (§3): in `value = 5`, `value` is a name. A name is a type in a
		type's place: after `as`, in `List of int` and `int?`, after `is`, in `use`. Comments are
		not tokens; they are what the gaps between tokens hold besides blanks.
	- *In the hosting API*, because `Reqq.Repl` may reference only `Reqq.Hosting` (§14), and so
		that any host's REPL can color an entry the same way. Offsets are UTF-16 characters, as
		editors count, though the lexer counts UTF-8 bytes.
	- *The terminal's sixteen colors*, so its theme decides how they look, without yellow, which
		a light background washes out. Names and operators keep the text's color.
	- *`NO_COLOR`*, set to anything, turns them off (no-color.org). *Rejected for now:* a
		meta-command for it.
	- *Rejected:* colors from the binder (procedures apart from variables), which would bind the
		entry at every key; a later slice may add them.
- **The groups of a condition have a background** as the entry is typed (*agreed and built 2026-12-24*,
	[idea 12](dumb-ideas.md)): `[1 < a and a < 9] or [b and c]`, each group a shade of the terminal's own.
	- *An `and` that is a side of an `or`,* in a condition as in a pattern, which only the rule that `and` binds tighter shows.
		With one of the words alone, or in brackets, there is nothing to tell apart. The first group of a pattern has what
		is tested in it: `[a is >= 2 and < 10] or [> 22 and < 30]`, as the parser has it.
	- *A group in a group* (`a and f(b and c or d) or e`) is a step further, three at most; to be looked at again once used.
	- *A step is lighter on a dark background and darker on a light one,* a tenth or less of the way, with the hue as it is: more people see a
		change of lightness than one of saturation.
	- *The terminal is asked for its background* (the escape sequence OSC 11), once, at the start, with a question behind it that every terminal
		answers, so the wait ends there and not at a time limit. Windows Terminal answers within hundredths of a second. The console window
		that comes with Windows ignores the question, and shows no groups: a guess could be hard to read.
		What is typed while it waits is kept, and a late answer is still taken. Outside Windows it is asked only where `COLORTERM` says 24-bit color.
	- *In the hosting API* as `ReqqSession.Groups`, for the reason `Classify` is. `NO_COLOR` turns it off too.
	- *Not in the preview pane or the editors:* an editor's grammar can't, as a theme's rules color a text, not what is behind it.
- **An error's ID is a link** to its page at a console (*built 2026-12-25*, [idea 15](dumb-ideas.md)), with the escape sequence OSC 8. A terminal
	that knows no links shows the ID as it is, so nothing is asked first. `NO_COLOR` leaves it: a link is no color. The address is
	`ScriptDiagnostic.HelpLink`, for the editors too, so there is one place to change if the pages move: they are on the site, `https://madq.github.io/Reqq/diagnostics/rq0100/` (*2026-12-27*). A host asks
	for links with `ReplLoop.Links`.
- **Completion after a dot binds the whole entry** (*built 2026-12-25*, [idea 16](dumb-ideas.md)), as an editor's does, and not only what is
	left of the dot: so `xs.Where(.` lists the members of an item. It needs a type, so after
	`xs as dynamic = ["a"]`, where `xs.Where(.Length > 0)` is an error, nothing is listed.
- **Editors** get their colors from a TextMate grammar, `editors/vscode/syntaxes/reqq.tmLanguage.json`, in a small extension for
	Visual Studio Code ([how to install it](../../editors/README.md)). *Decided and built 2026-12-23.*
	- *Patterns, not the parser.* Visual Studio reads the same format, and nothing has to run. The price is a wrong color now and
		then, since a grammar can't know which words are keywords (§3). It takes a word for one only where the word can be one:
		`say` at a clause's start, `value` after `parse`, and none before a `=` or after a `.`.
	- *Compared with the parser by a test,* over every sample and conformance case. What still differs is listed, so it can't grow unseen.
	- **The open script runs in the editor's terminal** (*built 2026-12-25*), from a button, a menu or Ctrl+F5, as `reqq --pause <script>` in the script's folder.
		The terminal has the keyboard, since `reqq` asks there for grants: the editor grants nothing itself. Not a task of the editor's, which it refuses to
		start outside the user's own folder when no folder is open. Visual Studio [does the same](visual-studio.md#running-the-open-script) in a console window.
	- **A language server** says what is wrong in a script as it is typed: `reqq --language-server`, which the extension starts. *Decided and
		built 2026-12-24.*
		- *A project of its own,* `Reqq.LanguageServer`, on the hosting API alone (§14). So any program that embeds Reqq can do what it does:
			`ReqqEngine.Check` compiles without running, and a diagnostic has an end. A check gives the errors of a run, which the conformance suite
			compares for every case.
		- *The protocol is our own code,* on .NET's JSON. The part an editor needs is small, and a library would be bigger than the server.
		- *The whole script again at every change.* It takes milliseconds, and nothing kept from before can be wrong.
		- *A `use` counts as granted,* for the check alone. Nothing runs, so there is nothing to protect, and somebody writing a script wants its
			real errors, not that nobody granted it anything yet. What is used without a `use` is still RQ0133, with the `use` to write. `address shell` and
			`capture` count as there, as a script has no way to ask for them. The server never asks for a grant, saves one or reads the saved ones.
		- *An open module's text wins* over the file's, and a module's errors show at the `requires` that brings them.
		- *Exact colors,* built 2026-12-24: the server says what each word is (the protocol's semantic tokens), and the editor lays that over
			the grammar's colors. The binder notes what a name was bound to, in the same check that finds the errors, so a constant, a
			procedure, a type, a namespace and a member each have a color wherever they are named. `ReqqEngine.Classify` gives them to any host.
			- *Only the words.* The grammar gets strings, comments and numbers right by their looks, which a test shows, and colors the
				escapes in a string, which one color for the whole string would hide.
			- *A keyword keeps the shade the grammar gives it,* so nothing changes color twice as a script opens.
			- *A parameter is a variable:* most themes color the two alike, and a script tells them apart nowhere else.
			- *Not in the REPL,* for the reason under *Highlighting*: its entry would be bound at every key.
		- *Completion,* built 2026-12-24: opens after a dot and as a word is typed, as the editor does for other languages. `ReqqEngine.Complete`
			gives it to any host, and shares its lists with the REPL's (*Completion*, below).
			- *From the binder.* The whole script is compiled with a name in the word's place, and the binder notes what it sees there: the
				variables with a type by then, parameters and exposed ones among them, and the type of what is left of the dot. So a lambda's
				parameter has its members too. The errors of an unfinished script don't matter to it.
			- *Nothing where a new name is written,* such as a procedure's or a parameter's: what is typed there is never in the list.
			- *A `use` is offered every type there is,* as it grants what it names. Elsewhere, only what the script may use.
			- *A `dynamic` value has nothing after its dot.* The REPL knows what it holds; here no value exists yet.
			- *Computed from the text as it was asked for,* and not given up when the user types on, as the editor narrows the list itself.
			- *Enter picks from the list only where that changes the text,* a setting the extension makes for Reqq. Many lines end in a whole word, `end`
				or `do`, and Enter must end the line there.
		- *Hover, go to definition and an outline,* built 2026-12-24. `ReqqEngine.Describe` says what the word at a place means and where it is
			declared, and `ReqqEngine.Outline` what a script declares; any host has them.
			- *A line of Reqq:* a variable with its type, a procedure's or a constant's first line, the overload a call chose, a type's full name.
			- *A variable is declared where it first gets a value,* as the script has no other place for it. What a procedure exposes is declared outside it.
			- *Into modules too,* as the editor has them open. What .NET or the host declares leads nowhere, as there is no script to show.
			- *The outline is the parser's alone:* procedures, those in them, and constants. A script with errors has one too.
			- *Not shown:* keywords, .NET's own documentation, which a program that runs scripts doesn't have at hand, and comments above a
				procedure. A module's name in a `requires` leads nowhere yet.
		- *Help with a call's arguments,* built 2026-12-29: opens at the `(` and the `,` of a call, and marks the argument the caret is in. `ReqqEngine.DescribeCall`
			gives it to any host.
			- *The parser says which call and which argument,* the binder what may be called: it notes that before it looks at the arguments, so a call that is still
				being written has help.
			- *A call without its `)` is closed first,* in a copy of the text, or the lines below would be its arguments, and the procedure it calls would be gone.
			- *The overload marked* is the one the binder chose; while the arguments fit none, the first that has room for them. One the user goes to with the arrow keys
				stays, until the help opens anew.
			- *Not in the lines of a block lambda* that is an argument: the help would stay open over all of them.
			- *Not for* a cast, a `dynamic` value's method, or .NET's own documentation, as in a hover. *Not yet* for an index: most take one argument that is
				plain from the value, and a `[` starts a list too.
		- *Documentation,* agreed 2026-12-30, to be built after 0.3.0 is out: the summary below the signature in completion and in a hover, and in the help with a call the text of the argument too.
			- *From three places:* a procedure's doc comments ([§3](#3-lexical-structure)), a module's included; the XML file beside a library or in a package; and for .NET the XML files of the SDK's
				reference packs. Those are 32 MB, so `reqq` doesn't bring them: without an SDK there is no text.
			- *Looked up for the item that is marked,* not for the whole list. In a trial, finding one member in all 116 of .NET's files took 21 ms as bytes, and reading them all as XML 556 ms.
			- *In two slices:* the hosting API and the editors, then the REPL. There the first sentence shows beside the list as soon as an item is marked, and no more, as the box covers the user's lines.
		- *Find references and rename,* agreed 2026-12-28, in three slices, all built the same day: references in a script and its modules, rename there,
			and the other scripts of the open folder.
			- *What a script declares:* variables, constants, parameters, procedures and labels. Not .NET's names, nor those a host exposes.
			- *The binder notes every word at once* (`NameView`), so all the places of a name take one compile. `ReqqEngine.FindReferences` gives them to any
				host, and the editor marks the other uses of the name at the caret with them.
			- *A call of either is a place of both,* where a `dynamic` variable and a procedure have one name and the run decides.
			- *A rename checks itself,* by compiling the text it makes (`ReqqEngine.Rename`). With another tree, a new error, or a word that means something else, it
				changes nothing and says why. A script that has errors already can be renamed in, as long as there are no new ones: what a call
				with an error is given has the new name too, and a clause that can't be read keeps the old one. A word that named nothing may name what is
				renamed: that puts a slip right.
			- *Some names stay:* `main`, what a call chooses between when it runs (above), and without a folder what a module's users may name, which is its procedures, its
				constants, and those procedures' parameters. A file with nothing but declarations is taken for a module, with a `main` too, as it may be both.
			- *A variable given to an `interpret`* is not renamed, as the code it runs is text. *Rejected:* renaming it anyway, and leaving the text to the user.
			- *A tuple's element keeps its name:* `pair = (total, count)` becomes `(total: sum, count)`. A tuple taken apart at once, as in `(a, b) = (b, a)`, stays
				plain.
			- *The other scripts* are every `.reqq` file in the open folder, but for `bin`, `obj`, `.git`, `node_modules` and linked folders. Without a folder, or for
				a file outside it, a module's names are not renamed, as nobody can say who uses them. References then come from the open scripts.
				- *Each is compiled with its modules, as for a run,* and the places are put together (`ScriptGroup`): a module by itself means nothing, as it may name what
					the script that loads it has. The module is one of the scripts too, since its `main` is bound only there.
				- *Only for a name others can see,* and only the scripts that load its file: a variable is renamed without reading the folder.
				- *Every script that loads a changed file is checked,* also one that doesn't load the name. What is in the way there is a refusal that names the file.
				- *As the editor has them,* where they are open, and else from disk. One that can't be read is a refusal, as it may have the name; so is a folder.
				- *Any host can do it:* `ReqqEngine.Rename` and `FindReferences` take the others as `ScriptFile`s.
			- *The changes are the answer,* never written to a file: the editor makes them, and can undo them. A refusal is an error to the editor, which shows it.
				Visual Studio doesn't (tried 2026-12-28), so there the extension shows the reason in the status bar
				([Visual Studio](visual-studio.md)).
		- *Quick fixes,* agreed and built 2026-12-30: the ones that change the text at the mistake, those that add a line at the top, turning a warning off, and fetching packages
			([packages](packages.md#in-editors)).
			- *Only what is certain.* A fix may not guess: `ToUpper` gets its `()` only if it can be called with nothing, and `x = null` becomes `x is null` only where `x` can be null.
				*Set aside:* the name a misspelled one was meant to be.
			- *The engine makes them* (`ScriptDiagnostic.Fixes`), so any host has them, and only when they are asked for. They are changes for the editor to make, as a rename's are.
			- *All of a kind in the file at once* is a second choice, when there are several, as after a word of the language was renamed.
			- *A line at the top* is a `use` (RQ0133, RQ0225), or the `requires package` for a type of a package that another one needs (RQ0226), with its `use`. It goes below the last of its kind, else above
				the first clause. A comment that starts the file stays first, and one right above the first clause stays with that. While a package or a library of the script's is missing, no `use` of .NET's
				own types is offered: the name may be the package's. Nor for a name that several of .NET's types have, such as `Timer`.
			- *A warning is turned off for its place only,* by a `#warn off` on the line above and a `#warn on` on the line below. `#warn` can't be everywhere, so the text with both is parsed
				first, and they go around the smallest piece of the script that can have them.
		- *The extension runs `reqq` from the `PATH`,* or from the setting `reqq.path`, and only in a folder the user trusts: a folder's own settings
			could name any program. Without `reqq` the grammar's colors stay.
	- *Not from `reqq --register`,* until the extension has proved itself.
	- *On GitHub,* `.reqq` files are colored as Rexx, the closest it knows.
- **Completion** lists what can complete the word before the caret, through PrettyPrompt's
	completion callbacks. *Decided and built 2026-12-16.*
	- *What it lists.* At a word: the session's variables, constants and procedures, then the
		keywords, then the types and namespaces the script may use, each that starts with what is
		typed. After a dot: the members of what is left of it, found by binding that expression as
		an entry of its own with the session's variables (`s.Trim().` lists a string's members); after a
		type, its static members and nested types; after a namespace, what it holds.
	- *Extension methods, since 2026-12-24,* after a value's own members, as they are called: `xs.` lists `Where`. Those whose first
		parameter can take the value; only the call says whether the rest fits. A tuple's elements by their names come first of all. Not after a `dynamic` value, which has none (.NET interop §2).
	- *Types, since 2026-12-24.* Parentheses change nothing: `(Comparer of int).` lists the static members of
		`Comparer of int`, `(Math).` those of `Math`. A generic type without its type arguments, `Dictionary.`,
		lists the types nested in it, as they are written `Dictionary.KeyCollection of (string, int)` (.NET interop §1).
		Where only a type can stand, after `as` and `of` and in a `use`, only types and namespaces are listed: `x as int.`
		has none, and `x as st` no variable `stock`. *Rejected:* `Default` after `Comparer of int.`: picking it could not add the parentheses it
		needs, and the error says how to write it.
	- *`default` only where it fits, since 2026-12-28:* after a value or a dictionary type, where it is the first keyword for a `d`. A name of the script's
		comes before it, as `say name day` joins two values. Where a `select` or a `change` goes on, no name can stand: `when`, `default` and `end` are all
		there is, and nothing was listed there before. The parser decides, given the text with a `default` at the caret, so completion has no
		rules of its own to keep in step.
	- *A `dynamic` session variable* lists the members of the type of the value it holds now, as
		Python's REPL does: `d as dynamic = "hi"`, then `d.` lists a string's. Its static type has none.
	- *Only what the script may use*: no member of a type the host did not grant (RQ0133), no
		namespace without a granted type, and only members a script can reach: no indexers,
		operators, constructors or events.
	- *When it opens*: by itself after a dot and, since 2026-12-28, at the first letter of a word; and on Ctrl+Space or Tab after part of a word. Tab still indents where
		nothing completes the word before the caret (in a string, a comment, a number, or after a blank). *Rejected at first, 2026-12-16,* was the first letter, as the list
		covers the line while the user types words they know. What answers that: it closes when the word is whole and starts no other, Esc closes it for the rest of the
		word, and `#complete off` goes back to the dot.
		- *Enter runs the entry though the list is open,* as the user may not have looked at it: `say to` would otherwise become `say total`. It picks once the user has moved
			in the list with Up or Down. Tab always picks. With `#complete off` Enter picks too, since the user asked for the list.
		- *`#complete on 400ms`, since 2026-12-29,* opens it only after a pause in a word, for who types faster than they read. Not after a dot, which is typed for the list, nor
			for a list that is open. The wait is where the next key is read, which then gives Ctrl+Space: PrettyPrompt draws a letter only after it has decided about the list, so a
			wait there would hold the letter back.
		- *What `#complete` sets is remembered,* on or off and the pause, in a text file of the lines the user would type (`settings`, beside the history), so it can be edited by hand and needs
			no format of its own. A host gives `ReplEditor` a file for it, or none.
		- *The list is asked for again at each letter,* well under a millisecond, so it narrows to what still fits. PrettyPrompt alone keeps the rest below.
	- *A keyword brings its blank, since 2026-12-28:* `d`, Tab gives `default ` in the REPL and both editors. Not one that can end its line (`end`, `do`, `return`):
		Visual Studio Code's list is open while one types, and Enter would put the blank in instead of starting a line. Nor a value or a type (`null`, `dynamic`), nor where a blank follows already. Only Tab and Enter pick it, as a typed blank
		would be a second one. `ScriptCompletion.TakesBlank` tells any host.
	- *A call brings its brackets, since 2026-12-28:* `int.TryPa`, Tab gives `int.TryParse(|)`, with the caret between them, and `xs.ToArr` gives `xs.ToArray()|`, as
		there is nothing to pass. Not where they are there already, after `call`, before an `of`, or for a method that needs one (`OfType`). Nor where the place takes a function,
		`words.Select(int.Parse)`: the binder says so, when every overload that fits takes a delegate there. `ScriptCompletion.TextAt` gives any host the text and the caret.
		An editor gets a snippet, as nothing else in the protocol can place the caret; one without snippets gets the name alone. Visual Studio has none, and its extension places the caret itself.
	- *The REPL closes brackets and quotes, since 2026-12-28,* as the editors do: `(` gives `(|)`, a typed `)` or `"` goes over the one that is there, and Backspace in an
		empty pair takes both. Nothing is remembered: what is a pair is read from the text, so an entry from the history works too, and a `)` that would leave another bracket
		open is put in. Typing both gives what it always did. Enter runs an entry whose closing bracket is still to the right of the caret, and adds a line inside `[|]` or a block.
		In the REPL a typed `(` picks the marked method or procedure; an editor would put a second bracket in.
	- *Tab goes on in a call, since 2026-12-30,* while its help is open: to the end of the string or the argument, then past the comma or the closing bracket. Blanks were what it gave before, in the string
		too, and nobody wants those there. It still completes part of a word first, and still indents at the start of a line. With the help closed by Esc it indents.
	- *Tab on the empty prompt puts the last entry right, since 2026-12-30,* with the fixes the editors have (`ScriptDiagnostic.Fixes`), and a line under the error says which. Tab again brings the next one.
		- *Only for an entry that did not run.* One with a warning has run, and would run twice.
		- *A type that is not granted needs `#allow`,* as a `use` is no grant in a session. Tab brings that line, and the entry again once it is granted. The user still says yes, with Enter.
			Not for a library or a package, whose code can do anything: its `#allow` is typed.
		- *Nothing runs by itself,* and nothing is added to the history but what the user ran.
	- *`{` brings the `$`, since 2026-12-28:* typed in a string that is still empty, `"|"` becomes `$"{|}"`, in the REPL and in the editors (`textDocument/onTypeFormatting`).
		With anything in the string already it is text, which can have a brace of its own, and a `$` would break that.
	- *An unfinished entry is closed before it is bound:* its open brackets and blocks would take in the session's procedures, which are bound below it, and hide them.
	- *Nothing* in a string, a comment or a number (`1.5`).
	- *In the hosting API* (`ReqqSession.Complete`), as `Classify` is.
- *Help with a call's arguments in the REPL,* built 2026-12-29: as the editors have it (*Editors*, above), in PrettyPrompt's overload pane. `ReqqSession.DescribeCall` gives it to
	any host.
	- *What a session adds:* its variables, constants and procedures. An entry's open blocks are closed as well as its brackets, as for completion.
	- *The pane takes no say in which overload it marks:* it opens at its first, and keeps the index. So the REPL gives it the overloads in their order but from another start, so
		that the right one is at that index.
	- *Up and Down are the help's while it is open,* also when there is one overload: the pane has it so. Esc gives them back.
	- *`#complete off` leaves it:* that is for the list. Decided 2026-12-29, for now: if the help gets annoying, it changes.
- Not yet: the members of a
	variable the REPL's entry itself assigns, as only the session's are known before it runs; and colors from the binder
	in the REPL.

## 14. Solution structure

The goal is a layout that stays maintainable as the solution grows large. Dependencies point
one way only; nothing references "upward".

```
Reqq/
├─ Reqq.slnx
├─ global.json                pins the SDK (11.0.101); tests run on Microsoft.Testing.Platform
├─ nuget.config               nuget.org only; feeds configured on the machine are cleared
├─ Directory.Build.props      net11.0, LangVersion=preview, Nullable, warnings-as-errors,
│                             artifacts output in artifacts/
├─ Directory.Build.targets    enforces the reference table below (error REQQ0001)
├─ Directory.Packages.props   central package management
├─ .editorconfig
├─ README.md
├─ AGENTS.md                  working rules for AI agents
├─ docs/                      see §15
├─ src/
│  ├─ Directory.Build.props   InternalsVisibleTo the project's own test project
│  ├─ Reqq.Syntax/            source text, lexer, tokens, parser, syntax tree, diagnostics
│  ├─ Reqq.Semantics/         symbols, type system, binder, bound tree, lowering
│  ├─ Reqq.Runtime/           ReqqValue, call-site caches, built-in functions; used by both tiers
│  ├─ Reqq.Program/           what runs around a script: its threads, `address shell`, exit code, Ctrl+C;
│  │                          used by `reqq` and by the programs it builds
│  ├─ Reqq.Interpreter/       interpreter tier (closures over the bound tree)
│  ├─ Reqq.Emit/              IL tier
│  ├─ Reqq.Hosting/           public embedding API, sandbox policy, address environments, ALCs
│  ├─ Reqq.Repl/              line editor, highlighting, completion (library)
│  ├─ Reqq.LanguageServer/    checks scripts for editors, over the Language Server Protocol (library)
│  ├─ Reqq.Packages/          fetches NuGet packages for `ReqqEngine.Packages`: a library of its own, for hosts that want it
│  ├─ Reqq.Packages.Fetcher/  `reqq-fetch`, which Reqq.Packages starts: the only process with NuGet's code in it
│  ├─ Reqq.Cli/               `reqq` executable / dotnet tool: run scripts, start the REPL or the server
│  ├─ Reqq.Sdk/               the MSBuild SDK for `.rqproj` projects: a package with `reqq` in it, no code of its own
│  ├─ Reqq.Preview/           Explorer's preview pane: a COM class in native code (Windows)
│  └─ Reqq.Generators/        source generators (syntax nodes, keyword tables); netstandard2.0
├─ tests/
│  ├─ Directory.Build.props   TUnit test executables
│  ├─ Reqq.<Project>.Tests/   one per src project (Generators has none yet); Cli's runs the
│  │                          built `reqq` as a process
│  └─ Reqq.Conformance/       cases/: .reqq programs + expected output, run on BOTH tiers
├─ bench/
│  └─ Reqq.Benchmarks/        BenchmarkDotNet
├─ site/                      the documentation site, made of docs/ (Node.js, not in the solution)
├─ samples/                   example scripts and an example host
├─ resources/                 the logo and the icons made from it
└─ editors/                   the grammar, and the extensions for Visual Studio Code and Visual Studio
```

Project references (each project may only reference those listed; `Directory.Build.targets`
fails the build otherwise). Generators are referenced as analyzers only, never as assemblies:

| Project | References |
|---|---|
| Syntax | (Generators) |
| Runtime | (Generators) |
| Semantics | Syntax, Runtime, (Generators) |
| Program | Runtime |
| Interpreter | Semantics, Runtime |
| Emit | Semantics, Runtime, Program |
| Hosting | Interpreter, Emit, Program |
| Repl | Hosting |
| LanguageServer | Hosting |
| Packages.Fetcher | |
| Packages | Hosting, (Packages.Fetcher) |
| Cli | Repl, LanguageServer, Packages |
| Sdk | Cli |
| Preview | Syntax |

Packages does not refer to Packages.Fetcher's assembly: it has the program's files in a folder `nuget` beside it, and starts it.

Rules:

- `AllowUnsafeBlocks` is enabled per project, only where needed (expected: Syntax, Runtime, Preview).
- `InternalsVisibleTo` only for a project's own test project.
- Every public API in `Reqq.Hosting` has XML docs; missing docs are an error there.
- Generators target `netstandard2.0` (a Roslyn requirement); everything else targets
	`net11.0` with `LangVersion=preview`. When a .NET 12 preview SDK is installed, the TFM and
	`global.json` move to it.
- The generators' `Microsoft.CodeAnalysis.CSharp` package must not be newer than the compiler
	in the pinned SDK, or the generator does not load.
- Tests use TUnit on Microsoft.Testing.Platform; benchmarks use BenchmarkDotNet.

### Packages

Four projects are NuGet packages, all with one version and published together:

- **`Reqq.Hosting`** has every assembly up to Hosting in it: Syntax, Semantics, Runtime, Program, Interpreter and Emit too. A package for each would make their names and
	their types something others may depend on, and only Hosting's API is meant for that. A host compiles against Hosting and Runtime, whose exceptions
	are in Hosting's API; the others are there to run, and the compiler doesn't see them. A parser as a package of its own can still be split off, if someone needs one.
- **`Reqq.Packages`** needs `Reqq.Hosting`, and brings `reqq-fetch`.
- **`Reqq.Cli`** is the `reqq` command as a .NET tool, and **`Reqq.Sdk`** has it inside.

**The extensions for the editors have that version too** (2026-12-28), changed or not. *Why:* one number says what belongs together, and nobody has to look up which
extension goes with which `reqq`. They had their own before, up to 0.8.1, and went down to 0.2.0, as they were in no marketplace yet. A test compares every place that names the version.

The version has no `-preview`: below 1.0 a version promises nothing already, and a preview's would have to be asked for by everyone who installs it. The
symbols go to nuget.org beside the packages, with links to the source on GitHub.

They are published by a workflow on GitHub ([release.yml](../../.github/workflows/release.yml)) that the owner starts by hand. It builds, tests and packs, and publishes only when its box is
ticked. nuget.org trusts that workflow of this repository (*trusted publishing*), so there is no key to keep, or to lose.

The GitHub release that the workflow makes has files too: the extensions for both editors, and `reqq` for Windows, Linux and macOS, on x64 and Arm, for a machine with only the .NET runtime. They
bring no runtime along, which would make them 43 MB each and not 5, and are not signed. *Rejected:* the packages on GitHub Packages as well, which wants an access token even for
a public one.

## 15. Documentation

Documentation is maintained from the start, in the repository, as Markdown.

```
docs/
├─ README.md          map of the documentation
├─ design/            why: design notes and decisions (this file, numeric model, …)
├─ language/          what: the language reference (normative)
├─ guide/             how: tutorials and walkthroughs
├─ hosting/           embedding API guide
├─ api/               API reference, made from the XML comments
├─ repl/              REPL usage and meta-commands
└─ diagnostics/       one page per diagnostic ID (RQ0001, …)
```

- **Design notes say why; the reference says what.** A decision lands in `design/` first and
	is reflected in `language/` once implemented.
- **Every diagnostic has a page**, like the C# compiler's error docs.
- **Code samples in the docs are tested**, so examples cannot rot: the conformance runner runs
	those of `language/`, the README and the run-time diagnostics on every tier, and the Syntax and
	Semantics tests parse and bind the other diagnostic pages'. The design notes' are not, as they
	are often proposals, not built yet.
- **A site and guides are planned:** the [documentation plan](documentation-plan.md).
- **The API reference is made from the XML comments** by a test, `The_API_reference_is_what_the_comments_say`, which fails when they
	have changed since (*built 2026-12-24*; the plan says why not DocFX).

## 16. Open questions

- **The spread's spelling** (§4, *Array literals*): `[..xs, 4]` is C#'s, a symbol where principle 1
	asks for a word. Kept for now (2026-12-21), to be investigated further: is there a word that
	reads as well (`over`, `all`, `each`), and would both be allowed?

Open questions elsewhere:

- Numeric: see the [numeric model](numeric-model.md#8-open-questions).
- .NET interop: see [.NET interop](dotnet-interop.md#4-open-questions).
- Ideas not yet promoted to decisions: see [dumb ideas](dumb-ideas.md).
- Work decided but not built: the [GitHub issues](https://github.com/MadQ/Reqq/issues).

## Change log

- 2026-12-08: first draft, capturing the initial design conversation.
- 2026-12-08: inferred untyped locals, `#checked`, `#culture`, `is null`; added the dumb ideas list.
- 2026-12-08: §14 updated for the scaffolded solution (net11.0, TUnit, nuget.config, artifacts
	output, the enforced reference table).
- 2026-12-08: §3 settled by the lexer: strings and chars exactly as in C# (`"…"` strings with
	C# escapes, `'c'` chars; Rexx's `'…'` strings and `'a'c` dropped), `//` comments, nesting
	block comments, `///`/`---` doc comments, Unicode identifiers, hex/binary string grouping.
	Samples switched to double quotes.
- 2026-12-08: `char` literals match C# for characters above U+FFFF (too many characters); no
	`Rune` literal. Closes that open question.
- 2026-12-08: §4 declaration syntax decided: `name as Type [= value]`, no introducer keyword,
	one declaration per clause, redeclaring in the same scope is an error, constants deferred.
	`as` is provisional. Closes that open question; shadowing and constants are new ones.
- 2026-12-08: §7 procedures and scope decided: `procedure name(params) [as Type] [expose …]`
	blocks, hoisted; parameters in the header; inferred return type; one scope per procedure
	(answers shadowing); top-level variables only through `expose`; call clauses allowed;
	`call` kept for Rexx-style calls. §8 updated for call clauses.
- 2026-12-08: §7 `return foo()` allowed for a void call in a procedure that returns nothing
	(dumb idea 3, adopted without a discard form).
- 2026-12-08: §7 errors decided: `catch [name] [as Type] [when …]` and `finally` on a plain
	`do … end`, catch variable scoped to its clause, `raise` / bare `raise` to rethrow, Rexx's
	`signal on` dropped. `try … end`, failed `address` commands, object construction and
	`using` are open.
- 2026-12-08: the parser (reference: `docs/language/syntax.md`): §6 clause-separating words end
	expressions; §10 block lambdas inside brackets end clauses at line starts; §11 the syntax tree
	is a postorder node array. `catch`, `finally` and `raise` are keywords. `parse`, `arg` and
	`pull` report "not supported yet" until parse templates are designed.
- 2026-12-08: binder, slice 1: §3 hex, binary and `u8` strings are `byte[]` (closes that open
	question); §7 a parameter needs a type or a default, return types are inferred from the
	first `return` and a cycle is an error, `expose` shares storage. Binder diagnostics are
	RQ0100–RQ0128. New open questions: array type syntax, `select` with no match, the
	`#checked`/`#culture` directives.
- 2026-12-09: §7 a `select` with no matching `when` and no `otherwise` raises a run-time error
	(Rexx, C#'s `switch` expression); an empty `otherwise` does nothing on purpose. Closes that
	open question.
- 2026-12-09: interpreter, slice 1: §7 run-time errors (.NET exceptions stay .NET exceptions;
	Reqq's own are `ReqqException`, IDs from RQ1000); §11 `ReqqValue` slots and control flow as a
	status; §12 the first hosting API (`ReqqEngine`, `RunResult`, `Tier`, `Culture`). The
	conformance case format is in `tests/Reqq.Conformance/cases/README.md`. New open question:
	the script location of a .NET exception ([#1](https://github.com/MadQ/Reqq/issues/1)).
- 2026-12-09: IL tier, slice 1: §11 typed code compiles to typed IL in one `ReqqScript` class
	per program, in a collectible load context per run; `dynamic` values stay `ReqqValue`s with
	the runtime's operations; the place of a run-time error comes from a per-method statement
	number; a loop's repeated test is the loop's statement on both tiers (the interpreter used
	to blame the body's last statement); no IL tier under Native AOT. §12 `ExecutionTier.Compiled`.
	`a otherwise b` on a `dynamic` left side now converts `b` to `dynamic`, as C#'s `??` does,
	so a boxed value on the right becomes the primitive a dynamic operator can use.
- 2026-12-09: §7 at most 1,000 nested calls on every tier, RQ1003 past it (the tiers used to fail
	at depths some 35 times apart, with the host thread's stack). §12 `Run` runs a script on
	its own 16 MB thread and keeps its last 16 programs. §11 error places by exception filter;
	checked arithmetic carried on the bound nodes.
- 2026-12-09: §11, §12 a compiled script stays loaded while the engine keeps its program, and
	each run is a new instance; it used to be loaded, JIT-compiled and unloaded around every run,
	about 0.9 ms a run ([#3](https://github.com/MadQ/Reqq/issues/3)). Tiering (start on the
	interpreter, compile hot code) is the direction, for later; its questions are in §16.
- 2026-12-09: §12 script threads are reused across runs and engines, unbounded, ending after 30
	seconds idle; a run carries its caller's execution context. Starting one per run cost about
	0.75 ms ([#4](https://github.com/MadQ/Reqq/issues/4)).
- 2026-12-10: §11 the interpreter compiles the bound tree into closures once per program,
	typed for numeric and `bool` work, with procedure frames on one stack per run; it walked the
	tree and decided every node's operation on every evaluation. About 7.5 times faster on typed
	arithmetic, 3 times on calls, a third of the stack per call ([#2](https://github.com/MadQ/Reqq/issues/2)).
- 2026-12-10: .NET interop gets its own note, [dotnet-interop.md](dotnet-interop.md). Calling a
	type makes an object (closes that open question in §16); what the host grants is in scope by
	simple name; with no grants a script gets a safe core of .NET (§12).
- 2026-12-11: §16 lists whether `end while`/`end until` may follow a loop with a header, found
	while testing `do over` collections (interop slice 2a).
- 2026-12-11: §5's absence reads implemented (interop slice 2b): a null string's methods and
	comparisons read it as `""`; `Count`, `Length`, indexers and array elements of a null
	collection give `0` or the element default. Decided along the way: only `Count` and `Length`
	read as empty (`IsEmpty` would read `false`); an index on a null collection is not evaluated;
	the error row's wording is RQ1004's. §16 lists "declared sequences start empty" (§4) and "a
	missing key reads as the default" (§2) as open, neither being implemented. `List? of T` (§4)
	now binds; it gave an error type without a diagnostic, so its members crashed both tiers.

	**Breaking:** `s = ""` is true for a null `s`, and `s < "a"` compares it as `""`; before,
	`=` compared with `string.Equals`, so a null string equaled nothing but another null.
- 2026-12-11: slice 2b review: a comparison with a `dynamic` operand reads a null as `""` against
	a run-time string too (§5), and a declared string against a `dynamic` reads as `""` in the
	binder when ordered, so `s = d` and `s < n` agree with `s = t` and `s < t`, while `s = d` with `d`
	holding `5` stays false. §16 asks whether §5 reaches a
	string method's arguments.
- 2026-12-11: a member of a null `dynamic` value is RQ1004, `Count` and `Length` included (§5):
	a null has no run-time type to say it is a collection (interop slice 3a).
- 2026-12-11: §10 lambdas are .NET delegates, target-typed or `Func`/`Action` when typed; an untyped
	parameter with nothing to type it is an error, so the `logIt` sample types its parameter (interop
	slice 4a).
- 2026-12-12: §5 the extension-method row is implemented: a null sequence receiver reads as empty
	where the `this` parameter is `IEnumerable` or `IEnumerable<T>`; a `dynamic` receiver finds no
	extension method (RQ1005) (interop slice 4b).
- 2026-12-12: §5 an extension method whose `this` parameter is an array reads a null receiver as
	empty too (`Enumerable.Reverse` has an array overload) (interop slice 4b).
- 2026-12-13: resource disposal and async leave the open questions: `using` is a `do using r = expr`
	header, and `await` blocks the script for now (interop slice 4d, §3 of the interop note).
- 2026-12-13: §7 *Resources: `do using`* is implemented (interop slice 4d2): the variable lives
	in its block and is read-only there, an exception to one scope per procedure, as the catch
	variable will be (*Scope*).
- 2026-12-13: §7 *Procedures*: procedures take named arguments, by C#'s rules (interop slice 4d3).
- 2026-12-14: `await` is a keyword, a prefix operator at the precedence of `not` that blocks the
	script until a task is done (interop slice 4d4, §2 *Awaiting* of the interop note). Like every
	keyword it is not reserved: where no value follows it, it is a name.
- 2026-12-14: §7 errors, planned for building. Decided: `catch` and `finally` go on a `try … end`
	block, not on `do` (closes that open question); `raise` takes exceptions only; a `do using`
	inside a `try` is disposed before its `catch` runs, as in C#. Following C#: the catch type
	must be an exception type, a `catch` an earlier one covers is an error, a bare `raise` only
	inside a `catch` (not in a lambda or `finally` there). A `catch` never catches `exit`, and
	sees a Reqq error that .NET wrapped as the `ReqqException` it is, as the host does. The
	safe core gains the common exception types ([.NET interop §1](dotnet-interop.md#what-a-script-may-use-by-default-a-safe-core)).
	New open question: catching the host's cancellation.
- 2026-12-14: §7 errors built, on both tiers. An `exit` in a `when` counts as false, as an error
	there does. New open question: `catch as Type` without a name, which reads as a declaration
	today.

	**Breaking:** `do … catch … end` no longer parses; it is `try … catch … end`.
- 2026-12-14: §7 errors review. An `exit` in a `finally` ends the script with its value on both
	tiers, at the top level too, and drops an error the `finally` was running for, as C# drops an
	exception a `finally` replaces.
- 2026-12-14: §12 the `reqq` command planned: an integer `exit` value is the exit code, another
	value is written out with code 0, errors are code 1; diagnostics on standard error in the
	compilers' `path(line,column)` form; safe core plus `--allow`; script arguments refused until a
	script can read them (new open question, §16). The hosting API gives each diagnostic its place.
- 2026-12-14: §12 the `reqq` command built (reference: `docs/language/command.md`), with
	`--tier`, `--allow` and `-` for standard input. `RunResult.Diagnostics` holds
	`ScriptDiagnostic`s: ID, severity (the hosting API's own `ScriptSeverity`, not the compiler's),
	message, path, and line and column counted from 1, the column in UTF-16 characters.
	`ReqqException.Description` is its message without the ID and place. Open questions on the
	encoding of script output and on IDs for the command's own errors (§16).

	**Breaking:** `RunResult.Diagnostics` was a list of the compiler's `Diagnostic`, with spans in
	UTF-8 bytes.
- 2026-12-14: §7 decided ([#1](https://github.com/MadQ/Reqq/issues/1), §16 question closed): a
	.NET exception thrown by a script keeps its type and gets its place in `Exception.Data`;
	hosts read the place of any run-time error with `ScriptPlace.Of`; an error keeps the first
	place it was given, re-raised or not.
- 2026-12-14: §7 built: both tiers place every run-time error in the filters that placed Reqq's
	own, and the conformance suite checks that every error a case ends with has a place the tiers
	agree on. `reqq` shows a .NET exception's place. The interpreter now gives a call's statement
	back however the call ends, so an exception .NET code throws after a lambda failed (List.Sort's
	wrapper) is placed at the caller, as on the IL tier. A script cannot make up a place: the
	value in `Exception.Data` is one only the runtime makes, tied to its exception.
- 2026-12-14: §7, [#7](https://github.com/MadQ/Reqq/issues/7): a run unwraps only its own Reqq
	errors. A Reqq error records the run it was thrown in, so another script's error that a host
	method caught and wrapped stays inside the host's exception, for the run and for `catch`.
	A host's own wrapper around an error of the same script's lambda is still unwrapped.
- 2026-12-14: #7 review: the run an error belongs to is the last it went through as itself, not
	the first, so another script's error a host lets through is unwrapped from a lambda like any
	other; RQ1003 from a lambda's own call is tagged with its run on the IL tier (it is counted
	before the lambda's filter) and placed where the exception around it was, as the interpreter
	places it. A lambda kept past its run is the one way its `exit` leaves the run.
- 2026-12-14: §11 decided and built ([#11](https://github.com/MadQ/Reqq/issues/11)): the binder
	clears a statement's hidden variables when it is done, and a loop or `try` those of the
	statements inside it, rather than each tier tracking liveness. Before, an awaited task and its
	result, among others, stayed reachable until the procedure returned, or for the whole run at
	the top level.
- 2026-12-14: §11 built ([#13](https://github.com/MadQ/Reqq/issues/13)): the IL tier clears its
	own hidden locals, its pooled temporaries included, after the statement that used them, by the
	binder's rule. Before, a `do over` collection or a struct copied for a call stayed reachable
	until the method returned. #13 review: one `HiddenClearing` rule for both, and a loop no longer
	clears again what every way out of an inner statement already cleared.
- 2026-12-15: §12 decided ([#2](https://github.com/MadQ/Reqq/issues/2)): the script thread keeps
	its 16 MB stack, with the reason: a reservation that commits only what a run touches, ten times
	the 1,000 calls of the deepest kinds measured. §7's stack figures updated (the interpreter some
	0.4 to 1.4 KB a call, from 2.4 KB of the tree walker). A test runs each kind to the limit on a
	quarter of the stack. Found on the way: a `catch` that raises again around a deep recursion can
	overflow a small stack ([#14](https://github.com/MadQ/Reqq/issues/14)).
- 2026-12-15: §7, a `catch` body runs after the .NET handler, on both tiers
	([#14](https://github.com/MadQ/Reqq/issues/14)): run in it, a `catch` that raised again at
	every level of a recursion took some 8.5 KB of stack a level and could end the process on a
	small stack; now it takes none. Nothing a script sees changes. §12's headroom no longer counts
	on it, and a test measures the stack while an error unwinds.
- 2026-12-15: §7, a lambda kept past its run ([#12](https://github.com/MadQ/Reqq/issues/12)):
	its `exit` ends its own run, not the run that called it, and is the new RQ1008 once its run
	has ended; RQ1003 for a lambda's call is counted before its filter in the interpreter too, so
	both tiers place it alike. Breaking: a kept lambda's `exit` no longer ends the calling script.
	Open (§16): an `exit` from a run that is going but not waiting on the call.
- 2026-12-15: §7, `parse` decided (*Parsing text*), answering two open questions: Rexx's
	classic templates (words, `.`, literal, variable and positional patterns, `upper`, `lower`,
	`caseless`) over `parse var`, `parse value … with` and `parse arg`; targets are strings only
	(typed targets became dumb idea 6); `parse arg` parses the arguments joined, or each with its
	own template when the templates are separated by commas; Rexx's `arg` and `pull` short forms
	are dropped, with an error that points to `parse arg`. New open question: the culture of
	`upper` and `lower`. Built in slices, `parse pull` last.
- 2026-12-15: §7, `parse` slice 1 built (reference: `docs/language/parsing.md`): `parse var` and
	`parse value … with` with every template form, on both tiers. The binder lowers a template to
	calls on `TemplateCursor` (`Reqq.Runtime`), so the tiers share it. `caseless`, `lower`,
	`upper`, `value`, `var` and `with` are keywords (not reserved). New diagnostics: RQ0036 (`arg`
	or `pull` alone), RQ0037 (a member as a target), RQ0038 (a comma outside `parse arg`), RQ0174
	(a target that is not a string). `parse value with` parses `""`. `upper` and `lower` use the
	invariant culture, as proposed in §16, until that question is settled. `parse arg` and `parse
	pull` still report RQ0030.
- 2026-12-15: §7 and §12, `parse` slice 2 built: `parse arg`, joined for one template and one
	argument per template when they are separated by commas, on both tiers and in procedures and
	lambdas. Public API: `ReqqEngine.Run(source, path, arguments)`; the arguments are copied when
	the run starts, a null list is none and a null argument reads as `""`. The `reqq` command passes
	everything after the script's path to the script (breaking: such arguments were refused).
	Only `parse pull` still reports RQ0030.
- 2026-12-15: §8, `address` decided, answering the open question of a failed command: a
	command is an expression whose value is what the environment's handler returned (Rexx's `rc`
	and `result` are dropped); a failure is an exception the handler throws; a command is a string
	literal or an interpolated string, nothing glued together; the handler gets a
	`FormattableString`; environments are registered by the host and checked at compile time.
	Rexx's `address env` alone and `address value` are dropped. New open questions: asynchronous
	handlers, and environments of the `reqq` command.
- 2026-12-15: §8, `address` built, on both tiers: `ReqqEngine.Address` (both overloads), commands
	as clauses, as expressions (taking the rest of the expression) and in `do address` blocks,
	lambdas included. New diagnostics RQ0039 (`address env` alone), RQ0175 (environment not
	registered, once for a `do address` block) and RQ0176 (command not a literal or interpolated
	string). A result of a type the script may not use is seen as its nearest granted base class.
	RQ0030 no longer covers `address`.
- 2026-12-15: §12, the `reqq` command ends a missing grant's errors with the `--allow` options that
	grant it; `use` states a script's needs ([.NET interop §1](dotnet-interop.md#stating-what-a-script-needs-use)).
- 2026-12-15: §9, `interpret` decided: the interpreter runs interpreted code on both tiers; `exit`
	ends the run and `return` the code; on by default (`ReqqEngine.AllowInterpret`); the code sees
	only its listed variables and its own procedures. Representation, errors and caching proposed.
- 2026-12-15: §9 slice 1 built: `interpret code` with no list, on both tiers through the runtime's
	`InterpretCode` hook; the code shares the script's run (`ScriptRun`); RQ1009 for code that does
	not compile, RQ0178 where the host turned it off; each `interpret` counts as a call; the engine
	caches interpreted code apart from scripts. §12: `AllowInterpret`.
- 2026-12-15: §9, after review: RQ1009 carries the code's missing grants (`ReqqException.MissingGrants`,
	and `reqq`'s `--allow` line); the engine's caches drop programs of an older scope; a `dynamic`
	code value is accepted and checked when the `interpret` runs.
- 2026-12-15: §9 slice 2 built: `interpret`'s `expose` and `using` lists, either or both; listed
	variables live in cells the code shares (`VariableCell` in the runtime; the IL tier's boxes are
	`VariableCell<T>` instead of `StrongBox<T>`; a listed top-level variable's cell is in its slot or
	field); the cache keys interpreted code by its list too. RQ0179 for assigning a `using`
	variable, RQ0180 for a name listed twice.
- 2026-12-15: §9 slice 2, after review: a struct the code changes in place through a listed
	variable keeps the change on both tiers (the interpreter stores the box back into an IL cell);
	`expose` of a variable that may not be assigned there is RQ0181 of its own (was RQ0162, or
	RQ0179 for a `using` variable given on).
- 2026-12-15: §13 slice 1 built: `ReqqSession` runs entries on the interpreter, with the session's
	variables in cells (`dynamic` unless declared; declaring one again replaces it); procedures kept
	as text and bound again with each entry; an expression entry says its value (`NodeKind.Echo`,
	nothing for null); compile errors change nothing, a run-time error keeps what came before it;
	`exit` ends the session. §4 and §12 follow: declared REPL variables keep their type, and `reqq`
	with no script starts the REPL at a console or runs piped input as a script.
- 2026-12-15: §13 slice 1, after review: `#abutment` lasts past its entry, and a kept procedure keeps
	the mode it was defined in; errors in a kept procedure are placed in it (`<procedure q>(2,5)`);
	echo works in an entry's blocks and branches, not in procedure or lambda bodies; input that ends
	inside an entry reports only what it leaves open; banner and prompts go to standard error.
- 2026-12-15: §13 slice 2 decided: PrettyPrompt as the line editor, entries edited and recalled
	whole, history kept between sessions; meta-commands `#allow`, `#load` and `#help` run by the
	REPL's loop, with errors from RQ9001; `use` does not last past its entry, as it grants nothing.
- 2026-12-15: §13 review: Ctrl+C while an entry runs is the host's to decide (the `reqq` command
	ends itself, after giving the console back), not `ReplEditor`'s; no history without a profile
	folder; `#load`'s undeclared variables are `dynamic`, as an entry's; `#help` lists keys only
	with an editor.
- 2026-12-15: §7 Cancellation decided and built: a host's `CancellationToken` stops a run at its
	next loop pass, `jump`, call or `interpret` with `ReqqCanceledException` (RQ1010), which no
	`catch` catches; `reqq` exits with 130 on Ctrl+C, and the REPL's Ctrl+C stops the entry alone.
	A REPL session's entries share what stops them, so a lambda an earlier entry made is stopped too.
	Review: `exit` checks too, so an `exit` in a `finally` cannot hide the cancellation; a nested run's
	cancellation is catchable by the script that ran it; the check is one load (the tiers keep the
	run's `RunCancellation` in a field), and a run without a token allocates nothing for it. §16: a
	new question on another run's lambda.
	§16: the question of catching the host's cancellation is answered; new questions on kept lambdas
	and `await`.
- 2026-12-15: the absence questions decided (§2 principle 4, §4, §5): declared sequences start
	empty, made by constructor, as an empty array, by an interface's obvious class or the type's
	`Empty`, else null; `T?` keeps null. A missing key reads as the default only on a dictionary
	made with `default v` (§4, *Stems*); every other dictionary keeps C#'s indexer. A string passed
	to a method stays exact. §16: the three questions answered; `grid[x, y]` for a tuple key asked.
	Declared sequences starting empty is implemented, and so is `Dictionary of (K, V) default v`,
	as `Reqq.Runtime.DefaultDictionary` (in the safe core), with RQ0182 and RQ0183. Review: a type
	with no empty value starts as null rather than an error; `Dictionary?` before `default` is
	RQ0182; `default` takes one operand; §12 says a granted collection's constructor runs at a
	declaration.

	**Breaking:** a declared sequence with no value is no longer null.

- 2026-12-15: §4 type syntax decided: tuple types `(int, string)`, where a list after `of` is
	counted against the type's parameters (`List of (int, int)` is a list of pairs); array types
	`array of T`, made with a length (`array of int(5)`); tuple values `(1, "a")`; `grid[x, y]` is
	`grid[(x, y)]` on an indexer that takes one tuple. §16: the tuple-key and array-syntax questions
	answered; tuple names, deconstruction, multi-dimensional arrays and array literals asked.
	Tuple and array types are implemented, and messages name them as Reqq writes them. An array is
	made through the constructor .NET gives every array type, so neither tier needed a new node.
	The count rule after `of` looks at simple names only. Tuple values and
	`grid[x, y]` are implemented on both tiers and in the run-time binder. §16: conversions
	between tuple types asked.

- 2026-12-15: review of the type syntax: one type in parentheses groups it (`(int)` is an `int`);
	`grid[x, y]` chooses among several tuple indexers by overload resolution, typed and dynamic; a
	generic method's type arguments follow the count rule (`Enumerable.Empty of (int, int)()`);
	run-time messages name arrays and tuples as the binder does. §4: a `dynamic` tuple element is
	`object`. §16: what a `dynamic` element should be asked.
- 2026-12-16: tuples, part 2, decided (§4): deconstruction `(a, b) = t` with `.` to throw an element
	away, from a tuple, a type's own `Deconstruct` method or a `dynamic` value, and in
	`do (key, value) over`; a tuple-typed expression converts to another tuple type element by
	element, ranked as C# ranks it; `=` and `<>` compare tuples element by element, `dynamic` ones
	too; element names `(x as int, y as int)`, `(x: 1, y: 2)`, names inferred from variables and read
	from .NET members, never part of a type's identity; a `dynamic` element reads as `dynamic`.
	Names on a generic type's arguments (`List of (x as int, y as int)`) and typed deconstruction
	targets stay in §16. Deconstruction built, on both tiers: RQ0184, RQ0185, RQ0187 and RQ1011 are
	new.
- 2026-12-16: tuple conversions and `=` built (§4): a tuple-typed expression converts to another
	tuple type element by element (`ConversionKind.ImplicitTuple`, lowered by the binder), overload
	resolution ranks tuple targets, and `=`/`<>` compare tuples element by element, static and
	`dynamic`. §16 adds the conversion between nullable tuple types, which C# lifts.
- 2026-12-16: tuple element names and `dynamic` elements built (§4): `(x as int, y as int)`,
	`(x: 1, y: 2)`, names taken from variables and members and from .NET's
	`TupleElementNamesAttribute`, `ItemN` past the seventh element, and a `dynamic` element that
	reads as `dynamic`. A tuple type with names or a `dynamic` element is a type symbol of its own,
	equal (`==`) to the one of its .NET type. RQ0186 is new; names on a type argument are RQ0030
	and stay in §16 with the nullable tuple type and `DynamicAttribute`.
- 2026-12-16: review fixes for tuples part 2 (§4): an element of an element, and one past the
	seventh, is written in place (`n.outer.a = 5`, `t.Item9 = 90`); so is any value-type field of a
	variable or of a reference, `obj.point.X = 1`, which was RQ0138. `+=` on a `dynamic` element reads
	it as `dynamic`. `(x: 1)` is RQ0186, as `(x as int)` is. A `do (key, value) over` loop is named
	only by a label (Labels).
- 2026-12-16: array literals decided and built (§4): `[2, 3, 5]`, an array of its elements' common
	type, or of a declared array type's element type, element by element, as C# converts a
	collection expression; overload resolution ranks collection targets by their element types.
	Principle 1 (§2) lists `[ ]` for array literals. RQ0188 and RQ0189 are new. §16: other
	collection types as targets, a spread, an array of `dynamic`, and whether a blank before `[`
	should start a literal.
- 2026-12-16: array literals for other collection types (§4): an array for the read-only
	interfaces, a `List of T` for `ICollection of T` and `IList of T`, the collection builder for
	`ImmutableArray of T`, and construction plus `Add` for a class such as `List of T` or
	`HashSet of T`. §16 loses "other collection types" and gains the span-only builder and a
	dictionary literal.
- 2026-12-16: array literals, review fixes (§4): a nullable struct collection type
	(`ImmutableArray? of int`) takes a literal; two equally good `Add` methods make a type no
	target (RQ0102); a literal's own array type no longer breaks a tie between collection
	overloads, so `array of int` against `List of int` is ambiguous for `[1]` as for `[]`.
- 2026-12-16: the `#checked` and `#culture` directives decided ([numeric model §6](numeric-model.md#6-overflow-division-and-formatting));
	§16 loses their entry. An unknown directive, ignored until now, is RQ0041: Reqq's are
	`#abutment`, `#checked` and `#culture`. §9 (`interpret`) and §13 (directives last in the REPL)
	cover all three.
- 2026-12-16: §3 review of the directives: only a comment may follow a directive's setting or
	name (RQ0032, RQ0190), where the rest of the line was ignored.
- 2026-12-16: §4 constants decided and built: `constant Name [as Type] = value`, values known
	when the script compiles, folded at each use, seen by every procedure without `expose` (§7);
	`interpret` gives one with `using` (§9) and the REPL keeps them (§13). New diagnostics RQ0042,
	RQ0191, RQ0192, RQ0193. §16 loses the question and gains read-only variables of any value.
	`constant` becomes a keyword, by position only.
- 2026-12-16: constants after review: a block lambda's constants are its own (§4); in the REPL a
	constant sees those kept from earlier entries, wherever their text is placed, and replacing one
	with a variable needs the kept procedures that use it defined again (§13).
- 2026-12-16: typed deconstruction targets decided and built (§4): `(n as long, s) = t` declares
	`n`, converting its element implicitly; RQ0194 for `name as Type` in other parentheses. §16 loses
	the item.
- 2026-12-16: typed `parse` targets decided and built (§7): `count as int` reads its word by the
	type's parser in the run's culture; no word left is RQ1012, or null for `int?`; a word the type
	cannot read is RQ1012; RQ0195 for a type that cannot read one. Breaking: `as` after a target
	name is the keyword. In any type, a `.` with a blank before it ends the type.
- 2026-12-16: typed targets after review: a nullable reference type takes null when no word is
	left (§7); the type dot rule written into §4; enums as typed `parse` targets added to §16.
- 2026-12-16: `parse` finished but for `parse pull` (§7): an enum is a typed target, read by a
	member's name only, its case matched unless the parse is `caseless`; `upper` and `lower` keep the
	invariant culture (both §16 questions closed).
- 2026-12-16: after review, an enum target refuses a word that starts with white space (`"\n3"`)
	and ignores white space after a name (§7); §16 asks whether a number's word should do the same.
- 2026-12-16: §13 highlighting decided and built: `ReqqSession.Classify` from the parser, the
	terminal's sixteen colors, `NO_COLOR` to turn them off.
- 2026-12-16: §13 completion decided and built: `ReqqSession.Complete`, a dot's left side bound with
	the session's variables, a `dynamic` variable's members from its value, only granted types.
- 2026-12-17: §7 tracing decided: `trace off|all|labels|results` and `trace value`, Rexx's output
	form, `ReqqEngine.TraceOutput` and `Trace`, `reqq --trace`, a procedure's setting restored on
	return, and no cost to a program without `trace` or `interpret`.
- 2026-12-17: §7 tracing slice 1 built on both tiers. Added while building: a block lambda's `trace`
	is not given back, a session starts with the engine's setting and a `#load`ed script keeps its
	own, and a `select`'s `when` and `otherwise` are indented under it. §13 says `trace` is built.
	From review: `ReqqEngine.Trace` takes the hosting API's own `ScriptTrace` enum, and a bare
	`trace ?` gets RQ0030 alone.
- 2026-12-17: §7 decided: tracing costs nothing while off. `interpret` alone will no longer make a
	program traceable; how a program with a `trace` avoids the cost is in §16.
- 2026-12-17: §7 zero-cost tracing built on both tiers, closing its §16 question. A body with a
	`trace` or an `interpret` always runs traced and gives its caller's setting back; every other
	body of a program that can trace is compiled a second time without tracing, run while the
	setting is `off`. A block lambda now gives the setting back as a procedure does (a break from
	slice 1); `trace off` alone no longer makes a program traceable. `TraceBenchmarks` shows no
	difference left on either tier. From review: a program that interprets but cannot trace
	still keeps the setting its code makes (its `trace off`, and the give-back of its procedures
	and lambdas), with a tracer from the start of its run.
- 2026-12-17: §12, the `reqq` command's start-up measured and recorded: a publish for one
	runtime is ReadyToRun (`exit 1` 157 → 147 ms from listing the safe core, then 129 with
	ReadyToRun; a million-pass loop 233 → 222 → 177 ms); the tool package stays portable, since a per-runtime one installs behind a
	`.cmd` shim on Windows that costs more than it saves. The safe core is listed type by type
	([.NET interop §1](dotnet-interop.md#what-a-script-may-use-by-default-a-safe-core)).
- 2026-12-17: §11 tiering decided (closes its §16 question): `ExecutionTier.Tiered`, the default
	for the engine and the `reqq` command, starts on the interpreter and moves a hot run to IL. Heat
	is a budget in the cancellation poll; the whole program compiles off the script's thread; a run
	moves at the next run, then at calls, then at loop passes (on-stack replacement), in three
	slices; under Native AOT it stays on the interpreter. Conformance adds a run that moves at the
	first safe point and again halfway.
- 2026-12-17: §11 tiering slices 1 and 2 built. A hot run compiles its program for its later runs,
	and its calls move to compiled code once the compile is done. A program a tiered engine runs is
	bound to move (`Binder.BindTiered`): the variables procedures share are in `VariableCell<T>`
	cells on both tiers, which the compiled script takes over at the move. The compiled script
	adopts the interpreted run's identity, cancellation, tracer and call count, and calls a
	procedure for the interpreter through one `Call(procedure, stack, frame)` override per script.
	Every conformance case that has safe points also runs moved at its first one and halfway
	through them, in `Reqq.Hosting.Tests`, which can reach the engine's internals.
- 2026-12-17: §11 tiering slice 3 built: a run moves at a loop's pass. The binder numbers the loops
	that can move, with their exits, for both tiers; each has a compiled entry that takes the
	frame's variables from the interpreter's slots, runs the rest of the loop, writes them back,
	and returns how it ended, through one `Resume(loop, slots, frame, out returned)` override per
	script. The code after the loop runs interpreted again. A loop in a procedure whose variables a
	lambda shares waits for the next call, which the plan had not said; whether it, and a `do over`
	an array or a string, should move is a §16 question.
- 2026-12-17: §11 tiering slice 3b built, closing its §16 question: a `do over` an array or a string
	moves at a pass, with its collection and next index in two hidden variables the binder makes in
	a program bound to move; and a loop in a procedure whose variables a lambda shares moves too, as
	the interpreter keeps those in the IL tier's cells in such a program. Found while building: a
	member that changes a struct in such a cell in place gives the struct back to the cell, as the
	top level's already did. A `do over` that an enumerator walks still waits. Measured: cold
	`reqq` runs of a 10,000,000-element walk 660 → 466 ms and of a procedure loop beside a lambda
	638 → 443 ms; a shared procedure variable costs some 30% more interpreted while a run bound to
	move has not moved.
- 2026-12-17: §7, loops: `end while`/`end until` may follow any loop, one with a header too, as
	Rexx's `do i = 1 to 5 until x` (closes that §16 question). The test runs before the loop
	variable steps, so it sees the pass just run; both tiers stepped first before, which no loop
	could show, as only a plain `do` had a bottom test. After `end`, `while` and `until` always
	start a condition. `end while`/`end until` on `do using` or `do address` is RQ0043 (it was
	the misleading RQ0027); `end while`/`end until` with no condition is RQ0044.
- 2026-12-17: §7 *Modules*, §12: `requires "path"` loads a module of procedures and constants,
	bound and run as one program with the script; names are flat; the host resolves the file, and
	a host that sets no resolver loads none. RQ0045 to RQ0048 and RQ0197 to RQ0199. Part of the
	§16 question on procedures in other files; nested procedures stay open.
- 2026-12-17: §7 *Modules*, after review: a module's constants fold in its own `#checked` (an
	enum's `+` and `-` wrap where unchecked); a module that requires the script back loads nothing
	more (the engine asks the resolver for the script's own path, and `ModuleResolvers.Files`
	gives each file one spelling); `-- module:` marks a module sample in the docs, and
	`-- modules: off` a host that loads none.
- 2026-12-17: §7 *Modules*, §9, §13: `requires` in a REPL entry (the session keeps the module
	and asks for it again at each entry, leaving one it does not find out of that entry only, and
	replacing with RQ9004 what an entry defined of its names meanwhile; an
	entry's name that a module holds is RQ0198), in a
	script `#load` runs, and in `interpret`'s code (its own modules, relative to the file of the
	`interpret`).
- 2026-12-18: §7 *Parsing text*, §12, §13: `parse pull` built. It reads the next line of
	`ReqqEngine.Input` (a `TextReader`, none unless set: RQ1014), with one template; at the end of
	the input every target is null (a typed one that is not nullable is RQ1012). The `reqq`
	command gives its standard input, the REPL the console; `interpret` code and a session's
	entries share the input. A read is not cancelled. RQ0030 is now the binder's alone.
- 2026-12-18: §7 *Tracing*, §12, §13: interactive tracing. `trace ?setting` turns pausing on, a bare
	`trace ?` toggles it, a setting without `?` turns it off; `trace value` takes no `?`. The run
	pauses after each clause it shows and reads a line from `ReqqEngine.Input`: empty runs on, Reqq
	runs as an `interpret` of every variable in reach (its errors written, then a pause again). End of
	input turns pausing off; no input is RQ1015, a host that forbids `interpret` RQ0178. Not taken:
	Rexx's `=` and skip counts. `ReqqEngine.TracePauses`, `reqq --trace ?results`. From building it: a
	loop pauses at the end of each pass, so a typed line sees the pass as it ended; a pause due when a
	procedure returns to a caller that does not pause is dropped; `trace ?` in the code of an
	`interpret` whose script cannot pause is RQ0200; `trace ?off` is `trace off`. RQ0030 no longer
	covers `trace ?`.
- 2026-12-18: interactive tracing, from review: a line typed at a pause runs with tracing suspended,
	as in Rexx, so a lambda it calls neither traces nor pauses in turn, unless the line sets a trace
	itself. A `trace ?` that fails with RQ1015 changes nothing, so a REPL session without input is not
	left failing every entry. `reqq --trace ?off` is `--trace off`. A bare `trace ?` toggles the
	suspended pausing only in the typed line's own code, which the binder marks; one in a lambda the
	line calls toggles that lambda's setting, as anywhere. A pause inside a pause (a typed line that
	turns pausing on, then calls a lambda) leaves the outer line's own trace standing. The code of an
	`interpret` in a typed line, and a lambda written in it, are the line's own code.
- 2026-12-18: §12 `RunAsync` (async slice 5a, [.NET interop §3](dotnet-interop.md#3-slices)) on the
	engine and the session, which gives a task instead of blocking the host's thread; a session refuses
	a second entry while one runs (`InvalidOperationException`), `Run` too. §7 *Cancellation*: an
	`await` that waits is interrupted by a cancellation, closing that open question.
- 2026-12-18: §12 `RunAsync`, from review: the session's binding failures (a module resolver that
	throws) are held in the task, as the engine's are; only the three listed cases are thrown at once.
- 2026-12-18: §12 `RunAsync`, from review: `Complete` works while an entry runs, under a lock the
	entry takes to keep what it defined; a binding failure that is a cancellation gives a cancelled task.
- 2026-12-18: §7 *Tracing*: only the run's own thread pauses (async slice 5b); §16's question on
	pauses from other threads closed, and one on the trace setting shared by a run's threads added.
- 2026-12-18: §7 *Tracing*, from review: a thread pauses while a run's main body runs on it, so a lambda of
	an earlier REPL entry pauses in the entry that calls it; another thread's clause makes no pause due.
- 2026-12-18: §7 *Tracing*, from review: a body run inline, without script threads, pauses on the main body's
	thread.
- 2026-12-18: §12: `ReqqEngine.ScriptThreads`, false runs a script on the caller's thread as in a
	browser, with RQ1017 for an `await` that would wait.
- 2026-12-18: §7: a `finally` with an `await` runs after its block, as C#'s does, so a `when`
	further out tests the error after it ran (.NET interop slice 5c2).
- 2026-12-18: §7 *Whose setting*, settling §16's question: the trace setting follows the flow of
	control, so an `async` call or a lambda on another thread starts with its starter's and keeps its
	own (not built yet).
- 2026-12-18: §7 *Whose setting*, built: a flow of control's setting in an `AsyncLocal`, a copy for
	each body that sets it and each async call (`cases/trace/async-own`, `parallel-own`).
- 2026-12-18: §7 *Cancellation* and *A lambda kept past its run*, settling §16's three questions on
	kept lambdas (not built yet): a host stops a lambda kept past its run with a token in a scope of
	its own (`AsyncLocal`); a lambda checks its own run's cancellation, not its caller's; an `exit`
	that cannot unwind into its run tells the run to end at its next check.
- 2026-12-18: §7 *Cancellation* and *A lambda kept past its run*, built: every run has a cancellation
	of its own whose flag holds reasons (cancelled, ended, asked to end by an `exit`), so a check is
	still one read; `ReqqEngine.CancelKeptCalls` returns a `KeptCallScope`; the run's top level takes
	an `exit`'s ask back before its `finally` blocks run (`cases/lambdas/exit-elsewhere`,
	`exit-waited-finally`).
- 2026-12-18: §16: whether an `exit`'s ask to end wakes a main body waiting in an `await`.
- 2026-12-18: §7 *A lambda kept past its run*, from review: no `exit` asks a run to end once the
	run is ending with an `exit` of its own, so a late one does not cut its `finally` blocks short.
- 2026-12-18: §7 *A lambda kept past its run*, settling §16's question: an `exit`'s ask to end wakes
	a main body waiting in an `await`, as cancellation does; an `async` body's wait goes on (built
	the same day).
- 2026-12-18: §7 *A lambda kept past its run*, from review: in a REPL session, a lambda an earlier
	entry made that waits in the running entry's main body wakes for that entry's asks; a body
	awaiting a task that never ends still holds the run at its end, until its host cancels it.
- 2026-12-18: §8, settling §16's question of an asynchronous `address` handler: a command whose
	handler returns a task waits for it as `await` does and gives its result; a handler may take
	the token that stops the run (`Address` overloads with a `CancellationToken`). Not built yet.
- 2026-12-18: §8, built: a command waits for its handler's task, on both tiers and in `async`
	bodies, and the `Address` overloads with a `CancellationToken` give a handler the run's token.
	Registering a task-like value type that is not public is refused. **Breaking:** a script that
	took a handler's task as a value and awaited it (`t as dynamic = address db …` then `await t`)
	now gets the task's result from the command itself.
- 2026-12-18: §12: an exception that came out of a compiled script keeps the script's code loaded
	while it lives (its stack trace keeps the collectible assembly), so a host that stores scripts'
	exceptions keeps their code. Settles [#15](https://github.com/MadQ/Reqq/issues/15): both
	holders it found were the test framework's, not Reqq's.
- 2026-12-19: §12 and §13: the `reqq` command's `--allow` and the REPL's `#allow` take a namespace
	too ([.NET interop §1](dotnet-interop.md#granting-a-namespace-reqqengineallownamespace)).
- 2026-12-19: §12 `Expose` decided: a host gives scripts a value, read-only, or a property with a
	getter and an optional setter; exposing is not a grant; a script that declares an exposed name
	is an error (RQ0104); the word stays `Expose`. Not built yet.
- 2026-12-19: §12 `Expose` built, with `ExposeProperty` for the property form and RQ0202. A public
	type that is not granted stays itself (its members RQ0133, listed in `MissingGrants`); only one
	that is not public is seen as its base.
- 2026-12-19: §12 `Expose`, after review: an exposed delegate is called by name; `expose` and
	`interpret` lists of an exposed name (RQ0117, RQ0202, `using` allowed); a deconstruction converts
	to the name's type; the decision bullet no longer says a `T` not granted is seen as its base.
- 2026-12-19: *Resources* decided, not built yet: several resources in one `do using`, and no
	assigning a struct's field through its variable (.NET interop §4 has the rest of the batch).
- 2026-12-19: *Resources* built: several resources in one `do using`, and no assigning a struct's
	field through its variable (.NET interop §2, *Disposing*).
- 2026-12-19: §8: a command waits for a result whose `GetAwaiter()` is an extension method, as
	`await` does (.NET interop §2, *Awaiting*; #16).
- 2026-12-19: §8: a command whose result's own `GetAwaiter()` gives no awaiter is RQ0168, as
	`await` of it is, no longer the result unawaited (.NET interop §2; #16).
- 2026-12-19: §4 *Read-only variables*, settling §16's question (not built yet): `readonly Name
	[as Type] = value` holds a value the script gets when it runs, set only by its declaration
	(RQ0203 otherwise) and shallow as C#'s; a word of its own, as a constant is folded, holds above
	its line and is seen by every procedure, which such a value cannot be; procedures see it only
	through `expose`, and read-only there.
- 2026-12-19: §4 *Read-only variables* built; a struct's member assigned through one is RQ0203,
	not RQ0162 as first written, whose message is about `do using`.
- 2026-12-19: §4 *Read-only variables*, review fixes: a struct's method called through one changes
	it, as through a `do using` variable (no defensive copy); one without a value is still declared;
	code an `interpret` or a trace pause gives it to reports RQ0203 too.
- 2026-12-20: [numeric model §5](numeric-model.md#same-object-is-same-as), *Same object*: `a is
	[not] same as b` asks whether two values are one object (not built yet).
- 2026-12-20: `is same as` built ([same object](../language/expressions.md#same-object)): RQ0204 and RQ1018.
- 2026-12-20: §15: the samples of `language/` and the README run on every tier, as those of the
	run-time diagnostics did; the note says which samples each test checks.
- 2026-12-20: §16's questions closed, each in its section (not built yet where an issue is named):
	the `as` in declarations stays (§4); the extension is `.reqq` (§3); doc comments keep `///`
	and `---` and hold Markdown (§3); a `[` after a blank starts an array literal, as a `(` does
	([#17](https://github.com/MadQ/Reqq/issues/17), §6, breaking); `jump` to a block's label is
	forbidden, RQ0121 (§7); Reqq will have nested procedures, design to come
	([#25](https://github.com/MadQ/Reqq/issues/25), §7); a module's `trace` lines name their file
	([#20](https://github.com/MadQ/Reqq/issues/20), §7); a typed `parse` target's value must start
	its word, as an enum's does ([#19](https://github.com/MadQ/Reqq/issues/19), §7); `catch` at
	the start of a clause inside a `try` is always the keyword, so `catch as T` works
	([#18](https://github.com/MadQ/Reqq/issues/18), §7); the `reqq` command writes redirected
	output as UTF-8 ([#22](https://github.com/MadQ/Reqq/issues/22)), numbers its own errors RQ9xxx
	([#21](https://github.com/MadQ/Reqq/issues/21)) and gets an opt-in `shell` environment
	([#23](https://github.com/MadQ/Reqq/issues/23)) (§12). What is left of tuples and arrays moved
	to [#26](https://github.com/MadQ/Reqq/issues/26) and [#27](https://github.com/MadQ/Reqq/issues/27)
	(§4). The encoding question's link to #3 pointed at an unrelated issue.
- 2026-12-20: §6, a `[` after a blank starts an array literal, as a `(` after one starts a
	parenthesized term; only a glued `[` indexes ([#17](https://github.com/MadQ/Reqq/issues/17),
	built). **Breaking:** `xs [1]` indexed before and concatenates now; the binder warns where `xs`
	is a value a script indexes (RQ0205, Reqq's first compile-time warning). `#abutment off` keeps
	the old reading.
- 2026-12-20: §12, the `reqq` command's own errors share RQ9000 and up with the REPL's, the
	other tool around a script ([#21](https://github.com/MadQ/Reqq/issues/21)).
- 2026-12-20: §7, `catch as Type`, a `catch` with a type and no name, built
	([#18](https://github.com/MadQ/Reqq/issues/18)): `catch` starting a clause of a `try`'s own is
	always the keyword; in a block nested in the `try` it stays a name. **Breaking:** `catch as int`
	or `catch = 1` there declared or assigned a variable named `catch` before.
- 2026-12-20: §7, a typed `parse` target's value must start its word, as an enum's does, built
	([#19](https://github.com/MadQ/Reqq/issues/19)); white space after it is trimmed by Reqq, for a
	`char` too. **Breaking:** a word such as `"\n3"` read as 3 before and is RQ1012 now.
- 2026-12-20: §7, Modules: a module's `trace` lines name its file, `lib/text.reqq:12 *-* …`,
	built ([#20](https://github.com/MadQ/Reqq/issues/20)): its path from the script's folder, made
	of the `requires` that loaded it, with `/`; its `*,*` lines line up under its `*-*`. The
	script's own lines are unchanged.
- 2026-12-20: §12, the `reqq` command's own errors have IDs, built
	([#21](https://github.com/MadQ/Reqq/issues/21)): `reqq: error RQ9005: …` for an option written
	wrong, and the REPL's RQ9002 and RQ9003 for a type `--allow` cannot grant and a script that
	cannot be read. **Breaking** for a tool that matched the old lines, `reqq: no option …`.
- 2026-12-20: §12, the `reqq` command writes redirected output as UTF-8 without a BOM, standard
	output and standard error alike, built ([#22](https://github.com/MadQ/Reqq/issues/22)); a
	console keeps its own encoding. **Breaking** on Windows for a tool that read the command's
	redirected output in the console's code page.
- 2026-12-20: §12 and §13, the `reqq` command's `shell` address environment, built
	([#23](https://github.com/MadQ/Reqq/issues/23)): granted with `--address shell`, or the
	REPL's `#address shell` (`ReplLoop.Address` for other hosts), it runs a program directly, each
	word of the command one argument and a hole's value part of one word, and gives its exit code;
	the program shares the command's standard streams. A script that uses it ungranted gets RQ0175
	and a last line naming the option.
- 2026-12-20: §7 *Nested procedures* designed ([#25](https://github.com/MadQ/Reqq/issues/25), not
	built yet): one sees only what it exposes of the procedure around it, shared storage, as a
	procedure exposes the top level; it is called only inside that procedure, hoisted there, and
	declared directly in its body; as a value it is a delegate that keeps its exposed variables alive.
- 2026-12-20: §7 *Nested procedures* built ([#25](https://github.com/MadQ/Reqq/issues/25)), lowered
	in the binder to a lambda held in a hidden variable of the procedure around it; tracing and
	`interpret` inside one work as in any procedure. RQ0117 names the procedure around for a name a
	nested procedure exposes and nobody assigns. Not yet: an `async` nested procedure (RQ0030).
- 2026-12-21: §4 *Tuples*, what was left ([#26](https://github.com/MadQ/Reqq/issues/26)), built:
	element names and `dynamic` on a type argument, an array's element and a nullable tuple, carried
	through members, loops, lambdas and generic methods; a nullable tuple's conversion to another, and
	`=` and `<>` on nullable tuples. A .NET member's `dynamic` and names are read at any depth.
	**Breaking:** the elements of a `List of dynamic` or an `array of dynamic`, and every other
	`dynamic` type argument, are `dynamic`, where they were `object`: `l[0].Foo` is looked up when
	the line runs (RQ1005) instead of being RQ0129, `x = l[0]` declares a `dynamic` variable, and
	such a type is named with `dynamic` in messages.
- 2026-12-21: §4, what was left of arrays and array literals
	([#27](https://github.com/MadQ/Reqq/issues/27)), built: a spread, `[..xs, 4]`; dictionary
	literals, `["a": 1]`; multi-dimensional arrays, `array 2d of int`; a `dynamic` element, which
	makes an `array of dynamic`; and collection types whose builder takes only a span. The spread is
	spelled as in C#, an exception to principle 1 that §16 keeps open. RQ0206 and RQ0207 are new, and
	messages name `int[,]` as `array 2d of int`.
- 2026-12-21: §12, `address capture` ([#28](https://github.com/MadQ/Reqq/issues/28)), built: a program's
	exit code and its output as text, granted with `shell`. §8: the tuple element names and the
	`dynamic` of what a handler returns reach the script. **Breaking:** the command of a handler that
	returns `dynamic` is `dynamic`, where it was `object`.
- 2026-12-21: §7, `async` nested procedures ([#29](https://github.com/MadQ/Reqq/issues/29)), built:
	lowered as `lam async` is, so a waiting call holds no thread on the IL tier.
- 2026-12-23: the first sample, `fp` ([samples](../../samples/README.md)), run on every
	tier by the conformance suite (§14, §15). §16 has three questions the samples raised: text for a
	program's input, writing to standard error, and a call chain over several lines.
- 2026-12-23: more samples: `logsummary`, `rename`, `guess` and an example host, `samples/Host`, a
	project of the solution, which the conformance suite runs too (§14). §16 has one more question: how
	a script tells a missing argument from an empty one.
- 2026-12-23: §12, the `reqq` command asks at a console for the grants a script needs, `--no-ask` and
	`--forget`.
- 2026-12-23: §12, *always* works in an elevated run: answers only an administrator can write, which end when
	the script or a module of it changes (RQ9006).
- 2026-12-23: §12, `reqq --register` makes Windows run `.reqq` files by their name (RQ9007), with `--unregister`, `--pause`
	and the REPL's `#register` and `#unregister`.
- 2026-12-23: §12, `reqq --register` gives Explorer's preview pane a previewer for `.reqq` files.
- 2026-12-23: §12, a check belongs where there is a boundary: what a program with the user's rights can do
	already is not guarded against.
- 2026-12-23: §3, a line that starts with `.` goes on with the one before it. §7, **Breaking:** an argument that was
	not passed is null for `parse arg`, not `""`; both read as empty.
- 2026-12-23: §7 and §12, `warn` built: a line for the host's error output, `ReqqEngine.ErrorOutput`. **Breaking:** in a script with a
	procedure `warn` of its own, a clause `warn("x")` is now the instruction; `call warn "x"` or another name calls the procedure.
- 2026-12-23: §8 and §12, `with input` built: a text for a command, a program's standard input for `shell` and `capture`.
	New diagnostics RQ0209, RQ0210 and RQ1019. `ReqqEngine.Address` has two overloads whose handler gets the input. The open
	questions the first samples raised are all answered.
- 2026-12-23: §12, `--dangerously-grant-all`, `--footgun-mode` and `--sandbox` built, with `ReqqEngine.AllowEverything`
	([.NET interop §1](dotnet-interop.md#granting-everything-reqqenginealloweverything)). New diagnostic RQ9008.
- 2026-12-23: §6, *Patterns after `is`* built ([patterns](../language/patterns.md)): comparisons, literals, constants and
	enum members after `is`, joined by `not`, `and` and `or`. New diagnostics RQ0211 to RQ0215, the last two warnings.
	**Breaking:** `x is int or true`, where `x` is `dynamic` or an object, asks whether `x` is `true`.
- 2026-12-23: §10, *Terse lambdas* built ([terse lambdas](../language/lambdas.md#terse-lambdas)): `.Where(.age > 3)` for `.Where(lam p to p.age > 3)`.
	New diagnostics RQ0216 and RQ0217.
- 2026-12-23: §13, *Editors*: a TextMate grammar and an extension for Visual Studio Code. In the REPL, what `is same as`
	compares with is no longer colored as a type.
- 2026-12-23: §12, the preview pane has a previewer of our own, in color; §14, a new project, `Reqq.Preview`. What gives a
	script its colors is in `Reqq.Syntax`; `ReqqSession.Classify` is as it was.
- 2026-12-23: §15, a plan for a documentation site, guides and tutorials ([documentation plan](documentation-plan.md)), proposed.
- 2026-12-23: §14, `site/`; §15, the documentation plan is agreed and its pilot built: the site, `docs/toc.json`, a check of the output a
	page shows, and four pages. `do` has a page of its own in the reference.
- 2026-12-23: §15, wherever a page first shows a grant or `use`, it says beside it how to settle or turn that off, footgun mode
	included: the sandbox is for scripts of others, and must not read as a wall to the author of one.
- 2026-12-23: §7, **Breaking:** a loop's step of 0 is an error, RQ0218 or RQ1020.
- 2026-12-23: §7, **Breaking:** a positional pattern of `parse` counts its column from 0, not from 1.
- 2026-12-23: §7: a loop whose next step would not fit its variable's type ends without it.
- 2026-12-23: §7: `args`, the arguments as an array; a script without instructions starts with its `main`. **Breaking:** a module's `main` is no longer the script's to call.
- 2026-12-23: §7, a `while` after a loop's header, `do i = 1 to 10 while x`; `script.path` and `script.folder`. §12, a list in a shell command is an
	argument for each value; warnings are written before the script runs, `ReqqEngine.Warned`.
- 2026-12-23: §6, two strings that touch, `"a""b"`, are the warning RQ0049. A missing `then` is one error, where it is missing. **Breaking:** a procedure's name
	where a value is needed is RQ0140, not RQ0100.
- 2026-12-23: §12, *Nesting*: code nests up to 1,000 levels, more is RQ0034; it ended the process when the binder ran out of stack. The interpreter checks the
	stack inside deep expressions and blocks, not at calls alone.
- 2026-12-23: §3, **Breaking:** a line of a raw string indented less than its closing quotes is RQ0050. `u8` goes on an interpolated string too. Blanks
	between a raw string's indentation and a hole that starts the line are no longer lost.
- 2026-12-23: §4, **Breaking:** `name as string?` starts as null, not as `""`.
- 2026-12-23: §7, **Breaking:** an exposed variable used before its first assignment is RQ0100 in a procedure with a declared return type too.
- 2026-12-24: §15, the API reference is made from the XML comments, by our own code.
- 2026-12-24: §13, the groups of a condition with `and` and `or` have a background in the REPL.
- 2026-12-24: §8 and §12, the gaps of [#32](https://github.com/MadQ/Reqq/issues/32). **Breaking:** in the `reqq` command, the code of
	an `interpret` loads modules from the script's folder only, and no file loads one from a network share it is not on (RQ0051); a
	handler's result of a public type of which nothing is granted is that type, not an `object`, so a use of its members is RQ0133.
- 2026-12-23: §7, *Modules*, **Breaking:** a module does not see the procedures and constants of the script that requires it.
- 2026-12-23: §3 and §7, the directive `#dijkstra on` and its warning RQ0666, which `jump anyway` answers.
- 2026-12-23: §6, the warnings RQ0221 (an `object` compared with a string), RQ0222 (`not x > 3` on a whole number) and RQ0223 (`"a:" x otherwise y`).
- 2026-12-23: §7, a procedure that returns nothing may call itself (it was RQ0114, which no `as Type` could answer).
- 2026-12-24: the silent mistakes of [#34](https://github.com/MadQ/Reqq/issues/34):
	- §3, a line that ends with an operator goes on with the next one;
	- §3, **Breaking:** `true`, `false`, `null`, `not` and `lam` cannot name anything a script makes (RQ0052);
	- §6, the hint RQ0224 for a comparison after a joined text; RQ0022 names what a clause may have meant to call;
	- §7, **Breaking:** `main`'s `return` ends the script as the top level's does, so the error of an `async` call nobody awaited is the script's;
	- §12, `ReqqEngine.AsyncErrorDropped`, and a line on standard error, for each such error that does not end the run.
- 2026-12-24: §11, *Tiering*: the work of `async` calls, and of lambdas on other threads, moves to the IL tier as the main body's does
	([#35](https://github.com/MadQ/Reqq/issues/35)).
- 2026-12-24: §7, *Cancellation* ([#33](https://github.com/MadQ/Reqq/issues/33)): once a run is cancelled, a `catch` catches no
	`OperationCanceledException`, and the host gets `ReqqCanceledException` for it. **Breaking**, as is this: a plain `exit` at the top level checks,
	as every other `exit` did. A host's scope stops a session's kept lambda between entries. §12: a program refused with RQ0034 is not cached.
- 2026-12-24: §11, *Tiering*: loops in lambdas and nested procedures move to the IL tier, and a lambda made before the move runs compiled from its
	next call on ([#36](https://github.com/MadQ/Reqq/issues/36)).
- 2026-12-24: §13, *Completion*: types in parentheses and generic types after a dot, and only types where a type must stand.
- 2026-12-24: §13, *Editors*: a language server, `reqq --language-server`, with errors as you type in Visual Studio Code. §14: `Reqq.LanguageServer`.
	The hosting API has `ReqqEngine.Check`, and `ScriptDiagnostic` an end.
- 2026-12-24: §13, *Editors*: exact colors in Visual Studio Code, from the language server. The hosting API has `ReqqEngine.Classify`, and
	`ScriptTextKind` a constant, a procedure, a method, a member and a namespace.
- 2026-12-24: §13, *Editors*: completion in Visual Studio Code, from the language server. The hosting API has `ReqqEngine.Complete`.
	*Completion*: extension methods after a dot, and only types at a word after `as` and `of`, in the REPL too.
- 2026-12-24: §13, *Editors*: hover, go to definition and an outline in Visual Studio Code, from the language server. The hosting API has
	`ReqqEngine.Describe` and `ReqqEngine.Outline`.
- 2026-12-24: §7, *Modules*, §12: `requires library "path"` for .NET libraries, which `reqq` asks for, and `--allow lib/Acme.dll`
	([.NET interop §1](dotnet-interop.md#libraries-of-a-scripts-own-requires-library)).
- 2026-12-24: [Visual Studio](visual-studio.md), a new note: what an extension would take, and `.rqproj` files as SDK-style projects.
- 2026-12-25: §13, the REPL: an error's ID is a link to its page at a console (`ReplLoop.Links`, `ScriptDiagnostic.HelpLink`), and completion
	after a dot binds the whole entry, so `xs.Where(.` lists the members of an item.
- 2026-12-25: **Breaking.** §13, the REPL: a session variable that no entry declared has the type of its value, not `dynamic`, and a later entry may give it
	another. An error in a branch that gives it another type (RQ0102), and in `#load`ed scripts and `ReqqSession` too. An entry that fails before
	it assigns a variable of a new type, declared or not, leaves the old one. In an entry that has called a procedure sharing it, a variable can't be declared again (RQ0104).
- 2026-12-25: §14: `resources/`, the logo, and the icon of `reqq.exe` made from it.
- 2026-12-25: §13, *Editors*: Visual Studio Code runs the open script in its terminal. §12: `--pause` works on Linux and macOS too.
- 2026-12-25: §12, `reqq --build` and `--output`: a script as a program ([compiler.md](compiler.md)). New diagnostics RQ0227 and RQ9009. §7: `script.path` and `script.folder` in one are
	the program's own. §14: `Reqq.Program`, which Emit and Hosting may reference.
- 2026-12-25: §14: `Reqq.Sdk`, which may reference Cli. §12: `--name`, `--reference` and `--inputs` for `reqq --build`.
- 2026-12-25: §13: the language server knows the libraries of a script's project ([Visual Studio](visual-studio.md#how-an-editor-knows-a-project)), and sees changed files without being told.
- 2026-12-26: `requires package "Name" "version"` ([packages.md](packages.md)), RQ0056 to RQ0059. §12: `--allow package:Name@version` and `--allow feed:source`. §14: `Reqq.Packages` and
	`Reqq.Packages.Fetcher`.
- 2026-12-26: §12: `reqq --fetch`, which gets a script's packages and doesn't run it. §13: `requires package` in the REPL and in editors ([packages.md](packages.md#in-the-repl)).
- 2026-12-26: Reqq is under the MIT License, for being embedded: who ships it has only the notice to keep. The licenses go with the `reqq` command and into the packages ([notices](../../THIRD-PARTY-NOTICES.txt)).
- 2026-12-26: §14, *Packages*: `Reqq.Hosting` is one package with all of Reqq's assemblies, the four packages have one version, and each has a page.
- 2026-12-26: §14, *Packages*: a workflow on GitHub makes and publishes them, started by hand.
- 2026-12-26: §13: the REPL reads plain lines in a terminal without a size. The tests run on Linux, macOS and Windows on GitHub ([`tests.yml`](../../.github/workflows/tests.yml)).
- 2026-12-27: §13: an error's ID links to its page on [the site](https://madq.github.io/Reqq/), no longer to the file on GitHub (`ScriptDiagnostic.HelpLink`).
- 2026-12-27: §14, *Packages*: the four packages are on nuget.org, first as version 0.1.0.
- 2026-12-27: §14, *Packages*: the workflow that publishes a version also tags its commit, `vX.Y.Z`, and makes a GitHub release of it.
- 2026-12-27: §14, *Packages*: that release has the extensions for the editors and `reqq` for each system.
- 2026-12-27: §7, *Parsing text*: a target of a template can have a default, `parse arg dir or "."`. **Breaking:** `or` after a target is a keyword; `parse var x a or b` had three targets.
- 2026-12-27: §7, *Changing a value*: `change pattern when "" to "*.cs"`, and a block of `when … to …`. **Breaking:** in the REPL, `change x` joined two variables.
- 2026-12-27: §7, *Blocks*: `select n` tests a value, `when 1 or 2 then …`, and `x = select n when 1 to "one"; otherwise "many"; end` gives one. **Breaking:** a variable named `select` no longer joins with a value after it.
- 2026-12-28: §14, *Packages*: the extensions for the editors have the packages' version.
- 2026-12-28: §7, *Blocks*: `size = if n < 10 to "small" else "big"`. **Breaking:** a variable named `if` no longer joins with a value after it.
- 2026-12-28: §13: the tests run on Arm too, on Linux and Windows; on macOS they did already.
- 2026-12-28: §13, *Editors*: finding references and renaming are agreed, and the first of three slices is built: find references. The hosting API has
	`ReqqEngine.FindReferences`. Hover knows labels and the names of arguments.
- 2026-12-28: §13, *Editors*: the second slice, renaming in a script, is built: `ReqqEngine.Rename`.
- 2026-12-28: §13, *Editors*: Visual Studio shows the reason a name can't be changed in the status bar, as it doesn't show the error.
- 2026-12-28: §5, §7: **Breaking:** `default` takes the place of `otherwise`, as the operator and in `select` and `change`. `otherwise` is an error that says so.
- 2026-12-28: §13, *Completion*: `default` only where it fits, and `when`, `default` and `end` where a `select` or a `change` goes on.
- 2026-12-28: §13, *Editors*: the third slice, finding and renaming a name in the other scripts of the open folder, is built.
- 2026-12-28: §13, *Completion*: a keyword that something follows is put in with a blank.
- 2026-12-28: §13, *Completion*: a method or a procedure is put in with the brackets of its call.
- 2026-12-28: §13: the REPL closes brackets and quotes as they are typed.
- 2026-12-28: §13: a `{` typed in an empty string brings the `$` before it.
- 2026-12-28: §13, *Completion*: the REPL's list opens as a word is typed, Enter runs the entry unless the user moved in the list, and `#complete off` turns it off.
- 2026-12-29: §13, *Completion*: `#complete on 400ms` opens the list after a pause, and what `#complete` sets is kept between sessions.
- 2026-12-29: §13: on Windows the command keeps its files in `%LOCALAPPDATA%\.reqq`, not `%LOCALAPPDATA%\Reqq`. The first run moves what is in the old folder, and leaves
	that empty, for a REPL that still runs with it. Elsewhere it stays `$XDG_STATE_HOME/reqq`,
	in a folder that is hidden already.
- 2026-12-29: §13, *Editors*: help with a call's arguments, from the language server. The hosting API has `ReqqEngine.DescribeCall`.
- 2026-12-29: §13: help with a call's arguments in the REPL too. The hosting API has `ReqqSession.DescribeCall`.
- 2026-12-29: §13: `!git status` in the REPL runs a command in the platform's shell (`ReplLoop.Shell`). New diagnostic RQ9011.
- 2026-12-29: §13: the exit code of a `!` command that Ctrl+C ended is not said.
- 2026-12-29: §13: `#cd` goes to another folder (RQ9012), and `requires`, `#load` and an `interpret`'s modules count from it. An entry that changes the current folder itself now moves its `requires` too. The hosting API has `ReqqSession.Folder`.
- 2026-12-29: §9 and §13, a fix: the code that a `#load`ed script's procedure interprets counts its `requires` from that script's file, also when an entry calls it, not from the entry's folder.
- 2026-12-29: §2 a principle more: stay close to Rexx and ARexx, within reason. By it a cast reads text, `int("10")`
	([numeric model §4](numeric-model.md#cast-syntax-the-functional-cast)).
- 2026-12-29: §3: the directive `#warn off RQ0205` turns a warning off, and `on` turns it on again, from its line on. New diagnostics RQ0060 and RQ0061.
	`#dijkstra on` is short for `#warn on RQ0666`, so in the REPL it now holds for the entries after it too.
- 2026-12-29: §3, a fix: a `//` comment may follow a directive, as `--` and `/*` could.
- 2026-12-30: §13: quick fixes in the editors, for what can be put right without a guess, to add a missing `use` or `requires package`, and to turn a warning off (`ScriptDiagnostic.Fixes`).
- 2026-12-30: §13, *REPL*: Tab on the empty prompt brings the last entry back put right, or the `#allow` it needs; in a call whose help is open Tab goes on to the next place.
- 2026-12-30: §3 and §13, *Editors*: documentation in completion, hover and the help with a call is agreed, and how a doc comment describes an argument. Not built yet.
