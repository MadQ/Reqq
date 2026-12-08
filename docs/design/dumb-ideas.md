# Dumb ideas

Ideas that might be brilliant, might be terrible, and haven't earned a place in the
[language design](language-design.md) yet. Nothing here is decided. An idea leaves this list
by being adopted (moved into a design note, with a link back) or rejected (kept here, with
the reason, so nobody proposes it again without new arguments).

Status values: **raw** (just written down), **promising**, **adopted**, **rejected**.

---

## 1. Try-calls: drop the `out` parameter, handle failure with `otherwise`

**Status:** promising

C# today:

```csharp
var num = int.TryParse("123", out var n) ? n : otherNumber;
```

Idea:

```rexx
num = int.TryParse("123") otherwise otherNum
```

### How it could work

- A **try-call** is a call to a method shaped `bool M(…, out T value)` that leaves out the
	trailing `out` argument.
- It evaluates to "a `T`, or absent": `true` gives the `out` value, `false` gives absence.
- `otherwise` already handles absence for null ([language design §5](language-design.md#5-null-and-absence)),
	so it handles a failed try-call the same way. One operator, one concept.
- It works for the whole BCL Try-pattern without any changes to .NET:

	```rexx
	port  = int.TryParse(text) otherwise 8080
	user  = cache.TryGetValue(id) otherwise loadUser(id)
	item  = queue.TryDequeue() otherwise leave
	```

### Questions

- **Without `otherwise`**: should `num = int.TryParse(s)` be an error, or throw on failure
	(turning every `TryX` into an `X` for free)? Throwing is tempting but surprising.
- **In conditions**: something to bind and test at once, e.g.
	`if int.TryParse(s) gives n then …`.
- **Several `out` parameters** (`bool TryX(…, out A a, out B b)`): the result could be a
	tuple `(A, B)`.
- **Overloads**: if a real overload matches the shorter argument list, the real overload
	wins, and leaving out the `out` argument is never considered.
- **Why not `else`**: `num = M(x) else other` would be ambiguous inside a one-line
	`if … then … else …`.
- **`otherwise leave`/`otherwise iterate`**: allowing control flow on the right side is
	powerful and a little scary.

---

## 2. Terminal escape sequences without the pain

**Status:** raw

Colors, cursor movement and the like are ANSI/VT escape sequences today, and even with `\e`
they read like line noise:

```rexx
say "\e[1;31mError:\e[0m file not found"
```

The idea is *some* way to make them easy to write and read. Nothing is designed yet; some
directions to explore:

- **Named sequences in interpolation holes**, e.g. a well-known object whose members are the
	sequences: `$"{term.bold}{term.red}Error:{term.reset} file not found"`. Needs nothing new
	in the language, only a library.
- **A string suffix or prefix** that enables a markup inside the string, such as
	`"[bold red]Error:[/] file not found"t` (Spectre.Console's markup, roughly). Lexer support
	is small (one more suffix), but it is a second language inside strings.
- **A `say` option**, so the markup belongs to output and not to every string.
- **Turning it off**: whatever it is should emit nothing when output is redirected or
	`NO_COLOR` is set, which favors something evaluated at run time over a pure literal.

### Questions

- Library (zero language cost) or syntax (shorter, checked at compile time)?
- Only colors and styles, or cursor movement, clearing and hyperlinks too?

---

## 3. Return a void call

**Status:** adopted without the discard variant (2026-12-08), see
[language design §7](language-design.md#procedures). The discard marker was left out until
real code shows a need for it.

C# refuses `return Foo();` in a `void` method when `Foo` is `void`, so leaving early after a
call takes three lines:

```csharp
if (whatever)
{
	Foo();
	return;
}
```

Oddly, C# already allows the same thing in expression-bodied form: `void Bar() => Foo();`
and `Action a = () => Foo();` are fine. Only the statement form is missing.

Idea:

```rexx
procedure bar(a as int, b as string)
	if whatever then return foo()       -- foo returns nothing: call it, then return
	if whatever then return void meh()  -- meh returns a value: discard it explicitly
	-- more code here
end bar
```

### How it could work

- **`return call`** where the call returns nothing, in a procedure that returns nothing: the
	call, then a plain `return`. Pure sugar; both tiers lower it the same way.
- **A value in a procedure that returns nothing** stays an error without a marker. A call
	clause may discard a result silently (`list.Remove(x)` as a clause), but `return meh()`
	reads as "return what `meh` returns", and quietly dropping it would mislead.
- With an **inferred return type** ([§7](language-design.md#procedures)), a procedure whose
	`return`s are all void calls returns nothing.

### Questions

- **The discard marker.** `_` (as in C#'s `_ = M()`) does not work: `return _ meh()` is `_`
	concatenated with `meh()`. Candidates: `return void meh()` (reads as "return void, after
	meh"), `return after meh()`, or no marker at all and leave the two-clause form
	(`meh(); return`).
- Is the discard variant worth a word at all, given `then do; meh(); return; end`?
