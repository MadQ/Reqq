# Delegates and events

A delegate is a value that can be called: a [procedure](procedures.md), a .NET method or a [lambda](lambdas.md). You can keep
one in a variable, pass it to a method, combine it with others, and attach it to an event of a .NET object.

```rexx
f = twice
say f("yo")

say string.Join(" ", "3 1 2".Split(" ").Select(int.Parse))

procedure twice(text as string) as string
	return text || text
end
```

```output
yoyo
3 1 2
```

## A procedure or a method as a value

A procedure's name or a method's name without parentheses is a delegate where a delegate is expected. Give the type in the
declaration, or pass the name to a parameter of a delegate type.

```rexx
parse as Func of (string, int) = int.Parse
say parse("42") + 1

s = "Ahoy"
upper as Func of string = s.ToUpper
s = "changed"
say upper()

say Enumerable.Range(1, 4).Where(isEven).Sum()

procedure isEven(n as int) as bool
	return n % 2 = 0
end
```

```output
43
AHOY
6
```

The value before the dot is taken when the delegate is made: `upper` keeps the string that `s` held then. A null one is an error
at that point ([RQ1004](../diagnostics/RQ1004.md)), except a null `string`, which [counts as empty](null.md). A virtual method runs the object's own override.

### Without a declared type

A new variable can take a name with no type given, when there is one method to choose: every procedure is one, and so is a .NET method
that has no other overload and is not generic. The variable's type is then `Func` or `Action`, with the parameters and the result of
the method.

```rexx
shout = log
shout("land")
root = Math.Sqrt
say root(16)

procedure log(text as string)
	say "log:" text
end
```

```output
log: land
4
```

A method with several overloads, or a generic one, has no type of its own, so `m = Math.Max` is
[RQ0134](../diagnostics/RQ0134.md). Declare the
delegate type, or call the method.

A variable of the same name as a procedure wins over the procedure. When the variable holds no delegate, which for a `dynamic` one shows as the line runs, `name(…)` still calls the
procedure. So does a call of a `dynamic` one that names the procedure's parameters, `name(size: 3)`, or passes a lambda.

A procedure's name stands for a value only where it is converted to a type, as when it is assigned, passed or returned.
`say twice` and `twice is null` are [RQ0140](../diagnostics/RQ0140.md).

### Which method is chosen

The delegate type's parameters choose the overload, as in C#. The method must take each of them unchanged, or by a reference
conversion, such as a `string` to an `object`. It must return the delegate's result in the same way. An `int` to a `long` is
such a change, so that is [RQ0156](../diagnostics/RQ0156.md). A lambda converts instead:

```rexx
parse as Func of (string, long) = lam text to int.Parse(text)
say parse("42")
```

```output
42
```

A procedure or a method that returns a value does not match an `Action`, or an event's delegate that returns nothing
([RQ0156](../diagnostics/RQ0156.md)). An `async` procedure matches only a delegate that returns a `Task`
([RQ0201](../diagnostics/RQ0201.md)).

A delegate made from a procedure takes all the procedure's parameters. Their defaults do not apply to a call of the delegate.

An extension method cannot be a delegate yet ([RQ0030](../diagnostics/RQ0030.md)), and neither a method's name nor a lambda can
be passed to a call that is chosen when it runs ([RQ0153](../diagnostics/RQ0153.md)).

## `Func` and `Action`

`Func` is a delegate that returns a value, and `Action` is one that returns nothing. The last type of a `Func` is its result.

| Type | Takes | Returns |
|---|---|---|
| `Func of int` | nothing | `int` |
| `Func of (string, int)` | `string` | `int` |
| `Action` | nothing | nothing |
| `Action of string` | `string` | nothing |

Call a delegate as you call a procedure, with `f(…)` or with `call`. Any value of a delegate type can be called, such as the one a
procedure returns.

