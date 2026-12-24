# Enum members

Where an enum is expected, its members can be written without its name. Case counts.

```rexx
day as DayOfWeek = Monday
if day < Friday then say "not yet"
say "ABC".Equals("abc", OrdinalIgnoreCase)
parts = "a,, b".Split(",", RemoveEmptyEntries or TrimEntries)
hours as Dictionary of (DayOfWeek, int) = [Monday: 8, Friday: 6]
say parts.Length hours[Friday]
```

- **An enum is expected** of a value given to something whose type is known (a variable declared or
	already assigned, a member, a parameter, `return` in a procedure declared with `as`, an element of a
	typed literal), beside an enum (`=`, `<>`, `<` and the like, `and`, `or`, `xor`, `-`), and after
	`otherwise`. `and`, `or`, `xor`, `not` and parentheses pass it on to the names inside them.
- **Anywhere else** the name is not declared ([RQ0100](../diagnostics/RQ0100.md)): `x = Monday` for a
	new `x`, `say Monday`, an `object` or `dynamic` target, an element of a tuple value.
- **Several members beside a comparison** take parentheses: `if style = (Bold or Italic)`.
- **A variable, constant, procedure or exposed name** that has the member's name is an error there
	([RQ0208](../diagnostics/RQ0208.md)); write `DayOfWeek.Monday`.
