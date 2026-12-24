# How Reqq runs a script

What happens between `reqq script.reqq` and the first line of output, and what makes a script slow or fast? You can use Reqq
without knowing. It helps when an error comes earlier than you expect, or when a script takes too long.

## First the whole script is checked

1. **Parse.** `reqq` reads the text and splits it into clauses. A missing `end` is found here.
2. **Bind.** It finds what each name means, a variable, a procedure or a .NET type, and gives every expression a type. A
	misspelled name, text where a number is needed, or a type without a grant is found here.
3. **Run.** Only when all of that is right does the first line run.

So an error in the last line stops a script before its first, even in a branch that would not run:

```rexx
-- invalid: RQ0100
say "starting"
if false then say nmae
```

This is on purpose. A script that renames files should not find a typing mistake halfway.

Modules that a script [`requires`](../../language/requires.md) are checked with it. Two things can only be checked later, as
they aren't known before:

- **`dynamic` values.** What you do with one is looked up when the line runs, so a misspelled member is an error there.
- **The code of an [`interpret`](../../language/interpret.md).** It goes through the same three steps when the `interpret` runs.

What depends on data, a file that isn't there or a number too large, is always found while the script runs.

## Then it runs, in one of two ways

Reqq has two ways to run a script, called **tiers**:

- **The interpreter** goes through the script's steps itself. It starts at once, and is slower in long calculations.
- **Compiled code** is what a C# compiler would make: IL, .NET's machine language, which .NET turns into the processor's own. It
	is fast, but making it takes time.

Most scripts are done before compiling would pay off, so `reqq` starts every script on the interpreter. It counts loop passes
and calls. When a script gets **hot**, after a millisecond or two of such work, it is compiled in the background while it goes
on running. When the compiled code is ready, the script moves to it, at the next call of a procedure or the next pass of a loop.
You notice nothing but the speed.

A run that has moved has the same variables and goes on at the same place.

## Choose a tier yourself

`--tier` picks one: `tiered`, the default, `interpreter` or `compiled`.

```powershell
reqq --tier compiled totals.reqq
```

You seldom need it. `compiled` can save some time for a script that calculates for long, in the cases below that don't move by
themselves.

## The results never differ

A script gives the same output, the same errors at the same lines and the same exit code on every tier. If you find a
difference, it is a bug in Reqq.

This holds because the two share a lot. The meaning of the script is settled once, when it is bound, before a tier is chosen.
Joining text and working with `dynamic` values is the same code in both. And every test of the language, the samples of these
guides included, runs with all three settings, and must give the same.

What does differ from run to run is what .NET or your machine decides: the time, the order in which
[calls that run at once](async.md) end.

## What is fast, and what is slow

These are whole runs of small scripts, start-up included, on one Windows PC in December 2026. Yours will differ; compare the
lines with each other.

| Script | `tiered` | `interpreter` | `compiled` |
|---|---|---|---|
| Nothing but `exit 0` | 0.19 s | 0.19 s | 0.26 s |
| A loop of 10 million passes that adds up numbers | 0.25 s | 0.50 s | 0.24 s |
| The same loop with a `dynamic` total | 0.80 s | 0.92 s | 0.73 s |
| The same loop inside a `try` | 0.51 s | 0.50 s | 0.25 s |
| That `try` calling a procedure with the loop in it | 0.26 s | 0.50 s | 0.24 s |
| 100,000 times `text \|\|= "x"` | 1.15 s | 1.02 s | 0.92 s |
| 100,000 times `Append` on a `StringBuilder` | 0.22 s | 0.26 s | 0.25 s |

What to take from it:

- **Most of a short script's time is the start,** about a fifth of a second. Ten thousand passes more or less don't show.
- **Start one script, not a thousand.** A loop inside a script is far cheaper than a loop that starts `reqq` each time.
- **Leave out `dynamic`** where a type will do. A variable without `as` has a type, so this costs you nothing to write.
- **Build long text with a `StringBuilder`,** or `string.Join`. `||=` copies the whole text each time. For a few hundred pieces
	it doesn't matter.
- **Some loops don't move while they run:**
	- One inside a `try` or a `do using`. Put the loop in a procedure, as in the table, and it moves.
	- A `do over` a list or a dictionary, and a loop inside it. Put the work of one pass in a procedure: its calls move. That helps
		when a pass has much to do. An array moves by itself.
	- One in a lambda or in a [nested procedure](../../language/procedures.md), and the many calls of a lambda that a method such as
		`Sum` makes. Procedures of the script that they call do move. For long calculations there, use `--tier compiled`.

[Calls that run at once](async.md) move too, each by itself, also while the script waits for them.

```rexx
text = StringBuilder()
do i = 1 to 5
	text.Append(i).Append(' ')
end
say text.ToString().TrimEnd()
```

```output
1 2 3 4 5
```

In most scripts none of this decides the time. Reading files, waiting for programs and the network do, and there it helps to
[wait for several at once](async.md). Measure before you change anything: `Measure-Command { reqq totals.reqq }` in PowerShell,
or `time reqq totals.reqq` in bash.

## See also

- [The `reqq` command](../../language/command.md), for its options.
- [When something goes wrong](../start/when-it-goes-wrong.md), for reading errors.
- [Execution architecture](../../design/language-design.md#11-execution-architecture), for how it is built, with measurements.
