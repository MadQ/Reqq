# Numbers

As in C#:

| Form | Examples |
|---|---|
| Decimal integer | `0`, `42`, `1_000_000` |
| Real | `3.14`, `.5`, `1e10`, `1.5E-3` |
| Hexadecimal | `0xFF`, `0x_FF_FF` |
| Binary | `0b1010_0101` |

- `_` may separate digits, but not end a number. After `0x` or `0b` it may also come first.
- Suffixes, in either case: `u`, `l`, `ul`, `lu` on integers; `f`, `d`, `m` on decimal
	numbers. A hexadecimal or binary number takes only integer suffixes, and a real only
	`f`, `d`, `m`.
- Any other letters glued to a number are [RQ0008](../diagnostics/RQ0008.md): `10px` is an
	error, not a concatenation.
- A `.` after an integer is a number only when a digit follows it: `1.ToString()` calls a
	method on `1`.
