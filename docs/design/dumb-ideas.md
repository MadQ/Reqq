# Dumb ideas

Ideas that might be brilliant, might be terrible, and haven't earned a place in the
[language design](language-design.md) yet. Nothing here is decided. An idea leaves this list
by being adopted (moved into a design note, with a link back) or rejected (kept here, with
the reason, so nobody proposes it again without new arguments).

Status values: **raw** (just written down), **promising**, **adopted**, **rejected**.

---

## 1. Try-calls: drop the `out` parameter, handle failure with `otherwise`

**Status:** promising

C# today:

```csharp
var num = int.TryParse("123", out var n) ? n : otherNumber;
```

Idea:

```rexx
num = int.TryParse('123') otherwise otherNum
```

### How it could work

- A **try-call** is a call to a method shaped `bool M(…, out T value)` that leaves out the
  trailing `out` argument.
- It evaluates to "a `T`, or absent": `true` gives the `out` value, `false` gives absence.
- `otherwise` already handles absence for null ([language design §5](language-design.md#5-null-and-absence)),
  so it handles a failed try-call the same way. One operator, one concept.
- It works for the whole BCL Try-pattern without any changes to .NET:

  ```rexx
  port  = int.TryParse(text) otherwise 8080
  user  = cache.TryGetValue(id) otherwise loadUser(id)
  item  = queue.TryDequeue() otherwise leave
  ```

### Questions

- **Without `otherwise`**: should `num = int.TryParse(s)` be an error, or throw on failure
  (turning every `TryX` into an `X` for free)? Throwing is tempting but surprising.
- **In conditions**: something to bind and test at once, e.g.
  `if int.TryParse(s) gives n then …`.
- **Several `out` parameters** (`bool TryX(…, out A a, out B b)`): the result could be a
  tuple `(A, B)`.
- **Overloads**: if a real overload matches the shorter argument list, the real overload
  wins, and leaving out the `out` argument is never considered.
- **Why not `else`**: `num = M(x) else other` would be ambiguous inside a one-line
  `if … then … else …`.
- **`otherwise leave`/`otherwise iterate`**: allowing control flow on the right side is
  powerful and a little scary.
