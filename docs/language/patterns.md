# Patterns after `is`

`x is T` asks whether a value is of a type, and `x is null` whether it is null. More can follow the `is`: a comparison with its
left side left out, a literal, a [constant](variables.md#constants) or an [enum's member](enums.md), joined with `not`, `and` and `or`:

```rexx
do n over [1, 5, 25, 27, 33]
	if n is >= 2 and < 10 or > 22 and < 30 and not 27 or 33 then say n    -- 5, 25 and 33
end

try
	raise InvalidOperationException("no such file")
catch e when e is ArgumentException or InvalidOperationException
	say e.Message
end

day = DayOfWeek.Sunday
say (day is Saturday or Sunday)    -- True
say (day is not (Saturday or Sunday))    -- False
```

- **`not` binds first, then `and`, then `or`,** as everywhere. Brackets group.
- **The value is evaluated once,** and each part means what it would written out: `n is >= 2 and < 10` is
	`n >= 2 and n < 10`, and `n is 33` is `n = 33`.
- **After `and`, the value has the type before it:** `x is int and > 3` compares an `int`, whatever the type of `x`.
- **For a `dynamic` value or an object,** a value that cannot be compared with the constant is not it: `x is 33` is
	`False` for a text, where `x = 33` is an error.
- **A condition of its own ends the pattern:** in `x is int and y > 3` and `x is int and ready`, with a variable `ready`, the
	`and` joins two conditions. Values are constants for that reason
	([RQ0213](../diagnostics/RQ0213.md)). Where an `or` in the pattern meets an `and` outside it, brackets have to say what belongs
	together ([RQ0211](../diagnostics/RQ0211.md)): `a is (1 or 2) and b = 3`.
- **A part that changes no answer** is a warning ([RQ0214](../diagnostics/RQ0214.md)), as in `x is not string or int`, and so
	is a pattern that gives one answer to every value ([RQ0215](../diagnostics/RQ0215.md)).
