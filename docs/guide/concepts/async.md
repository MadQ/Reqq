# Async and threads

When does a script wait, when do two things happen at once, and what can go wrong then? Most scripts never need to know: they do
one thing after another. This page is for the script that waits for several web pages or programs, and shouldn't wait for them
in turn.

## One thing after another

A clause is done when it ends. `say` has written, `File.ReadAllText` has read, and `address shell "git fetch"` waits until `git`
has ended. The next clause never runs beside it.

Some .NET methods, mostly with a name that ends in `Async`, don't work that way. They start something and give you a **task**,
which stands for the result that will come. `await` waits for the task and gives its result:

```text
page = await client.GetStringAsync(url)
```

`await` blocks the script there. That is all you need to use such a method, anywhere in a script. When there is a twin without
`Async`, `File.ReadAllText` for `File.ReadAllTextAsync`, use the twin, except where the wait should run beside others, as below.

## Start now, wait later

To do something else while you wait, put the work in an `async procedure`. A call of it gives a task:

<!--
-- grant: System.Threading.Tasks.Task
-->
```rexx
a = fetch("first")
b = fetch("second")
say "both are on their way"
say await a
say await b

async procedure fetch(name as string)
	say "asking for" name
	await Task.Delay(100)
	return name "is here"
end fetch
```

```output
asking for first
asking for second
both are on their way
first is here
second is here
```

`Task.Delay` stands in for a slow answer. The two waits run at the same time, so this takes 100 ms and not 200.

What happens at a call:

1. The body starts at once, and the caller waits.
2. At its first `await` of something that isn't done, or at an [`address`](../../language/address.md) command that takes time,
	the body hands back to its caller.
3. From then on both run, each on a thread of its own.
4. `await` on the call's task gives what the body returned.

So a body that never waits gains nothing: it has finished before the caller goes on. Only an `await` or a command counts as
waiting: `Thread.Sleep` or `File.ReadAllText` in the body keeps the caller waiting too. **`async` is for waiting, not for
calculating.** To spread calculations over the processor's cores, hand them to .NET: `Task.Run(lam () to count(n))` starts one
on another thread.

> [!NOTE]
> **`Task` needs a grant**
>
> `async procedure` and `await` need none, but `Task.Delay`, `Task.Run` and `Task.WhenAll` are members of `Task`. `reqq` asks, and `a`
> settles it for that script. Too strict? [Turn the sandbox off](../../language/command.md#no-sandbox).

## Start several, and wait for all

Start them all, then await each. The results come in the order in which you await, whichever was done first:

<!--
-- grant: System.Threading.Tasks.Task
-->
```rexx
names = ["pear", "fig", "apple"]
sizes = names.Select(lam name to measure(name)).ToArray() -- starts them all now, not one by one in the loop
total = 0
do size over sizes
	total += await size
end
say "together:" total

async procedure measure(name as string)
	await Task.Delay(50)
	return name.Length
end measure
```

```output
together: 12
```

**The `.ToArray()` matters here.** `Select` is lazy: it makes an item only when the loop asks for it. Without `.ToArray()`, the
loop would start the first call, wait for it, start the second, and so on, with the right result and no time won.

`await Task.WhenAll(sizes)` waits for all at once, and gives an array of the results.

With hundreds of items, don't start them all: a server may refuse you, and hundreds of programs slow the machine. Take them in
groups, with `names.Chunk(16)` around the code above. [Run programs at the same time](../tutorials/programs-at-once.md) does it
step by step.

## What is safe to share

Once two bodies run at the same time, both can change the same thing. `n += 1` reads `n`, adds, and writes it back. When two do
that at once, one addition is lost, and no error says so. A trial with eight calls that each added 100,000 to one variable ended
at 182,847, and not at 800,000.

- **Safe:** a body's parameters and own variables, constants, and anything that nobody changes. A list passed as an argument
	is still the caller's list, not a copy. A line that `say` writes comes out whole.
- **Not safe:** a variable that several running calls `expose` and assign, and a `List` or `Dictionary` that several change.

The simple way out is to share nothing: let each call return its result, and add up in the caller, as `total` above does. Only
the main script changes `total`, and it does one thing at a time.

When they must share, let one in at a time with a `SemaphoreSlim`. The `finally` lets the next one in after an error too;
without it, the others would wait forever:

<!--
-- grant: System.Threading.Tasks.Task
-- grant: System.Threading.SemaphoreSlim
-->
```rexx
total = 0
gate = SemaphoreSlim(1) -- one at a time
a = add(3)
b = add(4)
await a
await b
say total

async procedure add(n as int) expose total, gate
	await Task.Delay(20)
	await gate.WaitAsync()
	try
		total += n
	finally
		gate.Release()
	end
end add
```

```output
7
```

A `ConcurrentDictionary` can be changed by several at once, but only each of its methods is safe by itself: `counts[key] += 1`
is still a read and a write, and loses additions. Use its `AddOrUpdate` for that. Both types need a grant, as `Task` does.

`Interlocked` does not help with a Reqq variable: a `ref` argument is
[a copy that is written back](../../language/arguments.md#arguments-passed-by-reference).

## When a call fails

An error in the body goes into the task, and comes out at the `await`. So put the `try` around the `await`, not around the call:

```rexx
task = check("")
say "started"
try
	await task
catch e as ArgumentException
	say "failed:" e.Message
end

async procedure check(name as string)
	if name = "" then raise ArgumentException("no name")
end check
```

```output
started
failed: no name
```

### Errors in a call nobody awaits

Before a script ends, it waits for all its `async procedure` calls, so a forgotten `await` does not lose the work. When one of
them failed and nobody awaited it, a script that reaches its end ends with that error:

```text
> type forgotten.reqq
save()
say "done"

async procedure save()
	raise InvalidOperationException("disk full")
end save
> reqq forgotten.reqq
done
forgotten.reqq(5,2): error InvalidOperationException: disk full
```

Three things to know:

- **An `exit` wins.** A script that ends with `exit`, even `exit 0`, still waits for its calls, but ends with that exit code.
	So does an error of the script's own, and when several calls failed, the first of them. `reqq` writes a line that starts with
	`warning` to standard error for each error that is dropped so. A `return`, at the top level or in `main`, hides nothing.
- **Only an `await` of the call's own task counts.** An error that you caught at `await Task.WhenAll(a, b)` comes back at the
	end of the script. When calls may fail, await each one in a `try`, or catch the error in the body and return it as a result.
- **This is for Reqq's own calls.** A task from .NET, such as `File.WriteAllTextAsync(…)` or `Task.Run(…)`, is not waited for,
	and its error is lost when nobody awaits it. A script that ends first can leave half a file. Always `await` those.

## Why it works this way

In C#, a method that uses `await` must be `async`, and so the word spreads to every caller. In Reqq, a plain script may
`await`, and only what should run beside the rest is `async`. A script has nothing else to do while it waits, such as keeping a
window alive, so blocking it costs nothing.

## See also

- [`async procedure`](../../language/procedures.md#async-procedure) and [`await`](../../language/expressions.md#await), for the
	rules.
- [Get data from a web API](../tutorials/web-api.md), with real requests.
- [Errors, cancelling and threads](../../hosting/errors-and-cancelling.md), for a program that runs scripts.
