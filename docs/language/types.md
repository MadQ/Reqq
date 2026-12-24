# Types

`of` makes a generic type, `?` before `of` makes the generic type nullable, and `default` gives a
collection its default value.

```rexx
lookup = Dictionary of (string, List of int) default null
empty = List of int()
known = lookup is not null and empty is List of int
```

- Messages name types as they are written here: `array of byte`, `(int, string)`.
