# Arguments

Arguments are the values a call passes to a procedure, a method, a constructor, an indexer or a delegate. This page is about
how to write them, which ones can be left out, and how `ref` and `out` work.

```rexx
say greet("Ada")
say greet("Ada", "Ahoy")
say greet("Ada", punctuation: "?")

procedure greet(name as string, greeting = "Hello", punctuation = "!")
	return greeting || ", " || name || punctuation
end
```

```output
Hello, Ada!
Ahoy, Ada!
Hello, Ada?
```

## Arguments by position

An argument without a name goes to the parameter at its position. The `(` comes right after the name of what is called, with no
blank. The [`call` instruction](instructions.md) takes its arguments after the name, with or without parentheses.

```rexx
shout("ahoy", 2)
call shout "hey", 1
call shout("ho", 1)

procedure shout(text as string, times as int)
	do i = 1 to times
		say text.ToUpper()
	end
end
```

```output
AHOY
AHOY
HEY
HO
```

A call of a [procedure](procedures.md) passes at most as many arguments as it has parameters. It passes at least as many as there
are parameters without a default.

## Named arguments

`name: value` passes an argument to the parameter of that name, as in C#. Named arguments can come in any order.

```rexx
say Math.Clamp(max: 10, value: 15, min: 0)
say "ahoy".Substring(length: 2, startIndex: 1)
say greet(punctuation: ".", name: "Bob")
call greet name: "Cy"

procedure greet(name as string, greeting = "Hello", punctuation = "!")
	say greeting || ", " || name || punctuation
	return name
end
```

```output
10
ho
Hello, Bob.
Bob
Hello, Cy!
```

- Parameter names are case-sensitive.
- Arguments by position can come before named ones.
- An argument by position can follow a named one only while each named one before it is in its own position:
  `Math.Clamp(value: 5, 0, 10)` is fine, `Math.Clamp(min: 0, 5, max: 10)` is [RQ0165](../diagnostics/RQ0165.md).
- A parameter takes one argument only.
- A procedure's parameter that gets no argument, by position or by name, must have a default.

Named arguments work for a procedure, also after `call`, and for a .NET method, a constructor, an indexer and a delegate. A
delegate's parameters have the names its type gives them: a `Func`'s are `arg1`, `arg2` and so on.

```rexx
minus as Func of (int, int, int) = lam (a, b) to a - b
say minus(arg2: 1, arg1: 10)
ages = Dictionary of (string, int)()
ages[key: "Ann"] = 30
say ages[key: "Ann"]
```

```output
9
30
```

An array's index has no names ([RQ0166](../diagnostics/RQ0166.md)).

### The order of evaluation

Arguments are evaluated in the order they are written, not in the order of the parameters.

```rexx
say order(second: note("b"), first: note("a"))

procedure note(text as string) as string
	say "evaluating" text
	return text
end

procedure order(first as string, second as string)
	return first second
end
```

```output
evaluating b
evaluating a
a b
```

## Leaving arguments out

A parameter with a default can be left out. To leave out one before another that you pass, name the one you pass. This holds for
procedures and for .NET methods that have defaults.

```rexx
say greet("Ann")
say greet("Ann", punctuation: "?")

procedure greet(name as string, greeting = "Hello", punctuation = "!")
	return greeting || ", " || name || punctuation
end
```

```output
Hello, Ann!
Hello, Ann?
```

## Many values for a `params` parameter

A .NET method whose last parameter is `params` takes any number of values for it. It also takes an array of the
parameter's type, or an array literal, as that one argument. An array of another type can count as a single value:
`string.Format("{0}", numbers)`, with an array of `int`, formats the array itself.

```rexx
say string.Join(", ", 1, 2, 3)
say string.Join(", ", [4, 5])
say string.Format("{0}{1}{2}{3}", 1, 2, 3, 4)
say string.Format(format: "{0}{1}", args: [5, 6])
```

```output
1, 2, 3
4, 5
1234
56
```

A `params` parameter can be named only when it is given such an array or a literal.

## Arguments passed by reference

An argument of a call (also of `call`) that is `out` or `ref`, a blank, then a name passes that
variable by reference. The method can then write to the variable.

```rexx
quotient = Math.DivRem(17, 5, out remainder)
say quotient remainder
words = "a b".Split(" ")
Array.Resize(ref words, 3)
say words.Length
```

```output
3 2
3
```

### What follows the word

- Only a variable follows `out` or `ref`: a name, not a member, an element or a call
  ([RQ0157](../diagnostics/RQ0157.md)). It cannot be a constant ([RQ0192](../diagnostics/RQ0192.md)) or a `readonly` variable
  ([RQ0203](../diagnostics/RQ0203.md)).
- `out n` declares `n`, with the parameter's type, when there is no variable of that name yet.
- `ref` needs a variable that exists ([RQ0100](../diagnostics/RQ0100.md)).
- A variable that exists must have the parameter's type exactly. No conversion is made either way
  ([RQ0158](../diagnostics/RQ0158.md)).
- The word must be the parameter's: `out` for an `out` parameter, `ref` for a `ref` one. Without it, a variable or a value does
  not go to such a parameter ([RQ0159](../diagnostics/RQ0159.md)).
- A method or a constructor takes `out` and `ref`. A procedure, an indexer and an array's index do not
  ([RQ0159](../diagnostics/RQ0159.md)).

```rexx
ok = int.TryParse("42", out n)
say ok n
ok = int.TryParse("x", out n)
say ok n
```

```output
True 42
False 0
```

