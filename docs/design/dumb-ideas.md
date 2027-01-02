# Dumb ideas

Ideas that might be brilliant, might be terrible, and haven't earned a place in the
[language design](language-design.md) yet. Nothing here is decided. An idea leaves this list
by being adopted (moved into a design note, with a link back) or rejected (kept here, with
the reason, so nobody proposes it again without new arguments).

Status values: **raw** (just written down), **promising**, **adopted**, **rejected**.

---

## 1. Try-calls: drop the `out` parameter, handle failure with `default`

**Status:** adopted for slice 4c (2026-12-13), as
[.NET interop §2, *Try-calls*](dotnet-interop.md#try-calls) describes. Decided: a try-call is a
`T?` without `default`, neither an error nor a throw, and a real overload wins. Binding in a
condition, several `out` parameters and `default leave` are still open, below.

C# today:

```csharp
var num = int.TryParse("123", out var n) ? n : otherNumber;
```

Idea:

```rexx
num = int.TryParse("123") default otherNum
```

### How it could work

- A **try-call** is a call to a method shaped `bool M(…, out T value)` that leaves out the
	trailing `out` argument.
- It evaluates to "a `T`, or absent": `true` gives the `out` value, `false` gives absence.
- `default` already handles absence for null ([language design §5](language-design.md#5-null-and-absence)),
	so it handles a failed try-call the same way. One operator, one concept.
- It works for the whole BCL Try-pattern without any changes to .NET:

	```rexx
	port  = int.TryParse(text) default 8080
	user  = cache.TryGetValue(id) default loadUser(id)
	item  = queue.TryDequeue() default leave
	```

### Questions

- **Without `default`**: should `num = int.TryParse(s)` be an error, or throw on failure
	(turning every `TryX` into an `X` for free)? Throwing is tempting but surprising.
- **In conditions**: something to bind and test at once, e.g.
	`if int.TryParse(s) gives n then …`.
- **Several `out` parameters** (`bool TryX(…, out A a, out B b)`): the result could be a
	tuple `(A, B)`.
- **Overloads**: if a real overload matches the shorter argument list, the real overload
	wins, and leaving out the `out` argument is never considered.
- **Why not `else`**: `num = M(x) else other` would be ambiguous inside a one-line
	`if … then … else …`.
- **`default leave`/`default iterate`**: allowing control flow on the right side is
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

---

## 4. Enum members without the enum's name

**Status:** adopted (2026-12-21), see [.NET interop §2, *Enums*](dotnet-interop.md#enums). The
questions below were answered there: overload resolution takes the bare name as it takes a lambda;
`dynamic` and `object` targets stay RQ0100; enums only. A `select` takes no value, so a `when` is a
comparison like any other (`when day = Monday`).

Where the type a value must have is already an enum, its members could be named alone. Given
a .NET enum

```csharp
[Flags] enum Foo { None = 0, Bar = 1, Meh = 2 }
```

the idea is that both of these work:

```rexx
thing as Foo = Bar or Meh          -- the target type says which enum
thing as Foo = Foo.Bar or Foo.Meh  -- the old way, still fine
```

The same goes for a field or property of type `Foo`, and for an argument to a `Foo`
parameter. Swift does this with a leading dot (`.bar`); Reqq would leave the dot out, since
it prefers words to symbols.

### How it could work

- **Binder only.** The binder knows the target type, so it rewrites `Bar` to `Foo.Bar`, and
	neither tier ever sees the short form. It costs nothing at run time, and the tiers cannot
	disagree about it.
- **The target type flows through the enum's own operators.** `Bar or Meh` has no type of its
	own, so the target `Foo` passes into both operands of `or`, `and` and `xor`, and into
	`not Bar`.
- **Places a target type comes from:**
	- an assignment to a typed variable, field or property;
	- an argument to a parameter;
	- a `return` in a procedure with a declared type;
	- the other operand of `=`/`<>` (`if thing = Bar`);
	- a `when` in a `select` on an enum value.
- **Shadowing: an error, not a silent choice.** Suppose `Bar` is both a member of the target
	enum and a variable in scope. Choosing either one silently would let a new variable change
	what an old line means. So that case is an error that asks for `Foo.Bar`, following "errors
	early and specific" ([§2](language-design.md#2-guiding-principles)).
- **Message-level diagnostics** (once they exist) could offer a code fix each way: shorten
	`Foo.Bar` to `Bar`, or spell `Bar` out as `Foo.Bar`. The REPL's completion could list the
	members once it knows the target type.

### Questions

- **Overloads.** When the overloads of a method take different enums at the same position,
	`M(Bar)` needs overload resolution with the bare name as a candidate in each one, as C#
	does for lambdas. Either try every overload, or allow the bare name only when all
	candidates agree on the parameter's type.
- **`dynamic` and `object` targets** have no enum to look in, so `Bar` is the ordinary "not
	found" error there. That is probably right, but the message should say why.
- **How far it reaches.** Should it cover static members of any type (`x as TimeSpan =
	Zero`)? C# has discussed "target-typed member access" along these lines. Limiting it to
	enums keeps it predictable.

---

## 5. Raise a text

**Status:** raw (2026-12-14). `raise` takes exceptions only for now
([language design §7](language-design.md#errors)).

Rexx scripts signal a condition with a word or a message, not an object. Making an exception
for every failure is C#'s ceremony:

```rexx
raise InvalidOperationException("no such user: " name)
```

Idea:

```rexx
raise "no such user:" name
```

### How it could work

- A text after `raise` throws a `ReqqException` with its own run-time ID and the text as its
	message, placed at the `raise` like any Reqq error, so `catch e as ReqqException` catches it
	and the host sees an ID.
- Only a value whose type is `string` counts; any other value that is not an exception stays
	an error, so nothing is converted silently.

### Questions

- **One ID or the script's own?** Every raised text would share one ID; a script might want to
	give its errors their own (`raise "E42" "no such user"`?).
- **Is it worth it?** `raise Exception("…")` is one word longer, and it says what is thrown.

---

## 6. Typed targets in a parse template

**Status:** adopted (2026-12-16), see [`parse`](language-design.md#parsing-text-parse). The questions
below were answered there: the run's culture; no word left is an error, or null for a nullable
type; any type .NET parses from text (`ISpanParsable`), and an enum by a member's name.

A target could carry a type, and the word it takes would go through that type's `Parse`:

```rexx
parse arg count as int, name
parse var line x as double y as double .
```

- It is explicit: the type is written where the word lands, so it is no silent coercion
	(principle 3), and it reads as a declaration does (§4).
- A word that does not parse is the type's own `FormatException`, placed at the `parse`.

### Questions

- Which culture: the run's (`ReqqEngine.Culture`, as `int.Parse` called by a script uses) or
	the invariant one, so a script's input reads the same everywhere?
- A missing word: `Parse("")` fails, so is it an error, the type's default, or a `T?`?
- Only types with a static `Parse(string)`, or any type a string converts to?

---

## 7. The clipboard as a property: `clip`

**Status:** raw (2026-12-16), from the owner. The general hook below is adopted (2026-12-19) as
the property form of `Expose` ([language design §12](language-design.md#12-embedding)); `clip`
itself stays raw. Its last question is settled with it: a script that declares an exposed name
is an error, not a variable that hides it.

Read and write the clipboard's text as if it were a variable:

```rexx
a = clip
clip = "copied from a script"
notes = clip.md
```

- `a = clip` reads the clipboard's text; `clip = a` sets it. A clipboard with no text reads as
	`""` (absence reads as empty, principle 5).
- A format after a dot: `clip.html`, `clip.rtf`, `clip.md`. Markdown is not a clipboard format
	of its own, so `clip.md` would convert one (HTML Format, say) to Markdown.
- It fits the Rexx feel: no `Clipboard.GetText()` call, no `using`.

### How it could work

- **A host property, not a language keyword.** .NET has no cross-platform clipboard: Windows
	has its own API, macOS `pbcopy`/`pbpaste`, Linux `wl-copy` or `xclip`. So the clipboard
	belongs to the host. The CLI and the REPL would provide it; an embedding app might provide its
	own, or none.
- **A general hook.** `clip` could be the first of the **global properties** a host registers
	through `Reqq.Hosting`: a name, a getter, an optional setter, each a call when the line runs.
	The CLI registers `clip`; a game host might register `score`. That gives the embedding API
	something useful too.
- **Sandbox.** The clipboard can hold passwords, so reading it is a capability the host grants,
	like a .NET type (language design §10). It is off unless granted.
- **Name lookup.** A global property is looked up after the script's own variables, so a
	script with a variable called `clip` keeps it. The binder can tell which one a name means, so
	the IL tier compiles it as a call.

### Questions

- Is the name a property (`clip`) or a call (`clip()`)? A property that changes on its own, and
	whose assignment has a side effect, reads like a variable but is not one.
  - musings: i'm thinking of introducing something like "special" Reqq "things"/extensions/addins, of which `clip` can be the first.
    - such "things" could be opt-in, used similarly to `requires`, so they can be lazy-loaded.
    - possibly a library of "things".
    
- What may be assigned: only text (principle 3, no silent coercion), or any value as `say`
	writes it?
- Formats: which ones, and is a conversion (HTML to Markdown) part of `clip`, or a separate
	function that takes `clip.html`? A converter is a dependency the core may not want.
- Beyond text: an image, a list of files?
- Is a variable called `clip` silently hiding the property right, or should that be a warning?

---

## 8. Allow pattern-matching / short-forms for `when`

**Status:** adopted (2026-12-23), from the owner, and built: [language design §6](language-design.md#patterns-after-is), which has
the answers to the questions below.

- e.g. `catch e when e is IOException or UnauthorizedAccessException` instead of `catch e when e is IOException or e is UnauthorizedAccessException`

It would hold wherever `is` does, not after `when` alone: `if x is int or long then …`.

The owner likes C#'s patterns for values too (2026-12-23): `a is >= 2 and < 10 or > 22 and < 30 and not 27 or 33` says what
takes some working out as `a >= 2 and a < 10 or a > 22 and a < 30 and a <> 27 or a = 33`.

### How it works (proposed, and agreed)

- **After `is` comes a pattern:** a type, a comparison with its left side left out (`>= 2`), or a literal (`33`, `"yes"`, `null`),
	joined with `not`, `and` and `or`, which bind in that order as everywhere, and brackets. No property patterns
	(`{ Length: > 5 }`), which are braces and symbols where `lam` or a plain comparison reads well.
- **Nothing breaks:** `is >= 2`, `is 33` and `is A or B` are errors today (RQ0105, RQ0019, RQ0140).
- **The value is evaluated once,** and the binder rewrites the pattern to the long form, so the tiers never see it.
- **Only literals and constants as values.** A variable would make `x is int and ready` a guess: a condition of its own, as it
	is today, or a value to compare with?

### Where the pattern ends

C# has two sets of words: `and` and `or` stay inside a pattern, `&&` and `||` end it. Reqq has one. `x is int and y > 3` works today
and must go on working, so an operand that cannot be part of a pattern (`y > 3`) ends it. That leaves one case with two
readings: `a is 1 or 2 and b = 3` is `(a is 1 or 2) and b = 3` to most readers, and `a is 1 or (a is 2 and b = 3)` by precedence. Proposed: an error
that asks for brackets, only where an `or` in the pattern is followed by an `and` outside it. An error can be relaxed later, but a
meaning cannot be changed.

### A warning for a part that does nothing

The classic slips have one thing in common: a part of the pattern changes no answer. A warning can say so without guessing
at style, "`or int` changes nothing here: did you mean `not (string or int)`?":

- **`x is not string or int`** is true for every value that is no string, an `int` included, so `or int` does nothing. C#
	warns of this one since C# 14 (CS9336), and so it needs no error of its own.
- **`… or 33 and not 27`** is `… or (33 and not 27)`: 33 is never 27, so `not 27` does nothing, and a 27 that an earlier part lets in
	stays in. C# says nothing about it (tried 2026-12-23).
- **`> 5 and < 3`** is never true.

It would not warn of a mix of `and` and `or` that is right, only because it has no brackets.

### Questions

- **A name that is both** a type and a variable of the script: the variable, as today, or an error, as RQ0208 is for
	enum members?
- **Enum members:** `day is Saturday or Sunday` follows from it, and reads better than anything Reqq has for it now, as
	`day = (Saturday or Sunday)` combines the two as flags. Is it part of this from the start?
- **Which equality** has a literal: that of `=`, so that `x is 33` and `x = 33` always agree? And a `dynamic` value?

---

## 9. Run a script by its name: register `.reqq` with Windows

**Status:** adopted (2026-12-23), from the owner. Asking for the grants a script needs,
registering, and the preview pane are built: [language design §12](language-design.md#12-embedding), the `reqq` command. So are
colours in the preview pane, with a handler of our own. `.rqproj` files are to come.

`fp C:/x` in cmd or PowerShell runs `fp.reqq`, as it would run `fp.cmd`, and a double-click runs it too.

### How it could work

- **`reqq --register` and `reqq --unregister`**, options because a bare `register` could be a script's
	name, and `#register` in the REPL. The command supplies that one, so an embedded REPL has none.
- **For the current user only**, so it needs no administrator.
- **A double-click runs the script** (agreed 2026-12-23). `.ps1` files open in an editor instead, for safety;
	here the sandbox and the question for grants do that work. When `reqq` owns its console, it waits for
	a key at the end, or the window would close on the output.
- **Explorer's context menu:** `Run`, `Run as administrator` (Windows' own `runas` verb), and perhaps
	`Edit`.
  - Also check if popular editors are installed, and offer to register for those too, for example
	`Edit in VS Code`.
- **The preview pane:** PowerToys hooks its source code previewer to an extension with one registry value
	per user, which registering could set for `.reqq`. Without PowerToys, Windows' own text previewer would do.
	Colours need Reqq support in PowerToys, or a preview handler of our own, which it became.
- `.rqproj` files, once there is such a format.

### Questions

- ~~`PATHEXT`: does `%PATHEXT%;.REQQ` expand as it should?~~ It does (tried 2026-12-23).
- ~~Do arguments, pipes and exit codes come through from both cmd and PowerShell?~~ They do, from Windows
	PowerShell too, and so does redirection.
- ~~How does PowerToys show an extension it does not know, and does an update of it keep the value?~~ As plain
	text, and it does, unless its own list has `.reqq` one day.
- ~~Which `reqq` is registered when there are several?~~ The one that ran `--register` last.
- **Remembered grants in a run as administrator:** any program of the user can write the file they are
	kept in, so an elevated run that believed it would hand that program the administrator's rights. So
	an elevated run keeps its own ([language design §12](language-design.md#12-embedding)).

---

## 10. `--dangerously-grant-all`

**Status:** adopted (2026-12-23), from the owner, and built: [language design §12](language-design.md#12-embedding), the `reqq`
command. Whether an administrator can forbid it is still open.

A switch that lets the script use every .NET type, and run programs, with no question asked.

### Questions

- What restricts it: administrators only, a UAC prompt? Asking for elevation may work backwards: it would
	make the one run with no sandbox also the one with the most rights. The opposite, refusing it in an
	elevated run, may be the safer rule.
- It should hold for one run only: never remembered, never part of what `--register` registers, and
	perhaps not offered in the REPL.
- The engine has no such grant: `AllowAssembly` refuses .NET's own assemblies on purpose
	([.NET interop §1](dotnet-interop.md#1-decided)). A mode of the engine, which any host could
	then switch on, or something only the command can do?

- Musings: The UAC prompt's purpose is to enter "footgun mode", so i don't think it's backwards.
	We need to add these "convenience" options. If Reqq ever goes public, we don't want to prevent
	people from adopting it because it's "Too strict to be usable". We're not here to prevent users
	from shooting themselves in the foot. We default to a sandboxing and safety stance on purpose, but
	if footguns is what the user wants, we'll warn them loudly and then let them have their way.
	Also, Windows now has a `sudo` command; we'll need to figure out how we handle `sudo reqq xyz`.

### Agreed (2026-12-23)

- **Two ways in.** For one run, the switch: typing its name is the consent, so it has no UAC prompt, only a
	loud warning on standard error. For good, a setting (`--footgun-mode on`, say), which takes one UAC prompt,
	or `sudo`, to switch on and is kept where only an administrator can write; runs are then not elevated.
	*Why not UAC for each run:* it does not only ask, it also gives the script an administrator's rights, and a
	scheduled task has nobody to answer it.
- **An elevated run is not refused it**, and `sudo reqq` takes the same options as any other run. Only the
	remembered answers to the question for grants are not used there, since another program could have written them.
- **The editor in idea 9's context menu:** one `Edit` item, for the editor chosen when registering, not one
	for each editor found.
- ~~Still open: whether the engine gets a mode for it, and whether the REPL offers it.~~ Both, see below.

- **Two settings** (agreed 2026-12-23). One is the user's own, with no UAC prompt, and elevated runs ignore it; the other is the machine's,
	which takes an administrator to switch on and holds for elevated runs too. This replaces the one setting with a UAC prompt above.
	*Why:* a check belongs where there is a boundary ([language design §12](language-design.md#12-embedding)). A program that can
	write the user's setting can already do all a script could with it; an elevated run is where that would give it more.

### Proposed, and agreed (2026-12-23)

- **What it turns off:** the list of .NET types, and the question for them, and `--address shell` is on. What it
	leaves: the language's own errors, and the types a script cannot use for another reason than the sandbox.
- **What it says,** on standard error, before the script starts and in every run, so that it is in a scheduled task's log too:
	that the script can do anything its user can, or anything an administrator can when the run is elevated. The
	setting needs the warning more than the switch does, since whoever runs the script may not be who set it.
- **It is remembered nowhere:** the switch does not become an *always*, and `--register` does not put it on the
	command line it registers.
- **The engine:** a mode of its own (`AllowEverything()`, say), which the command switches on. A host that wants no
	sandbox has to list assemblies today, and `AllowAssembly` refuses .NET's own.
	A script then finds a type by its full name in any assembly .NET can load, without the assembly named as
	`--allow 'System.Uri, System.Private.Uri'` must now.
- **The REPL:** as an option when it starts, `reqq --dangerously-grant-all`, and no `#` command. Otherwise a pasted line could turn it on.
- **The machine's setting is kept beside the elevated answers,** in `HKLM\Software\Reqq` on Windows, which only an administrator can
	write already ([language design §12](language-design.md#12-embedding)), and the user's beside the user's own answers. `reqq` says how to
	switch it off each time it warns.

### Questions

- ~~Which name for the setting?~~ `--footgun-mode on`.
- **Can an administrator forbid it,** for a machine many people use? The same place could hold a "never".

---

## 11. for "simple" `lam`s: optionally tersify† by inference.

**Status:** adopted (2026-12-23), from the owner, and built: [language design §10](language-design.md#terse-lambdas), which has the
answers to the questions below, all as proposed.

e.g.:
```reqq
shown = rows
	.Where(.changes.Count > 0)
	.OrderBy(.name)
```

i'm not married to the leading `.`s, but i feel it reads better; no surprising "where the hell did `changes` and `name` come from?!"


†I hereby coin this term.

### How it works

- **An argument that starts a name with a dot is a lambda** when a delegate with one parameter is expected there:
	`.Where(.changes.Count > 0)` is `.Where(lam r to r.changes.Count > 0)`. The dot means "of the item".
- **The lambda is the whole argument,** not the part around the dot, so `.Where(.old <> .new)` is one lambda, and both dots are
	the same item.
- **The dots earn their place.** Without them, a new variable `name` would change what `.OrderBy(name)` means, or need an
	error as enum members do (RQ0208). With them a reader sees where the name comes from, and so does the parser.
- **Nothing breaks:** an expression that starts with `.name` is an error today (RQ0019), after an open bracket on a line of its own too.
- **A line that starts with a dot still goes on with the one before it.** The two do not meet: that dot
	comes after a complete value, this one where a value is expected.
- **Lowered to an ordinary lambda** before overloads are resolved, so the tiers never see it.

Of the 13 lambdas in the [samples](../../samples/README.md), 8 could be written so. The other 5 pass the item itself to
something (`lam f to Path.GetFileName(f)`).

### Questions

- **The item itself** has no name after the dot. Keep `lam` for it, or a word, `it`? Proposed: keep `lam`: once an
	item needs a name, giving it a good one is worth the two words.
- **A call inside the argument:** in `.Where(.tags.Any(.name = "x"))`, whose `name`? The innermost lambda's (agreed 2026-12-23), and
	`lam` when the outer item is wanted. But `.Select(Path.GetFileName(.path))` must then be the outer call's, as `GetFileName`
	expects a string. So "innermost" means the innermost argument where a delegate is expected, which only the binder knows,
	and overloads that take either (a string or a delegate) make it harder.
- **Two dots side by side:** `.first .last` should join two values with a blank, but a blank before a dot is an error today
	(RQ0029), as it is most often a slip. Proposed: it stays one, and `$"{.first} {.last}"` is the way.
- **Outside an argument?** `byName as Func of (Row, string) = .name` expects a delegate too. Proposed: arguments only, at first.
- **Two parameters,** or none: `lam`, as now.
- **`do with`:** Visual Basic uses the same leading dot for `With thing … .Name = "x" … End With`. If Reqq ever wants
	that, the two would share the dot; is that a conflict, or the same idea?

---

## 12. Show the groups of a pattern by their background

**Status:** adopted and built (2026-12-24), see [language design §13](language-design.md#13-repl), *The groups of a condition*. From
the owner (2026-12-23).

In a condition such as `a is >= 2 and < 10 or > 22 and < 30`, give each group a background of its own, subtly:
`[a is >= 2 and < 10] or [> 22 and < 30]`. Its hue is that of the normal background, with the saturation or the luminance
adjusted, by how much contrast there is.

### How it could work

- **The parser knows the groups,** as `and` binds tighter than `or`; the `[ ]` above are nodes it already has. It would be more exact than
	any color of a word.
- **Where:** in the REPL, as an entry is typed (what the owner meant). It already colors from the parser, and a terminal can paint any
	background. The preview pane could follow, as its handler is our own. An editor's grammar can't: a theme's rules
	set a text's color, not what is behind it.
- **The shade needs the terminal's background,** which the REPL doesn't know: it uses the terminal's sixteen colors so that the theme decides.
	It can ask (the escape sequence OSC 11), once at the start. Where no answer comes, no groups are shown, rather than a guess that
	may be hard to read.

### Questions

- **Only patterns, or every `and` in an `or`?** `x > 1 and y > 2 or z` is misread just as easily.
  - Musing: every `and` in an `or`
- **Only where there is something to tell apart?** A lone `a and b` needs no background. Proposed: only with both words, unbracketed.
  - Musing: As proposed.
- **Groups in groups** (`not (1 or 2 and 3)`): a step further for each, or the outermost alone?
  - Musing: Let's try that and revisit later.
- **PrettyPrompt,** the REPL's line editor, takes a color for a piece of text: does it take a background as well, in 24-bit color?
  - Musing: Let's find out.
- **High contrast and color blindness:** a change of luminance is seen by more people than one of saturation. `NO_COLOR` turns it off
	with the rest.
  - Musing: agreed.


## 13. I actually really like `do i = 1 to 10 while x`. let's do that.

**Status:** adopted (2026-12-23), from the owner, and built: [language design §7](language-design.md#loops). It works after `over` too, and
`until` stays at the `end`.


## 14. Maybe change the multi-dimensional array syntax so the number of dimensions can be a variable?

**Status:** raw, from the owner. Now it is part of the type: `array 2d of int`
([language design §4](language-design.md#type-syntax)).


## 15. Make `RQxxxx` clickable links in the REPL.

**Status:** adopted and built (2026-12-25), from the owner: [language design §13](language-design.md#13-repl), *An error's ID is a link*.

## 16. Hitting `.` in the REPL to start a terse lambda should invoke auto-completion.

**Status:** adopted and built (2026-12-25), from the owner: [language design §13](language-design.md#13-repl), *Completion after a dot binds the whole entry*.

## 17. Add line numbers in multi-line statements?

**Status:** raw, from the owner.

## 18. I think I'm regretting the _default to dynamic in the REPL_ idea. 

**Status:** adopted and built (2026-12-25), from the owner: [language design §13](language-design.md#13-repl), *A variable no entry declared has the type of its
value*. The first two lines below now work as they are, and a later entry may still give `b` a value of another type.

```reqq
reqq> b = File.ReadAllLines(@"Reqq.Runtime.xml");
reqq> b.Count()
(1,1): error RQ1005: A dynamic value of type array of string has no member 'Count'; the extension method 'Count' needs a value whose type is known when the script is compiled: declare it with 'as Type'.
reqq> b as IEnumerable of string = File.ReadAllLines(@"Reqq.Runtime.xml");
reqq> b.Count()
2466
```

Using the explicit type is kind of inconvenient. Let's talk about this at some point.


## 19. Related to 18.: adding a `(make type explicit)` hint after the end of `b = ` line _might_ help. But this is that idea for "everywhere else".

**Status:** rejected (2026-12-25): with 18 built, a type rarely has to be written in the REPL, so there is little left to hint at.

## 20. Also related to 18.: In the REPL, maybe add macro aliases for types (user configurable): e.g., `reqq> b es = File.ReadAllLines(@"Reqq.Runtime.xml")`, where `es` could expand
    to `IEnumerable of string`. Or maybe use `#es` for alias? IDK. Let's think about it.

**Status:** rejected (2026-12-25), for the reason 19 was: `b = File.ReadAllLines(…)` has its type without a name for it.

## 21. This is probably a really bad one. The parens in `b.Count()` add nothing (except ceremony). Could/should we _not_ require the parens for methods with no parameters, even without `call`?

**Status:** raw, from the owner.

### I feel it fits Reqq's guiding principles very well, but it gets confusing if an object has both a `Foo` property and a `Foo()` method. But honestly, personally
    I would rather take the "imperfection" and accept both the benefits and disadvantages too. We could also make it either opt-in or opt-out, so pundits can have their way.


## 22. Create custom .net attributes for types, fields, consts, methods, properties, (events?), etc., so that a code generator can create pre-built `ReqqEngine` factories.

**Status:** raw, from the owner.

Also include a supporting infrastructure for this, as necessary. We might need to unseal `ReqqEngine` and related types so 
that the generator can build the required code.


## 23. Exposed properties and methods can run on several threads, so it's on the author of the exposed things handle synchronization. Should we add a way "auto-handle" that for the author?

**Status:** raw, from the owner.

For example, the author could provide either a `Lock` instance (or any other synchronization object?), or `Action<T>`s/`Func<T,TResult>`s for pre and post access to the exposed thing. It is still the author's responsibility to get the syncronization right. I haven't really thought this through yet. Let's discuss.

## 24. A debugger of Reqq's own: a debug adapter in `reqq`

**Status:** set aside (2026-12-26) for the .NET debugger, which can debug a script that `reqq --debug` runs ([how](visual-studio.md#running-and-debugging)). Written down for what that leaves out.

It would speak the Debug Adapter Protocol, as the language server speaks its own, and run the script on the interpreter with a check at each clause, where [interactive tracing](../language/trace.md#interactive-tracing) pauses now. It would give:

- **watches and conditions in Reqq,** where the .NET debugger takes C#, with `total.Value` for a variable that a lambda shares;
- **the code of an `interpret`,** a step at a time;
- **editors that Microsoft's debugger may not be used in,** such as VSCodium and Cursor.

The price is a whole debugger to write and keep: stepping, the calls that led there, variables, threads and `async`. And it would show the interpreter, not the IL tier.

## 25. A light bulb at an error, that fixes it

**Status:** adopted and built (2026-12-30), from the plan for [packages in editors](packages.md#in-editors): the three below, the fixes that change the text at the mistake, and turning a
warning off ([language design §13](language-design.md#13-repl)). Set aside: guessing which name a misspelled one was meant to be.

- **fetch the package** that an RQ0057 is about;
- **add the `use`** that an RQ0225 asks for;
- **write `requires package`** for the package that an RQ0226 names.

## 26. In `parse arg dir pattern . ; if pattern = "" then pattern = "*.cs"`, the `if...` is tedious. Let's tersify that to something more C#-like.

For example, like so: `pattern "" to "*.cs"`. And even

```rexx
pattern do 	-- or maybe 'switch' instead of `do`?
	""  to "*.cs"
	when .Length > 2 to [.Length..2]
	default "*.*"
end
```

In the above form, the new value is assigned directly to `pattern`. To assign it to another variable:

```rexx
new_pattern = pattern do
	""  to "*.cs"
	is > "abc" to "something"
	when .Length > 2 to .[..2]
	default "*.*"
end
```

We should also be able to extend `parse ...`, e.g. `parse arg dir pattern .Length is 0 to "*.cs"` . 

...and probably other related things I haven't even thought of yet.

### What came of it

**Status:** `or` in a template is adopted and built (2026-12-27): [language design §7](language-design.md#parsing-text-parse).
So are `change`, [Changing a value](language-design.md#changing-a-value-change), and `select` as a value, [Blocks](language-design.md#blocks) (both 2026-12-27). The three forms, in the order they were built:

```rexx
parse arg dir or "." pattern or "*.cs" count as int or 10 .

change pattern when "" to "*.cs"

change pattern
	when "" to "*.cs"
	when "src" or "lib" to "*.reqq"
	when .Length > 20 to "*.*"
end

new_pattern = select pattern
	when "" to "*.cs"
	when .Length > 20 to "*.*"
	default pattern
end
```

**`or` in a template** gives a target its value when there is none: the word is null or empty.

- Not `default` (`otherwise` then): it means null alone everywhere else, where a word that a template doesn't find is mostly `""`.
- Not `else`: in `if x then parse arg dir else …` it could belong to either.
- In templates only. In an expression `or` is taken, for `bool`s and for the bits of numbers: `int.TryParse("x") or 80` runs, and doesn't give 80. For the same reason
	there is no `pattern or= "*.cs"`.
- It does what `parse arg dir pattern .Length is 0 to "*.cs"` above is after. There, the `.` is a word to skip.
- **Breaking,** a little: after a target, `or` could be the name of another one.

**`change`** gives a variable a new value, and names it once.

- The verb says that the variable changes, which `pattern do` doesn't. `pattern "" to …` starts like two texts side by side, which joins them.
- When nothing matches, the value stays as it is, so it needs no `default`.
- It takes whatever can be assigned to, so a property and an element too: `change options.Pattern when "" to "*.cs"`. The object and the index are evaluated once, as with `+=`.
- It breaks next to nothing: `change pattern` was an error (RQ0022) but in the REPL, and `change` can still be a variable's name.

**`select` as a value** is for another variable, or for any place that takes a value. When nothing matches and there is no `default`, it is RQ1000, as for the `select` there is.

**`to`, and not `then`:** `then` does something, and `to` gives a value. `then` is followed by a clause everywhere, so the first `when` shows which of the two a `select` is. The wrong word gets an
error that names the right one.

**After `when`** comes a pattern, as after `is`, or a condition that starts with a dot, which stands for the value.

**A range in a pattern** can't be `1 to 9` then, as in `when 1 to 9 to "digit"`. `>= 1 and <= 9` says it now, and `1 thru 9` could one day (the owner's idea, and clearer than `to`).

Open:

- **The dot alone,** and `.[..2]` above. `change` has the dot before a name, `to .Trim()`, and leaves these two out for now.

**`select n` with `when … then`** came along: the `select` of clauses takes a value to test as well, which saves the `n is` in each `when`.

## 27. `if` as a value

**Status:** adopted and built (2026-12-28): [language design §7](language-design.md#blocks). From the plan of `select` as a value, 2026-12-27.

```rexx
size = if n < 10 to "small" else "big"
```

C#'s `n < 10 ? "small" : "big"`, in words. A `select` said it already, with more to type: `select when n < 10 to "small"; default "big"; end`.

- For it: it needs no `end`, no `;`, and no `default`, which reads as the operator without a `;` before it. `to` gives a value here too.
- Against it: a second way to say one thing, and `else` in an `if … then x = if … to … else …` needs a rule for which `if` it belongs to. The `else` of a
	value is required, which is the rule: the first one completes the value.

## 28. Tab brings the brackets of a call, and `{` in a string brings the `$`

**Status:** adopted and built (2026-12-28), with a blank after a keyword, and brackets and quotes that close themselves in the REPL ([language design §13](language-design.md#13-repl)). `|` is the caret:

| Typed | Becomes |
|---|---|
| `say int.TryPa`, Tab | `say int.TryParse(\|)` |
| then `"` | `say int.TryParse("\|")` |
| then `{` | `say int.TryParse($"{\|}")` |

### How it could work

- **The brackets of a call.** Completion knows the overloads: `Trim(|)` where one takes something, `ToArray()|` where none does. None where a `(` follows already.
	Built. The REPL places the caret (PrettyPrompt's `CompletionEdit`), and the editors take a *snippet*. Whether Visual Studio does has to be tried.
- **Typing over the closing one.** Visual Studio Code lets `)` be typed over only when it made the pair itself, unless `editor.autoClosingOvertype` is `always`, which the extension
	now sets for Reqq. In the REPL, `(` picks the item too.
- **Quotes.** Both editors close them already, and the REPL now does, brackets as well (`FormatInput`), with typing over them.
- **The `$`.** The language server can answer the `{` (`textDocument/onTypeFormatting`), the REPL in `FormatInput`.
	Built. Visual Studio Code asks only with `editor.formatOnType`, which the extension now sets for Reqq.

### Questions, answered 2026-12-28

- **When does `{` bring the `$`?** A string can want a real `{`, as in `"{ \"a\": 1 }"`, which a `$` breaks. So only in a string that is still empty, `"|"`, and one undo
	takes it back.
- **A method given as a value,** `xs.Select(int.Parse)`, wants no brackets. So none where the place takes a function, which the binder says.


## 29. Consider using `!` to run shell commands. It could probably be shortcut for `address shell`.

- Let's discuss.

**Status:** adopted and built for the REPL (2026-12-29), with the system's real shell: [language design §13](language-design.md#13-repl).

- **In the REPL only,** at the start of an entry: `!git status`. IPython has it too.
- **Not in a script:** there `address shell` says it in words, and words go over symbols ([§2](language-design.md#2-guiding-principles)).
- **It needs what `address shell` needs,** `#address shell` or `--address shell`, or it would be a way around that. Without it, the error says what to type.


## 30. A status line in the REPL, that shows the current folder and more

**Status:** raw (2026-12-29).

One the user can customize. Best would be if it stayed at the bottom, but how does that go with the terminal's scrolling?

- **Pinned to the bottom** takes a scroll region (`DECSTBM`), which everything that writes must respect: PrettyPrompt, which counts on the whole window, and each program an
	entry or a `!` ([29](#29-consider-using--to-run-shell-commands-it-could-probably-be-shortcut-for-address-shell)) starts, which may reset it. Whether the lines that scroll
	out still reach the scrollback is the terminal's choice.
- **A dim line above each prompt** needs none of that. It scrolls away with the entry, and so says later in which folder each one ran. The better start.
- **Customized how?** By a procedure that gives the text, rather than by a format language of its own. There is no file yet that the REPL runs at its start, to define it in.
- **The folder changes with `#cd`** (built 2026-12-29), which says the new one, as no prompt does. A `!cd` changes only its own shell's.


## 31. Code and VS need REPLs too.

**Status:** promising (2026-12-30). Shelved until after 0.3.0, as [#48](https://github.com/MadQ/Reqq/issues/48) (2027-01-01).

The REPL is there, in `reqq`. What an editor adds is the way from the script to it.

- **Visual Studio Code: `reqq` in its terminal.** The extension opens a script there already, so a command *Reqq: Open REPL* is little work, and it has the colors, the completion and Tab as they
	are. To be tried: whether PrettyPrompt draws well in that terminal, and which keys the editor keeps for itself, Ctrl+Space being one to look at.
- **The useful part is *Run Selection in REPL*:** the lines that are marked, or the clause at the caret, go to the open REPL, as Python's and PowerShell's extensions do. Text sent to a terminal arrives as
	typed keys, so closing brackets, completion and Enter in the middle of a block would all act on it. Sent as a paste it is one entry, if PrettyPrompt takes a bracketed paste: to be tried first, as everything hangs on it.
- **Visual Studio: every statement stays editable, and runs where it is** (the owner's idea, 2027-01-01). Alt+Enter runs the statement or block at the caret, and its output appears right below it. A bar in the left
	margin marks that block. It is a script, not a prompt with a history: to run something again, go there, change it and press Alt+Enter.
	- *Why not as C# Interactive:* there Up goes into the text above, where one can only select, and the history is on Alt+Up. The component it is made of,
		[Interactive Window](https://github.com/dotnet/interactive-window), makes each entry read-only once it has run, so it is the wrong base.
	- *Tried 2027-01-01, in a throwaway extension in 18.x, and it works.* The output is no text of the script but a view between its lines (`InterLineAdornmentTag`, which is public), so it is never saved. Since the script is a
		file, the language server gives colors, completion and errors as it does anywhere. The same editor works in a tool window.
	- *A second mode leaves the script's editor an editor only* (the owner's wish, 2027-01-01): Alt+Enter copies the block to a REPL window and runs it there, possibly with the blocks it depends on. Those are known, as the binder
		notes every use of a name. Running one again can do harm, so only those that have not run or have changed, and not unseen.
	- *The session is a process of its own.* An endless loop was stopped, and the session still had its variables. An endless `say` didn't block the editor, since the script waits while the output is not taken.
	- *Output goes stale.* It is dimmed when its statement changes. A statement that uses a variable of a changed one isn't marked, and `n = n + 1` counts on each time it runs: as in a notebook, the order of running
		counts, not that of the lines. *Reset* and *Run all above* are the remedies.
	- *An unfinished block takes all that follows it,* as the parser sees it: a `do` without `end` runs to the end of the script. To be decided.
	- *Alt+Enter* is the second key of the light bulb in Visual Studio's editor; Ctrl+. is the first and stays.
	- *Still to do:* copying from the output by keyboard, an error's line counted in the script, and input for a statement that asks for it.
- **Which folder, and which grants?** The script's folder, so that its `requires` work. The grants are the REPL's own to start with, as in the terminal (agreed 2027-01-01). Those of the open script, project or solution may take their place, so where they come from stays one exchangeable part from the start.
- **A notebook** is another thing, with cells and kept output, and an idea of its own.

**When:** after 0.3.0, and after the [documentation in the editors](language-design.md#13-repl). In Visual Studio Code the first step is *Open REPL*, and the trial of the paste.
