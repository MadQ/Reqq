# Procedures

```rexx
total = 0
say greet("Ada")

procedure greet(name as string, punctuation = "!") as string expose total
	total += 1
	return "Hello," name || punctuation
end greet
```

`procedure name[(parameters)] [as Type] [expose names]`, then its clauses and `end`. A parameter
is `name [as Type] [= default]`.

## Nested procedures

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

A procedure declared in another's body, directly and not inside a block, is that procedure's own
([language design §7](../design/language-design.md#procedures)):

- It sees no variable of the procedure around it but the ones its `expose` lists, which it shares:
	it reads and writes them in place. It can expose what that procedure exposes in turn. Constants
	are seen without `expose`. Exposing a name the procedure around it never assigns is
	[RQ0117](../diagnostics/RQ0117.md).
- It is called only inside the procedure around it, in itself, and in the procedures nested beside
	it, and it can be called before its declaration. Its name cannot be one of a procedure it sees
	([RQ0112](../diagnostics/RQ0112.md)).
- Named as a value it is a delegate, which keeps the variables it exposes alive after the call
	around it has returned.
- Otherwise it is a procedure: parameters, defaults, named arguments, its return type, its own
	nested procedures, and `async` (below).

## `async procedure`

```rexx
async procedure twice(x as int)
	say "twice of" x
	return x * 2
end

t = twice(21)
say "called"
say await t
```

`async procedure` declares a procedure whose call runs its body at once, on a thread of its own, and
gives a `Task` of what the body returns (a `Task` when it returns nothing): `as Type`, and its
`return`s, are the body's. The caller goes on when the body finishes or first waits for a task that
is not done, and from then on the two run at once
([.NET interop §3, slice 5b](../design/dotnet-interop.md#3-slices)). The arguments are evaluated by
the caller, before the body starts.

- What the body gives, the error it ends with, or its `exit`, goes into the task, and an `await` of
	the task gives it back there.
- A run waits for its calls that nobody awaited before it ends. When its main body ended without
	an error or an `exit` of its own, the first such call to end with one ends the run with it, so a
	forgotten `await` does not lose an error; otherwise the main body's ending stands. A cancellation
	stops the calls too, each at its next check, and the run ends with RQ1010 once they have.
- A body waits only for a task that is not done, which a script gets only from what its host
	granted: without such grants every body has finished before its caller goes on.
- `async` is a keyword only right before `procedure`; elsewhere it is a name.
- No more than 10,000 calls of a run may be unfinished at once:
	[RQ1016](../diagnostics/RQ1016.md).
- Without script threads (a browser, WASI, or a host that turns them off), a body runs to its end
	on its caller's thread, and an `await` of a task that is not done is
	[RQ1017](../diagnostics/RQ1017.md), as nothing else runs to complete it.
- An async procedure's name converts to a delegate that returns a `Task`, not to one that returns
	nothing: [RQ0201](../diagnostics/RQ0201.md).
- A [nested procedure](#nested-procedures) can be `async` too. A call of it that waits goes on after
	the procedure around it has returned, and keeps the variables it exposes alive. They are shared
	while both run, and so are the top-level variables any async procedure exposes: nothing locks
	them, so `await` a call before relying on what it changes.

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
