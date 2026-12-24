# Arguments

## Arguments passed by reference

An argument of a call (also of `call`) that is `out` or `ref`, a blank, then a name passes that
variable by reference. A line break between the word and the name is a blank inside brackets, as
anywhere in them; one that ends the clause, as among a `call` instruction's arguments, leaves the
word on its own. Followed by anything else, the word is an ordinary name: `f(out)` and `f(out + 1)` read
a variable called `out`.

```rexx
quotient = Math.DivRem(17, 5, out remainder)
words = "a b".Split(" ")
Array.Resize(ref words, 3)
```

What may follow the word, and where an argument passed by reference may go, is the binder's to
say ([.NET interop §2](../design/dotnet-interop.md#ref-and-out-arguments)).