```rexx
hi as Action = lam () do
	say "hi"
end
hi()
call hi
say make()("q")

procedure make() as Func of (string, string)
	return twice
end

procedure twice(text as string) as string
	return text || text
end
```

```output
hi
hi
qq
```

A call of a value that is not a delegate is [RQ0154](../diagnostics/RQ0154.md), and a call of a null one is
[RQ1004](../diagnostics/RQ1004.md).

## Combining delegates

`+` joins two delegates into one that calls both, in order. `-` takes one away. `+=` and `-=` do the same to a variable, a field
or a property.

```rexx
one as Action = lam () do
	say "one"
end
two as Action = lam () do
	say "two"
end

both = one + two
both()
both -= one
both()
both -= two
say both is null
```

```output
one
two
two
True
```

- Both sides have one delegate type. A lambda, a method's name or `null` takes the other side's type.
- At least one side must already be a delegate value: `hello + bye`, with two procedure names, is
  [RQ0140](../diagnostics/RQ0140.md), and two lambdas are [RQ0105](../diagnostics/RQ0105.md). Put one in a variable first.
- A `Func` made of several returns what the last one returns.
- `-` takes away the last one that matches. Taking away one that is not there changes nothing.
- Taking everything away leaves `null`.
- Two different delegate types are [RQ0102](../diagnostics/RQ0102.md), even where C# would accept them.
- A delegate and another kind of value is [RQ0105](../diagnostics/RQ0105.md). With text it is
  [RQ0106](../diagnostics/RQ0106.md), as `+` does not join text.

### Removing the same delegate

`-=` removes only the delegate it is given. Two lambdas written alike are two delegates, so keep a lambda in a variable if you
want to remove it. A procedure is one delegate for each delegate type, so its name removes what its name added.

```rexx
calls as Action = first
calls += second
calls -= lam () do
	say "second"
end
calls -= first
calls()

procedure first()
	say "first"
end

procedure second()
	say "second"
end
```

```output
second
```

## Events

An event of a .NET object takes handlers: `+=` adds one and `-=` removes one. Nothing else can be done with an event, as in C#
outside the type that declares it. Reading it, assigning it with `=` or calling it is [RQ0160](../diagnostics/RQ0160.md).

The safe core has no type with an event, so this sample needs a grant. `reqq` asks for it.

