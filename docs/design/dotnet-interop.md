# .NET interop

Status: **draft**, living document. Part of the [language design](language-design.md).

How a Reqq script uses .NET: naming types, making objects, reading and calling members, and
what the host lets it touch. The guiding principles decide most of it: C#'s semantics where
.NET is involved, a static story for the IL tier, sandboxed by default, and absence reads as
empty ([language design §2](language-design.md#2-guiding-principles)).

## Contents

1. [Decided](#1-decided)
2. [How it works](#2-how-it-works)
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
- One value that no constructor takes is the type's cast, C#'s `(T)x`: its `explicit` operators,
	unboxing and the reference downcast ([numeric model §4](numeric-model.md#cast-syntax-the-functional-cast)).
	A constructor that takes the value wins, so the call makes an object whenever it can.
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

### Stating what a script needs: `use`

*Decided and built 2026-12-15* ([`use`](../language/use.md), [RQ0040](../diagnostics/RQ0040.md),
[RQ0177](../diagnostics/RQ0177.md)).

`use` states a .NET type a script needs. It is a **request, not an import and not a grant**:
the host still decides what a script gets, and a granted type is in scope by its simple name
with or without it (above).

```rexx
use System.IO.Directory, System.IO.File

do f over Directory.GetFiles(".", "*.reqq")
	say f File.ReadAllLines(f).Length
end
```

- A `use` the host granted changes nothing. One it did not grant is an error at the `use`,
	which says what the script needs. *Why:* the script's needs are on its first lines, and a
	script moved to a stricter host fails there, before anything runs, with the list of what to
	grant, rather than at its first use of each type.
- Using a granted type without a `use` stays allowed: `use` documents and checks, it is never
	required.
- *Why not an import:* rejected above. A `use` brings no name into scope that a grant does not.
- The `reqq` command adds its own fix to a missing grant, whether from a `use` or from a use of
	the type: `reqq: to grant what the script needs, run it with --allow System.IO.File`. A type
	outside the core library gets its assembly's name, as `--allow` needs it, and a name with a
	blank or a backtick is in single quotes, which PowerShell and the POSIX shells pass on literally.
	*Decided 2026-12-18, built 2026-12-19:* `--allow` and the REPL's `#allow` take a namespace too,
	when the name is not a type: `--allow System.IO`, or `--allow "System.IO, System.IO.FileSystem.Watcher"`
	for the namespace in that assembly. A script's `use` of a namespace gets the `--allow` of the
	namespace, with the name of an assembly that has it when the core library has none of its types,
	as a fresh `reqq` may not have loaded that assembly. *As built:* the namespace's types are
	looked for once the engine is made, still before the run, so a misspelt one fails there.
- `use` names types by their qualified names, several separated by commas; a simple name is
	RQ0019. *Decided and built 2026-12-25:* but for the namespace of a library that the script has, `use Dapper`, as many
	packages have one of a single word. The library says what the name means, so nobody has to guess. `use System`
	stays an error: .NET's own is far more than it seems to ask for. A nested type takes dots, as everywhere in Reqq, and one nested in a generic type is
	named without type arguments (`Dictionary.KeyCollection`) or, since 2026-12-24, as code names it,
	`Dictionary.KeyCollection of (K, V)`. A generic type is named by its
	definition, `use System.Collections.Concurrent.ConcurrentDictionary of (K, V)`, where only the
	number of type parameters counts.
- *Decided 2026-12-18, built 2026-12-19:* `use` names a namespace too, `use System.IO`, met only by a
	namespace grant of that namespace (*Granting a namespace*, below); one whose types the host
	granted one by one does not meet it, as the script asked for the whole namespace. Unmet, it is
	RQ0177, which names the namespace to grant.
- `use` clauses come first, before the script's first instruction (comments and directives may
	come before them); a `use` anywhere else, in a block or a procedure too, is RQ0040. `use` is
	the keyword only before a type's name, so `use = 1` is still a variable.
- A type a `use` names and the host did not grant is RQ0177 at the `use`, which names it as the
	`use` writes it (dots, `of (K, V)`), and the script's uses of that type then report nothing
	more, by its qualified name or its simple one. A type of the same simple name in another
	namespace of the core library is reported as without the `use`; one in another library is not, as the
	script asked for the one it means. A type used
	without a `use` is RQ0133 at each use, as before. A type that does not exist is RQ0101. The
	binder binds the `use` clauses before anything else, so this holds in a procedure's signature,
	which is bound before the top level.
- `RunResult.MissingGrants`: the types a script asked for or used that the host did not grant, as
	`Type`s, in source order and each once, a generic one as its definition, so a host can show
	them or pass them to `Allow`. It is what this compile found, not always all the script needs:
	the members of a value whose type is not granted are not looked at, so a type reached only
	through one (`File.OpenText(f).ReadLine()` needs `StreamReader` once `File` is granted) shows
	up on the next run. A `use` that lists every type is how a script says it all at once. The `reqq`
	command prints its `--allow` line from it.
- *As built:* a type is found among the granted types first, then among the public types of the
	loaded assemblies, then among those of the assemblies the process was started with, as RQ0133
	finds them. So `HttpClient`, `JsonObject` or `ZipFile`, in libraries nothing has loaded yet, are types
	to grant, not unknown names, whatever ran before in the process. By its simple name only .NET's
	own is found (`System` and below). Finding one loads its assembly, which runs none of its code.
	The names are read once per process (`LoadableTypes`, about 80 ms with the load), only for a name that is
	nothing else, so a correct script doesn't pay for it. A name that is a constant, a variable or an exposed
	name of the script's is never taken for a type that isn't granted. A host published as one file has no
	assemblies to look in, and sees the loaded ones alone. A namespace whose types are in several
	assemblies (`System.Net`) is granted from one of them; the types in the others are asked for when used.
	*Rejected:* a list of well-known names, which .NET outgrows, and looking there before the loaded
	ones, which makes every ordinary error slower.

### What a script may use by default: a safe core

With no grants, a script may use a safe core of .NET (`TypeScope.SafeCore`):

- C#'s keyword types, `Half`, `Int128`, `UInt128`, `BigInteger`, `Complex`, and `Nullable<T>`
	(what `int?` means);
- `Math`, `MathF`, `MidpointRounding`, `Convert`, `BitConverter`;
- `StringBuilder`, `Encoding`, `Rune`, `StringComparer`, `StringComparison`, `StringSplitOptions`;
- `DateTime`, `DateTimeOffset`, `DateOnly`, `TimeOnly`, `TimeSpan`, `DayOfWeek`, `DateTimeKind`,
	`Guid`;
- `Array`, `Enumerable`, `ValueTuple` of every arity, and the types LINQ's results are seen
	through: `IGrouping`, `ILookup`, `Lookup` and `IOrderedEnumerable`;
- the delegates `Action` and `Func` of every arity, `Predicate`, `Comparison` and `Converter`;
- the non-generic `IEnumerable`, `IEnumerator`, `ICollection`, `IList` and `IDictionary`, and
	`IComparable`, `IComparable<T>`, `IEquatable<T>`, `IFormattable`, which collections and values
	are seen through;
- the collections: `List`, `Dictionary`, `HashSet`, `Queue`, `Stack`, `LinkedList` (and
	`LinkedListNode`), `PriorityQueue`, `SortedDictionary`, `SortedList`, `SortedSet`,
	`OrderedDictionary`, `KeyValuePair` (both), `CollectionExtensions`, `KeyNotFoundException`,
	`Comparer`, `EqualityComparer`, `ReferenceEqualityComparer`, and the generic interfaces
	collections are seen through (`IEnumerable`, `IEnumerator`, `ICollection`, `IList`,
	`IDictionary`, `ISet`, their `IReadOnly…` forms, `IComparer`, `IEqualityComparer`,
	`IAlternateEqualityComparer`, `IAsyncEnumerable`, `IAsyncEnumerator`); and Reqq's
	`DefaultDictionary`, what `Dictionary of (K, V) default v` makes
	([language design §4](language-design.md#stems-are-replaced-by-indexed-collections));
- regular expressions: `Regex`, `RegexOptions`, `Match`, `MatchCollection`, `Group`,
	`GroupCollection`, `Capture`, `CaptureCollection`, `MatchEvaluator`, `ValueMatch`,
	`RegexMatchTimeoutException`, `RegexParseException` and `RegexParseError`;
- the exceptions a script catches and raises most ([language design §7](language-design.md#errors)):
	`Exception`, Reqq's own `ReqqException` (to catch and read; a script cannot make one), and what .NET's core throws: `ArgumentException`,
	`ArgumentNullException`, `ArgumentOutOfRangeException`, `ArithmeticException`,
	`DivideByZeroException`, `OverflowException`, `FormatException`, `InvalidCastException`,
	`InvalidOperationException`, `NotSupportedException`, `NotImplementedException`,
	`NullReferenceException`, `IndexOutOfRangeException`, `ObjectDisposedException`,
	`TimeoutException`, `AggregateException` and `OperationCanceledException`. Exceptions of the
	host's own areas (files, the network) come with its grants. What an exception's members
	return stays behind the sandbox: `TargetSite` is a `MethodBase` the script can hold but not
	use.

Nothing that reaches outside the script (`Regex.CacheSize`, the one setting of the process among its members, is read-only,
RQ0137): no file system, processes, network, environment,
reflection or threads, until the host grants them. The exact list is a public part of the
hosting API, and changing it is a deliberate change.

Every type is listed by name, never a whole namespace: `System.Collections.Generic` also has
public plumbing nobody would grant (`NonRandomizedStringEqualityComparer`,
`ObjectEqualityComparer`, `TreeSet`), and so has `System.Text.RegularExpressions` for its compiler
and source generator (`RegexRunner`, `RegexRunnerFactory`, `RegexCompilationInfo`,
`GeneratedRegexAttribute`). A namespace would also grow with each .NET, widening the sandbox
unseen. And finding a namespace's types meant reflecting all of CoreLib's 1,447 exported types,
10 ms of every cold start of `reqq`
([language design §12](language-design.md#the-reqq-command)).

- *Rejected:* granting nothing by default (every host would repeat the same core list), and
	granting everything with sandboxing as an opt-in (it reverses "sandboxed by default",
	[language design §12](language-design.md#12-embedding)).

### A regex has a match timeout

Decided and built 2026-12-19. A `Regex` a script makes, and a static `Regex` method it calls, get
`ReqqEngine.RegexTimeout` when the call names no timeout: one second unless the host sets it,
`Timeout.InfiniteTimeSpan` for none. The binder picks the overload that takes a timeout, adding
`RegexOptions.None` when the call names no options, and passes the engine's; a call that names
a longer one gets the engine's, and a `Regex`'s own methods use the timeout it was made with. A match that runs out
throws `RegexMatchTimeoutException`, which a `catch` may handle. The value is kept with the grants,
so a change compiles scripts again.

- *Why:* a pattern can backtrack for a very long time, .NET's default is no limit, and the
	process-wide setting would reach the host's own code.
- *Rejected:* leaving it to the host (the default stays unsafe), and taking `Regex` out of the
	safe core (too common a tool).
- **A call chosen when it runs** (a `dynamic` pattern) gets the same swap from the run-time binder.
- **A static method made a delegate** (a method group) is a lambda that calls the method as the script would, so it has the timeout
	too.
- **The engine's is a limit, not only a default** (decided by the owner, 2026-12-24). A script that names a longer timeout, or none,
	gets the engine's, without a word, as the pattern may well be fast enough. *Rejected:* an error, as a timeout can be worked out at run
	time. A script that may use everything keeps what it names: it could run the match on a thread of its own.
- **Not covered:** a `Regex` the host passes in, which has the timeout the host made it with. The limit is for one match, so a
	script can still spend any time on many.

### Granting a type: `ReqqEngine.Allow`

A host grants types with `engine.Allow(typeof(File), typeof(Path))`, on top of the safe core.

- **By type, or by namespace** (below).
- A generic type is granted by its definition, `typeof(List<>)`, and an array by its element
	type. A constructed generic, an array, a pointer or a by-ref type is an `ArgumentException`.
- The types nested in a granted type come with it.
- *Decided and built 2026-12-24* ([#31](https://github.com/MadQ/Reqq/issues/31)): **a nested type can be granted on its own**,
	and the types it is in are then names on the way to it, no more. With `Environment.SpecialFolder` granted, a script writes
	`System.Environment.SpecialFolder` or `Environment.SpecialFolder`, and `Environment.MachineName` is RQ0133. *Why:* a grant
	of the outer type hands over far more, here the environment variables and `Exit`. A granted type of the outer
	type's simple name wins over the way. A denied outer type closes it.
- **A nested type's simple name alone is not in scope,** however it was granted, and `use` does not bring it: the error says
	what to write. *Why:* it is as in C#, where it takes a `using` of its own, `use` is no import, and nested names are
	often vague by themselves (`Enumerator`, `Options`). *Rejected:* in scope only when granted on its own, so that a wider
	grant would break a script.
- **What a script is told to grant is the nested type,** in RQ0133 and `MissingGrants`, unless it uses the outer type too.
- **Types nested in a generic type.** *Decided and built 2026-12-24* ([#37](https://github.com/MadQ/Reqq/issues/37)): the type arguments of the whole path come after
	the whole name, the outer type's first and then the nested type's own: `Dictionary.KeyCollection of (string, int)`,
	`Dictionary.AlternateLookup of (string, int, int)`, `Dictionary.KeyCollection.Enumerator of (string, int)`.
	- *Why:* `of` comes last everywhere in Reqq, and the name is then the one `use` has. C#'s order would need parentheses,
		`(Dictionary of (string, int)).KeyCollection`, as `List of int.Enumerator` is a list of `int.Enumerator`.
	- *What it gives up:* the name does not say which part an argument belongs to, so `Crate.Lid of (int, int)` can be
		`Crate<int>.Lid<int>` and `Crate<int, int>.Lid`. That is RQ0132. None of the 551 nested types of .NET's runtime has such a twin.
	- *What had a meaning keeps it:* a variable of the outer type's name, a type nested in one that is not generic, and a
		member of such a type (`ImmutableArray.CreateBuilder of int()`) come first.
	- *Too few or too many type arguments, or none,* is RQ0141, with the form to write.
	- *One tuple type:* `List.Enumerator of (int, string)` counts as `List of (int, string)` does (language design §4), by the outer type's
		simple name only.
	- *Messages* name the type so too, where they said only `KeyCollection`.
- **Static members of a generic type.** *Decided and built 2026-12-24* ([#38](https://github.com/MadQ/Reqq/issues/38)): the type goes in parentheses,
	`(Comparer of int).Default`, `(Comparer of int).Create(…)`. A type in parentheses before a `.` is that type, whichever it is:
	`(Math).PI` is `Math.PI`.
	- *Why:* `of` takes the whole dotted name after it, so `Comparer of int.Default` is a `Comparer` of `int.Default`. It stays an
		error, RQ0101, which says how to write it. Guessing would be wrong for `List of Environment.SpecialFolder`, which has
		the same shape. Parentheses group a type already where one is expected.
	- *Only before a `.`:* `(Comparer of int)` alone is still RQ0140, and `(int)(5.5)` is no cast.
	- *A variable of the name wins,* as without the parentheses. Grants are the type's and its type arguments', as everywhere.
	- *A type nested in a generic one* keeps the one name it has: `(Dictionary of (string, int)).KeyCollection` is RQ0101,
		which says `Dictionary.KeyCollection of (string, int)`. So is `Dictionary of (string, int).KeyCollection`, which was
		accepted where a value stands, and nowhere else, until later that day. Its own static members, an enum's too, are `(Crate.Size of int).Large`.
	- *Also accepted, as it always was:* `Comparer of (int).Default`, since a list in parentheses ends the `of`. The guides use the
		form above.
- A script compiled before a grant is compiled again on its next run: the program cache keys on
	the grants, and the denials (below), as well as the source.

### Granting a namespace: `ReqqEngine.AllowNamespace`

*Decided 2026-12-18, built 2026-12-19.*

```csharp
engine.AllowNamespace("System.IO");                                    // core library and loaded assemblies
engine.AllowNamespace("System.IO", typeof(FileSystemWatcher).Assembly); // one assembly
```

- **A snapshot, taken at the call.** The grant is the public types of that namespace in the core
	library and every assembly loaded at the call, or in the one assembly named, as if each had
	been passed to `Allow`: generic definitions as definitions, nested types with the types they
	are in. *Why:* a namespace in .NET spans assemblies, and one not loaded yet has no types to
	find. A rule checked when a script compiles would see whatever happens to be loaded then, so
	the same script with the same grants could bind differently from one run to the next; a
	snapshot binds the same every time, and the scope stays a set of types. A host whose types
	live in an assembly that may not be loaded yet names it.
- **Exactly that namespace,** as C#'s `using`: `System.IO` grants none of `System.IO.Compression`.
	*Why:* a grant of a namespace and all below it would make `AllowNamespace("System")` grant
	reflection, processes, and everything else under it.
- A namespace with no public types where the grant looks is an `ArgumentException`, which catches
	a misspelt name.
- The grant is remembered as a namespace grant too, for a script's `use` of the namespace (*Stating
	what a script needs*, above). The namespaces a `use` asked for and the host did not grant are
	`RunResult.MissingNamespaces` (and `ReqqException.MissingNamespaces` for RQ1009), beside
	`MissingGrants`: each list is what its method takes, and a namespace is no `Type`.
- *As built:* the search without an assembly passes over dynamic and collectible assemblies (a
	compiled script is both); a plug-in in a collectible load context is granted by naming its
	assembly.

### Granting an assembly: `ReqqEngine.AllowAssembly`

*Decided and built 2026-12-19.*

```csharp
engine.AllowAssembly(typeof(Acme.Widgets.Widget).Assembly);   // every public type of the host's library
```

- **Its public types, as if each had been passed to `Allow`:** generic definitions as
	definitions, nested types with the types they are in. An assembly's types do not change once it
	is loaded, so the grant is the same whenever a script compiles, as a namespace's snapshot is.
	*Why:* a host with a library of its own for scripts would otherwise grant it type by type, or
	namespace by namespace, and miss the ones it adds later.
- **Each namespace its public types are in counts as granted** for a script's `use`, as
	`AllowNamespace` with that assembly would (*Stating what a script needs*, above): what the
	assembly has of it, not the namespace's types in other assemblies.
- **An assembly that ships with .NET is an `ArgumentException`:** one signed with the runtime's
	strong-name keys, public key token `7cec85d7bea7798e` (the core library) or `b03f5f7f11d50a3a`
	(the rest of the runtime, and the `System.*` packages built with it). *Why:* the core library
	alone holds `File`, `Environment`, `Thread` and reflection; a grant of it would pass over the
	safe core's point in one call, and a framework assembly is never the host's own library. Its
	types are granted by type or by namespace, where what a script gets is visible in the call.
	The check guards against an accident, not an attack: the host is trusted, and .NET does not
	verify strong names. *Why the key, not a marker:* the runtime's assemblies carry no metadata
	that says so (checked 2026-12-19); their keys are few and fixed.
- **The name is `AllowAssembly`,** beside `AllowNamespace`. *Why:* `Allow(typeof(Widget).Assembly)`
	would read as a grant of the type `Assembly`.
- As the other grants: a denied type stays denied (`Deny`, below); an assembly with no public
	types is an `ArgumentException`, which catches the wrong assembly; a dynamic assembly (one made
	with `AssemblyBuilder`, as a compiled script is) is an `ArgumentException`, having no fixed set
	of types; a script compiled before the grant is compiled again on its next run.
- *As built:* a host's own type that is denied reads to a script as a name never declared (RQ0100),
	not as a type it may not use (RQ0133): the binder looks for a type it could name in that error
	only in `System` namespaces, so a denial does not tell a script which of the host's types exist.
	The `reqq` command has no assembly grant; a script asks for a library with `requires library` (below).

### Granting everything: `ReqqEngine.AllowEverything`

*Agreed and built 2026-12-23.*

```csharp
engine.AllowEverything();   // no sandbox: for scripts trusted as the host's own code is
```

- **It fills in missing grants, and adds no names.** Where a script would get RQ0133 or RQ0177, it gets the type.
	*Why not every type in scope,* as if each had been passed to `Allow`: a name such as `Timer` would then be ambiguous
	(`System.Threading`, `System.Timers`), and hundreds of extension methods would compete with each other's and with LINQ's, so
	a script could stop compiling, or change its meaning, by getting more. This way it means what it means with the exact grants.
- **A simple name is one of .NET's own,** in `System` and below: the core library's, or else any other
	assembly's, and RQ0132 when several have it. That is the type RQ0133 would have named. Any other type is found by its full name.
- **A `use` does what the grant it asks for would:** it settles which of two types a name is, and brings a static class's extension
	methods. Here alone it is more than a statement, as there is no list of grants to make that choice. In a session it holds for the entries after it.
- **Types in assemblies not loaded are found too,** from the metadata of the files the process was started with: about 55 ms once
	per process, only for a script that names a type neither loaded nor in the core library. So what a name means does not
	depend on what happens to be loaded.
- `Deny` still holds, against an accident: with reflection granted, it stops nobody. `AllowInterpret`, `RegexTimeout` and the
	`address` environments are not types, and stay as the host sets them.
- It cannot be taken back; a host that wants both kinds of script makes two engines.

### Libraries of a script's own: `requires library`

*Decided and built 2026-12-24, for scripts the `reqq` command runs and for hosts ([reference](../language/libraries.md)).*

```text
requires library "lib/Acme.Widgets.dll"
use Acme.Widgets
```

- **The script names the file,** next to the `use` that names what it takes from it. *Why not a project file:* the owner wants Reqq projects
	in Visual Studio one day, and those will be real SDK-style MSBuild projects ([Visual Studio](visual-studio.md)), with its
	`PackageReference` and `ProjectReference`. A second, smaller format of our own would then be one too many; and a script of one file that needs
	one library should stay one file. ooRexx has the clause (`::requires "name" library`), and C#'s file-based programs have `#:package`.
- **A request, not a grant.** Nothing a script writes grants anything to it. The host's `Libraries` resolver answers, and there is none by default (RQ0053).
- **A library is a grant of everything:** its code runs as the host's own, and no check of names can hold it. So the question `reqq` asks says so, and
	is asked for each library by its full path.
- **One question, not two.** The `use` is met by the library, with no grant of the types: whoever lets its code run has nothing left to protect from
	its names.
- **Its types still need a `use`** (RQ0225), so that a library's `Timer` or `Path` does not make a name of the script's ambiguous, or
	change what it means, when the library is updated. The message names the library.
- **A namespace .NET has too is not met by the library** (RQ0177): a library with one type in `System.IO` would otherwise seem to grant it.
	The library's own types there are in scope.
- **A type that two libraries have** by one full name, as `Microsoft.Extensions.Logging` and its `Abstractions` do, is an error where the script names it
	(RQ0228). A `use` of the namespace is none: the script may not know of the type.
- **What a library needs** is loaded from beside it, but is not the script's (RQ0226). It asked for one library, and which others that one happens
	to use can change with its version.
- **Loaded with `Assembly.LoadFrom`,** into .NET's own context, for the life of the process. *Rejected:* a load context for each script, which could be
	unloaded and could hold two versions. The same type would then be two types, so a value could not go from one script to another or to the host.
- **Always, until it changes.** `reqq` remembers the answer with the file's SHA-256, in any run and not only an elevated one: the path
	`bin/Acme.dll` says less about what is in it than a script's own path does. The files the library needs are not watched, as they are known only once it has
	run. An elevated run therefore offers *once* alone, as an answer kept there must not be one that a program of the user's can change the meaning of.
- **`Deny` holds** for a library's types.
- **Found again at each run,** as modules are: the engine asks the resolver whether its answers are the same before it runs a program it kept.
- **In the REPL `#allow` takes the path,** as it takes a type's name, and a refusal names it. *Rejected:* the question. The REPL asks for no other grant, and
	an entry is typed again in one key.
- **The language server asks nothing and runs nothing.** *Built 2026-12-24.* A script opened in an editor must not run a library's code, so the server reads
	the file into memory and empties every method before .NET loads it. *Why:* not to call the code is not enough. A test library whose every piece of
	code reports itself showed two that ran in a check: a default value that an attribute of the library computes, and the module
	initializer, which .NET itself runs when a value of an enum of the library's is made. The file is not locked either, and can be built again.
	- *Each document has a load context of its own,* so two scripts may have two versions open. One that changed is loaded again.
	- *One with native code of its own in the file* (C++/CLI) is refused, as that runs when it loads. One compiled ahead of time (ReadyToRun)
		loses its native code and loads.
	- *Rejected:* `MetadataLoadContext`, which runs nothing either, but whose types are not the `typeof(…)` the binder compares with.
- **A default value is what the metadata has:** a parameter whose default an attribute of the library's own computes gets its type's default, as in C#.
- **Packages,** `requires package "Dapper" "2.1.35"`, are fetched, and then work as these do: [packages](packages.md).

### Taking a type away: `ReqqEngine.Deny`

*Decided 2026-12-18, built 2026-12-19.*

```csharp
engine.AllowNamespace("System.IO");
engine.Deny(typeof(File), typeof(Directory));    // the rest of System.IO, but not these
```

- **A denied type is never granted,** whatever grants it (a type, a namespace, the safe core) and
	in whichever order the calls come. It is then a type that is not granted, as without the grant:
	a value of it is held and passed on, its members are not used, and a `dynamic` value of it is
	seen as its nearest granted base. Nested types go with it, as they come with a grant.
- **Types only, not members.** *Why:* a member can be reached many ways (another overload, an
	inherited or interface member, a method group, a `dynamic` call, a sibling type such as
	`FileInfo.Delete`), and every one would have to honour the denial, on both tiers, for it to
	mean anything. A host that wants a type without one of its members grants a wrapper of its own.
- The safe core can be denied from too (a host that wants no `Regex`, §4).
- *As built:* a denied type is reported where a script uses it (RQ0133) or asks for it (RQ0177),
	but it is not in `RunResult.MissingGrants`: that list is what to grant, and the host has said it
	will not.
- A keyword type (`int`, `string`, `object`) is an `ArgumentException`: a script cannot do without it.

## 2. How it works

How the decisions above work. Proposed in the first draft, approved with slice 1 and implemented
in it, except where a point says otherwise.

### Binding is static

Members are resolved by the binder, from the .NET metadata of the granted types, so the IL tier
emits a direct `call`, `callvirt` or `newobj`, and the interpreter calls a member it already
knows. Members of `dynamic` values are resolved at run time by the same rules (*Members of
`dynamic` values*, below).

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
- **Properties and fields can be assigned:** `sb.Capacity = 64`. It replaced the earlier
	"assigning to a member or an index is not supported yet".
- **A method needs its parentheses** to be called. Without them it is a method group, which
	becomes a delegate where it is given a delegate type (*Method groups*, below), and is RQ0134
	anywhere else.
- **A call as a clause** (`list.Add(x)`) discards its result, as for procedures
	([language design §7](language-design.md#procedures)).
- **A variable wins over a type** of the same name, C#'s rule for a local.
- **A variable named like its type** (`Color Color`, C#'s rule; decided and built 2026-12-19): a
	member access through the name is the type's static member when every member of that name is
	static, and the variable's otherwise. `DayOfWeek = DayOfWeek.Friday` then `DayOfWeek.Monday` is
	the enum's value, `DayOfWeek.ToString()` the variable's. Only when the variable's type is the
	type the name gives; a group that mixes static and instance overloads stays the variable's. Any
	simple name whose value has that type counts, as in C#: a constant too, and a name the host
	exposes, as C#'s rule covers a property (built 2026-12-19, #16); completion after the dot offers
	the type's static members as well.
- **What a method cannot be called with yet** says so (RQ0030) rather than binding to the wrong
	overload: spans and pointers. (Generic methods were on this list until slice 4b, `ref` and
	`out` parameters until slice 4c; a method group, a lambda and a call chosen at run time still
	take none.)
- **A value no variable can hold** is RQ0030 wherever it would enter one: a ref struct (a span)
	lives only on the stack, which the interpreter's slots are not on, and a pointer is unsafe
	code. That covers a type annotation (a type argument included), calling the type, and reading
	or writing a field or property of such a type; methods and indexers that return one were
	already refused.
- **Static abstract and static virtual interface members** are RQ0030: C# reaches them only
	through a type parameter (CS8926), and a direct call has no body to run.
- **Overload resolution in slice 1** is C#'s for the cases it covers: applicability in normal and
	expanded (`params`) form, the better conversion (identity, then the better target, then signed
	over unsigned), and the tie-breakers for identical parameter types (normal form over expanded,
	no defaults over defaults). Members of the most derived type hide the base type's.
- **Diagnostics:** RQ0129–RQ0146, each with a page in [diagnostics](../diagnostics/README.md).

### Operators and conversions a type defines

Slice 2a. A .NET type's own operators and conversions work as they do in C#.

- **Operators are resolved as C# resolves them.** The candidates are the operators of both
	operands' types, or of the nearest base type that has one that applies; the better one wins by
	the rules of overload resolution, and the predefined operators count only when no type defines
	one. So `date2 - date1` is a `TimeSpan`, and `date + span` a `DateTime`.
- **Lifted forms** come with them, as in C#: an operator on value types takes their nullable
	forms too. A null operand gives null for arithmetic, `false` for `<` and the other orderings,
	and for `=` and `<>` compares the nulls, without calling the operator.
- **In a checked context** (the default, numeric model §6) a type's `checked` operator is
	chosen over its plain one, as in C#.
- **`not`** on a type calls its `~` (`op_OnesComplement`), or else its `!` (`op_LogicalNot`):
	Reqq has one word for both. `**` on a `BigInteger` is `BigInteger.Pow`.
- **`=` and `<>` on a reference type** call its `operator ==` and `operator !=` when it defines
	them, as C# does: two `Version`s made from one text are equal. A type without them (`object`,
	`StringBuilder`) compares references. A string compares ordinally, as before.
- **Implicit conversions a type defines** apply wherever an implicit conversion does: an
	assignment, an argument, an operand. They follow C#'s algorithm (the most specific source
	and target type, a standard conversion on each side, lifted between nullable types), so
	`b as BigInteger = 2` works.
- **Explicit conversions a type defines** are reached through the functional cast
	([numeric model §4](numeric-model.md#cast-syntax-the-functional-cast)): `long(big)` to a keyword
	type, and to any other type by calling it, when none of its constructors takes the value.
- **On `dynamic` operands** they are chosen when the line runs, by the same rules (slice 3b,
	*Operators and conversions on `dynamic` values* below).
- **A condition on a `dynamic` value** (`if d`, and the test of a `do` loop whose control
	variable is `dynamic`) is a conversion to `bool` like any other: a type's own implicit
	conversion to `bool` applies.
- **They need the type's grant,** as members do (RQ0133), since they run its code: `a + b`, `a = b`, and a conversion
	*from* such a value. A conversion *to* a type that is not granted stays, as only a member the host did grant can ask for such
	a value: LINQ to XML's `Element("name")` takes an `XName`.
- **`=` on tuples** compares them element by element ([language design §4](language-design.md#type-syntax)),
	`dynamic` ones too.
- **Tuple element names and `dynamic`** a .NET member declares (`TupleElementNamesAttribute`,
	`DynamicAttribute`) are kept, at any depth, on a method's result, a property, a field and a
	parameter: `Math.DivRem(7, 2).Quotient`, an `IEnumerable<(int Index, T Item)>`'s elements. A
	member of a constructed type gives the type arguments the names they were written with. Not read:
	the names a .NET class gives in its own base type (`class Points : List<(int X, int Y)>`).
- **Not yet:** `op_True`/`op_False`, which make a type usable as a condition without a conversion
	to `bool`.

### Enums

Enums work as in C#, on both tiers.

- **Operators:** two values of one enum compare (`<`, `=`, …); `E + n` and `E - n` give an `E`,
	and `E - E` its underlying number; `and`, `or`, `xor` and `not` work bit by bit, as C#'s `&`,
	`|`, `^` and `~`. Each lifts to `E?`. In a checked context only `+` and `-` check their result,
	as in C#; the bitwise ones cannot leave the underlying type's range.
- **Conversions:** the constant `0` converts to any enum (`none as StringSplitOptions = 0`); an
	enum and a number convert to each other only explicitly, through the cast: `DayOfWeek(5)`,
	`int(d)`. A constant enum expression folds, and a constant out of range is RQ0108.
- **Text:** an enum prints as its name, a `[Flags]` combination as its names joined by `, `
	(`RemoveEmptyEntries, TrimEntries`), and a number no member names as the number. `HasFlag`
	is `Enum`'s own method.
- **Members without the enum's name** (decided and built 2026-12-21,
	[#30](https://github.com/MadQ/Reqq/issues/30)): `day as DayOfWeek = Monday`,
	`s.Split(",", RemoveEmptyEntries or TrimEntries)`, `if day = Friday`. A name that is nothing in
	the script waits for the enum its place expects, as a lambda waits for its delegate type.
	- *Places:* any conversion to a known type (a declaration, an assignment, an argument, a typed
		`return`, a default, a constant with `as`, an element of a typed literal), the other operand of
		a comparison, `and`, `or`, `xor` or `-` with an enum, and the right side of `otherwise`.
		`and`, `or`, `xor`, `not` and parentheses pass the enum down. A tuple value has no
		target type (language design §4), so its elements take the full name, but a
		deconstruction's targets do give theirs.
	- *Overloads:* the name fits a parameter whose enum has the member. Two that fit equally well are
		ambiguous (RQ0131), as for any argument. A type parameter that only this argument would fix is
		no enum.
	- *A value of the script with that name* is RQ0208, whatever its type, so that a new variable
		never silently changes what an old line means at a place that expects the enum. In a call,
		that place is the chosen overload's parameter. A constant that is the very member is fine. A
		type's name is no value, so `code as TypeCode = String` works; a constant's value can use no
		variable, so there a member is meant. A cast's operand expects nothing: `int(Monday)` reads
		the variable.
	- *Nothing expects one:* RQ0100, which names the enum when it has no such member, and shows the
		parentheses `style = Bold or Italic` needs.
	- *Grants* are the long form's: RQ0133. Enums only, not static members of other types (`Zero` of
		`TimeSpan`): that can be added later without a break.
	- The binder makes it the literal the long form is, so the tiers have no code for it.
- **How each tier holds one:** on the IL tier an enum is its underlying number, as in C#. The
	interpreter holds it as a box of the enum type, so that it prints by name; its operators go
	through the underlying number and back.

### `do over` a collection

Slice 2a. `do x over items` takes what C#'s `foreach` takes, found the way C# finds it:

1. a public `GetEnumerator()` whose result has `MoveNext()` and `Current` (the pattern: a
	`List`'s struct enumerator);
2. else `IEnumerable<T>`, for exactly one `T` (a variable typed `IEnumerable of int`);
3. else `IEnumerable`, whose elements are `object`;
4. else an extension `GetEnumerator()` from a granted type that takes the collection, as C# 9
	does (decided and built 2026-12-19), chosen as an extension call is (§2, *Extension methods*).
	Both tiers call it with the collection, boxed when its `this` parameter is an interface.

A multi-dimensional array is walked by Array's own enumerator, as in C#, and its elements still
have the element type: each `object` the enumerator gives is unboxed to it.

- **The enumerator is disposed** however the loop ends: after the last pass, at a `leave`, an
	`iterate` of an outer loop, a `jump`, a `return` or an error. C#'s rule decides whether: an
	`IDisposable` enumerator always, a sealed or struct one that is not, never, any other when
	it turns out to be at run time.
- **On the IL tier** that is a `try`/`finally`. `leave`, `iterate` and `jump` are emitted as IL's
	`leave` opcode, the only branch that may exit a protected block; a jump never enters one,
	since a label is visible only in its own block and the blocks inside it. A struct enumerator
	stays in its local and is called in place, never boxed or copied.
- **In the interpreter** the enumerator is a box for a struct one, which `MoveNext` changes in
	place, as C# changes its local.
- **A null collection runs no passes** (language design §5), where C#'s `foreach` throws.
- **A change to the collection while it is walked** is the collection's own business: a `List`
	throws its `InvalidOperationException` at the next step, on both tiers alike.
- **A `dynamic` collection** may be any `IEnumerable`, its enumerator disposed too.
- **Anything else is RQ0146**, which says why: no `GetEnumerator()` and no `IEnumerable`,
	`IEnumerable<T>` for two element types, or an enumerator that is a ref struct (a span's).

### The sandbox checks members, not just types

Granting a type grants its members, inherited instance members included, but a value of a type
that is not granted can only be held and passed on, never used. So `x.GetType()` is allowed,
since it is a member of `object`, but the `Type` it returns has no usable members, and
reflection stays out of reach through any granted type. A host type that derives from an
ungranted one exposes the inherited instance members through itself.

Static members are the exception: `Type.Name` reaches only the statics of granted types, not
those a granted type inherits from an ungranted base. A static takes no value of the type, so
inheriting it says nothing about the type; and `Action.CreateDelegate`, which `Delegate`
declares, would make a delegate to any public method of any type, `File.Delete` included,
which was reachable this way until the slice 4a review.

### Value types keep C#'s copy semantics

- **On the IL tier** this is free: a struct is a struct.
- **The interpreter** holds a struct that is not a primitive as a box in a `ReqqValue`. A
	member used on a variable uses that variable's own box, so a mutating method changes the
	variable. Every other read of the variable clones the box, so no two variables share one,
	except for `readonly` structs (`DateTime`, `TimeSpan`, `Guid`, …), which nothing can change.
- **On the IL tier** a variable receiver goes by address (`ldloca`, `ldarga`, `ldflda` for a
	global); any other value-type receiver is copied to a temporary first, as C# does. A method the
	struct inherits or implements is called through `constrained.`.
- **Assigning to a member of a copy** (a list element, a call's result, a property) is RQ0138,
	as in C#. A struct field of a variable or of an object is no copy, as in C#: `obj.Point.X = 5`
	and `outer.Inner.X = 5` write it in place. The binder lowers such a write to reading the field
	into a temporary, assigning its member and writing it back, level by level, so the tiers need
	no field addresses.
- **Known gaps from C#**, the same on both tiers:
	- an array element of a struct type is a copy too, so `points[0].X = 5` is RQ0138 where C#
		changes the element in place;
	- a mutating method called on a struct field of a struct (`outer.Inner.Grow()`) changes a copy.

	Both need the address of an element or a field (`ldelema`, `ldflda`, and the matching
	read-change-write in the interpreter); they come when a script needs them.
- **A variable starts at `default(T)`** on both tiers, as
	[language design §4](language-design.md) says: the interpreter fills each value-type slot of a
	frame (and of the top level) when it is made, so one whose only assignment never ran reads as
	`0`, `false` or a struct of zeros, not as empty. A struct taken out of a `dynamic` value is a
	copy, as unboxing it is in IL.

### Null receivers

A member read or call on a null value is RQ1004: `'customer' is null; cannot read .Name`
([language design §5](language-design.md#5-null-and-absence)), not a
`NullReferenceException`. The receiver is checked before the arguments are evaluated, so a call
among them does not run.

Slice 2b. A receiver that §5 reads as empty is not an error:

- **A `string`** that a method is called on, or that is compared with another, reads as `""`:
	the binder rewrites it to `s otherwise ""`.
- **A collection** (an array, a string, anything `IEnumerable`, `IAsyncEnumerable<T>` included)
	gives `0` for `Count` and `Length`, and the element default for an indexer or an array
	element. The bound read carries a flag rather than a rewrite, so the receiver is evaluated
	once: where it would be RQ1004, the interpreter returns the default, and the IL tier's null
	test pops the receiver and branches to a default instead of the throw. As with RQ1004, the
	index is not evaluated.
- **Anything else** stays RQ1004: a write (`items.Add(x)`, `items[0] = 1`, and `items[0] += 1`,
	whose read is part of the write), any other member of a collection, any member of a plain
	object.

### Members of `dynamic` values

Slice 3a. A member of a `dynamic` value is found when the line runs, by the rules above applied
to the value's run-time type, as C#'s `dynamic` does:

```rexx
d as dynamic = StringBuilder()
d.Append("ahoy").Append(5)
say d.Length d.ToString()
```

- **What works:** reading and writing a field or property (`d.Name`, `d.Name = v`, `d.Count += 1`),
	calling a method (`d.Append(x)`), and reading and writing an indexer or an array element
	(`d[0]`, `d["k"] = v`). The result is `dynamic`.
- **A `dynamic` argument** makes a call choose its overload at run time, among the candidates the
	binder found: `Math.Max(d, 1)`, `sb.Append(d)`, `list[d]`, `StringBuilder(d)`. A `dynamic`
	argument counts as its run-time type (a null one as the null type); every other argument keeps
	its static type, a constant its constant-ness. The result is `dynamic`, except a constructor's,
	which is its type. A method of a mutable struct called with a `dynamic` argument is RQ0030 for
	now: the IL tier would call it on a copy, where the interpreter changes the variable.
- **One set of rules.** The run-time binder is the binder's own member lookup, overload
	resolution and conversions, called with run-time types, so a call means the same whether its
	types are known when the script is compiled or only when it runs.
- **The sandbox** applies to the run-time type. A type that is not granted is used as its nearest
	granted base class (C#'s rule for a type it cannot see); a member that class does not have is
	looked for in the granted interfaces the type implements, so a private iterator behind an
	`IEnumerable of int` still has `GetEnumerator()`. A member found in two interfaces is ambiguous.
- **A null `dynamic` receiver** is RQ1004 for every member, `Count`, `Length` and indexers
	included: a null has no run-time type, so nothing says it is a collection
	([language design §5](language-design.md#5-null-and-absence)). A receiver whose type is
	static keeps its rule: a null `List of int` read with a `dynamic` index reads as `0`, its index
	not evaluated, as with a static one. The site carries the element type and makes its default
	on every read: a struct's default is a box a `dynamic` changes in place, so it is never shared.
	Writing an element of a struct that is not a variable is RQ0138 with a `dynamic` index as with
	a static one; a value the script makes `dynamic` itself, `dynamic(x)`, is a `dynamic` like any
	other, and a write through it changes its box.
- **A struct in a `dynamic`** is its box, and a member called or assigned through the `dynamic`
	changes the box in place, as C# changes a boxed struct through an interface. `d2 = d1` shares
	the box, as two `object` references do; converting it to a typed variable copies it.
- **What cannot be found** is a run-time error: RQ1005 when the run-time type has no member of
	that name that a script can use (a method read without `()`, a static member through a value,
	an event, a write to a read-only member, an extension method, which C#'s run-time binder does
	not look for either), RQ1006 when no overload takes the arguments' run-time types or two take
	them equally well. A generic method's type arguments are inferred from the run-time types.
- **Call-site caches.** Each place in the script has one site, shared by both tiers, by every run
	of the program and by every thread. It keeps what it resolved for each set of run-time types it
	has seen, so a loop over one type resolves once.
- **In each tier:** the interpreter's closure holds the site; the IL tier gets the program's sites
	as an array when the script is loaded, and calls the site at its index.

### Operators and conversions on `dynamic` values

Slice 3b. An operator with a `dynamic` operand, and a conversion from `dynamic` to a static type,
are chosen when the line runs, by the rules of *Operators and conversions a type defines* and
*Enums* applied to the run-time types, as C#'s run-time binder does:

```rexx
start as dynamic = DateTime(2026, 12, 1)
finish as dynamic = DateTime(2026, 12, 11)
say (finish - start).Days
```

- **What works:** a type's own operators (checked and lifted forms included), `**` on a
	`BigInteger`, `-`, `+` and `not` on a type, the enum operators (`day + 1`, `day1 < day2`,
	`flags and mask`), and a type's implicit conversions, the source type's and the target
	type's: `b as BigInteger = d` with an `int` in `d`.
- **A static operand keeps its static type** while the operator is chosen, as in C#: in
	`d + span`, `span` is a `TimeSpan` whatever `d` holds. The predefined operators on numbers,
	`bool` and strings look at the values, as they did before slice 3b.
- **`=` and `<>` on a reference type** call its `operator ==` when it has one, as they do on
	static types: two `Version`s made from one text are equal. A type without one compares
	references.
- **`=` and `<>` on a struct** with no `operator ==` (a `KeyValuePair`) are RQ1002, as C#'s run-time
	binder refuses them and as the same code on static types is RQ0105 (decided and built
	2026-12-19; until then they compared with `Equals`). Enums, and structs that have the operator
	(`DateTime`, tuples), compare as before. *The cost, accepted:* a script that relied on the
	comparison breaks.
- **One place, one site.** The site first tries the predefined operators on numbers, `bool`,
	strings and null, without a lookup; only other run-time types resolve, once per pair of
	types, and it keeps what it found as the member sites do.
- **What cannot be done** is a run-time error: RQ1002 when no operator takes the run-time types,
	RQ1006 when two take them equally well (`d1 - null` on a `DateTime`, as in C#), and the
	`InvalidCastException` of a conversion that does not exist.
- **The sandbox** applies as to members: a run-time type that is not granted is seen as its
	nearest granted base class, whose operators are the ones that count.

### Lambdas and delegates

Slice 4a. A lambda ([language design §10](language-design.md#10-lambdas)) is a .NET delegate,
on both tiers, so a script can hand one to any method that takes a delegate:

```rexx
items = List of int()
items.Add(3)
items.Add(1)
items.Add(2)
items.Sort(lam (a, b) to b - a)
items.ForEach(lam (n as int) do
	say n
end)
double = lam (x as int) to x * 2
say double(21)
```

- **A lambda takes the delegate type it goes to:** a parameter's type, an assigned variable's,
	field's or property's type, or the declared return type of the procedure it is returned from.
- **A lambda whose parameters all have types has a natural type**, as in C# 10: `Func` when it
	returns a value, `Action` when it does not. Its return type is inferred as a procedure's is:
	the expression's type, or the first `return`'s. So `double = lam (x as int) to x * 2` makes
	`double` a `Func of (int, int)`.
- **A lambda with nothing to type it is an error:** a parameter with no type, and no delegate
	type to take one from. Reqq does not make the parameter `dynamic` silently, for the reason
	RQ0103 gives for procedures.
- **A lambda captures variables by reference,** as in C#: it reads and writes the variable
	itself, so a change after the lambda is made is seen by it, and a change it makes is seen
	outside. A procedure is one scope, so one activation has one of each variable: a `do` loop's
	control variable is shared by every lambda made in the loop, `do x over items` included,
	where C#'s `foreach` makes a new variable on each pass. Python and JavaScript's `var` work
	this way too.
- **A lambda's own names:** its parameters, and in a block lambda any name it assigns that the
	enclosing scope does not have. It sees what the scope it is written in sees: in a procedure,
	the procedure's variables and the ones it exposes. A parameter with the name of a variable it
	can see is an error, since nothing shadows in Reqq.
- **Calling a delegate:** `f(x)` calls a variable of a delegate type, and the variable wins over
	a procedure of the same name, as a C# local wins over a method. Any value of a delegate type
	can be called (`make()(3)`), and a `dynamic` one is called through a site.
	- *A `dynamic` variable beside a procedure of its name* (*decided and built 2026-12-24*): the variable's value when it can be called, else the
		procedure, as with a variable whose type is known. That shows only when the line runs, so the call is a dynamic one, of the value
		or of a delegate of the procedure with the arguments given. *Why:* a REPL's variables are `dynamic`, so `q = 5` there hid a procedure `q`, and so did
		an entry that failed and left `q` null. No warning for the same name: `area = area(3)` is natural.
		- *A call that names the procedure's parameters,* `q(size: 3)`, or that has a lambda as an argument is the procedure's, whatever the variable holds. No delegate
			that a script makes has names for its parameters, and no dynamic call takes a lambda. The owner confirmed it. **Breaking** for one of a host's own delegate type, or
			an object with an `Invoke`, whose parameters have the same names: call it by position, or as `q.Invoke(size: 3)`.
- **In overload resolution** a lambda is applicable to a delegate parameter as in C#: the same
	number of parameters, its declared parameter types identical to the delegate's, and its body
	binding with a result that converts to the delegate's return type. A lambda passed to a call
	chosen at run time (one with a `dynamic` argument or receiver) is an error, as in C#.
- **A lambda's own errors when no overload takes it**
	([#8](https://github.com/MadQ/Reqq/issues/8)). A lambda whose body has an error is applicable
	to no candidate, so the call would say only that no overload takes its arguments (RQ0130), or,
	for a generic method, that its type arguments cannot be inferred (RQ0155): a lambda with errors
	infers no result. Before saying so, the binder looks at the candidates that could take the
	lambda:
	- they are usable, take the arguments where they are written, every other argument fits, and
		the lambda's place is a delegate type taking as many parameters as the lambda has;
	- a generic one is judged with the type arguments written with `of`, or else those inference
		fixes without the lambdas' results (the `TSource` of `items.Where`).

	When they all give the lambda one delegate type, fully known, the lambda is bound to it, its
	result included: `items.Where(lam n to n + 1)` is RQ0102, *cannot convert int to bool*. When
	they give it the same parameter types and differ in the result (`Max` has a dozen), it is bound
	with those and infers its result, so only its body's errors come out. Either way, if it reports
	errors, they are the call's, and RQ0130 or RQ0155 is not reported, as in C#. If it binds
	cleanly, the lambda is not the problem, and they are. A result of `null` is not the lambda's
	error when it infers its result: only the candidates could say what type `null` is, so
	`Pick(lam x to null)` stays RQ0130, not RQ0119, whose `as Type` a lambda's result cannot take.

	*Why the candidates must agree:* when they give the lambda different parameter types (one
	overload takes a `Predicate of string`, another a `Func of (int, bool)`), an error is an error
	against one of them only, and could blame a lambda that is right for the one meant. Roslyn
	binds it against the candidate it does best with; Reqq says RQ0130, which claims no more than
	it knows. So does a lambda with a parameter count no candidate takes, and a call whose other
	arguments fit no candidate.
- **In a block lambda** `return` leaves the lambda; `leave`, `iterate` and `jump` cannot cross
	its edge; `exit` still ends the script, even from inside a .NET method that called the
	lambda, and even when that method wraps what its callback throws (`List.Sort` makes it an
	`InvalidOperationException`): each tier unwraps an `exit` or a Reqq error where the script
	started, and the error keeps the place the lambda gave it. Only the run's own errors are
	unwrapped: another script's, which a host method caught and wrapped, stays inside the host's
	exception (language design §7, [#7](https://github.com/MadQ/Reqq/issues/7)). The same for an
	`exit`: a lambda a host keeps and calls from another script's run ends its own run, not that
	one, and its `exit` after its own run has ended is RQ1008 (language design §7,
	[#12](https://github.com/MadQ/Reqq/issues/12)). `procedure` and `expose` are not allowed in a
	lambda.
- **The safe core** has `Action` and `Func` of every arity, `Predicate`, `Comparison` and
	`Converter`.
- **Calling a delegate field or property** of an object or a type, `x.Handler(a)`, calls the
	delegate, as in C#, where a method of that name would be called otherwise; on a `dynamic`
	value too, where the site finds no method of the name. Parentheses after any other value that
	is not a delegate are RQ0154.
- **In each tier:** a captured variable of a procedure lives in a box made when the procedure
	starts (a parameter's from its argument), and the procedure and every lambda made in that
	activation share the box. A top-level variable needs no box: it is a field of the script
	already, as an exposed one is. (One an `interpret` lists has one, in that field or slot, as
	the code it runs gets the box itself: [language design §9](language-design.md#9-interpret).)
	- The IL tier does what C# does with the boxes: a box per variable (`VariableCell<T>`, which is
		C#'s `StrongBox<T>` with a way in for interpreted code), and a closure
		class per lambda holding the script and the boxes it uses. The lambda's body is a method of
		the script, which the closure's `Invoke` calls; the delegate is made with `ldftn` and
		`newobj` over `Invoke`.
	- The interpreter keeps a cell for each captured variable in the procedure's frame, and the
		lambda's frame gets the cells it uses in a slot of its own. In a program bound to move between
		the tiers, a procedure's cell is the IL tier's `VariableCell<T>`, so a loop that moves takes
		it over ([language design §11](language-design.md#11-execution-architecture), *Tiering*,
		slice 3b). The delegate of the target
		type is made over a generic thunk that runs the lambda, without `Reflection.Emit`. Under
		Native AOT a thunk over value types needs that generic instantiation kept by the host,
		like the granted types themselves.
	- A lambda called on a thread other than the script's gets a stack of its own and shares
		the script's variables and output. Its calls count toward the call limit (RQ1003) of that
		thread, so runaway recursion there is a script error, not a crash of the process. On the
		script's own thread every lambda counts with the script, whichever thread made it.
- **`+` and `-` on delegates** came in 4d1 (*Events and delegate arithmetic*, below). (Method
	groups came in 4b, below.)

### Generic methods

Slice 4b. A generic method is called as C# calls it, its type arguments inferred from the
arguments, or written with `of` after its name:

```rexx
items = "3 1 2".Split(" ")
say Enumerable.Max(items)
say string.Join(",", Enumerable.Select(items, lam s to s.Length))
none = Enumerable.Empty of string()
say none.Count()
```

- **Inference is C#'s two phases** (C# spec §12.6.3): bounds from the arguments' types (exact,
	lower and upper, through arrays, nullables, base classes, interfaces and variance), exact
	bounds from a lambda's declared parameter types, then, once a lambda's or a method group's
	delegate parameter types are fixed, a lower bound from what it returns. So a lambda with
	untyped parameters can still be inferred: `Select(items, lam s to s.Length)` makes `TResult` an
	`int`. A `dynamic` argument gives a lower bound of `object`.
- **A broken constraint** on inferred type arguments makes the method no candidate, as in C#; when
	it is the only one, or the type arguments are written, it is RQ0142.
- **Tie-breaks:** a method that is not generic beats a generic one with the same parameter types,
	then the one whose declared parameter types are more specific (`Max(IEnumerable of int)` over
	`Max of TSource`), then C#'s others.
- **Diagnostics:** RQ0155 when the arguments do not say what a type argument is (nothing mentions
	`TResult` in `Enumerable.Empty()`), RQ0141 for the wrong number written, RQ0142 for a broken
	constraint.
- **Type arguments written with `of` pick** the methods with that many type parameters, instance
	and extension alike: `items.Contains of int(1)` on a `List of int` is `Enumerable`'s, as `List`'s
	own `Contains` takes none. The count is RQ0141 only when no method of either kind has it, and
	a name that is a static method says so instead (`sep.Join of string(…)` is RQ0135).
- **On `dynamic` arguments** the site infers from the run-time types, through the same resolution.
	Type arguments written with `of` are still checked when the script is compiled (RQ0141, RQ0142):
	the site chooses among methods already given them. On a `dynamic` receiver they are RQ0030.

### Extension methods

Slice 4b. The extension methods of every granted static class are in scope, as the types are, and
are called on the value they extend; this is what makes LINQ work:

```rexx
words = "pear fig apple kiwi".Split(" ")
say words.Count()
say string.Join(" ", words.Where(lam w to w.Length > 3).OrderBy(lam w to w))
groups = words.GroupBy(lam w to w.Length).OrderBy(lam g to g.Key)
do g over groups
	say g.Key string.Join(",", g)
end
```

- **Instance methods first,** as in C#: an extension method is considered only when no instance
	method of the name takes the arguments. `list.Reverse()` is `List`'s own; `list.Count()` is
	`Enumerable`'s, since `Count` is a property there, not a method.
- **The receiver goes to the `this` parameter** by identity, a reference conversion or boxing,
	never by a numeric or user-defined conversion (C#'s rule). An extension method whose `this`
	parameter cannot take the receiver's type at all is no candidate, so `n.Count()` on an `int` is
	RQ0129, as in C#, and `separator.Join(…)` stays RQ0135 (string's `Join` is static).
- **Two equally good extension methods** are ambiguous (RQ0131).
- **A null receiver reads as empty** when the `this` parameter is `IEnumerable`,
	`IEnumerable of T` or an array (`Reverse` has an overload for arrays;
	[language design §5](language-design.md#5-null-and-absence)): the binder
	passes `receiver otherwise <an empty array>`, so `items.Where(…)` on a null `items` is empty.
	Any other `this` parameter is given the null, as in C#, and the method says what it makes of it.
	The run-time binder applies the same rule to the method it chooses, so a `dynamic` argument
	does not change what a null receiver means.
- **On `dynamic`:** an extension method is chosen at run time when an argument is `dynamic` and the
	receiver's type is static. On a `dynamic` receiver none is found, as in C#'s run-time binder:
	RQ1005, whose message says to declare the receiver's type. A call with a `dynamic` argument has a
	`dynamic` result, so a chained call needs a typed variable in between.
- **Method syntax only.** Query syntax (`from w in words where …`) is not planned.
- **The safe core** gains `IGrouping`, `ILookup`, `Lookup` and `IOrderedEnumerable`, which
	`GroupBy`, `ToLookup` and `OrderBy` return. `ParallelEnumerable` (threads) and `Queryable`
	(expression trees) stay out.
- **In the IL tier**, a null-as-empty receiver is a coalesce whose type is an interface, which goes
	through a local of that type: the verifier would otherwise merge the two arms (a `List` and an
	array) to their common base class, `object`.

### Method groups

Slice 4b. A method or a procedure named without parentheses, where a value goes to a conversion,
becomes a delegate of the type it is converted to:

```rexx
parse as Func of (string, int) = int.Parse
say parse("42") + 1
numbers = "3 1 2".Split(" ").Select(int.Parse)
say Enumerable.Range(1, 4).Where(isEven).Sum()
f = isEven
say f(3)

procedure isEven(n as int) as bool
	return n % 2 = 0
end
```

- **The method is chosen as C# chooses it:** overload resolution with arguments of the delegate's
	parameter types, normal form only; it must then take each of them by identity or a reference
	conversion and return the delegate's result the same way. Otherwise RQ0156.
- **In type inference** a method group gives its result type once its delegate's parameter types
	are fixed, as a lambda does: `Select(int.Parse)` makes `TResult` an `int`.
- **A natural type,** `Func` or `Action`, when the group is one method that is not generic, as in
	C# 10; every procedure has one. With several overloads and no delegate type, it is RQ0134, which
	says how to give one.
- **The receiver is evaluated when the delegate is made,** checked for null (RQ1004) and, for a
	struct, boxed as a copy, as in C#: `upper as Func of string = s.ToUpper` keeps the string `s`
	held then. A virtual method is bound to the receiver's override.
- **A procedure's group** is lowered to a lambda that calls the procedure.
- **Not yet:** an extension method as a delegate (RQ0030). A method group passed to a call chosen
	at run time is RQ0153, as a lambda is (C#'s CS1976).
- **In each tier:** the IL tier makes the delegate as C# does, `ldftn` (or `ldvirtftn` for a
	virtual method) and `newobj`; the interpreter uses `MethodInfo.CreateDelegate`, which binds a
	virtual method to the target's override in the same way.
- **A static method's delegate is made once** per delegate type and shared by every place that
	makes it, as C# 11 caches it: the IL tier keeps it in a static field of the script, the
	interpreter in its compiled closures. So two `Math.Sqrt` delegates are one object, in both
	tiers, which `=` on `object` shows. A delegate of an instance method is made each time, on its
	receiver. Making a static method's delegate 100,000 times costs 6.6 ms rather than 22.3 ms in
	the interpreter, and 1.9 ms rather than 13.2 ms in the IL tier (`LambdaBenchmarks`,
	*MethodGroup*).

### Events and delegate arithmetic

Slice 4d1 (done, 2026-12-13). An event takes handlers with `+=` and gives them up with `-=`, as
in C#, and so does a delegate: `+` and `-` combine delegates and take one away. The safe core has
no type with an event, so this sample shows the delegate form; a granted type's event is written
the same way, `timer.Elapsed += tick`.

```rexx
items = List of int()
add as Action of int = items.Add
add += lam n do
	say "added" n
end
add(5)
say items.Count
```

- **`+` and `-` on delegates** are C#'s: both operands of one delegate type (a lambda, a method
	group or `null` takes the other's type), combined by `Delegate.Combine` and removed by
	`Delegate.Remove`. The combined delegate calls each in order, and a `Func` returns what the
	last one returns. Removing every handler leaves null. `d += handler` and `d -= handler` on a
	variable, field or property are the same operators. A delegate and anything that does not
	convert to its type (`total + f`, a call's parentheses forgotten) is RQ0105, no operator, as in
	C#: not a conversion error on the operand that is fine. Text is RQ0106 (`+` does not
	concatenate), and a value whose type converts to the delegate's implicitly (a user-defined
	conversion) combines, as in C#.
- **Two delegates of different types** are RQ0102 where they are written. C# accepts
	`Action of object + Action of string` by variance, and `Delegate.Combine` then throws when it
	runs, as it takes delegates of one type only; Reqq says so when the script is compiled
	(principle: errors early and specific). An event's own `+=` keeps C#'s rule, variance
	included, since the event's accessor decides. A delegate held through variance (an
	`Action of object` in a variable of type `Action of string`) passes that check, so `+` and `-`
	also check the run-time types: the `InvalidCastException` of a failed conversion, which names
	both, never `Delegate.Combine`'s `ArgumentException`, which names neither.
- **An event** is a target of `+=` and `-=` only, which call its add and remove accessors: an
	instance event through a value, a static one through its type. Anything else, reading it,
	assigning it with `=` or calling it to raise it, is RQ0160, as C# allows only the type that
	declares an event to see its handlers.
- **To remove a lambda,** keep it in a variable: two lambdas written alike are two delegates, and
	`-=` removes only the one it is given, as in C#.
- **A procedure is one delegate per delegate type** for the whole run, so `timer.Elapsed -= tick`
	removes what `timer.Elapsed += tick` added, as a C# method group does, wherever each is
	written. The binder makes each such delegate once, in a hidden top-level variable that the
	program fills before its first line; without it each conversion would make a new closure, and
	`-=` would silently remove nothing.
- **Both lowered in the binder,** to calls of the accessors and of `Delegate.Combine` and
	`Remove` (behind the runtime's check of the run-time types), followed by a cast back to the
	delegate type. Neither tier has anything of its own
	to do, so they cannot disagree.
- **On a `dynamic` value,** `d.Name += handler` and `-=`, with a handler whose delegate type is
	known when the script is compiled, are decided when they run: an event's add or remove
	accessor, or for a field or property of that exact delegate type, the value read, combined and
	written back. A field or property that can hold any delegate (`object`, `Delegate`) goes by the
	delegate in it, as `d.Tag = d.Tag + handler` does and as C#'s `dynamic` does; when it holds
	something else, `+` or `-` is not defined for the two (RQ1002), and the same for a member of any
	other type (`d.Volume += handler` on an `int`), as `d.Volume = d.Volume + handler` says. `+` and `-` with a `dynamic` operand combine delegates as with static ones, on
	the run-time operator site, which holds the `dynamic` value to exactly the other's delegate
	type (`InvalidCastException` otherwise, never `Delegate.Combine`'s `ArgumentException`). The
	`dynamic` value is seen as its granted type, as every `dynamic` value is: a delegate whose type
	the host did not grant shows as a base without `+`, so it does not combine. A lambda or a
	method group written at `+=` or `-=` on a member of a `dynamic` value takes the member's
	delegate type when it runs, as it takes an event's type when the receiver's type is static:
	its natural type (`Action of (object, ElapsedEventArgs)`) is retyped to the member's
	(`ElapsedEventHandler`) when the two have the same parameter and return types. `-=` with a
	procedure removes what `+=` added: the retyped delegates have one type, target and method, so
	they are equal. One with no natural type is the
	error that says why. A variable of another delegate type is converted, not retyped, as with a
	static receiver, where it is RQ0102. A
	handler that is itself `dynamic` is still RQ1005 on an event: `+=` with it reads the member,
	which an event does not allow.

### Disposing: `do using`

Slice 4d2 (done, 2026-12-13). A `do` block with a `using` header disposes its value when the
block ends, however it ends, as C#'s `using` statement does:

```rexx
numbers = List of int()
numbers.Add(7)
do using e = numbers.GetEnumerator()
	if e.MoveNext() then say e.Current
end
do using e as IEnumerator of int = numbers.GetEnumerator()
	say e.MoveNext()
end
do using numbers.GetEnumerator()
	say "no name needed"
end
```

- **Three forms:** `do using name = value`, `do using name as Type = value`, and
	`do using value` with no name, whose value is held where the script cannot see it.
	`do using = 1 to 3`, `do using over items` and `do using as int = …` stay loops over a variable
	called `using`, as before.
- **Several resources in one `do using`** (decided and built 2026-12-19), separated by commas:
	`do using a = open(x), b = open(y)`, each in any of the three forms. They are opened in turn,
	so a later value may use an earlier name, and disposed in the reverse order, as C# does for
	several declarations in one `using`; when one fails to open, the ones before it are disposed and
	the block does not run. The binder makes each a `do using` around the rest. *Why:* it saves a
	level of nesting, and C# has it.
- **It is not a loop.** The block runs once; `end while` and `end until` are refused, and `leave`
	and `iterate` belong to the loop around it.
- **The value must convert to `IDisposable`** (RQ0161 otherwise), as in C#. `object` is refused,
	though it might hold something disposable: the binder goes by the type it sees. A `dynamic`
	value is converted when the block starts, and one that is not disposable is an
	`InvalidCastException` before the block runs. A struct is disposed through a box; a nullable
	struct when it has a value; null is not disposed.
- **Every way out disposes it:** the end of the block, `leave`, `iterate`, `jump`, `return`,
	`exit`, and an error, which goes on after `Dispose` has run. An error in `Dispose` itself is
	placed at the `do` line.
- **The variable lives only in its block,** an exception to one scope per procedure, as the
	catch variable will be ([language design §7](language-design.md#7-control-flow)). After `end` the name is free, so
	the next block can use it again, with another type. A name the body already has is RQ0104, as
	C# refuses a local that hides another. A procedure cannot `expose` it.
- **The variable is read-only** in its block (RQ0162): no `=`, compound assignment, `out` or
	`ref`, loop control, or assignment from a lambda. Assigning it would leave its first value
	undisposed. Calls on it are allowed, including ones that change a struct it holds. Assigning
	into a struct it holds, a field (`e.Field = 1`), a property or an indexer, also through a
	field of the struct, is RQ0162 too, as C#'s CS1654 (decided and built 2026-12-19); one through
	a variable given with `using` is refused the same way.
- **What is disposed** is what C# disposes. A class or interface value is converted to
	`IDisposable` when the block starts and kept; the variable cannot change, so that is still its
	value at the end. A struct in a variable is boxed at the end instead, so `Dispose` sees what
	the block's calls did to it, as C# disposes the variable itself.
- **Lowered in the binder** to the assignments, a hidden `IDisposable` variable, and a general
	try/finally whose finally calls `Dispose` when it is not null. Both tiers know try/finally and a
	call, and nothing of `using`, so they cannot disagree about it.
- **`catch` and `finally`** do not go on the block: they belong to a `try` around it
	([language design §7](language-design.md#errors)), which disposes the value before its
	`catch` runs, as C#'s `try { using (…) { … } } catch` does.

### Awaiting

Slice 4d4 (done, 2026-12-14). `await value` blocks the script until the value is done and gives
its result, much as C#'s `.GetAwaiter().GetResult()` does: the script's thread waits. A host
whose API returns tasks lets a script use it as if it did not:

```text
text = await File.ReadAllTextAsync(path)     -- with File granted
await Task.Delay(100)                        -- with Task granted
```

- **A prefix operator,** at the precedence of `not` and unary `-`: `await a + b` is
	`(await a) + b`, and `await x.Load()` awaits what the call gives. `await` can be a clause of
	its own, as a call can, and an `await` whose task gives nothing (`Task`, `ValueTask`) can be
	nothing else: its value is RQ0118.
- **The word stays unreserved.** It is the operator only when what follows it on the line can
	start a value (a name, a literal, `(`, a string). Followed by `=`, an operator or the end of
	the clause it is a name: `await = 3`, `say await + 1`. `-` and `+` do not count, as awaiting a
	negated number means nothing. `(` does count, even right after the word, so `await(t)` awaits
	`t`, as in C#: something named `await` cannot be called as `await(x)`.
- **What can be awaited** is what C# awaits: a value whose type has a public instance
	`GetAwaiter()`, whose result implements `INotifyCompletion` and has a `bool IsCompleted` and
	a `GetResult()`. So `Task`, `Task of T`, `ValueTask`, `ValueTask of T`, what `ConfigureAwait`
	gives, and any hand-written awaitable. Anything else is RQ0168, which names the part that is
	missing; `null` is RQ0168 too, having no type. When the type has no `GetAwaiter()` of its own,
	an extension `GetAwaiter()` from a granted type that takes the value is used, as in C# (decided
	and built 2026-12-19). A `dynamic` value's is looked for on its run-time type only, as C#'s
	run-time binder does. An `address` command waits for whatever `await` waits for, an extension
	`GetAwaiter()` included, and refuses what it refuses for its `GetAwaiter()` (RQ0168), one of its
	own that gives no awaiter included, looked for on the type the script sees the result as (#16). One case
	is left out on purpose: a handler's result of a value type that is not public is boxed and
	seen as `object` when the host registers it, and an extension `GetAwaiter()` on an interface it
	implements is not used for it. Which extension methods apply depends on the grants when a
	script is bound, which may change after the handler is registered, so `Address` cannot know.
	The same holds the other way: granting an extension `GetAwaiter()` (an "await a `TimeSpan`"
	helper, say) makes every command whose result it takes wait, as `await` would, and give what
	its awaiter gives, so a host grants one knowing that.
- **No grant is needed.** Awaiting is the language's, as `do over`'s enumerator and `do using`'s
	`Dispose` are, so neither the task's type nor its awaiter's has to be granted. `Task` itself
	stays out of the safe core, as it brings `Task.Run`, and with it threads, which the host
	decides on (*The safe core* above).
- **Failure is the task's own exception,** as in C#: a faulted task throws what it failed with,
	not the `AggregateException` it holds it in, and a cancelled one `TaskCanceledException`. A
	null task is RQ1004, `'t' is null; cannot await it`.
- **How it waits:** when `IsCompleted` is false, the script's thread gives the awaiter a
	continuation that sets an event, waits for the event, and then calls `GetResult()`. A task that
	is done already costs a call or two and no wait.
- **A cancelled run stops at the `await` it is waiting in** (slice 5a), with RQ1010 placed at
	the `await`'s statement, without waiting for the task, which goes on: the run ends the wait, not
	the work, as `Task.WaitAsync(token)` does. An `await` that has to wait watches the run's
	cancellation (language design §7, *Cancellation*) from before the wait to its end, so a run
	cancelled already stops there too; one whose task is done already makes no check, as it does not
	wait. *Why:* a script waiting on a task that never ends could not be stopped otherwise,
	and the wait is the one blocking call the language makes itself. The lowering passes the run to
	`Awaiting.Wait` (`Awaiting.Wait(<a>, <a>.IsCompleted, <run>)`), which both tiers give it.
	A wait that the cancellation ends never calls the awaiter's `GetResult()`: a task that faults
	afterwards is unobserved (it reaches `TaskScheduler.UnobservedTaskException`, as an abandoned
	`Task.WaitAsync` leaves it), and a `ValueTask` over a pooled `IValueTaskSource` is not given
	back to its pool. Both are the cost of not waiting for work that may never end.
- **Lowered in the binder,** as `do using` is: `<a> = value.GetAwaiter()`, then
	`Awaiting.Wait(<a>, <a>.IsCompleted, <run>).GetResult()`, with `<a>` a hidden variable and
	`Awaiting.Wait` a run-time helper. Both tiers see only calls and a sequence, so they cannot
	disagree about `await`.
- **A `dynamic` value** is awaited by the pattern of its run-time type, found once per type. A
	result that is nothing reads as null, as a `dynamic` call to a method that returns nothing
	does; a run-time type without the pattern is RQ1005.
- **Deadlocks.** A script runs on a script thread, which has no synchronization context, so a
	task the script starts, or a host method it calls starts, continues on the thread pool and
	never needs the waiting thread. The wait's own continuation is given to the awaiter with no
	context current, so a lambda the host calls on its UI thread does not post it to a thread
	that is blocked in the wait; and when the lambda runs inside a task on a scheduler of the
	host's, it is given from a task on the default scheduler, as a `Task`'s awaiter with no context
	queues it to the current scheduler, which may need the blocked thread too. What can deadlock is a task that needs a thread the host is
	blocking: one started on a UI thread, whose continuation is posted back to it, while that UI
	thread waits in `ReqqEngine.Run`. The hosting docs say so; a host avoids it with `RunAsync`
	(slice 5a), which leaves its thread free, or by running scripts from a thread that is not one
	its tasks need. In a browser or under WASI, where the script runs
	on the caller's thread, a task that is not done cannot be waited for: its `await` is RQ1017
	(§3, slice 5c, *Without script threads*).

### `ref` and `out` arguments

Slice 4c (done, 2026-12-13). An argument passed by reference has C#'s word before it:

```rexx
quotient = Math.DivRem(17, 5, out remainder)
say quotient remainder
words = "a b".Split(" ")
Array.Resize(ref words, 3)
say words.Length
```

- **Only a variable** follows `out` or `ref`: a name, not a member, an element or any other
	expression.
- **`out n` declares `n`** when there is no variable of that name yet, with the parameter's
	type. A variable that exists must have the parameter's type exactly, as in C#: no conversion
	either way. `ref` needs a variable that exists, of the parameter's type exactly.
- **In overload resolution** a `ref` argument fits only a `ref` parameter and an `out` argument
	only an `out` parameter, by identity. An `out` argument that declares its variable fits a
	parameter of any type, and the chosen method gives the variable its type. A type argument is
	inferred from a `ref` or `out` argument by an exact bound, as in C#.
- **An `in` or `ref readonly` parameter** takes an ordinary value, as C# lets one be passed
	without `in`. Its attributes are recognised by name, as Roslyn does, so an assembly built for
	netstandard2.0 or .NET Framework, which carries its own copies of them, counts too. Between
	`M(int)` and `M(in int)` a value goes to the by-value one, C#'s last tie-break. The same holds
	wherever only values are passed ([#10](https://github.com/MadQ/Reqq/issues/10)): a call chosen
	at run time (an indexer's setter too), a user-defined operator, its lifted form, and a
	user-defined conversion, so a method behaves the same however it is reached. A method group
	and a lambda still need a delegate whose parameters match by kind, as in C#: `M(in int)` is
	not a `Func<int, int>`.
- **Only methods and constructors** take `out` and `ref`: an indexer's argument with either is
	RQ0159, as C# allows no `ref` or `out` indexer parameter.
- **A call chosen at run time** (a `dynamic` argument or receiver) with a `ref` or `out` argument is
	RQ0030 for now.
- **`out` and `ref` are not reserved:** at the start of an argument and followed by a name, they
	are the keyword. **Breaking:** `f(out x)` used to pass a variable named `out` concatenated with
	`x`.
- **The variable is copied in and copied back,** on both tiers: the method gets a reference to a
	copy, and the variable takes the copy's value when the method returns. The interpreter calls
	through `MethodInvoker`, which can pass nothing else, and the IL tier does the same with a
	temporary local so the tiers agree. It differs from C# only where something else sees the
	variable during the call: a lambda the method calls sees the old value, another thread does
	too (`Interlocked.Increment(ref count)` is not atomic), and a value the method wrote before it
	threw is lost.

### Try-calls

Slice 4c (done, 2026-12-13;
[dumb idea 1](dumb-ideas.md#1-try-calls-drop-the-out-parameter-handle-failure-with-otherwise)).
A call to a method shaped `bool M(…, out T value)` may leave out the last argument:

```rexx
port = int.TryParse("80x") otherwise 8080
say port
ages = Dictionary of (string, int)()
ages["ann"] = 42
say ages.TryGetValue("ann") otherwise 0
```

- **Its value is a `T?`:** the `out` value when the method returns `true`, absent when it returns
	`false`. So `int.TryParse(s)` is an `int?`; for a reference type it is the type itself, null
	when absent.
- **`otherwise` handles a failed try-call** as it handles any absent value, with no rule of its
	own. Without `otherwise` the `T?` is simply the value: not an error, and not a throw (making
	every `TryX` an `X` that throws was considered and rejected as surprising).
- **A real overload wins:** a method that takes the arguments as written is chosen by overload
	resolution as usual, and leaving out the `out` argument is tried only when none does.
- **Only the last parameter** is left out, and only when the method returns `bool`. Other `ref`
	and `out` parameters are written as above.
- **A null that the method gives on success** (a dictionary entry that holds null) reads as absent,
	like a failure. A script that needs the difference writes the `out` argument.
- **Deferred:** binding and testing at once in a condition (`if int.TryParse(s) gives n then`), a
	tuple for several `out` parameters, and control flow after `otherwise` (`otherwise leave`).
	They are dumb idea 1's remaining questions.

### Named arguments

Slice 4d3 (done, 2026-12-13). An argument may name its parameter, as in C#:

```rexx
say Math.Clamp(max: 10, value: 15, min: 0)
say "ahoy".Substring(length: 2, startIndex: 1)
ok = int.TryParse(result: out n, s: "7")
say ok n
```

- **C#'s rules.** A named argument goes to the parameter of its name, a positional one to the
	parameter at its position. A positional argument may follow named ones only while each of
	them is in its own position: `f(a: 1, 2)` is fine, `f(b: 1, 2)` is RQ0165. No parameter takes
	two arguments (RQ0164), and a parameter left out takes its default.
- **Overload resolution maps the names first.** A candidate that has no parameter of a name, or
	that the names give a parameter twice, is not applicable; then the types decide, as before.
	Generic inference and the better-member rules see each argument at its own parameter. When no
	candidate can take the names at all, and all fail the same way, the error is the name's
	(RQ0163, RQ0164, RQ0165) rather than RQ0130's list of types. A `params` array is named only in
	its normal form, as an array; an extension method's `this` cannot be named. A try-call leaves
	out the last parameter whatever the others are called.
- **The written order is the order of evaluation,** as in C#, not the parameters' order. When a
	named argument goes to an earlier parameter than one written before it, the binder evaluates
	the arguments from there on into temporaries, in the written order (`BoundSequence`, which both
	tiers run), and the call reads those. Constants, `out` and `ref` arguments and lambdas are not
	copied, as they have nothing to order. A `ref` argument still copies its variable in where its
	parameter stands, so the temporaries are filled before it: an argument written earlier that sets
	the variable is seen by the method, as in C#. The temporaries are not statements, and a run-time
	error is reported at the call's own place. A call whose names keep the parameters' order costs
	nothing extra.
- **Where names go:** the arguments of a .NET method, a constructor, an indexer, a delegate (by its
	`Invoke`'s names: a `Func`'s are `arg1`, `arg2`…), a Reqq procedure (by its parameters' names,
	also after `call`), and a call chosen when it runs. There the names travel with the site and are
	matched to the method chosen then, by the same rules (RQ1006 when none takes them). Two errors
	are reported at once: a name given twice, and a name that no candidate has a parameter of
	(RQ0163, decided and built 2026-12-19: the candidates are known, so it is wrong whatever method
	runs, where C# waits for the run). On a `dynamic` receiver the candidates are not known, and an
	unknown name is RQ1006 when the line runs. Anywhere else, such as an array's index, a name is RQ0166;
	an index of an array held by a `dynamic` value is RQ1006 when it runs.
	Named arguments that leave out a procedure's parameter with no default are RQ0167.
- **The name is any word,** keywords included, as a .NET parameter may be called `to` or `by`. A
	`:` had no other meaning inside an argument list, so nothing that parsed before changes.

### Calls in each tier

- **The interpreter** calls through `MethodInvoker` and `ConstructorInvoker`, which are
	reflection without most of reflection's cost. A typed fast path for common shapes can come
	later, with benchmarks. One is there already: a call of the delegate made for one of the
	interpreter's own lambdas runs the lambda's code with the arguments as they are, with no
	boxing and no `Invoke` ([#6](https://github.com/MadQ/Reqq/issues/6)). That is the delegate
	itself, or itself seen as a wider type: another delegate over the same lambda object can bind
	another method, so it is not taken for the lambda. It gives what `Invoke`
	would: a `dynamic` parameter takes its argument as `dynamic` holds it (the lambda says which
	are `dynamic`, since the delegate's type at the call may be a wider one), and a result of a
	reference type comes out as that type holds it, so a `dynamic` result is the boxed `object`. A
	delegate .NET combined, a method group, or any other delegate is called through `Invoke`,
	with up to four arguments passed one by one, without an array.
- **Under Native AOT**, the host must keep the types it grants from being trimmed. The hosting
	docs will say how.
- **A .NET exception** reaches the script as itself: the interpreter unwraps
	`TargetInvocationException`, so `catch e as FormatException` works the same on both tiers.
- **Members of `T?`** are lowered by the binder: `HasValue` is a null test, `Value` the explicit
	conversion to `T`, `GetValueOrDefault` an `otherwise`. Both tiers then share one path.
	`GetValueOrDefault(value)` is still a .NET call, so its argument runs whether or not the value
	is null, after the receiver, as in C#; the `otherwise` takes it from a hidden variable (a
	constant or a variable needs none). A receiver that is a variable is read when the call is
	made, after the argument, as C# reads a struct variable. It may
	be named `defaultValue:`, its .NET parameter's name; another name is RQ0163. A
	`dynamic` argument converts to `T` where the call is bound, as `i as int = d` does, and the
	result is `T` ([#5](https://github.com/MadQ/Reqq/issues/5)). *Why not a site, as for every other
	call with a `dynamic` argument:* `Nullable<T>` has one `GetValueOrDefault` that takes a value,
	so a choice made when the call runs could only make the same one, and `T` finds a wrong member
	before the run. A site would also see the receiver boxed, as a `T` or null, and the run-time
	binder would need to learn `T?` receivers for it.

## 3. Slices

1. **Static members of granted types** (done, 2026-12-10):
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
2. **Operators and absence**, in two parts:
	- **2a** (done, 2026-12-11):
		- user-defined operators and conversions (`date2 - date1`, `=` on a type with
			`operator ==`);
		- enums, `Flags` included;
		- the functional cast, and statics on keyword types;
		- `do over` any collection, its enumerator disposed.
	- **2b** (done, 2026-12-11): §5's absence reads.
3. **`dynamic`**, in two parts:
	- **3a** (done, 2026-12-11): member access on `dynamic` values and calls with `dynamic`
		arguments, the same rules applied to run-time types, with call-site caches and the same
		sandbox check;
	- **3b** (done, 2026-12-11): a type's operators on `dynamic` operands (`d1 - d2` on two
		`DateTime`s), and its implicit conversions when a `dynamic` value converts to a static type.
4. **Delegates and the rest**, in four parts:
	- **4a** (done, 2026-12-11): lambdas and delegates, closures, calling a delegate;
	- **4b** (done, 2026-12-12): generic methods with type inference (from lambdas too), method
		groups, extension methods, and with them LINQ;
	- **4c** (done, 2026-12-13): `ref` and `out` parameters, and try-calls
		([dumb idea 1](dumb-ideas.md#1-try-calls-drop-the-out-parameter-handle-failure-with-otherwise));
	- **4d**, in four parts:
		- **4d1** (done, 2026-12-13): events, and `+` and `-` on delegates;
		- **4d2** (done, 2026-12-13): `using`, as a `do using r = expr … end` header that disposes
			`r` when the block ends, however it ends;
		- **4d3** (done, 2026-12-13): named arguments, as C#'s `name: value`, only inside an
			argument list;
		- **4d4** (done, 2026-12-14): `await expr`, which blocks the script until the task is
			done: any `Task`, `ValueTask` or awaitable, the same on both tiers. Async procedures
			and a host `RunAsync` come later.
5. **Async**, decided 2026-12-18, in three parts, the behaviour settled before the speed:
	- **5a**: the host's `RunAsync` (`ReqqEngine.RunAsync`, `ReqqSession.RunAsync`), which gives a
		`Task of RunResult` instead of blocking the host's thread (language design §12); and an
		`await` that a cancelled run is waiting in stops it (§2, *Awaiting*). The script's own
		`await` still blocks the script's thread.
	- **5b**: async procedures and lambdas, the same on both tiers through one run-time helper:
		- *Spelling:* `async procedure fetch(url as string) as string … end fetch`, and
			`lam async (x) do … end`. `async` is a word, unreserved, as `await` is: the keyword only
			right before `procedure`, and in a lambda before its parameter list or its one parameter's
			name. So `lam async to …` has a parameter named `async`, and an async lambda with no
			parameters is `lam async () …`. The `as` names what `return` gives, as for any procedure,
			and a call gives `Task of` it; one that returns nothing gives `Task`.
		- *`await` inside one suspends,* and everywhere else blocks, as it does now. C# makes an
			`await` outside an `async` method an error; Reqq keeps it, as its results are the same and
			only the thread differs.
		- *Order as in C#:* a call runs its body at once, up to the first `await` of a task that is
			not done, and only then does the caller go on; from there the two run at once. An error, or
			an `exit`, goes into the call's task, and comes out where the task is awaited: an `exit`
			awaited ends the run.
		- *How:* the helper runs the body on a script thread of its own (with its own frames, as a
			lambda on another thread has) and hands back to the caller at the first real suspension.
			Both tiers call the helper, so they cannot disagree. Its cost is a thread per call that is
			suspended, reused as script threads are.
		- *A run waits for its async calls that nobody awaited* before it ends, and an error in one is
			the run's error. *Why:* otherwise their output comes after `Run` has returned and their
			errors are lost, and a script that forgets an `await` fails without a word.
			- *Awaited* means a script `await` of that very task finished. A task the script hands to
				.NET instead (`Task.WhenAll(t1, t2)`, awaited) is not awaited itself: an error in it that the
				script caught at the `WhenAll` is the run's error again at its end. *Why:* .NET does not say
				whether a task's error was seen, and seeing it only through another task is rare enough to
				document rather than track.
			- *An `exit` in a call nobody awaited* ends the run as an error in one does: when the main
				body ended without an error or an `exit` of its own, the run ends with that `exit`'s value;
				otherwise the main body's ending wins, as the first error does. The first of several, by
				when it happened, counts.
			- A cancellation ends the run with RQ1010, as it ends an `await`, once its calls have
				stopped too, each at its next check. *Why:* the run's end stops watching its token, so a
				call still inside a .NET method then would never see the cancellation, and a loop in it
				would run for ever on its script thread.
			- *It waits after its main body's own error or `exit` too*, so a call that never finishes
				(one waiting for a task nobody completes) keeps the run going until its host cancels it.
				*Why:* ending the run under a call still running would let its output and its
				side effects land after `Run` returned. The RQ1016 page says so.
			- *A failure that does not end the run is told of* (*decided and built 2026-12-24*), by `ReqqEngine.AsyncErrorDropped`, each once and
				not the one the run throws: an `exit 0` said that all went well. It is no error of the run, as an `exit` is the script's
				say. One that the script caught at a `WhenAll` is told of too, for the reason above.
			- A failure the run ends with, or drops because the main body's ending won, is marked as
				seen on its task: otherwise the task's finalizer would report it as unobserved, and it
				would keep the run, and through it the script's loaded code, alive until then.
		- *No async lambda for a delegate that returns nothing* (C#'s `async void`): `lam async` given
			to an `Action`, or an async procedure's name as one, is a compile-time error. *Why:* nothing
			could await it, so its error would surface only at the run's end, far from its cause.
			[RQ0201](../diagnostics/RQ0201.md).
		- *`Task` as a type argument needs no grant.* A lambda's natural type, `Func of (int, Task of
			int)`, must be callable in a script granted nothing, and `Task` is not in the safe core. So
			`Task` and `Task of T`, with `T` granted, count as granted where they are a generic
			argument; `Task` written as a type, and its own members, still need the grant. *Why:* the
			language makes these tasks itself, and a script that never names `Task` should not need it
			granted to call what it wrote.
		- *Lowered in the binder* to calls of the helper, `AsyncCalls.Start(run, body)`, where `body` is
			a lambda with no parameters: a call's arguments are evaluated first, into hidden variables
			the lambda shares, then the lambda calls the procedure; `lam async (x) … end` is `lam (x)`
			whose body starts its own. Both tiers run lambdas on other threads already, with their own
			frames, so neither has code of its own for `async`. The script threads come from the host,
			through the run (as tiering's compiler does); a run without any (a browser, WASI) runs each
			body to its end on the caller's thread, and an `await` there of a task that is not done is
			RQ1017 (slice 5c, *Without script threads*).
		- *Bodies stay interpreted* on the interpreter until slice 5c: a machine on another thread does
			not move.
		- *Which thread code goes on after an `await` is not part of the language:* the conformance
			suite never compares threads, so slice 5c's state machine and the helper may differ there
			and nowhere else.
		- *A limit on unfinished calls* (10,000), RQ1016 once it is reached, so a loop of calls cannot
			start threads without end. It is the language's, on both tiers, whether a call holds a thread
			or not (slice 5c). A system whose own limit on
			threads is lower ends the call that cannot get one with RQ1016 too, with a message that says
			so, rather than with a .NET exception.
			A host may set the limit, `ReqqEngine.AsyncCallLimit`, read when a run or a session's
			entry starts, as `ScriptThreads` is, with 10,000 as its default, applied on both tiers alike
			(`cases/async/call-limit.reqq`, through the runner's `-- call-limit:` line). The limit travels
			with the script threads the run gets (`ScriptThreadSource.CallLimit`): a run without them runs
			each body to its end on its caller's thread, so its calls are unfinished only while one calls
			another; the host's limit does not apply there, and the default of 10,000 bounds how deep such
			calls go. *Why:* a host that
			sandboxes scripts wants a cap of its own, and one that runs many calls a higher one; sizing it
			from the host's thread source instead would make a run's result depend on the machine.
		- *A REPL session's entries share their calls*, as they share their cancellation: a call that a
			lambda of an earlier entry starts is the calling entry's, which waits for it and reports its
			error. *Why:* the entry that made the lambda has ended, so nothing else would. A call that a
			host makes of such a lambda between entries joins them too, and is the next entry's,
			which waits for it and reports its error, placed at the lambda's line (settled 2026-12-18).
			*Why:* in the REPL there is always a next entry, and the person sees the error there; an
			event of the session's would be API with no user yet. Revisit when an embedder needs one.
		- *A cancelled run's wait for its calls* is placed at the main body's last statement, on both
			tiers and whichever thread sees the cancellation first: no statement is running then, and
			the last one run, or a body's `await`, would differ between runs. A cancelled run still
			waits for a call in a .NET method to reach its next check, as it waits for its main body
			(RQ1010).
		- *Concurrency:* two pieces of a script can now run at once, so a top-level variable a
			procedure shares can be raced on, as a lambda .NET runs on another thread can already. A
			script gets a task that is not done only from what its host granted, so the host still
			decides whether it can run concurrently at all. Pauses (`trace ?`) are taken only on a thread
			a run's main body runs on (language design §7, *Tracing*), which settles §16's question on pauses
			from other threads. `say` and each traced line are written whole, under a lock on the
			output, so lines from two threads never mix mid-line.
	- **5c**: the IL tier compiles async procedures and `lam async` bodies to state machines, so a
		suspended call holds no thread; the interpreter keeps the helper. Settled 2026-12-18:
		- *The binder marks what it lowers:* the 5b lowering's own nodes carry what the IL tier needs, the
			`Start` call its body, procedure and arguments (`BoundAsyncStart`), and an `await`'s sequence
			its awaiter, `IsCompleted`, task and result (`BoundAwaitParts`). The interpreter ignores the
			marks and runs the lowering as before. *Why:* the binder still decides once what they mean;
			the tiers differ only in how a body waits, and the interpreter needs no new node.
		- *A body starts on a script thread of its own,* as in 5b, and its caller goes on at its first
			real wait or its end; the state machine then gives the thread back at every real wait. *Why:*
			a blocking `await` in a procedure the body calls hands back to the body's caller (5b); on the
			caller's own thread it could not, and the caller would block where the interpreter goes on, so
			a script that opens a gate after a call it did not await would hang on the IL tier only. Starting
			the body on its caller's thread, as C# does, was decided first and dropped for this the same
			day. A thread hop per call is the cost; a suspended call holds no thread.
		- *After a real wait* the body goes on on a script thread, which has the stack the call limit
			needs, with the context its call captured. A cancellation of the run while it waits ends the
			wait with RQ1010 at the `await`, and the task goes on, as in §2.
		- *Without script threads* (a browser, WASI, or a host that sets `ReqqEngine.ScriptThreads` to
			false), neither tier suspends: a body runs to its end on its caller's thread. An `await`
			there, in a body or the main body, of a task that is not done is RQ1017 at that `await`, on
			both tiers, without waiting. Settled and implemented 2026-12-18.
			- *How:* the two places a wait begins check the run's thread source, `Awaiting.Wait` (every
				`await` of the interpreter, the main body's on both tiers, and the compiled ones the state
				machine does not suspend at) and `Machine<T>.Await`; compiled code is unchanged. Settled
				first as starting the call through the 5b helper and the compiled procedure's ordinary
				method; that is not needed, as the machine's first step already runs on its caller's thread
				without threads, and with the rule it never has a real wait to suspend at, so both give the
				same results.
			- *Why:* the tiers then agree, as the state machine alone would suspend where the
				interpreter cannot, and a run's results would depend on whether its code had moved. On
				one thread nothing else runs to complete the task, so the wait could never end: today it
				hangs, or the runtime may refuse it with a .NET exception (a single-threaded browser
				runtime may not block), and a specific error at the `await` says why instead.
			- *What it costs:* without script threads an `await` works only on a task that is done, and
				the state machine is not used there. Refusing every async call in such a run, a queue that
				starts a body only at its caller's `await`, and keeping the disagreement until an
				interpreter that can suspend were weighed and dropped: the first fails bodies whose tasks
				are all done; the second cannot run two bodies that wait on each other, changes when a
				body writes, and both tiers would need it; the third breaks the tiers' agreement.
			- *`ReqqEngine.ScriptThreads`* (true unless the platform has none) turns script threads off
				for a host: its runs go on the calling thread, as in a browser (language design §12). *Why:*
				the conformance suite runs RQ1017's page and its cases through the engine (`-- threads:
				off`), on every tier, and a host can try a script as it will run in a browser.
			- *Verified* by host tests without script threads (`AsyncMachineTests`: a body awaiting its
				caller, the main body, calls whose tasks are done; `AsyncCallTests`: the switch keeps a run
				and a session entry on the caller's thread) and by RQ1017's page, both samples run on every
				tier.
		- *The limit (RQ1016) stays on both tiers,* though a suspended compiled call holds no thread.
			*Why:* otherwise a script with 10,001 calls nobody awaited fails interpreted and runs once it
			moves: the tiers would disagree, and a run's result would depend on when it moved.
		- *In two parts.* An `await` the state machine does not suspend at yet blocks its thread there,
			as 5b's does, with the same results; the body's other `await`s still give the thread up:
			- **5c1** (built): the state machine, suspending where the `await` is the value of a statement
				(`await t`, `x = await t`, `return await t`, `say await t`, `if await t then`), under
				its conversion or trace point only, in loops, `if` and `select`, outside a `try`, `do
				using` and `do over`. Its variables are held in IL locals, as a moved loop's are, and
				stored to the machine's fields only when it stops; a variable a lambda captures stays in its
				cell, which the machine holds. A step after a wait counts its call depth again without the
				cancellation check that starting a call makes, which would give an RQ1010 with no place;
				the `await` makes that check, placed at the `await`.
				- *It counts the calls the interpreter's lowering makes:* a procedure's body counts two on
					its thread, the lambda its call is lowered to and the procedure, as the interpreter and
					5b's IL tier count them; a `lam async` body counts one. *Why:* RQ1003 then comes at the
					same depth on both tiers (`cases/async/call-depth.reqq`); counting the procedure alone
					put it one level deeper compiled, which the review of 5c1 found.
				- *A body that can trace but does not set the setting* is compiled twice, as a procedure is
					(language design §7, *Tracing*). The call's first step picks its copy by the setting, and
					every later step keeps it, as the interpreter's call keeps the copy it started with through
					its waits: tracing turned on while the body waits traces it on neither tier
					(`cases/trace/async-steps.reqq`, `async-steps-on.reqq`). The two copies number their
					`await`s alike and keep the variables in the same fields.
				- *A host's thread source that fails* when a step is to go on (anything but running out of
					threads, where the step goes on on the thread that woke it) ends the call with that
					error, which its `await` throws. *Why:* that request is made in the awaiter's
					continuation, where nothing would catch it, and the call would never end.
			- **5c2** (built): an `await` anywhere in an expression, and in a script's own `try`, `catch`,
				`finally`, `do using` and `do over`. Settled 2026-12-18:
				- *Deep in an expression:* before a step is compiled, a statement whose `await` is not the
					first thing it runs is split, the IL tier's own rewrite: what is evaluated before the
					`await` goes to hidden variables in order, the `await` becomes a hidden variable's
					assignment (a place 5c1 suspends at), and the statement reads the hidden variables. The
					right operand of `and`, `or` and `otherwise` with an `await` in it becomes an `if` that
					assigns a hidden variable. A constant is not moved; a variable a .NET method is called on
					by reference (a struct's) stays that variable, as in C#. The statement keeps its one trace
					point and its place. *Why:* the order of evaluation, and so every trace line, error and
					side effect, is the interpreter's; a value on the IL stack cannot outlive a step's return.
				- *In a protected block* (`try`, its `finally`, `do using`, `do over`): a step going on
					after a wait in it jumps to the block's start, which jumps on to the `await`, as IL cannot
					branch into a protected block; a step that stops in it leaves it with a flag set that every
					`finally` on the way out checks, skipping its body, since the block is not over. The IL
					tier's own hidden locals (an enumerator, an error a `catch` took, a resource) are kept in
					the machine's fields with the variables. A `catch` body already runs after its block.
				- *In a `finally` body:* the `finally` becomes ordinary code after the block, which a
					catch-all that keeps the error leads to, and which throws that error again at its end;
					every way out of the block (`return`, `leave`, `iterate`, a jump) goes through it first and
					then on to where it was going. Only a `finally` with an `await` in it is rewritten. *Why:*
					an `await` in a cleanup is plausible (`await connection.CloseAsync()`), and a suspended
					call should hold no thread wherever it waits.
				- *In a `catch`'s `when` condition* an `await` still blocks its thread. *Why:* the
					condition runs while the error is being thrown, before any `finally`, where nothing may
					leave; C# does not allow an `await` there at all.
				- *As built:*
					- The split is made while the step is emitted, not as a bound rewrite: before such a
						statement (or a `when` or loop condition) the step evaluates, in the emission's own
						order, what comes before each `await` into IL locals, then the `await`, and the
						statement then reads those locals (`MethodCompiler.Ahead`). A receiver is checked for
						null as it is kept, so RQ1004 comes before the arguments as before
						(`cases/async/receiver-checked.reqq`). An `await` of a `dynamic` value, and one in a
						node the split does not look into, still blocks, with the same results.
					- A step keeps every IL local the compiler declared in a field of the machine, not only the
						variables, so an enumerator, a value kept ahead, a pending branch or a caught error
						lives through a wait. A `ref struct` local (an interpolation's handler) is never alive
						across one.
					- *A `finally` with an `await` runs after its block on both tiers, as C# runs one*
						(`BoundTryFinally.Awaits`, set by the binder): the interpreter too catches the block's
						error, places it, runs the `finally` and throws it again. So the `when` of a `catch`
						further out tests such an error after that `finally` ran, and sees what it did, where
						it tests the error of a `finally` without one before it runs, as .NET's two passes do.
						*Why:* that is C#'s rule (guiding principle: C# semantics where .NET is involved), and
						the tiers must agree, though only the IL tier needs the rewrite to give up the thread.
		- *Tiering:* an async body does not move to its machine's steps mid-run. An interpreted call of an async procedure
			runs the 5b helper, whose body calls the procedure: when its thread has moved, through the bridge
			to the compiled procedure's ordinary method, whose `await`s block as the interpreter's do. So
			the IL tier compiles an async procedure twice, as that method and as the machine's steps,
			which compiled code starts. *Why:* the bridge then needs nothing new, and gives the same
			results. A call that is running moves as any code does, its loops at a pass and its calls, and keeps its thread: each
			thread of a run counts its own heat (*built 2026-12-24*, [#35](https://github.com/MadQ/Reqq/issues/35),
			[language design §11](language-design.md#11-execution-architecture), *Tiering*).
		- *Verified* by 5b's conformance cases and new ones (`cases/async/places.reqq`, an `await` in
			every place, those it suspends at and those it blocks at; `step-error.reqq`, an error's place
			after a wait; for 5c2 `expressions.reqq`, `receiver-checked.reqq`, `protected.reqq`,
			`finally.reqq` and `finally-error.reqq`) on both tiers, and host tests (`AsyncMachineTests`):
			twenty suspended compiled calls hold no thread, nor do twenty-four waiting deep in an
			expression, in a `try`, in a `finally` or in a `do over`; a compiled body without script
			threads goes on where its caller completes the task, and an `AsyncLocal` keeps its value
			across a real wait.
		- *Measured* (`AsyncBenchmarks`, through the engine; 5b, then 5c1): 200 calls suspended at once
			and then awaited, 1,832 µs and 167 KB, then 542 µs and 166 KB; one call awaiting
			`Task.Yield()` 1,000 times, 620 µs and 135 KB, then 1,050 µs and 181 KB. A real wait that is
			over in microseconds costs some 0.4 µs more: the next step is handed from the thread that
			completed the task to a script thread, where 5b's blocked thread caught the wake itself. An
			idle script thread spins briefly before it blocks, so such a hand-over usually finds it awake
			(without the spin, 2,857 µs). 5c2 changed neither within the error (compiled, before and
			after: 592 and 575 µs, 167 and 171 KB, the machine's fields for the compiler's own locals;
			1,122 and 1,131 µs, 178 KB both).

## 4. Open questions

None now.

The hosting API for grants is settled: by type, by namespace and
taking types away are built (`Allow`, `AllowNamespace`, `Deny`, §1), a whole assembly is decided
(`AllowAssembly`, §1, built), members are not granted, and `Expose` is no grant
([language design §12](language-design.md#12-embedding)).

## Change log

- 2026-12-10: First draft. Decided:
	- calling a type makes an object;
	- what the host grants is in scope by simple name;
	- the default grant is a safe core.

	The binding rules, the member-level sandbox, value-type copies and null receivers are
	proposed; the slices are listed.
- 2026-12-10: Slice 1 implemented; §2's proposals approved. Decided along the way:
	- the exact safe core, `Nullable<T>` included (§1);
	- grants by type, `ReqqEngine.Allow(params ReadOnlySpan<Type>)`, which recompile cached
		scripts (§1);
	- a variable wins over a type of the same name (§2);
	- the receiver is null-checked before the arguments (§2);
	- two known gaps from C#'s struct semantics: struct array elements and fields of struct
		fields (§2).
- 2026-12-10: Slice 1 review. Decided:
	- ref structs and pointers are refused wherever a value would enter a variable, and static
		abstract and static virtual interface members are refused (§2);
	- the interpreter starts every value-type variable at `default(T)`, which the IL tier
		already did (§2; it fixes `int` and `bool` too, which predate interop);
	- a struct read out of a `dynamic` value is a copy (§2).
- 2026-12-11: Slice 2 split into 2a (operators, conversions, enums, `do over`) and 2b (§5's
	absence reads). Decided for 2a:
	- a keyword type works wherever its .NET type's name does: `int.Parse(s)`, `int.MaxValue`,
		`string.Join(",", items)` (closes the open question);
	- the functional cast covers keyword types and enums
		([numeric model §4](numeric-model.md#cast-syntax-the-functional-cast)).
- 2026-12-11: Slice 2a implemented (§2). Decided along the way:
	- `not` on a .NET type calls its `~`, else its `!`;
	- a type's implicit conversions apply wherever implicit conversions do; its explicit ones
		only through the functional cast, so to keyword types and enums for now;
	- in a checked context only an enum's `+` and `-` check, as in C#;
	- the functional cast includes C#'s unboxing (`int(o)`) and explicit reference conversions
		(`string(o)`), checked at run time;
	- `do over` disposes the enumerator by C#'s rule; a null collection still runs no passes;
	- new diagnostics: RQ0145 (a cast does not read text) and RQ0146 (not a collection).

	**Breaking:** `=` and `<>` on a reference type that defines `operator ==` now call it, as
	C#'s `==` does. Before, they compared references, so two equal `Version`s were unequal.
- 2026-12-11: Review of slice 2a: `do over` a multi-dimensional array gives the element type,
	not `object`; a constant enum operator folds unchecked where C# does (`not` on a `byte` enum
	is 254, not an overflow).
- 2026-12-11: Slice 2b implemented: §5's absence reads (§2, *Null receivers*). Its decisions
	and its break (`s = ""` on a null `s`) are in the
	[language design change log](language-design.md#change-log).
- 2026-12-11: Slice 3 split into 3a (member access and `dynamic` arguments) and 3b (operators
	and conversions on `dynamic` operands). Decided for 3a (§2, *Members of `dynamic` values*):
	- a type that is not granted is used as its nearest granted base class, then through the
		granted interfaces it implements;
	- a null `dynamic` receiver is RQ1004 for every member, collections' included;
	- a struct in a `dynamic` is changed in place, its box shared as C# shares a box;
	- new run-time errors RQ1005 (no usable member) and RQ1006 (no single overload).
- 2026-12-11: Slice 3a implemented (§2, *Members of `dynamic` values*). Decided along the way:
	- the interfaces are looked in only for a type that is not granted, as the base-class rule is
		only for one; a granted type shows its own members, as it does to code that names it;
	- a value written through a `dynamic` (a member or an element) that does not convert to its
		type is the `InvalidCastException` a conversion from `dynamic` throws, as `x as int = d` is;
	- the binder's overload resolution is split into a part that reports and a part that only
		chooses, by the arguments' types and constants, which the run-time binder calls too;
	- a null collection whose type is static, read with a `dynamic` index, reads as empty as with
		a static index (found in the critic pass: it was RQ1004);
	- a cached call passes up to four arguments to `MethodInvoker` one by one, with no array:
		−28% allocated on the `DynamicMembers` benchmark.
- 2026-12-11: Review loop on slice 3a:
	- the default a null collection reads as is made on every read, not shared by the site;
	- an indexer of a static struct type that is not a variable, written with a `dynamic` index,
		is RQ0138, as with a static index; an explicit `dynamic(x)` is not checked;
	- `GetValueOrDefault` on a `T?` with a `dynamic` argument still binds statically: an open
		question, [#5](https://github.com/MadQ/Reqq/issues/5).
- 2026-12-11: Slice 3b planned (§2, *Operators and conversions on `dynamic` values*). Decided:
	- every operator with a `dynamic` operand, and every conversion from `dynamic`, has a site,
		which tries the predefined operators on the values first and resolves the rest by the
		binder's own operator and conversion rules, cached per pair of run-time types;
	- a static operand keeps its static type while a type's operator is chosen;
	- two operators that take the run-time types equally well are RQ1006; none is still RQ1002;
	- `=` on two structs without `operator ==` keeps comparing by `Equals` for now (§4).

	**Breaking:** `=` and `<>` on `dynamic` values of a reference type that defines
	`operator ==` now call it, as they do on static types since slice 2a. Before, they compared
	references.
- 2026-12-11: Slice 3b implemented. Decided along the way:
	- the binder's enum and user-defined operator rules are split into a part that reports and a
		part that only chooses, which the run-time binder calls, as overload resolution was in 3a;
	- a site whose static operand's type has operators of its own, or is an enum, skips the
		shortcut through the predefined operators, so a null `DateTime?` keeps its lifted `-` when
		the `dynamic` operand is null too (found in the critic pass: it was RQ1002);
	- `DynamicSite` has one virtual method per kind of site, so the IL tier keeps one array of
		sites and calls them without a cast;
	- the predefined operators on two `dynamic` numbers cost what they did, within the noise of
		the run (`Dynamic` benchmark); a `TimeSpan` `+` and `>` through their sites run 1.15× the
		static interpreter's time on the interpreter and 6.5× the IL tier's static code on the IL
		tier (`DynamicOperators` against `StaticOperators`);
	- the test of a `do` loop on a `dynamic` control variable goes through a conversion site to
		`bool` too (found by the review loop: it took only the predefined conversions, so a type's
		comparison giving something with an implicit `bool` worked in `b = i <= e` and threw in
		the loop). `DynamicOperations.IsTrue` is gone.
- 2026-12-11: Slice 4 split into 4a (lambdas and delegates), 4b (generic methods, method groups,
	extension methods, LINQ), 4c (`ref`, `out`, try-calls) and 4d (`using`, events, `async`,
	named arguments). Decided for 4a (§2, *Lambdas and delegates*):
	- a lambda is target-typed, and one whose parameters all have types has a natural type,
		`Func` or `Action`;
	- a lambda with an untyped parameter and nothing to type it is an error, not `dynamic`;
	- captures are by reference, one variable per activation, so a `do` loop's control variable
		is shared by the lambdas made in it, unlike C#'s `foreach`;
	- a variable of a delegate type wins over a procedure of the same name in a call;
	- a lambda argument to a call chosen at run time is an error, as in C#;
	- the safe core gains `Action`, `Func`, `Predicate`, `Comparison` and `Converter`.
- 2026-12-11: Slice 4a implemented (§2, *Lambdas and delegates*). Decided along the way:
	- parentheses after a variable that is not a delegate, with no procedure of that name, are
		RQ0154 (*not callable*) rather than "no such procedure"; a procedure still wins over a
		variable that is not a delegate;
	- a delegate field or property is called with `x.Handler(a)`, as in C#;
	- a captured variable lives in a box (`StrongBox<T>` on the IL tier, a cell in the
		interpreter) made when its procedure starts; top-level variables are hoisted instead;
	- each lambda gets a closure type of its own on the IL tier, top-level in the script's
		module, and its body is a method of the script;
	- the call limit (RQ1003) is counted per thread on both tiers, so a lambda that recurses
		without end on another thread is a script error there, placed in the lambda, and not a
		stack overflow of the process;
	- with one candidate of the call's argument count, overload resolution reports which argument
		does not fit, as before when there was only one candidate at all: a lambda that fails to
		bind then shows its own error rather than RQ0130;
	- a bare `return` in a lambda that must return a value is RQ0113, naming it "lambda";
		`expose` in a lambda is still RQ0030 (not supported yet) rather than an error of its own;
	- measured (`LambdaBenchmarks`, 100,000 calls with a capture): the IL tier calls a lambda as
		fast as a procedure (2.33 ms against 2.31 ms). The interpreter takes 2.4× its procedure
		call (7.2 ms against 3.0 ms) and allocates some 80 bytes a call, as it calls the delegate's
		`Invoke` through `MethodInvoker`; a direct path is
		[#6](https://github.com/MadQ/Reqq/issues/6).
- 2026-12-12: Slice 4a review (§2, *The sandbox checks members*, *Lambdas and delegates*):
	- **Sandbox:** `Type.Name` no longer reaches a static member a granted type inherits from an
		ungranted base. With `Action` in the safe core, `Action.CreateDelegate` gave every script
		a delegate to any public method. The rule was open before 4a for any granted type with an
		ungranted base; 4a made it reachable by default.
	- **Call limit across threads:** a lambda made on another thread and called on the script's
		thread counts with the script in the interpreter too. It used to get a machine of its own
		that counted from 0, so the tiers disagreed on where RQ1003 came.
	- **Wrapped `exit` and errors:** an `exit` or Reqq error that a .NET caller wrapped
		(`List.Sort`, `Parallel.For`) is unwrapped where the run started, on both tiers. The
		interpreter's lambda now places an error on every thread, not only on others, so the place
		survives the wrapping.
		- A future `catch` must unwrap the same way, or a script would see the wrapper.
	- `x.Handler(a)` calls a delegate field or property of a `dynamic` value too.
	- Overload resolution keeps what trial binding found for a lambda, by the lambda, the type and
		the parameter types of the lambdas around it. So a nested lambda is no longer bound again
		for every bind of the one around it.
	- Calling a procedure from a lambda no longer captures a variable that has the procedure's
		name.
- 2026-12-12: Slice 4b planned, one branch for all three parts. Decided:
	- **Generic methods:** C#'s two-phase type inference, lambdas with untyped parameters
		included; a candidate whose inferred types break a constraint is not applicable; a method
		that is not generic beats a generic one with the same parameter types, as in C#. Explicit
		type arguments are written with `of`, as for types: `Enumerable.Empty of int()`,
		`items.OfType of string()`. A call with a `dynamic` argument infers from the run-time
		types, as C#'s run-time binder does.
	- **Extension methods:** every extension method of every granted static class, in one flat
		scope, as types are; considered only when no instance method applies, as in C#. A null
		receiver reads as empty where the `this` parameter is `IEnumerable` or `IEnumerable<T>`
		(language design §5); any other null receiver is passed on, as C# passes it, since some
		extension methods are written to take one. Not found on a `dynamic` value, as in C#
		(RQ1005, with a hint to declare a type).
	- **LINQ:** method syntax only; query syntax is not planned. The safe core gains
		`IGrouping`, `ILookup`, `Lookup` and `IOrderedEnumerable`, so what `GroupBy` and `OrderBy`
		return can be used.
	- **Method groups:** `s.ToUpper`, `int.Parse` or a procedure's name convert to a delegate
		type, inference included; a group with one usable method (every procedure) has `Func` or
		`Action` as its natural type. The receiver is evaluated when the delegate is made, as in
		C#. A procedure's group is a lambda that calls it, so both tiers share one path. An
		extension method's group is not supported yet.
- 2026-12-12: Slice 4b done (§2, *Generic methods*, *Extension methods*, *Method groups*). What
	the work added to the plan:
	- **RQ0156** (*no overload matches the delegate type*) for a method group given a delegate type
		none of its methods fits: C#'s CS0123 and CS0407 in one diagnostic.
	- **An extension method whose `this` parameter cannot take the receiver's type is no
		candidate,** before inference: `n.Count()` on an `int` is RQ0129, not RQ0155. When no
		extension method applies and the name is a static method of the type, that is the error
		(RQ0135), as before extension methods.
	- **A procedure's name without parentheses** is now a method group where a value goes to a
		conversion: `f = twice` makes `f` a `Func`, where it was RQ0100 (*undefined name*). Elsewhere
		it is still an error. A breaking change, recorded here.
	- **Broken constraints that cannot even be constructed** (`INumberBase of string`, whose own
		constraint `string` breaks) are reported as broken constraints rather than throwing.
	- **The IL tier** writes a coalesce whose type is an interface through a local of that type,
		for the verifier.
	- **From the first critic pass:** a lambda's inferred return type no longer depends on its
		converting to the trial delegate type (`SelectMany(lam w to w)` was refused); a method
		group's method is chosen among normal forms only, as C# chooses it; a null receiver reads
		as empty on the run-time binder's path too; and type arguments written with `of` beside a
		`dynamic` argument are checked when the script is compiled.
	- **From the second critic pass:** a `this` parameter that is an array reads a null receiver
		as empty too, since `Enumerable.Reverse` has an array overload that an array receiver
		prefers; a procedure's group reports a cycle in its result type once.
	- **From the review loop:** a static method's delegate is made once per delegate type and
		shared, in both tiers, as C# 11 caches it (3.4 times faster in the interpreter, 6.8 times
		in the IL tier); type arguments written with `of` pick extension methods as well as
		instance methods, so `items.Contains of int(1)` is no longer RQ0141; a method group of one
		method converts to `object` in overload resolution only when it has a natural type, as the
		conversion itself requires.
- 2026-12-13: Slice 4c planned (§2, *`ref` and `out` arguments*, *Try-calls*). Decided:
	- `out` and `ref` are written before the argument, as in C#, and take only a variable;
		`out n` declares `n` when it does not exist, with the parameter's type, and an existing
		variable must have that type exactly;
	- an `in` or `ref readonly` parameter takes an ordinary value;
	- a try-call leaves out the last `out` argument of a method that returns `bool`, and is a
		`T?`: absent on failure, handled by `otherwise`, neither an error nor a throw without it;
	- a real overload that takes the arguments as written wins over a try-call;
	- a `ref` or `out` argument is copied in and copied back on both tiers, so they agree; it
		differs from C# only where something sees the variable during the call (§2).

	**Breaking:** `f(out x)` and `f(ref x)` no longer concatenate a variable named `out` or
	`ref` with `x`.
- 2026-12-13: Slice 4c implemented, as planned above: RQ0157, RQ0158 and RQ0159 are new; `ref` and
	`out` in a call chosen at run time, and in a method group or a lambda's delegate type, are
	still refused.
- 2026-12-13: Slice 4c review: `in` and `ref readonly` are recognised by attribute name, so older
	assemblies' copies of the attributes count; `M(int)` wins over `M(in int)` for a value, as in
	C#; `out` and `ref` in an indexer's arguments are RQ0159 (the interpreter does not copy back
	through an indexer, and C# has no such indexer).
- 2026-12-13: Slice 4d planned in four parts (§3). Decided: `using` is a `do using r = expr`
	header; named arguments are C#'s `name: value` (closes that open question); `await` blocks
	the script for now, and async procedures and `RunAsync` are open.
- 2026-12-13: Slice 4d1 implemented (§2, *Events and delegate arithmetic*): `+=` and `-=` on an
	event call its accessors, `+` and `-` on delegates are `Delegate.Combine` and `Remove`, both lowered in
	the binder; RQ0160 is new. Events of `dynamic` values are still RQ1005.
- 2026-12-13: Slice 4d1 review: a procedure converts to one delegate per delegate type for the
	whole run, so `-=` with a procedure removes it (it removed nothing before); two delegates of
	different types are RQ0102 for `+` and `-` (C# compiles them and `Delegate.Combine` throws);
	`+=` and `-=` on a `dynamic` value's event and `+`/`-` on `dynamic` delegates work; a static
	abstract interface event is RQ0030, as such properties are; text `+` a delegate stays RQ0106; a
	field or property that hides a base class's event (`new`) is the member used, as in C#.
- 2026-12-13: Slice 4d1 second review: calling an event is RQ0160, as documented (it was RQ0144);
	a typed lambda or a method group added to a `dynamic` value's event takes its natural type
	(it failed with RQ1005 when it ran); `+` and `-` on delegates check the run-time types, so a
	delegate held through variance is an `InvalidCastException`, not `Delegate.Combine`'s
	`ArgumentException`; a procedure's shared delegate is placed at the procedure, not at its
	first conversion. Decided: a lambda or a method group written at `+=`/`-=` on a `dynamic`
	value's member takes the member's delegate type when it runs, when the signatures match (it
	had only its natural `Action`/`Func`, which most .NET events, `EventHandler` types, refuse).
	Run-time messages name a constructed generic as Reqq writes it (`Action of string`) and an
	enum as itself, not its underlying integer type.
- 2026-12-13: Slice 4d1 third review: `+=` and `-=` on a `dynamic` value's member declared
	`object` or `Delegate` go by the delegate it holds (they refused any handler, while
	`d.Tag = d.Tag + handler` worked); a delegate `+` or `-` a value that cannot be one (`2 + f`)
	is RQ0105, as in C# and as the run-time site says (it was RQ0102 on the other operand); on a
	`dynamic` value's member of a type that holds no delegate (`int`, `string`), `+=`/`-=` is
	RQ1002, no operator, as its spelled-out `d.Volume = d.Volume + handler` is (it was a cast error).
- 2026-12-13: Slice 4d2 implemented (§2, *Disposing: `do using`*): `do using name [as Type] =
	value … end` and `do using value … end` dispose the value however the block ends, lowered in the
	binder to a try/finally both tiers share. Decided: the variable lives only in its block and is
	read-only there (RQ0162); the value must convert to `IDisposable` statically (RQ0161), a
	`dynamic` one when the block starts; a struct is disposed as the block left it, as in C#; the
	nameless form is allowed; `catch` and `finally` may attach later, as to a plain `do`. Several
	resources in one header, `catch` order and assigning a struct's members are open questions.
- 2026-12-13: Slice 4d2 review: a lambda parameter cannot hide a `do using` variable (RQ0104; it
	silently shadowed it); two top-level `do using` blocks with one name, each captured by a lambda,
	no longer give the compiled script two fields of the same name.
- 2026-12-13: Slice 4d3 planned. Decided: named arguments follow C#'s rules (a name or position
	maps each argument to a parameter; a positional argument may follow a named one only while
	the named ones sit in their own position; defaults fill the gaps; a named argument never takes
	the expanded form of a params array, nor an extension method's `this`); arguments run in source
	order, a named one out of parameter order being evaluated into a temporary first; they work on
	.NET methods, constructors, indexers, delegate calls, Reqq procedures and calls chosen at run
	time (`dynamic`), and are an error anywhere else, such as an array index.
- 2026-12-13: Slice 4d3 implemented: §2 *Named arguments*. Overload resolution maps arguments to
	parameters by name and position in every candidate, the run-time binder included; arguments
	out of their parameters' order are evaluated into temporaries first, so the written order
	holds on both tiers. Procedures take names too. New diagnostics RQ0163 to RQ0167. Open
	question: reporting a name no candidate of a `dynamic` call has at once.
- 2026-12-13: Slice 4d3 review: a `ref` argument after named arguments written before it takes its
	variable's value once they have run, on both tiers (it was copied in first); the temporaries no
	longer move the place a run-time error is reported at; a named index on an array held by a
	`dynamic` value is RQ1006.
- 2026-12-14: Slice 4d4 implemented (§2, *Awaiting*): `await value` blocks the script until the
	value is done, by C#'s awaitable pattern, lowered in the binder around the run-time helper
	`Awaiting.Wait`; `dynamic` values are awaited by their run-time type. Decided: `await` is a
	prefix operator at unary precedence and an ordinary name where no value follows it; awaiting
	needs no grant, and `Task` stays out of the safe core (it brings `Task.Run`, and threads);
	RQ0168 is new. Closes the open question on a host's synchronization context: script threads
	have none, so only a task that needs a thread the host blocks can deadlock, which the hosting
	docs say. New open question: extension `GetAwaiter` methods.
- 2026-12-14: Slice 4d4 review. The wait's continuation is also kept off a non-default
	`TaskScheduler.Current` (a host lambda run inside a task on its own scheduler deadlocked).
	Decided: `await(t)` is the operator, as in C#, so a name `await` cannot be called that way.
- 2026-12-14: Errors planned ([language design §7](language-design.md#errors)). The safe core
	gains the common exception types (§1). `catch` and `finally` go on a `try` around a
	`do using`, not on the block, which closes the open question on their order: the value is
	disposed first, as in C#.
- 2026-12-14: Errors review. A script sees `ReqqException` to catch it and read its `Id`, `Code`,
	`Line` and `Column`, but cannot make one, place one or have one made: its constructor and
	`Locate` are internal, and the factories for Reqq's own errors are on `ReqqErrors`, outside the
	safe core. One of Reqq's own errors, in words or at a place a script made up, would look real
	to the host.
- 2026-12-14: Wrapped errors ([#7](https://github.com/MadQ/Reqq/issues/7)): only an error of the
	run itself is unwrapped, so another script's error that a host method wrapped stays inside the
	host's exception (language design §7).
- 2026-12-14: A lambda's own errors when no overload takes it ([#8](https://github.com/MadQ/Reqq/issues/8);
	§2, *Lambdas and delegates*): the lambda is bound with the parameter types every candidate that
	could take it agrees on, and its errors are reported instead of RQ0130 or RQ0155, as in C#.
	When the candidates disagree, RQ0130 stays. Answers the open question on which candidate a
	lambda with errors is bound against.
- 2026-12-14: `in` parameters wherever values are passed ([#10](https://github.com/MadQ/Reqq/issues/10);
	§2, *`ref` and `out` arguments*): a call chosen at run time, a user-defined operator (lifted
	too) and a user-defined conversion take a method with `in` or `ref readonly` parameters, as a
	call bound before the run does. Before, the same call failed with RQ1005 once an argument was
	`dynamic`, and such an operator or conversion was not found (RQ0105, RQ0102).
- 2026-12-14: `GetValueOrDefault(value)` on a `T?` ([#5](https://github.com/MadQ/Reqq/issues/5);
	§2, *Members of `T?`*). Decided: a `dynamic` argument stays bound before the run, converted to
	`T`, and the result is `T`; answers the open question. **Breaking:** the argument now runs
	whether or not the value is null, as in C#; the `otherwise` it was lowered to skipped it when
	there was a value. Its argument may also be named `defaultValue:`, which was RQ0166.
- 2026-12-15: The interpreter calls its own lambdas directly ([#6](https://github.com/MadQ/Reqq/issues/6);
	§2, *Calls in each tier*): the delegate made for one of its lambdas runs the lambda's
	code with the arguments as they are, a `dynamic` parameter and a reference result kept in the
	form `Invoke` gives. Any other delegate passes up to four arguments to `MethodInvoker` without
	an array. A lambda call also no longer makes a closure object on the run's own thread: the one
	for a machine on another thread was made at every call. Measured (`LambdaBenchmarks`, 100,000
	calls, interpreter, before and after on the same machine): a lambda 7.63 ms and 10,158 KB to
	5.96 ms and 1.4 KB (a procedure takes 3.53 ms); .NET calling lambdas back 9.87 ms and
	11,183 KB to 8.94 ms and 6,496 KB; a method group 6.70 ms and 7,814 KB to 6.56 ms and
	4,689 KB. The IL tier is unchanged.
- 2026-12-15: A kept lambda's `exit` ends its own run ([#12](https://github.com/MadQ/Reqq/issues/12);
	§2, *Lambdas and delegates*): an `exit` records its run, and only that run catches or unwraps it,
	as with errors since #7. After its run has ended, a lambda's `exit` is RQ1008 (language design §7).
- 2026-12-15: §1, `use` decided: a script states the types it needs; a request, not an import or a
	grant. An ungranted `use` is an error at the `use`; the `reqq` command adds an `--allow` line to
	a missing grant. Form, placement, diagnostics and `RunResult.MissingGrants` proposed.
- 2026-12-15: §1, `use` built as decided, with the proposed details: qualified names (RQ0019
	otherwise), at the top only (RQ0040), RQ0177 at the `use` and nothing more at the uses, and
	`RunResult.MissingGrants`. A type a `use` asked for is also what its simple name means.
- 2026-12-15: §1, after review: `MissingGrants` is what one compile found (a type reached only
	through an ungranted one shows up on the next run), RQ0177 names the type as written, a `use`
	silences only its own type's uses, a type nested in a generic one can be named, and `USE` is
	RQ0021.
- 2026-12-15: §2, lambdas: the IL tier's boxes are the runtime's `VariableCell<T>`, not `StrongBox<T>`,
	so the code of an `interpret` can share a variable of either tier (language design §9).
- 2026-12-16: `=` on two tuples compares them element by element, `dynamic` ones too
	([language design §4](language-design.md#type-syntax)), which answers the open question about
	`dynamic` structs for tuples; a `KeyValuePair` stays open. A call chosen at run time converts a
	tuple-typed argument element by element, as the binder does.
- 2026-12-16: the tuple element names a .NET member declares are kept on its value, so
	`Math.DivRem(7, 2).Quotient` reads ([language design §4](language-design.md#type-syntax)).
- 2026-12-16: assigning to a member of a struct field of a variable or of an object
	(`obj.Point.X = 5`) writes it in place, as in C#, where it was RQ0138; the binder lowers it to
	read, change and write back.
- 2026-12-17: §1, the safe core lists its collection and regular-expression types by name in
	place of granting `System.Collections.Generic` and `System.Text.RegularExpressions` whole.
	Left out: the public plumbing of those namespaces (`NonRandomizedStringEqualityComparer`,
	`ByteEqualityComparer`, `EnumEqualityComparer`, `GenericComparer`, `GenericEqualityComparer`,
	`NullableComparer`, `NullableEqualityComparer`, `ObjectComparer`, `ObjectEqualityComparer`,
	`TreeSet`, `RegexRunner`, `RegexRunnerFactory`, `RegexCompilationInfo`,
	`GeneratedRegexAttribute`). A new .NET no longer widens the sandbox unseen, and a cold `reqq`
	no longer reflects all of CoreLib's exported types (10 ms).
- 2026-12-17: §2, lambdas: in a program bound to move between the tiers, the interpreter keeps a
	procedure's captured variables in the IL tier's `VariableCell<T>` (language design §11, tiering
	slice 3b), and a lambda's closure holds `VariableCell`s; a lambda's own variables keep the
	interpreter's cell.
- 2026-12-18: Async planned (§3, slice 5), closing the open question on async procedures and
	`RunAsync`. Decided: three parts, the behaviour before the speed: 5a the host's `RunAsync` and
	an `await` that a cancellation stops (§2, *Awaiting*); 5b `async procedure` and `lam async`,
	whose `await` suspends, run by one helper both tiers call; 5c a state machine in the IL tier. A
	run waits for the async calls nobody awaited; which thread code goes on after an `await` is not
	part of the language; the interpreter limits suspended calls to 10,000.
- 2026-12-18: §2 *Awaiting*, from review: a wait the cancellation ends leaves the task unobserved
	and a pooled `ValueTask` source unreturned, said; the lowering bullet shows the run argument.
- 2026-12-18: §3 slice 5b settled before it is built: what counts as awaited (a script `await` of
	that task), an `exit` in a call nobody awaited, no async lambda for a delegate that returns nothing,
	the lowering to `AsyncCalls.Start`, the limit on both tiers (RQ1016), pauses only on the run's thread.
- 2026-12-18: §3 slice 5b, as built: where `async` is a keyword (`lam async ()` for no parameters);
	`Task` as a type argument needs no grant; the run waits for its calls after a main error or `exit`
	too; the failures it handles are marked as seen; `say` and trace lines are written whole; RQ0201
	named. From review: a cancelled run waits for its calls to stop at their checks before it ends.
- 2026-12-18: §3 slice 5b, from review: a session's entries share their async calls; a cancelled
	run's wait for them is placed at the main body's last statement on both tiers; a thread the system
	will not start is RQ1016; the run without script threads does not give the same results where a
	body awaits its caller. §4: questions on that run and on the limit's size added.
- 2026-12-18: §3 slice 5b, from review: a host's call of a kept lambda between entries is the next
	entry's; §4 question on it added.
- 2026-12-18: §3 slice 5c settled: marked lowering, a body starting on its caller's thread, going
	on on a script thread, RQ1016 on both tiers (no longer lifted for the IL tier), two parts.
- 2026-12-18: §3 slice 5c: a body starts on a script thread of its own after all, as in 5b: on its
	caller's thread, a blocking `await` in a procedure it calls would block the caller.
- 2026-12-18: §3 slice 5c1, as built: the marks are on the lowering's own nodes; an `await` the
	machine does not suspend at blocks, rather than the whole body falling back; the bridge runs an
	async procedure's ordinary method, so it is compiled twice; verified and measured. An idle script
	thread spins briefly before it blocks. §4: a run without script threads now differs between the
	tiers where a body awaits its caller.
- 2026-12-18: §3 slice 5c1, from review: a procedure's machine counts two calls, as the lowering
	does, so RQ1003 comes at the same depth on both tiers; steps get an untraced twin, picked once per
	call; a thread source that fails ends the call with its error, its wait's registration taken back.
- 2026-12-18: §3 slice 5c, *Without script threads*: compiled code starts an async call as the
	interpreter does, so neither tier suspends, and an `await` of a task that is not done is RQ1017 on
	both, instead of a hang. Settles §4's question on runs without script threads; §2 *Awaiting* and
	slice 5b point to it.
- 2026-12-18: §3 slice 5c, *Without script threads*, implemented: the check is in the two places a
	wait begins, not a second way to start a call, which gives the same results; `ReqqEngine.ScriptThreads`
	added for hosts and the conformance suite; RQ1017 has its page.
- 2026-12-18: §3 slice 5c2 settled: hidden variables for an `await` deep in an expression, the IL
	tier's own rewrite; resuming into and stopping in a protected block; a `finally` with an `await`
	rewritten to code after the block; an `await` in a `when` condition still blocks.
- 2026-12-18: §3 slice 5c2, as built: the split is made as the step is emitted (IL locals, in the
	emission's order); a step keeps every IL local it declares; a `finally` with an `await` runs after its
	block on both tiers (`BoundTryFinally.Awaits`), so a `when` further out tests the error after it, as
	in C#.
- 2026-12-18: §4's async questions settled: a host may set the limit on unfinished calls
	(RQ1016; an engine property, 10,000 by default, not built yet); a call a host makes of a kept
	lambda between REPL entries stays the next entry's. The trace setting follows the flow of control
	(language design §7, not built yet).
- 2026-12-18: §3 slice 5b, built: `ReqqEngine.AsyncCallLimit`, carried by the run's script threads
	(`ScriptThreadSource.CallLimit`); without script threads the default applies, as a bound on how
	deep calls go. The trace setting
	follows the flow of control, built (language design §7).
- 2026-12-18: §1 grants by namespace, settling most of §4's question on the hosting API for
	grants: `AllowNamespace(ns[, assembly])` grants the namespace's public types as a snapshot taken
	at the call, exactly that namespace and none below it; `Deny(types)` takes types away, whatever
	granted them and in any order, and members are not denied (a host wraps instead); `use` and the
	`reqq` command's `--allow` and `#allow` name namespaces too. Not built yet. Still open: a whole
	assembly, and `Expose`.
- 2026-12-19: §1 grants by namespace and denials built, with `RunResult.MissingNamespaces` beside
	`MissingGrants` (a namespace is no `Type`). A denied type is not a missing grant. The `reqq`
	command's hint names a namespace's assembly when the core library has none of its types.
- 2026-12-19: §4: exposing an object is not a grant of its type ([language design
	§12](language-design.md#12-embedding)), settling that part of the question on grants.
- 2026-12-19: §4 open questions decided (not built yet): C#'s `Color Color` rule; an engine-wide
	default Regex timeout of one second; extension `GetAwaiter` and `GetEnumerator`; RQ1002 for `=`
	on `dynamic` structs with no `operator ==`; several resources in one `do using`; a struct's
	field not assigned through a `do using` variable; a named argument no candidate has reported at
	compile time in a `dynamic` call.
- 2026-12-19: The seven decided 2026-12-19 are built and moved into their sections: `Color Color`
	(§2, *Binding is static*); the Regex timeout (§1, *A regex has a match timeout*, with its gaps);
	extension `GetEnumerator` and `GetAwaiter` (§2, *`do over`*, *Awaiting*); RQ1002 for `=` on
	`dynamic` structs (§2, *Operators and conversions on `dynamic` values*); several resources in
	one `do using` and its struct fields (§2, *Disposing*); and RQ0163 at compile time for a named
	argument no candidate has (§2, *Named arguments*).
- 2026-12-19: Review fixes: the run-time binder gives a `dynamic` Regex call the timeout too, so
	only a host-passed `Regex` and a method group are left out (§1); an extension `GetEnumerator` on
	an empty nullable struct runs no passes on the IL tier too (§2).
- 2026-12-19: §2 *Disposing*: the read-only rule for a struct in a `do using` variable is stated
	as built, covering property and indexer setters as well as fields.
- 2026-12-19: #16, built: an `address` command waits through an extension `GetAwaiter()` as
	`await` does (*Awaiting*), except for a non-public value type, recorded there; `Color Color`
	covers a name the host exposes, and completion after its dot (*Binding is static*).
- 2026-12-19: #16 review fixes: `Color Color` covers a constant named like its type as well, so
	completion and the binder agree; *Awaiting* says what granting an extension `GetAwaiter()` does
	to `address` commands.
- 2026-12-19: #16 review fixes: an `address` command whose result's own `GetAwaiter()` gives no
	awaiter is RQ0168, as `await` of it is, where it gave the result unawaited before.
- 2026-12-19: §4's last question decided (not built yet), §1 *Granting an assembly*:
	`AllowAssembly(assembly)` grants its public types as `Allow` would and counts each namespace
	they are in as granted for `use`; an assembly that ships with .NET (signed with the runtime's
	keys), a dynamic one, or one with no public types is an `ArgumentException`. §4 has no open questions left.
- 2026-12-19: §1 *Granting an assembly* built: `ReqqEngine.AllowAssembly`, `TypeScope.WithAssembly`.
- 2026-12-20: §1 and §2: calling a type with one value that no constructor takes is its cast
	(numeric model §4, [#24](https://github.com/MadQ/Reqq/issues/24)), so a type's explicit
	operators are reached for every type, not only keyword types and enums.
- 2026-12-21: §2, tuple element names and `dynamic` a .NET member declares are read at any depth,
	parameters included ([#26](https://github.com/MadQ/Reqq/issues/26)). **Breaking:** a member C#
	declares `dynamic` reads as `dynamic`, where it read as `object`.
- 2026-12-21: §2, *Enums*: a member can be written without the enum's name where its place expects
	the enum ([#30](https://github.com/MadQ/Reqq/issues/30)). **Breaking:** a variable, constant or
	procedure with the name of a member of that enum is an error there (RQ0208), where it was read.
- 2026-12-23: §2, *Extension methods*: a mistake inside a lambda given to an extension method that shares
	its name with a property, as LINQ's `Count` does with a list's, is reported as what it is, where it
	was RQ0144 for the property.
- 2026-12-23: §1 *Granting everything* built: `ReqqEngine.AllowEverything`, `TypeScope.WithEverything`, `LoadableTypes`.
- 2026-12-23: §1, *Stating what a script needs*: a type or namespace in a .NET library nothing has loaded yet is one that is not
	granted (RQ0133, RQ0177), where it was unknown (RQ0100, RQ0101, RQ0110), so `reqq` asks for it.
- 2026-12-24: §1, the gaps of [#32](https://github.com/MadQ/Reqq/issues/32). **Breaking:** `RegexTimeout` is a limit for the timeouts
	a script names, and holds through a delegate; `Regex.CacheSize` is read-only.
- 2026-12-24: §2, *Operators and conversions a type defines*: they need the type's grant, as they did on `dynamic` values
	already. **Breaking:** an operator on an exposed value whose type is not granted is RQ0133, where it ran the host's code.
	RQ0133 names the part of a type that lacks the grant: of a `List of Item` the `Item`.
- 2026-12-24: §2, [#34](https://github.com/MadQ/Reqq/issues/34): a `dynamic` variable that holds nothing to call no longer hides a procedure of its
	name, and a host is told of the errors of `async` calls that a run drops.
- 2026-12-24: §3, 5c, a running `async` call moves to the IL tier ([#35](https://github.com/MadQ/Reqq/issues/35)).
- 2026-12-24: §1 *Granting a type* ([#31](https://github.com/MadQ/Reqq/issues/31)): a nested type granted on its own can be named, through
	the types it is in, which stay ungranted; RQ0133 and `MissingGrants` name the nested type, with dots.
- 2026-12-24: §1, *Types nested in a generic type* ([#37](https://github.com/MadQ/Reqq/issues/37)): named with all type arguments last, `Dictionary.KeyCollection of (string, int)`; `use`
	takes that form too, and messages name them so. §4: static members of generic types are an open question.
- 2026-12-24: §1, *Static members of a generic type* ([#38](https://github.com/MadQ/Reqq/issues/38)): `(Comparer of int).Default`.
- 2026-12-24: §1, *Static members of a generic type*: **Breaking:** `Dictionary of (string, int).KeyCollection(d)` is RQ0101, as it is with
	the type in parentheses. Write `Dictionary.KeyCollection of (string, int)(d)`.
- 2026-12-24: §1, *Libraries of a script's own*: `requires library "path"`, RQ0053 to RQ0055, RQ0225 and RQ0226. The hosting API has `ReqqEngine.Libraries` and `LibraryResolvers`.
- 2026-12-24: §1, *Libraries of a script's own*: libraries in the REPL (`#allow lib/Acme.dll`) and in the language server, which empties their methods.
	`LibraryResolvers.Files` takes `load`, and a default value that a library computes is its type's default.
- 2026-12-25: §1, *Stating what a script needs*: `use` takes a namespace of one word when a library of the script's has it.
- 2026-12-26: §1, *Libraries of a script's own*: two libraries with a type of one full name can be used together, and naming the type is RQ0228, where
	any `use` of its namespace stopped `reqq` with an ArgumentException.
- 2026-12-26: §1: a type that .NET can't load, as its base type is in a missing assembly, say, no longer hides the others of its assembly from a
	grant of a namespace, a `use` or an error's "not granted". Every loaded assembly is searched by the names in its metadata, and only the types that match are loaded (#39).
- 2026-12-27: §1: naming a type by its full name passes over a loaded assembly that has it but can't load it, as one of a load context being unloaded can't.
	It was RQ0055 for a library of the script's that had no part in it, or, without one, an exception thrown to the host ([#41](https://github.com/MadQ/Reqq/issues/41)).
