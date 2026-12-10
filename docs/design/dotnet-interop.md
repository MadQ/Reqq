# .NET interop

Status: **draft**, living document. Part of the [language design](language-design.md).

How a Reqq script uses .NET: naming types, making objects, reading and calling members, and
what the host lets it touch. The guiding principles decide most of it: C#'s semantics where
.NET is involved, a static story for the IL tier, sandboxed by default, and absence reads as
empty ([language design §2](language-design.md#2-guiding-principles)).

## Contents

1. [Decided](#1-decided)
2. [Proposed](#2-proposed)
3. [Slices](#3-slices)
4. [Open questions](#4-open-questions)

## 1. Decided

### Making an object: call the type

A type called like a procedure makes an object, as the functional cast `int(x)` already reads:

```rexx
sb = StringBuilder()
sb.Append("ahoy")
names = List of string()
raise ArgumentException("bad")
```

- The constructor is picked by overload resolution, like any call (§2).
- On a keyword type (`int`, `string`, `decimal`, …) the call is the functional cast, a
	conversion, as before. `decimal(5)` converts; the result is the same as C#'s `new decimal(5)`.
- A value type called with no arguments is its default value, as in C#.
- *Rejected:* a `new` keyword (`new StringBuilder()`). It would say "construct" up front, but
	it is one more word for what the type name already says, and Rexx never had it.

### Naming a type: what the host grants is in scope

Every type the host grants is in scope by its simple name, like C#'s global usings, and
nothing is written in the script to import it. A qualified name always works too.

```rexx
sb = StringBuilder()
same = System.Text.StringBuilder()
counts = Dictionary of (string, int)()
```

- Two granted types with the same simple name are an error that names both and suggests the
	qualified names. The error is at the use, not at the grant, so a host can grant two
	namespaces that clash in a name no script uses.
- Generic types are found by name and the number of type arguments: `List of int` is
	``List`1``.
- C#'s keyword types (`int`, `string`, `object`, …) and `dynamic` are always in scope.
- *Rejected:* an import in the script (`#using System.Text`). Explicit, but a line per
	namespace in every script, for types the host has already chosen to give it.

### What a script may use by default: a safe core

With no grants, a script may use a safe core of .NET:

- the primitive types, `string`, `object`, `Math`, `MathF`, `Convert`, `BitConverter`;
- `StringBuilder`, `Encoding`, `StringComparer`;
- `System.Collections.Generic`, LINQ (`Enumerable`), arrays, tuples;
- `DateTime`, `DateTimeOffset`, `DateOnly`, `TimeOnly`, `TimeSpan`, `Guid`;
- `Regex`.

Nothing that reaches outside the script: no file system, processes, network, environment,
reflection or threads, until the host grants them. The exact list is a public part of the
hosting API, and changing it is a deliberate change.

- *Rejected:* granting nothing by default (every host would repeat the same core list), and
	granting everything with sandboxing as an opt-in (it reverses "sandboxed by default",
	[language design §12](language-design.md#12-embedding)).

## 2. Proposed

How the decisions above would work. These are proposals for review, not decisions yet.

### Binding is static

Members are resolved by the binder, from the .NET metadata of the granted types, so the IL tier
emits a direct `call`, `callvirt` or `newobj`, and the interpreter calls a member it already
knows. Members of `dynamic` values are resolved at run time by the same rules, later (§3).

- **Overload resolution is C#'s:**
	- a candidate is applicable when every argument converts to its parameter implicitly (the
		numeric model's conversions, plus reference, boxing, nullable and user-defined implicit
		ones);
	- the better function member wins, with C#'s tie-breakers;
	- `params` arrays and optional parameters count, as in C#.
- **A member is one of:**
	- static, through the type: `Math.Max(a, b)`, `Math.PI`, `int.MaxValue`;
	- instance, through a value: `s.Length`, `s.ToUpper()`, `sb.Append(x)`;
	- an indexer: `list[0]`, `dict["k"] = 1`.
- **Properties and fields can be assigned:** `sb.Capacity = 64`. That replaces today's
	"assigning to a member or an index is not supported yet".
- **A method needs its parentheses.** `s.ToUpper` without `()` is an error that says so.
	Method groups come with lambdas and delegates.
- **A call as a clause** (`list.Add(x)`) discards its result, as for procedures
	([language design §7](language-design.md#procedures)).

### The sandbox checks members, not just types

Granting a type grants its members, inherited ones included, but a value of a type that is not
granted can only be held and passed on, never used. So `x.GetType()` is allowed, since it is a
member of `object`, but the `Type` it returns has no usable members, and reflection stays out
of reach through any granted type. A host type that derives from an ungranted one exposes the
inherited members through itself.

### Value types keep C#'s copy semantics

- **On the IL tier** this is free: a struct is a struct.
- **The interpreter** holds a struct that is not a primitive as a box in a `ReqqValue`. A
	mutating member called on a variable changes that variable's box. Every copy (an
	assignment, an argument, a return) makes a new box, except for `readonly` structs
	(`DateTime`, `TimeSpan`, `Guid`, …), which nothing can change, so a box can be shared.

### Null receivers

A member read or call on a null value is RQ1004: `'customer' is null; cannot read .Name`
([language design §5](language-design.md#5-null-and-absence)), not a
`NullReferenceException`. §5's absence rules (a null `string` reads as `""`, `.Count` of a
null collection is 0) come in a later slice, because each is a rewrite of its own in the
binder.

### Calls in each tier

- **The interpreter** calls through `MethodInvoker` and `ConstructorInvoker`, which are
	reflection without most of reflection's cost. A typed fast path for common shapes can come
	later, with benchmarks.
- **Under Native AOT**, the host must keep the types it grants from being trimmed. The hosting
	docs will say how.
- **A .NET exception** reaches the script as itself: the interpreter unwraps
	`TargetInvocationException`, so `catch e as FormatException` works the same on both tiers.

## 3. Slices

1. **Static members of granted types:**
	- type names and grants, with `ReqqEngine.Allow(…)` and the safe core;
	- `.NET` types in declarations (`sb as StringBuilder`, `items as List of int`);
	- making objects;
	- static and instance methods, properties, fields and constants;
	- indexers;
	- assigning to members and indexers;
	- overload resolution for methods that are not generic, `params` and optional parameters
		included;
	- RQ1004 on a null receiver;
	- struct copy semantics;
	- conformance cases on both tiers, and a page for each new diagnostic.
2. **Operators and absence:**
	- user-defined operators and conversions (`date2 - date1`, `=` on a type with
		`operator ==`);
	- enums, `Flags` included;
	- §5's absence reads;
	- `do over` any `IEnumerable`.
3. **`dynamic` member access:** the same rules applied to run-time types, with call-site caches,
	and the same sandbox check.
4. **Later:**
	- lambdas and delegates, and with them extension methods and LINQ;
	- generic method type inference;
	- try-calls for `out` parameters ([dumb idea 1](dumb-ideas.md#1-try-calls-drop-the-out-parameter-handle-failure-with-otherwise));
	- events, `async`, `using`, and named arguments.

## 4. Open questions

- **A name that is both a variable or procedure and a type.** Does the variable win (C#'s
	local-over-type rule)? And when a variable and its type share a name (`Color Color`), is
	`Color.Red` the type's member, as in C#?
- **The hosting API for grants:**
	- by type (`Allow<T>()`), namespace (`Allow("System.IO")`) or assembly;
	- whether a grant can take members away again (`File.Delete`);
	- whether `Expose("app", obj)` grants the object's type.
- **Regex in the safe core.** A pattern can backtrack for a very long time. Should scripts get a
	default match timeout, or should the host decide?
- **Named arguments.** C#'s `f(x, name: value)` uses a symbol, and `name = value` would read as a
	comparison. Is there a word for it, or are they left out?
- **Statics on keyword types.** `int.Parse(s)` and `string.Join(",", items)` mean the keyword's
	.NET type. The proposal is that keyword types work wherever a type name does.

## Change log

- 2026-12-10: First draft. Decided:
	- calling a type makes an object;
	- what the host grants is in scope by simple name;
	- the default grant is a safe core.

	The binding rules, the member-level sandbox, value-type copies and null receivers are
	proposed; the slices are listed.