> [!TIP]
> **Too strict for you? Turn it off.**
>
> Answer `a` and `reqq` does not ask again for this script. To have no questions at all, see
> [No sandbox](command.md#no-sandbox).

<!--
-- grant: System.Collections.ObjectModel.ObservableCollection`1,System.ObjectModel
-->
```rexx
items = ObservableCollection of string()

items.CollectionChanged += lam (sender, e) do
	say "the list now has" items.Count
end

items.Add("a")
items.Add("b")
```

```output
the list now has 1
the list now has 2
```

A lambda written after `+=` takes the event's delegate type, so its parameters need no types. A static event is written through its type, as
in `Console.CancelKeyPress += …`.

### A procedure as a handler

A procedure can be a handler. Its parameters may be wider than the event's, such as `object`. Its name then removes what its name
added.

<!--
-- grant: System.Collections.ObjectModel.ObservableCollection`1,System.ObjectModel
-->
```rexx
items = ObservableCollection of string()
items.CollectionChanged += log
items.Add("a")
items.CollectionChanged -= log
items.Add("b")
say items.Count

procedure log(sender as object, e as object)
	say "changed"
end
```

```output
changed
2
```

### A handler in a variable

To remove a lambda later, keep it in a variable and declare the event's own delegate type. A variable of another delegate type,
such as the `Action` a lambda with typed parameters gets on its own, is [RQ0102](../diagnostics/RQ0102.md) at `+=`.

<!--
-- grant: System.Collections.ObjectModel.ObservableCollection`1,System.ObjectModel
-- grant: System.Collections.Specialized.NotifyCollectionChangedEventHandler,System.ObjectModel
-- grant: System.Collections.Specialized.NotifyCollectionChangedEventArgs,System.ObjectModel
-->
```rexx
items = ObservableCollection of string()
note as NotifyCollectionChangedEventHandler = lam (sender, e) do
	say "added" e.NewItems[0]
end

items.CollectionChanged += note
items.Add("a")
items.CollectionChanged -= note
items.Add("b")
```

```output
added a
```

### Events on a `dynamic` value

`+=` and `-=` work on a `dynamic` value too, with a lambda or a procedure's name written there, or a variable of the event's own
delegate type. A lambda's parameters need types here ([RQ0147](../diagnostics/RQ0147.md)). A lambda's or a procedure's parameter
types must be exactly the event's: wider ones are an `InvalidCastException` when the line runs. A handler that is itself `dynamic` is an error when it runs
([RQ1005](../diagnostics/RQ1005.md)).

## What a lambda keeps

A lambda shares the variables it uses with the code around it, as in C#. It sees later changes, and its own changes show outside.
The variables stay alive as long as the lambda does.

```rexx
next = counter()
say next() next() next()

procedure counter() as Func of int
	count = 0
	return lam () do
		count += 1
		return count
	end
end
```

```output
1 2 3
```

### In a loop

A loop's control variable is one variable for all passes. Lambdas made in the loop share it, and see the value it has when they
run. C#'s `foreach` makes a new variable on each pass; Reqq does not. A variable first assigned in the loop's body is shared in the
same way, so copying the value to one does not help. To keep each value, pass it to a procedure that makes the lambda.

```rexx
shared = List of (Func of int)()
own = List of (Func of int)()
do i = 1 to 3
	shared.Add(lam () to i)
	own.Add(keep(i))
end

do f over shared
	say f()
end
say "---"
do f over own
	say f()
end

procedure keep(n as int) as Func of int
	return lam () to n
end
```

```output
4
4
4
---
1
2
3
```

## Errors

| Diagnostic | Cause |
|---|---|
| [RQ0030](../diagnostics/RQ0030.md) | An extension method is made into a delegate. |
| [RQ0102](../diagnostics/RQ0102.md) | Two different delegate types are combined, or a handler does not have the event's type. |
| [RQ0105](../diagnostics/RQ0105.md) | `+` or `-` between a delegate and another kind of value, or between two lambdas. |
| [RQ0106](../diagnostics/RQ0106.md) | `+` between text and a delegate. |
| [RQ0114](../diagnostics/RQ0114.md) | A procedure is passed as a delegate inside its own body, before its result type is known. |
| [RQ0134](../diagnostics/RQ0134.md) | A method with several overloads, or a generic one, is named where no delegate type chooses one. |
| [RQ0140](../diagnostics/RQ0140.md) | A procedure's name stands where no value of a type is wanted. |
| [RQ0147](../diagnostics/RQ0147.md) | A lambda without parameter types is added to an event of a `dynamic` value. |
| [RQ0153](../diagnostics/RQ0153.md) | A lambda or a method's name is passed to a call chosen when it runs. |
| [RQ0154](../diagnostics/RQ0154.md) | A value that is not a delegate is called. |
| [RQ0156](../diagnostics/RQ0156.md) | No overload matches the delegate type. |
| [RQ0160](../diagnostics/RQ0160.md) | An event is used other than with `+=` or `-=`. |
| [RQ0201](../diagnostics/RQ0201.md) | An `async` procedure is made into a delegate that returns no `Task`. |
| [RQ1004](../diagnostics/RQ1004.md) | A null delegate is called, or a delegate is made from a method of a null value. |
| [RQ1005](../diagnostics/RQ1005.md) | A `dynamic` handler is added to an event of a `dynamic` value. |

## See also

- [Lambdas](lambdas.md): writing a function where it is used.
- [Procedures](procedures.md): parameters, defaults and `expose`.
- [Arguments](arguments.md): how a call passes values.
- [The `reqq` command](command.md#grants-a-script-asks-for): granting a type a script needs.
