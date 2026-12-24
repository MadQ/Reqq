# Errors: `try`, `catch` and `raise`

A `try` block catches errors, so the script can handle them and go on. `raise` throws one. Errors are .NET exceptions,
and Reqq's own run-time errors are caught the same way.

```rexx
try
	n = int.Parse("12x")
	say n
catch e as FormatException
	say "Not a number:" e.Message
end
```

```output
Not a number: The input string '12x' was not in a correct format.
```

## The `try` block

A `try` block has its clauses, then `catch` clauses, a `finally` clause, or both, then `end`. It needs at least one
`catch` or `finally` ([RQ0035](../diagnostics/RQ0035.md)). Nothing else takes them: on a plain `do`, a loop or a
`do using` they are [RQ0028](../diagnostics/RQ0028.md). To protect one pass of a loop, put a `try` inside the loop.

```rexx
do word over ["12", "99999999999", "x"]
	try
		say int.Parse(word) + 1
	catch as OverflowException
		say word "is too big"
	catch e when word.Length = 1
		say word "is not a number:" e.Message
	finally
		say "done with" word
	end
end
```

```output
13
done with 12
99999999999 is too big
done with 99999999999
x is not a number: The input string 'x' was not in a correct format.
done with x
```

A `catch` is written `catch [name] [as Type] [when condition]`:

| Form | Takes | The error is |
|---|---|---|
| `catch` | every exception | not named |
| `catch e` | every exception | `e`, an `Exception` |
| `catch as FormatException` | that type and the types derived from it | not named |
| `catch e as FormatException` | that type and the types derived from it | `e`, of that type |

Each form may end with `when condition`.

### The word `catch`

At the start of a clause of a `try`'s own, `catch` is always the keyword. That is so in the `try`'s block, in its `catch`
bodies and in its `finally`. In a block nested in the `try`, such as a `do` or a `select`, and outside any `try`,
`catch` is an ordinary name.

## Which `catch` runs

The `catch` clauses are tried from the top. The first whose type fits the exception, and whose `when` condition is true,
runs. Only that one runs. If none does, the exception goes on to the `try` around this one, or ends the script.

```rexx
try
	raise ArgumentException("no name")
catch e as ArithmeticException
	say "arithmetic"
catch e as ArgumentException when e.Message = "no age"
	say "no age"
catch e as ArgumentException
	say "argument:" e.Message
catch e
	say "something else"
end
```

```output
argument: no name
```

- The type must be an exception type ([RQ0169](../diagnostics/RQ0169.md)).
- A `catch` that an earlier one already covers is [RQ0170](../diagnostics/RQ0170.md): a type after its base type, or
	anything after a `catch` with neither a type nor a `when`. A `catch` with `when` covers nothing.
- The `when` condition runs before any `finally` block between the error and this `try`. If the condition itself fails,
	it counts as false. An `exit` in a procedure the condition calls also makes it false.
- The name belongs to its `catch` clause only, so two clauses may use the same name. It may be assigned. It cannot be
	a name the procedure already has ([RQ0104](../diagnostics/RQ0104.md)).
- A `catch` never catches `exit`, so a script ends when it says so. Nor does it catch the cancellation of the run
	([RQ1010](../diagnostics/RQ1010.md)), such as Ctrl+C in the `reqq` command. The `finally` blocks run in both cases,
	though after a cancellation a loop or a call of a procedure in one stops it there. A .NET task that was canceled is an exception like any other.

Reqq's own run-time errors are `ReqqException`s. `Id` says which error it was, and `Line` and `Column` say where.

```rexx
try
	n = 0
	select
		when n > 0 then say "positive"
	end
catch e as ReqqException
	say e.Id "on line" e.Line
end
```

```output
RQ1000 on line 3
```

An exception type outside the types every script may use, such as `System.IO.FileNotFoundException`, needs a grant
before a `catch` or a `raise` can name it ([RQ0133](../diagnostics/RQ0133.md)). A `catch` without a type takes it all the
same. With `reqq`, answer `a` when it asks, or
[turn the sandbox off](command.md#no-sandbox).

## `raise`

`raise value` throws an exception. Make the exception by calling its type.

```rexx
try
	raise InvalidOperationException("the tank is empty")
catch e
	say e.Message
end
```

```output
the tank is empty
```

- The value must be an exception. Text and numbers are not: `raise "bad input"` is
	[RQ0171](../diagnostics/RQ0171.md).
- A `dynamic` value is checked when the `raise` runs. One that holds no exception is an `InvalidCastException`.
- A null value is the run-time error [RQ1007](../diagnostics/RQ1007.md).

`raise` alone, inside a `catch`, throws again what that `catch` caught, with its stack trace and its place. It does so
even if the catch variable was assigned since.

```rexx
try
	try
		n = int.Parse("x")
	catch e
		say "logging"
		raise
	end
catch as FormatException
	say "caught again"
end
```

```output
logging
caught again
```

Outside a `catch`, `raise` alone is [RQ0172](../diagnostics/RQ0172.md). So is one in a `finally` or a lambda inside a
`catch`.

## `finally`

A `finally` clause runs when its `try` is left, from the block or from a `catch`, however it is left: at its end, by
`leave`, `iterate`, `jump` or `return`, by `exit`, or by an error. It runs after the `catch`.

```rexx
say first()

procedure first() as int
	try
		return 1
	finally
		say "cleaning up"
	end
end first
```

```output
cleaning up
1
```

- `leave`, `iterate`, `jump` and `return` cannot leave a `finally` ([RQ0173](../diagnostics/RQ0173.md)). A loop that is
	inside the `finally` may be left.
- `exit` and `raise` may leave a `finally`, as any error may. What they do takes the place of what was leaving the block,
	an error too. Only a cancellation of the run stands: an `exit` in a `finally` does not replace it.

To close what a block opened, [`do using`](do.md#do-address-and-do-using) is often shorter.

## An error nothing catches

An error that no `catch` takes ends the script. What the script wrote before it stays written, and its `finally` blocks
run. The `reqq` command writes the error to standard error with its place, and the [exit code](command.md#exit-code) is 1
(130 after Ctrl+C).

```text
boom.reqq(2,1): error InvalidOperationException: boom
```

A .NET exception shows its type's name; one of Reqq's own errors shows its ID. A host that embeds Reqq gets the
exception.

## Errors

| Diagnostic | Cause |
|---|---|
| [RQ0028](../diagnostics/RQ0028.md) | `catch` or `finally` outside a `try` |
| [RQ0035](../diagnostics/RQ0035.md) | a `try` without `catch` or `finally` |
| [RQ0104](../diagnostics/RQ0104.md) | a catch variable whose name is already declared |
| [RQ0169](../diagnostics/RQ0169.md) | a `catch` of a type that is not an exception |
| [RQ0170](../diagnostics/RQ0170.md) | a `catch` that is never reached |
| [RQ0171](../diagnostics/RQ0171.md) | `raise` of a value that is not an exception |
| [RQ0172](../diagnostics/RQ0172.md) | `raise` alone outside a `catch` |
| [RQ0173](../diagnostics/RQ0173.md) | `leave`, `iterate`, `jump` or `return` out of a `finally` |
| [RQ1007](../diagnostics/RQ1007.md) | `raise` of null |

## See also

- [When something goes wrong](../guide/start/when-it-goes-wrong.md): reading a script's error messages.
- [Instructions](instructions.md): `exit`, `return` and `warn`.
- [`do`](do.md): `do using`, which disposes what a block opened.
- [Diagnostics](../diagnostics/README.md): every ID and its page.
