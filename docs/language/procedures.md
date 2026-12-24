# Procedures

A procedure is a named block of a script that is called to do a job, and may give a value back. It is what other
languages call a function or a subroutine.

```rexx
say greet("Ada")
say greet("Grace", "?")

procedure greet(name as string, mark = "!") as string
	return "Hello," name || mark
end greet
```

```output
Hello, Ada!
Hello, Grace?
```

A procedure is written `procedure name[(parameters)] [as Type] [expose names]`, then its clauses and `end` or
`end name`. A name after `end` must be the procedure's ([RQ0027](../diagnostics/RQ0027.md)).

A procedure stands among the script's clauses, or directly in [another procedure's body](#nested-procedures), but not
inside a block or a lambda ([RQ0030](../diagnostics/RQ0030.md)). The script runs past it, and a call may come before it.

A call is `name(arguments)`, as a clause of its own or inside an expression. `call name arguments` calls it too, and
discards what it returns. To use the value, call it in an expression. Arguments can be named, as in `greet(mark: "?", name: "Ada")`
([arguments](arguments.md)).

## Parameters

A parameter is written `name [as Type] [= default]`. It needs a type or a default
([RQ0103](../diagnostics/RQ0103.md)). Without `as`, it takes the type of its default.

```rexx
box("Ada")
box("Ada", 3)
box("Ada", edge: "*")

procedure box(text as string, width = 1, edge = "-")
	do i = 1 to width
		say edge text edge
	end
end box
```

```output
- Ada -
- Ada -
- Ada -
- Ada -
* Ada *
```

- A default must be a constant ([RQ0125](../diagnostics/RQ0125.md)). A default of `null` needs `as`
	([RQ0119](../diagnostics/RQ0119.md)).
- Parameters without a default come first ([RQ0126](../diagnostics/RQ0126.md)).
- A call passes a value for every parameter that has no default, and no more values than there are parameters
	([RQ0111](../diagnostics/RQ0111.md)).
- `as dynamic` takes a value of any type.
- Assigning a parameter does not change the caller's variable. An object is not copied, so a change to its content is
	seen by both.
- Two procedures cannot have the same name, even with different parameters ([RQ0112](../diagnostics/RQ0112.md)).

## Return values

`return value` ends the procedure and gives the value to its caller. `return` alone ends a procedure that returns
nothing.

`as Type` after the parameters says what a procedure returns. Without it, the first `return value` decides the type. A
procedure with neither returns nothing.

```rexx
report(3)
report(-1)
say half(5)

procedure report(n as int)
	if n < 0 then return
	say n "items"
end report

procedure half(n as int)
	return n / 2.0
end half
```

```output
3 items
2.5
```

- A procedure returns a value when its header says `as Type`, or when any of its `return`s gives one. Then a bare
	`return` is [RQ0113](../diagnostics/RQ0113.md), and reaching `end` without a `return` is
	[RQ0124](../diagnostics/RQ0124.md).
- A later `return` must give a value that converts to the type ([RQ0102](../diagnostics/RQ0102.md)).
- Using the result of a procedure that returns nothing is [RQ0118](../diagnostics/RQ0118.md).
- A recursive call may need the type before a `return` has given it. That is [RQ0114](../diagnostics/RQ0114.md): write
	`as Type`. A procedure in which no `return` gives a value needs nothing.

## Variables and `expose`

A procedure has its own variables. It does not see the script's. It does see the script's constants, the
[names a host exposes](expose.md), and [`args` and `script`](parsing.md#script-arguments).

`expose names` in the header shares variables of the script with the procedure, which reads and assigns them in place.
Names are separated by commas.

```rexx
total = 0
count = 0
add(4)
add(6)
say total "in" count "calls"

procedure add(n as int) expose total, count
	total += n
	count += 1
end add
```

```output
10 in 2 calls
```

- Each name must be a variable the script declares or assigns outside its procedures
	([RQ0117](../diagnostics/RQ0117.md)).
- Declare or assign it above the first call. When a call comes first, the procedure's use of the variable is
	[RQ0100](../diagnostics/RQ0100.md).
- A constant is not listed ([RQ0193](../diagnostics/RQ0193.md)). A [read-only variable](variables.md#read-only-variables)
	can be, to read it.
- A name cannot be both exposed and a parameter ([RQ0104](../diagnostics/RQ0104.md)).

The `expose` of an [`interpret`](interpret.md) does the same for the code it runs.

## Recursion

A procedure can call itself, and two procedures can call each other. Write `as Type` on one that calls itself before it
has returned a value. One that returns nothing needs no type.

```rexx
say factorial(5)

procedure factorial(n as int) as int
	if n <= 1 then return 1
	return n * factorial(n - 1)
end factorial
```

```output
120
```

Calls can be nested 1,000 deep. One more is the run-time error [RQ1003](../diagnostics/RQ1003.md). The calls of lambdas
and each [`interpret`](interpret.md) count too.

## Nested procedures

A procedure declared in another procedure's body belongs to that procedure.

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

```output
6
```

It is declared directly in the body, not inside a block ([RQ0030](../diagnostics/RQ0030.md))
([language design §7](../design/language-design.md#procedures)).

- It sees no variable of the procedure around it except those its `expose` lists. It shares them, reading and writing
	them in place.
- It can expose what the procedure around it exposes in turn.
- Constants are seen without `expose`.
- Exposing a name the procedure around it never declares or assigns is [RQ0117](../diagnostics/RQ0117.md).
- It can be called inside the procedure around it, by itself, and by the procedures nested beside it. It can be called
	before its declaration.
- Its name cannot be that of a procedure it sees ([RQ0112](../diagnostics/RQ0112.md)).
- Named as a value, it is a delegate. The delegate keeps the variables it exposes alive after the call around it has
	returned.
- Otherwise it is a procedure like any other, with parameters, defaults, named arguments, a return type and nested
	procedures of its own. It can be [`async`](#async-procedure).

```rexx
next = counter()
say next() next() next()

procedure counter()
	n = 0
	return bump

	procedure bump() expose n
		n += 1
		return n
	end bump
end counter
```

```output
1 2 3
```

## `async procedure`

A call of an `async procedure` runs its body and gives a `Task`. [`await`](expressions.md) the task to get what the
body returned.

```rexx
async procedure twice(x as int)
	say "twice of" x
	return x * 2
end

t = twice(21)
say "called"
say await t
```

```output
twice of 21
called
42
```

The body starts at once, on a thread of its own. The caller goes on when the body finishes, or first waits for a task
that is not done. From then on the two run at once
([.NET interop §3, slice 5b](../design/dotnet-interop.md#3-slices)).

- The caller evaluates the arguments, before the body starts.
- `as Type` and the `return`s are the body's. The call gives a `Task` of that type, or a `Task` when the body returns
	nothing.
- What the body gives, the error it ends with, or its `exit`, goes into the task. An `await` of the task gives it back
	there.
- A run waits, before it ends, for its calls that nobody awaited. So a forgotten `await` does not lose an error.
- Only an `await` of the call's own task counts. An error caught at `await Task.WhenAll(a, b)` ends the run again at its end,
	unless `a` and `b` are awaited too.
- The run does not wait for a task of .NET's that nobody awaits, such as `Task.Run`'s or `File.ReadAllTextAsync`'s, and its error is
	lost.
- When the main body ended without an error or an `exit` of its own, the first unawaited call to end with one ends
	the run with it. Otherwise the main body's ending stands.
- A cancellation stops the calls too, each at its next check. The run ends with [RQ1010](../diagnostics/RQ1010.md)
	once they have.
- A body waits only for a task that is not done. A script gets such a task only from what its host gave it: a type it
	granted, or an [`address`](address.md) environment, whose commands wait as an `await` does. Without those, every body has
	finished before its caller goes on. With `reqq`, answer `a` when it asks for one, or
	[turn the sandbox off](command.md#no-sandbox).
- `async` is a keyword only right before `procedure`, and in a [`lam async`](lambdas.md). Elsewhere it is a name.
- A run may have at most 10,000 unfinished calls at once, or as many as its host sets (`ReqqEngine.AsyncCallLimit`). One
	more is [RQ1016](../diagnostics/RQ1016.md).
- Without script threads (a browser, WASI, or a host that turns them off), a body runs to its end on its caller's
	thread. An `await` of a task that is not done is then [RQ1017](../diagnostics/RQ1017.md), as nothing else runs to
	complete it.
- The name of an async procedure converts to a delegate that returns a `Task`, not to one that returns nothing
	([RQ0201](../diagnostics/RQ0201.md)).

A [nested procedure](#nested-procedures) can be `async` too. A call of it that waits goes on after the procedure around
it has returned, and keeps the variables it exposes alive. They are shared while both run, and so are the top-level
variables any async procedure exposes. Nothing locks them, so `await` a call before relying on what it changes.

```rexx
say await total(3)

async procedure total(n as int) as int
	sum = 0
	do i = 1 to n
		await add(i)
	end
	return sum

	async procedure add(k as int) expose sum
		sum += k
	end add
end total
```

```output
6
```

## Errors

| Diagnostic | Cause |
|---|---|
| [RQ0027](../diagnostics/RQ0027.md) | a name after `end` that is not the procedure's |
| [RQ0030](../diagnostics/RQ0030.md) | a procedure inside a block or a lambda |
| [RQ0100](../diagnostics/RQ0100.md) | a variable the procedure does not see, or an exposed one first assigned after the call |
| [RQ0102](../diagnostics/RQ0102.md) | a `return` value that does not convert to the return type |
| [RQ0103](../diagnostics/RQ0103.md) | a parameter with neither a type nor a default |
| [RQ0104](../diagnostics/RQ0104.md) | a name both exposed and a parameter |
| [RQ0110](../diagnostics/RQ0110.md) | a call of a procedure there is not, or that cannot be seen from there |
| [RQ0111](../diagnostics/RQ0111.md) | too many or too few arguments |
| [RQ0112](../diagnostics/RQ0112.md) | two procedures with one name |
| [RQ0113](../diagnostics/RQ0113.md) | a bare `return` in a procedure that returns a value |
| [RQ0114](../diagnostics/RQ0114.md) | a return type needed before a `return` has given it |
| [RQ0117](../diagnostics/RQ0117.md) | an exposed name the surrounding code never assigns |
| [RQ0118](../diagnostics/RQ0118.md) | the result of a procedure that returns nothing, used as a value |
| [RQ0119](../diagnostics/RQ0119.md) | a type that would have to come from `null` |
| [RQ0124](../diagnostics/RQ0124.md) | a path that reaches `end` without a value |
| [RQ0125](../diagnostics/RQ0125.md) | a default that is not a constant |
| [RQ0126](../diagnostics/RQ0126.md) | a required parameter after an optional one |
| [RQ0193](../diagnostics/RQ0193.md) | a constant in `expose` |
| [RQ0201](../diagnostics/RQ0201.md) | an async procedure as a delegate that returns no `Task` |
| [RQ1003](../diagnostics/RQ1003.md) | calls nested more than 1,000 deep |
| [RQ1016](../diagnostics/RQ1016.md) | more unfinished async calls than the run may have |
| [RQ1017](../diagnostics/RQ1017.md) | an `await` that cannot wait without script threads |

## See also

- [Arguments](arguments.md): named arguments and arguments passed by reference.
- [Delegates](delegates.md#a-procedure-or-a-method-as-a-value): a procedure as a value.
- [Lambdas](lambdas.md): functions without a name.
- [`main`](parsing.md#main): the procedure a script can start with.
- [Modules](requires.md): procedures in a file of their own.
- [A tour in ten minutes](../guide/start/tour.md#procedures): procedures in use.
