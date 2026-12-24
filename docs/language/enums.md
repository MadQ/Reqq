# Enum members

An enum is a .NET type with a fixed set of named values, such as `DayOfWeek`. Where an enum is expected, its members can be written
without its name.

```rexx
day as DayOfWeek = Monday           -- DayOfWeek.Monday
if day < Friday then say "not yet"
say day day + 1
```

```output
not yet
Monday Tuesday
```

The full form, `DayOfWeek.Monday`, works everywhere. Case counts: `monday` is not a member.

```rexx
say "ABC".Equals("abc", OrdinalIgnoreCase)
parts = "a,, b".Split(",", RemoveEmptyEntries or TrimEntries)
hours as Dictionary of (DayOfWeek, int) = [Monday: 8, Friday: 6]
say parts.Length hours[Friday]
```

```output
True
2 6
```

## Where an enum is expected

An enum is expected in these places:

- **A value given to something whose type is known:** a variable declared or already assigned, a member, a parameter, an index,
	`return` in a procedure declared with `as`, or an element of a literal whose type is declared.
- **Beside an enum in a literal:** `[DayOfWeek.Monday, Friday]`.
- **Beside an enum,** with `=`, `<>`, `<` and the like, `and`, `or`, `xor` and `-`.
- **After `otherwise`.**
- **After `is`,** in a [pattern](patterns.md): `day is Saturday or Sunday`.

`and`, `or`, `xor`, `not` and parentheses pass it on to the names inside them.

**Anywhere else** the name is not declared ([RQ0100](../diagnostics/RQ0100.md)): `x = Monday` for a new `x`, `say Monday`, a target
of type `object` or `dynamic`, or an element of a tuple value.

## Several members

Some enums, such as `StringSplitOptions`, are sets of flags, combined with `or`.

**Several members beside a comparison take parentheses,** as a comparison binds tighter than `or`.

```rexx
options as StringSplitOptions = RemoveEmptyEntries or TrimEntries
if options = (RemoveEmptyEntries or TrimEntries) then say "both"
if (options and TrimEntries) = TrimEntries then say "trims"
say options
```

```output
both
trims
RemoveEmptyEntries, TrimEntries
```

## A name of your own

A variable, constant, procedure or [exposed name](expose.md) that has the member's name is an error where the enum is expected
([RQ0208](../diagnostics/RQ0208.md)). Write `DayOfWeek.Monday` for the member, or give yours another name.
A constant that is that very member, `constant Monday = DayOfWeek.Monday`, is no error.

```rexx
-- invalid: RQ0208
Monday = DayOfWeek.Friday
day as DayOfWeek = Monday
```

## Errors

| Diagnostic | Cause |
|---|---|
| [RQ0100](../diagnostics/RQ0100.md) | A member is written without its enum where no enum is expected, or the enum has no member of that name. |
| [RQ0208](../diagnostics/RQ0208.md) | A name of the script is also a member of the expected enum. |

## See also

- [Types](types.md)
- [Patterns after `is`](patterns.md)
- [Expressions and operators](expressions.md)
