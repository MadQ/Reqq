# Reqq numeric model

Status: **draft**, living document. Part of the [language design](language-design.md).

## Contents

1. [Summary](#1-summary)
2. [Literals](#2-literals)
3. [Types](#3-types)
4. [Conversions](#4-conversions)
5. [Operators](#5-operators)
6. [Overflow, division and formatting](#6-overflow-division-and-formatting)
7. [Runtime representation: `ReqqValue`](#7-runtime-representation-reqqvalue)
8. [Open questions](#8-open-questions)
9. [Considered and rejected](#9-considered-and-rejected)

---

## 1. Summary

- **Numbers work exactly like C#**: the same types, literals, promotions, implicit and
	explicit conversions, and user-defined `implicit`/`explicit` operators.
- **No silent coercion.** `"10" + 1` is a compile-time error (or a run-time error on dynamic
	values). Turning a string into a number is always explicit: `int(s)`.
- **Arithmetic and concatenation never share an operator.** `+` is arithmetic only;
	concatenation is blank, abuttal or `||`. This removes both the JavaScript footgun
	(`"10" + 1`) and the C# one (`"a" + 1 + 2` is `"a12"` but `1 + 2 + "a"` is `"3a"`).
- Rexx's string arithmetic and `NUMERIC DIGITS` are dropped (see [§9](#9-considered-and-rejected)).
- **Untyped locals get an inferred static type**, like C# `var`. Dynamic is opt-in.
- **Integer arithmetic is checked by default** (opt out with `#checked off`), unlike C#.
- Culture handling is C#'s (current culture), with `#culture <name>` to pin one per file.
- Typed code compiles to the same IL C# would produce. Dynamic values follow C# `dynamic`
	rules, evaluated on the run-time types.

## 2. Literals

Identical to C#:

| Literal | Type |
|---|---|
| `42` | `int` (or the first of `int`, `uint`, `long`, `ulong` that fits) |
| `42u`, `42l`, `42ul` | `uint`, `long`, `ulong` |
| `0x2A`, `0b10_1010` | as above |
| `1_000_000` | digit separators anywhere between digits |
| `1.5`, `1e3`, `1.5d` | `double` |
| `1.5f` | `float` |
| `1.5m` | `decimal` |

Lexer rules:

- Suffixes are case-insensitive, as in C#. (Keywords are lowercase; literal suffixes are not
	keywords.)
- Letters glued to a number that are not a valid suffix are an error: `1abc` is
	`RQxxxx: invalid numeric literal`, never "number abutted to variable". Classic Rexx's
	constant symbols such as `1abc` do not exist.
- `"ff"x` and `"0101"b` are **strings, not numbers** (see the
	[language design](language-design.md#string-literals)). Hex and binary numbers are `0xFF`
	and `0b0101`.
- A leading `-` is the unary operator, as in C#; constant folding makes `-2147483648` an
	`int`.

## 3. Types

All .NET numeric types are available under their C# keywords:
`sbyte byte short ushort int uint long ulong nint nuint float double decimal char`, plus
`Half`, `Int128`, `UInt128`, `BigInteger` and `Complex` by name.

Generic math works as in C#: arithmetic on a type parameter binds to the operators of its
`INumber<T>`-family constraints. (Generic constraint syntax is not designed yet.)

### String literals are interned

*Decided and built 2026-12-20.* A string literal is the same object wherever it appears and on
either tier, as C#'s are: the IL tier's `ldstr` interns it, and the interpreter interns it with
`string.Intern` when it builds the literal, once. A folded constant (`"a" || "b"`, a `constant`) is
a literal. A string made as the script runs is not interned, on either tier.

*Why:* a .NET call that compares references (`object.ReferenceEquals`, a `ConditionalWeakTable`,
a `HashSet` with `ReferenceEqualityComparer`) saw two equal literals as one object on the IL tier
and two on the interpreter (`object.ReferenceEquals("ab", "ab")` was `True` on one and `False`
on the other), and the tiers must never disagree. The interpreter takes the IL tier's answer,
which is C#'s, rather than the other way round: `ldstr` cannot be told not to intern.

*Cost, accepted:* a string the interpreter interns lives as long as the process. An `ldstr` string
does not: the IL tier's scripts load into a collectible load context, whose literals the runtime
frees when it unloads. So every distinct literal of code that runs on the interpreter is kept:
- code built for `interpret`, which never moves to the IL tier, without bound where a script
	builds it with a different literal each time (`interpret "x = \"" || i || "\""`);
- every script run on the default tier, hot or not, as a run starts on the interpreter there
	(only `ExecutionTier.Compiled` avoids it), bounded by the scripts' source, not by how often
	they run.

Each costs the literal's own size (a string object, about 20 bytes and 2 per character) and an
entry in the intern table, which the tiers agreeing is worth. *Rejected:* not
interning `interpret` code, which runs only on the interpreter, so the tiers would still agree
there; it would bound only the first case and make "the same object wherever it appears" false
between a script and the code it interprets.

## 4. Conversions

C# rules, unchanged:

- **Implicit** numeric conversions only where no information can be lost
	(`int` → `long`, `int` → `double`, …), plus constant conversions
	(`b as byte = 1` is fine because `1` fits).
- **Explicit** conversions for everything else.
- **User-defined** `implicit` and `explicit` operators on .NET types are honoured.
- Binary numeric promotion (`int + long` → `long`, `int + double` → `double`,
	`decimal + double` is an error) is C#'s.

### Cast syntax: the functional cast

C#'s `(int)x` does not fit Reqq: with blank concatenation, `(int) x` is a concatenation.
Instead, a **functional cast** uses the type name as a call:

```rexx
n = int(3.9)           -- 3, explicit conversion
b = byte(n)            -- explicit; overflow behaviour per §6
t = int("10")          -- 10, read from text
```

`int(x)` performs exactly the conversion C#'s `(int)x` would. Of a string, which C# does not cast, it
reads the number (*decided and built 2026-12-29*).

- **Why it reads text.** Until then `int("10")` was RQ0145, which pointed to `int.Parse`: the cast was C#'s and nothing
	more. But C#'s rule is about C#'s syntax, and the text is no silent coercion here (principle 3), as the script says
	`int`. Rexx reads a number from text everywhere, so the word for it should be short (principle 8).
- **One rule:** `T(text)` reads what a typed `parse` target `x as T` reads
	([language design §7](language-design.md#parsing-text-parse)), by the same code (`TextReading`): a type that is
	`ISpanParsable`, or an enum by a member's name; blanks around it left out; in the script's culture, where `int.Parse` takes the
	thread's. Text that can't be read, or none, is RQ1012, whatever `#checked` says: a misread text is no overflow.
- A plain number is read as a `Complex` too, as its real part; .NET's own parser takes only `<5; 0>`. A `string` is text already:
	its cast changes nothing.
- `Nullable of int(text)` is null for no text, as `x as int?` is.
- A constructor that takes the text wins, and so does a type's own explicit operator from `string`. A type that is not
	`ISpanParsable` but has a `Parse(string)` is still RQ0145.
- A `dynamic` value that holds text is read by a cast to a keyword type or an enum. An `object`'s cast is unboxing, and stays it.
- **A digit in single quotes that becomes a number is the warning RQ0230.** Both quotes make a string in Rexx, and here `n as int = '5'`, `int('5')`
	and `'5' * 2` would silently count with 53. The conversion stays C#'s, so it is a warning and not an error (*decided 2026-12-29*; for a few
	hours it was an error, for the cast alone), which `#warn off` answers. It is reported wherever the digit is converted to a number, but not for the
	operands of `+`, `-`, a comparison or the bit operators, as `c - '0'`, `'0' + n` and `c >= '0'` mean the codes. Only for a digit written
	there: a `char` variable's code, a constant's and a letter's are asked for on purpose.

- It works for every keyword type, the named numeric types of §3 (`Half`, `Int128`, `UInt128`,
	`BigInteger`, `Complex`) included, and a user-defined `explicit` operator counts:
	`long(big)` on a `BigInteger`, `Half(1.5)`. With more than one value, a named numeric type
	with constructors makes an object instead: `Complex(1, 2)`.
- Calling an **enum** type is its cast: `DayOfWeek(3)`, and `int(DayOfWeek.Monday)` back. An
	enum has no constructors, so this cannot be mistaken for making an object
	([interop §1](dotnet-interop.md#making-an-object-call-the-type)).
- It covers C#'s other explicit conversions to those types: unboxing (`int(o)` of an `object`
	holding an `int`; the box must hold exactly that type, or an enum of it) and the reference
	downcast (`string(o)`), each checked as it runs (`InvalidCastException`).
- A **nullable value** is cast through its value, as C#'s explicit nullable conversion does:
	`int(x)` of a `long?` or a `DayOfWeek?`, `DayOfWeek(e)` of an `int?`. A null has no value to
	take: `InvalidOperationException`.
- One value only: `int(1, 2)` is RQ0111.
- **Other .NET types** (*decided and built 2026-12-20,*
	[#24](https://github.com/MadQ/Reqq/issues/24)): a call on a type that is neither a keyword
	type nor an enum, `TimeSpan(x)`, runs the type's constructors first, and the type's cast
	when no constructor takes the one value. Where both would fit, the constructor wins, so
	`Foo(x)` is never ambiguous and makes an object, as calling a type always has
	([interop §1](dotnet-interop.md#making-an-object-call-the-type)); the cast is the fallback
	that lets every type be called one way.
	- The fallback is C#'s whole cast `(T)x`, as `int(x)` is: the type's user-defined `explicit`
		operators, and also unboxing (`TimeSpan(o)` of an `object` holding one) and the reference
		downcast (`Version(o)`), each checked as it runs. A value that is already of the type is
		itself, not a copy, as with `(T)x`.
	- Only for one value given by position: two values, a named argument or a `ref`/`out` one
		make a constructor call, as before.
	- A null literal is never cast: `Foo(null)` that no constructor takes is the constructors'
		error, not a null.
	- Text that no constructor takes is read, as by `int("10")`: `TimeSpan("1:30")`. With no cast at
		all, the error is the constructors' (RQ0102 or RQ0130).
	- *Not yet:* a `dynamic` value is matched against the constructors alone when the line runs;
		the fallback to the cast is not made there.

### Strings

- Number → string happens **only** through concatenation and interpolation, and is the one
	implicit conversion to string in the language.
- String → number is **always** explicit: the cast `int(s)`, or .NET's `int.Parse`, `double.TryParse`, ….

## 5. Operators

### Arithmetic

| Operator | Meaning | Notes |
|---|---|---|
| `+ - * /` | C# semantics | `/` on integers truncates: `7 / 2` = `3` |
| `%` | remainder | C# `%`, not Rexx's integer division |
| `**` | power *(adopted, subject to change)* | integers: exact, checked; floating: `Math.Pow`; `BigInteger.Pow` |
| unary `-` `+` | C# semantics | |

Rexx's `//` (remainder) is dropped. There are no `++`/`--` operators: `--` starts a comment.

`**` in detail (no C# operator to copy):

- On integers it multiplies exactly, checked by `#checked` like `*`. A negative exponent has no
	integer result and is run-time error RQ1001; `2.0 ** -1` is how to ask for `0.5`.
- On `float` and `double` it is `MathF.Pow` / `Math.Pow`.
- On `decimal` it multiplies exactly for a whole-number exponent (a negative one divides:
	`2m ** -2` is `0.25`) and throws `OverflowException` past `decimal`'s range. A negative exponent whose result is too
	small for `decimal`'s scale gives `0` (`2m ** -96`), not an overflow; one too large is
	`OverflowException` (`0.5m ** -200`), not a division by zero. A fractional
	exponent is RQ1001: `decimal` has no exact root.

### Comparison

| Operator | Meaning |
|---|---|
| `=` | equality: C# `==` semantics, including overloaded `operator ==` |
| `<>` | inequality: C# `!=` |
| `< > <= >=` | C# semantics |

- `=` is assignment at the start of a clause and equality inside an expression, as in Rexx.
- Strings compare **ordinally**. Rexx's numeric string comparison (`"1" = "01"` is true) is
	gone together with string arithmetic.
- Comparing values of unrelated types (`1 = "1"`) is a compile-time error where the types
	are known.
- Rexx's strict comparisons (`==`, `\==`, `>>`, …) are dropped. Writing `==` is an error:
	`did you mean '='?`

### Null tests: `is null`, never `= null`

In C#, `foo == null` calls an overloaded `operator ==` and can give surprising results
(the old workaround was `(object)foo == null`; today it is `foo is null`). Reqq makes the
safe form the only form:

```rexx
if customer is null then …
if customer is not null then …
if customer = null then …        -- error: did you mean 'customer is null'?
```

- `is null` / `is not null` always test the reference (or `HasValue`), never call
	`operator ==`.
- `is null` sees the real value: a null string is `is null` even though it *reads* as `""`
	([language design §5](language-design.md#5-null-and-absence)).

### Same object: `is same as`

*Decided and built 2026-12-20* ([same object](../language/expressions.md#same-object)). Whether two values are one object, never calling
`operator ==`, as `is null` never does:

```rexx
first = List of int()
second = first
if second is same as first then say "one list"
if List of int() is not same as first then say "another list"
```

- **The spelling is `a is [not] same as b`**, `is` as in `is null`. *Why:* `=` is C#'s `==`, which
	a type may overload to compare values, so identity needs a form of its own, and a word fits
	"words over symbols". `same as` after `is` cannot be a type test (`x is Customer`), as `as`
	never follows a type there. *Rejected:* `a is b`, which is the type test; `is identical to`,
	which reads as "equal in every field"; `a same as b`, which needs `not ( … )` to negate.
- **It is C#'s `object.ReferenceEquals(a, b)`:** two nulls are the same, a null and an object
	are not. `a is same as null` is `a is null`.
- **A value type or a string is an error** (RQ0204, when the script compiles): `1 is same as 1`,
	two `DateTime`s, two strings. Use `=`. *Why:* a value type has no identity, so C#'s answer
	(each side boxed apart, always false) is never what was meant; and whether two equal strings
	are one object depends on interning: a literal is interned, a string a script makes as it runs
	is not, so `"ab" is same as "a" || b` would be `False` with `b = "b"`. When this was decided
	the tiers also differed (the IL tier's literals were interned and the interpreter's were not);
	§3 *String literals are interned* settled that, and the rule stands on the first reason.
- **When the type is known only as the line runs** (`dynamic`, `object`, an interface, `Enum`,
	`ValueType`), a value type or a string held there is a run-time error (RQ1018), by the same rule:
	the answer never depends on boxing or interning.
- *As built:* `same` is a keyword only between `is` and `as`, so `x is same` still tests for a
	type named `same` and `same = 3` is a variable. The right operand binds as tightly as
	comparison's (`a is same as b and c` is `(a is same as b) and c`). A side whose type settles it
	lowers to `object.ReferenceEquals`; one checked as it runs, to `DynamicOperations.SameObject`.
	Both are plain calls, so the tiers share them. RQ0204 is reported once for the clause, even when
	both sides lack an identity.

### Logical and bitwise: words, overloaded like C#'s `&` and `|`

| Operator | On `bool` | On integers |
|---|---|---|
| `and` | logical, short-circuit | bitwise and |
| `or` | logical, short-circuit | bitwise or |
| `xor` | logical | bitwise xor |
| `not` | logical | bitwise complement |
| `shl`, `shr`, `ushr` | — | shifts (`<<`, `>>`, `>>>`) |

C# already overloads `&` and `|` across `bool` and integers; Reqq does the same with words,
with the static type deciding. On dynamic values the run-time type decides.

### Concatenation

Blank, abuttal and `||` (see [language design §6](language-design.md#blank-concatenation-and-abutment)).
`+` on two strings is an error: `'+' does not concatenate; use '||' or a blank`.

### Compound assignment

**Must-have**: developers coming from C#, C, C++ or Java expect it.
`+=`, `-=`, `*=`, `/=`, `%=`, `**=`, `||=`, with C# semantics (including the implicit
narrowing cast C# applies to `b += 1` on a `byte`).

### Precedence (high to low, proposed)

| Level | Operators |
|---|---|
| 1 | member access `.`, call `f()`, index `[ ]`, functional cast `int()` |
| 2 | unary `-` `+` `not`, `await` |
| 3 | `**` (right-associative) |
| 4 | `* / %` |
| 5 | `+ -` |
| 6 | `shl shr ushr` |
| 7 | concatenation: abuttal, blank, `||` |
| 8 | `< > <= >= = <>` |
| 9 | `and` |
| 10 | `xor` |
| 11 | `or` |
| 12 | `default` |

Concatenation sits below arithmetic and above comparison, as in Rexx, so
`say "Total:" a + b` prints the sum and `if name || suffix = expected` compares the
concatenation.

## 6. Overflow, division and formatting

### Overflow: checked by default

C# defaults to **unchecked** integer arithmetic: `int.MaxValue + 1` silently wraps. That is
the same class of silent surprise this model is trying to remove. So:

- Reqq defaults to **checked** arithmetic (`OverflowException`).
- `#checked off` opts a file out, for code that wants wrapping (hashing, bit tricks).
	There is no block-level form (*decided 2026-12-20*): code that wants wrapping goes in a
	module of its own with `#checked off`, which keeps one switch per file to read.
- *Decided 2026-12-16:* `#checked on` and `#checked off`, `on` the default; `on` lets code run
	by `interpret` turn checking back on. Like `#abutment`, it comes before the first clause
	(RQ0031), takes `on` or `off` (RQ0032), and holds for the whole file, its procedures and
	lambdas included. It covers integer `+ - * **` and unary `-`, explicit numeric conversions
	(`byte(x)`), compound assignment, enum arithmetic, a loop's step, and operations on
	`dynamic` values, `byte(d)` of one included: a cast of a `dynamic` value is C#'s explicit
	conversion of its run-time type, as `(byte)d` is. `decimal` throws either way, as in C#, and
	a constant that does not fit is RQ0108 either way, an enum constant (`DayOfWeek(4294967297)`)
	included.
- Code run by `interpret` takes the script's setting unless it has its own `#checked`; in the
	REPL, an entry's `#checked` holds for the entries after it. Both as `#abutment` does.
- Cost: the IL tier emits `add.ovf`/`mul.ovf`/`conv.ovf.*`, which is a branch-predicted
	flag check. Negligible for scripts; measurable only in tight numeric loops, which can opt
	out.
- Constant expressions that overflow are compile-time errors either way (as in C#).

### Division by zero

As in C#: integers and `decimal` throw `DivideByZeroException`; `float`/`double` produce
`±Infinity` or `NaN`.

### Culture

Same as C#: formatting and parsing use the **current culture** by default, so `1.5`
concatenates as `1,5` on a German machine.

- `#culture <name>` pins the culture for a file: `#culture invariant`, `#culture nl-BE`.
	It applies to concatenation, interpolation and Reqq's built-in parse and format functions.
- .NET APIs called directly (`double.Parse(s)`) keep their own .NET behaviour; Reqq does not
	patch the BCL.
- A host can set the default culture for the scripts it runs.
- *Decided 2026-12-16:* the name is `invariant` or a culture .NET knows (`nl-BE`, any case),
	checked when the script is compiled: an unknown one is RQ0190. Like `#checked`, it comes
	before the first clause, holds for the whole file, is taken by code run by `interpret`
	unless that code has its own, and in the REPL holds for the entries after the one that
	sets it. What it covers today is `say`, concatenation and interpolation: `parse` changes
	case with the invariant culture's rules, whatever the run's culture ([language design
	§7](language-design.md#parsing-text-parse), decided 2026-12-16), and Reqq has no format functions yet. It does
	not change the thread's culture, so `x.ToString()` and `double.Parse(s)`
	still format and parse in the host's: Reqq does not patch the BCL. *Not yet:* a
	`#culture current` that turns a pinned culture back into the host's.

An invariant-by-default rule was considered (see [§9](#9-considered-and-rejected)).

## 7. Runtime representation: `ReqqValue`

Statically typed code uses .NET types directly. Untyped locals get an inferred type, so
`ReqqValue` only appears where a value is genuinely dynamic: locals declared `dynamic`, REPL
top-level variables, variables exposed to `interpret`, and the hosting boundary.

### Untyped locals are inferred

```rexx
x = 1            -- x is int
x = 2.5          -- error: cannot convert double to int
```

Like C# `var`, the first assignment fixes the type. A local that should hold values of any
type is declared `dynamic`: `anything as dynamic`. REPL top-level variables stay dynamic so
that redefining them at the prompt keeps working.

### Layout: 16 bytes, tag in the reference slot

```csharp
public readonly struct ReqqValue
{
	// null            → the value is null
	// a TypeTag       → an inline primitive stored in bits; the tag says which
	// any other object → the value itself (string, decimal, BigInteger, user object, …)
	private readonly object? obj;
	private readonly ulong bits;
}
```

- Inline primitives (no allocation): `bool`, `char`, `sbyte`…`ulong`, `nint`/`nuint`,
	`float`, `double`, `Half`.
- Boxed (in `obj`): `string`, `decimal`, `Int128`/`UInt128`, `BigInteger`, all other value
	types and all reference types.
- A type test is a **reference comparison** against a static tag singleton
	(`ReferenceEquals(obj, TypeTags.Int32)`), and the tag object can carry per-type operation
	tables.
- 16 bytes is passed in two registers on x64 and Arm64.

Caveat: a 16-byte struct is not written atomically. A `ReqqValue` shared between threads
without synchronization can tear. Shared state must go through synchronized types; the
documentation will say so.

Alternatives considered:

- **24 bytes with an explicit kind enum.** Simpler to read, 50% larger, and a kind check is
	no faster than a reference compare.
- **NaN-boxing** (8 bytes). Not possible with GC references in .NET.

### Dynamic operations

- A binary operation on two `ReqqValue`s applies C# rules to the **run-time** types, as C#
	`dynamic` does: `1 + 2.5` is `3.5` (`double`); `1 + "2"` is a run-time error.
- Each operation site has a **call-site cache** keyed by the pair of tags it has seen. The
	interpreter uses it to skip type dispatch; the IL tier emits a guard plus the direct
	operation for the cached pair, falling back to the general path when the guard fails.

## 8. Open questions

None at present. The last three are decided:

1. ~~The functional cast on other .NET types~~: constructors first, the cast as the fallback
	(§4, decided and built 2026-12-20, [#24](https://github.com/MadQ/Reqq/issues/24)).
2. ~~Spelling of general reference equality~~: `is same as` (§5, *Same object*, decided
	2026-12-20). Its follow-up, interning the interpreter's string literals, is decided too (§3,
	*String literals are interned*).
3. ~~A block-level opt-out for checked arithmetic~~: none; a module with `#checked off` (§6,
	decided 2026-12-20).

Decided (2026-12-08): untyped locals are inferred; checked by default with `#checked off`;
`**` is power (subject to change); compound assignment is a must-have; `= null` is an error
in favour of `is null`; culture follows C# with `#culture <name>`.
Decided (2026-12-11): the functional cast for keyword types and enums (§4).

## 9. Considered and rejected

- **Rexx string arithmetic** (`"10" + 1` = `11`). Silent coercion with rules nobody
	remembers. Rejected.
- **`NUMERIC DIGITS`** (arbitrary-precision decimal arithmetic for every number). Slow by
	default and foreign to .NET. If wanted, an arbitrary-precision decimal type can come later
	as a library type, without changing the core model.
- **Decimal-by-default literals** (`1.5` as `decimal`). Would make `0.1 + 0.2 = 0.3` true,
	but breaks C# expectations and every `double`-based .NET API. Rejected in favour of C#
	literals; `1.5m` remains one character away.
- **`+` as string concatenation** (C#). Order-dependent results; rejected in favour of
	separate concatenation operators.
- **Invariant culture by default.** Avoids `1,5` surprises, but differs from every .NET API
	a script calls. Rejected in favour of C#'s behaviour plus `#culture`.
- **Dynamic untyped locals.** Most Rexx-like, but slower and errors move to run time.
	Rejected in favour of inference.

## Change log

- 2026-12-08: first draft.
- 2026-12-08: decided inference, checked arithmetic, `**`, compound assignment, `is null`,
	culture.
- 2026-12-08: samples switched to double-quoted strings (`'…'` is now a `char`, as in C#).
- 2026-12-08: `dynamic` locals are declared `name as dynamic` (declaration syntax decided in
	the language design, §4); closes open question 4.
- 2026-12-09: §5 `**` at run time, with the interpreter: integers exact and checked, a negative
	integer exponent is RQ1001; `decimal` exact for whole-number exponents, RQ1001 otherwise.
- 2026-12-09: §5 a `decimal` to a negative power too small for its scale gives `0`, not an
	overflow, and one too large `OverflowException` (review of the interpreter branch).
- 2026-12-11: §4 the functional cast is decided for keyword types (the named numeric types and
	user-defined explicit operators included) and enums; other .NET types stay open (open
	question 1). A string is never cast: RQ0145 points to `Parse`.
- 2026-12-11: §4 implemented, with unboxing and the reference downcast, which C#'s cast also
	does.
- 2026-12-11: §4 a cast takes a nullable value too, through its value (review of slice 2a).
- 2026-12-14: §5 `await` joins the unary operators' level (interop slice 4d4).
- 2026-12-16: §6 the `#checked` and `#culture` directives decided: spelling, placement, what they
	cover, and how `interpret` and the REPL take them. An unknown directive is an error (RQ0041).
- 2026-12-16: §6 review of the directives: a cast of a `dynamic` value to a number or an enum is
	C#'s explicit conversion (it was the implicit one, so `byte(d)` failed for an int that fits),
	checked as `#checked` says; an enum constant that does not fit is RQ0108 under `#checked off`
	too.
- 2026-12-20: §5 *Same object*, settling §8's question 2 (not built yet): `a is [not] same as b`
	is `object.ReferenceEquals`; a value type or a string is RQ0204 (RQ1018 when it shows only as
	the line runs), as identity of a box or a string depends on boxing and interning, which the
	tiers do differently. New open question: interning the interpreter's string literals.
- 2026-12-20: *Same object* built: `same` is a keyword only between `is` and `as`; RQ0204 once
	per clause; conformance cases in `same/`.
- 2026-12-20: §3 *String literals are interned*: the interpreter interns them as the IL tier's
	`ldstr` does, so a .NET call that compares references agrees on both tiers; closes the question
	left by *Same object*, whose rule for strings now rests on literals and computed strings
	differing.
- 2026-12-20: Review of *String literals are interned*: its cost is stated as it is (an interned
	literal is never freed, where an unloaded script's `ldstr` literals are) and accepted; not
	interning `interpret` code was rejected.
- 2026-12-20: §8's last questions closed. §4: a call on another .NET type runs its constructors
	first and its explicit conversion as the fallback (not built yet,
	[#24](https://github.com/MadQ/Reqq/issues/24)). §6: no block-level `#checked`; code that wants
	wrapping goes in a module with `#checked off`.
- 2026-12-20: §4 *Other .NET types* built ([#24](https://github.com/MadQ/Reqq/issues/24)).
	Decided along the way: the fallback is C#'s whole cast, unboxing and the reference downcast
	included, as `int(x)`'s is; one value by position only; a null literal is never cast; text a
	type parses is RQ0145. A `dynamic` value still meets the constructors alone.
- 2026-12-23: §7: a cast of a `dynamic` value (`long(d)`, `Half(d)`) finds the explicit operators the
	types define, as C#'s `(long)d` and a declared value's cast do; it took the predefined
	conversions only, so a `BigInteger`, `Half` or `Int128` in a `dynamic` did not cast.
- 2026-12-29: §4 a cast of a string reads it, by the rule and the code of a typed `parse` target, for every type one takes;
	RQ0145 is left for a type with only a `Parse` of its own, and RQ0230 is new: `int('5')`. **Breaking:** `int('5')` was 53, and a
	`dynamic` value that holds text threw `InvalidCastException` in a cast to a number.
- 2026-12-29: §4 RQ0230 is a warning, and for every digit in single quotes that becomes a number, `n as int = '5'` and `'5' * 2` too, not for a cast
	alone. `int('5')` is 53 again, so nothing breaks.