The method works on a copy, which the variable takes when the method returns. So a lambda that the method calls sees the old
value, and what the lambda assigns to the variable is overwritten. What the method wrote before it threw an exception is lost.
For the same reason, `Interlocked.Increment(ref n)` does not make a variable that several [`async`](procedures.md#async-procedure)
calls `expose` safe to change: each call changes its own copy, and updates are lost.

A call that is chosen when it runs, because its receiver or an argument is `dynamic`, cannot take `out` or `ref` yet
([RQ0030](../diagnostics/RQ0030.md)). Give the value a static type first.

### When `out` and `ref` are names

Neither word is reserved. Followed by anything but a name, the word is an ordinary variable.

```rexx
out = "o"
say string.Concat(out, "k")
```

```output
ok
```

A line break between the word and the name is a blank inside brackets, as anywhere in them. One that ends the clause, as among a
`call` instruction's arguments, leaves the word on its own.

## Try-calls

Many .NET methods answer `true` or `false` and give their result through a last `out` parameter, such as `int.TryParse`. You can
leave that argument out. The call then gives the result, or no value when the method answers `false`. This is a try-call.

```rexx
port = int.TryParse("80x") otherwise 8080
say port

ages = Dictionary of (string, int)()
ages["ann"] = 42
say ages.TryGetValue("ann") otherwise 0
say ages.TryGetValue("bob") otherwise 0
```

```output
8080
42
0
```

[`otherwise`](null.md) gives the value to use when the call failed. Its value must fit the result's type.

A call is a try-call when all of these hold:

- the method returns `bool`;
- its last parameter is `out`, and it is the one left out;
- no method of the name takes the arguments as written. A real overload wins: `Remove(key)` on a dictionary says whether it
  removed the entry.

The result's type is the `out` parameter's type, made nullable. `int.TryParse` gives an `int?`. A reference type, such as
`string`, gives that type, which is null when the call failed. Without `otherwise`, that is the call's value: a failed call is
not an error.

```rexx
number = int.TryParse("12")
say number.HasValue number.Value + 1
missing = int.TryParse("no")
say missing is null
```

```output
True 13
True
```

- An `int?` does not go where an `int` is needed ([RQ0102](../diagnostics/RQ0102.md)). Use `otherwise`, or `Value`.
- A method that succeeds and gives null, such as a dictionary entry that holds null, reads like a failure. Write the `out`
  argument when you need to tell them apart.
- Only the last parameter is left out. Other `out` and `ref` parameters are written as above.
- A try-call with a `dynamic` argument, or on a `dynamic` value, is an error when it runs ([RQ1005](../diagnostics/RQ1005.md)).

## Which overload is called

A .NET method can have several overloads. Reqq chooses one by C#'s rules, from the types of the arguments:

```rexx
say Math.Abs(-3)
say Math.Max(1, 2.5)
```

```output
3
2.5
```

- An argument may be [converted](conversions.md) on the way, but only where Reqq converts on its own, such as `int` to `double`.
- Names are matched to parameters first. An overload that lacks a name is not considered.
- An argument with `ref` or `out` fits only a parameter of the same kind.
- When no overload takes the arguments, the call is [RQ0130](../diagnostics/RQ0130.md). When only one could be meant, as in
  `Math.Sqrt("4")`, the error is at the argument that does not convert ([RQ0102](../diagnostics/RQ0102.md)). When two take the
  arguments equally well, it is [RQ0131](../diagnostics/RQ0131.md).
- A call with a `dynamic` argument, or on a `dynamic` value, chooses when it runs
  ([RQ1006](../diagnostics/RQ1006.md)).

A [lambda](lambdas.md) or a [method's name](delegates.md) can be an argument too.

## Errors

| Diagnostic | Cause |
|---|---|
| [RQ0030](../diagnostics/RQ0030.md) | `out` or `ref` in a call that is chosen when it runs. |
| [RQ0100](../diagnostics/RQ0100.md) | `ref` with a variable that does not exist yet. |
| [RQ0102](../diagnostics/RQ0102.md) | An argument, a try-call's result or its `otherwise` value has a type that does not convert. |
| [RQ0111](../diagnostics/RQ0111.md) | A procedure gets too many or too few arguments. |
| [RQ0130](../diagnostics/RQ0130.md) | No overload takes the arguments. |
| [RQ0131](../diagnostics/RQ0131.md) | Two overloads take the arguments equally well. |
| [RQ0157](../diagnostics/RQ0157.md) | Something other than a variable follows `out` or `ref`. |
| [RQ0158](../diagnostics/RQ0158.md) | A variable passed with `out` or `ref` does not have the parameter's type. |
| [RQ0159](../diagnostics/RQ0159.md) | `out` or `ref` is missing, is the wrong one, or goes where none is taken. |
| [RQ0163](../diagnostics/RQ0163.md) | No parameter has the name given. |
| [RQ0164](../diagnostics/RQ0164.md) | A parameter gets two arguments. |
| [RQ0165](../diagnostics/RQ0165.md) | An argument by position follows a named one that is out of its position. |
| [RQ0166](../diagnostics/RQ0166.md) | A name where nothing can be named, such as an array's index. |
| [RQ0167](../diagnostics/RQ0167.md) | A named call leaves out a procedure's parameter that has no default. |
| [RQ0192](../diagnostics/RQ0192.md) | A constant is passed with `out` or `ref`. |
| [RQ0203](../diagnostics/RQ0203.md) | A `readonly` variable is passed with `out` or `ref`. |
| [RQ1005](../diagnostics/RQ1005.md) | A try-call with a `dynamic` argument, or on a `dynamic` value. |
| [RQ1006](../diagnostics/RQ1006.md) | A call chosen when it runs finds no single overload. |

## See also

- [Procedures](procedures.md): declaring parameters and their defaults.
- [Delegates and events](delegates.md): passing a procedure or a method by name.
- [Null and absence](null.md): `otherwise` and values that are not there.
- [Conversions](conversions.md): which types convert on their own.
