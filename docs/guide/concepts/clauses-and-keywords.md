# Clauses and keywords

How does Reqq know where an instruction ends, and which word is a keyword? The answers explain why a script needs no semicolons,
why `say` can also be a variable, and what most first mistakes look like.

## A clause is one thing to do

A script is a list of **clauses**. A clause is one instruction, one assignment or one call, and it usually has a line to itself. A
`;` separates two clauses on one line.

```rexx
name = "Ada"                       -- an assignment
say "Hello," name                  -- an instruction
call greet name                    -- a call
greet(name); greet("Grace")        -- two calls on one line

procedure greet(who as string)
	say "Welcome," who
end
```

```output
Hello, Ada
Welcome, Ada
Welcome, Ada
Welcome, Grace
```

A value on its own is not a clause, as it would do nothing. `name.Length` alone on a line is an error, and so is `greet "Ada"`,
which is not a call without `call` or parentheses.

## Where a clause ends

A clause ends at the end of its line. It goes on to the next line in two common cases: while a `(` or `[` is open, and when the
next line starts with a `.` and a name. Such a line goes on with the last value of the line before, not with all of it.

```rexx
total = (1 +
	2)
say "total:" total
say "  ahoy  "
	.Trim()
	.ToUpper()
```

```output
total: 3
AHOY
```

An operator at the end of a line does not keep the clause open. Reqq reads two clauses, and reports both:

```rexx
-- invalid: RQ0019 RQ0022
total = 1 +
	2
```

```text
script.reqq(2,12): error RQ0019: Expected an expression.
script.reqq(3,2): error RQ0022: Only an instruction, an assignment or a call can be a clause. A command for the host goes to 'address' (or inside 'do address').
```

Put the expression in parentheses to break it over lines. Nothing ran here: Reqq checks the whole script before it starts.

The `;` matters after `then` too. An `if` without `do` takes one clause, so what follows the `;` always runs, unless it is an `else`:

```rexx
x = 0
if x = 1 then say "one"; say "done"
```

```output
done
```

To run several clauses under a condition, write `then do`, the clauses, and `end`.

## A blank joins values

Two values with a blank between them make one text with a blank in it. Two that touch, or that have `||` between them, are joined
with none. So a line of output needs no commas or `+`. Only a name can't touch the end of a quoted text: `"Hello"name` is an error
([RQ0009](../../diagnostics/RQ0009.md)), as letters there are a [suffix](../../language/strings.md#suffixes). Write
`"Hello" || name`.

```rexx
count = 3
say "Found" count "files"
say "#" || count
say count"%"
```

```output
Found 3 files
#3
3%
```

This comes from Rexx, and it gives the blank a meaning. What looks like spacing can change what a line says:

- **A call needs its `(` right after the name.** `greet("Ada")` is a call. `greet ("Ada")` would join `greet` and a text.
- **An index needs its `[` right after the value** the same way.
- **A `-` after a blank still subtracts.** `say count -1` writes `2`. To join a negative number, write `count (-1)`.

```rexx
-- invalid: RQ0140
say greet ("Ada")

procedure greet(who as string)
	return "Hello," who
end
```

```text
script.reqq(2,5): error RQ0140: 'greet' is a procedure, not a value. Call it as 'greet(…)', with no blank before the '('.
```

Arithmetic is done before joining, so `say "sum:" 1 + 2` writes `sum: 3`. Comparing is done after it, so put a comparison in
parentheses: `say "same:" (name = "Ada")`. Without them, the joined text is compared, and the line writes `False`.

If you want blanks to be only spacing, a file can say
[`#abutment off`](../../language/expressions.md#concatenation).

## Keywords are words in a place

`say`, `if`, `do` and `end` are keywords only where Reqq expects them. None of them is reserved. A .NET type or member can have any
name, and a script can use it.

Reqq decides from the start of a clause. A name followed by `=` is an assignment, whatever the name is. So is one followed by `+=`
or the like, and `as` after it makes a declaration. Otherwise, a keyword such as `say` starts its instruction.

```rexx
say = "a variable"
say say
if = 2
if if = 2 then say "if is" if
```

```output
a variable
if is 2
```

A few words separate the parts of a clause: `then`, `to`, `by`, `while` and others. They end the expression before them, so
a variable with such a name needs parentheses there. The message says so:

```rexx
-- invalid: RQ0020
then = 3
say "then:" then
```

```text
script.reqq(3,13): error RQ0020: Unexpected 'then': the clause is complete before it. Separate clauses with a new line or ';'. For a variable of that name, write '(then)'.
```

You can use keywords as names, but a reader has to stop and work out which is which. Keep it for names that come from .NET.

Keywords are lowercase. `SAY "hi"` is an error that asks whether you meant `say`
([RQ0021](../../diagnostics/RQ0021.md)).

## `=` sets and compares

Reqq has one `=`. At the start of a clause, after a name, it assigns. Inside an expression it compares.

```rexx
count = 3
empty = count = 0
say empty
if count = 3 then say "three"
```

```output
False
three
```

The second line sets `empty` to the answer of `count = 0`. It does not set both to zero.

There is no `==`:

```rexx
-- invalid: RQ0024
count = 3
if count == 3 then say "three"
```

```text
script.reqq(3,10): error RQ0024: '==' is not an operator: Reqq compares with '='.
```

## See also

- [Clauses and blocks](../../language/clauses.md), for the complete rules.
- [Expressions and operators](../../language/expressions.md), for precedence and joining.
- [Values and types](values-and-types.md), for what a name can hold.
