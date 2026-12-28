# Coming from C#

How to say in Reqq what you say in C#, and what looks familiar but behaves differently.

Reqq is a scripting language that uses .NET's types, so `List`, `Math`, `Regex`, LINQ and your exceptions are the ones you know.
It has no braces, no semicolons at the end of a line, and no classes of its own: a script is a list of clauses, one to a line,
and procedures. To install it and run a script, see [the first script](../start/first-script.md).

## Side by side

### Declarations

| Task | C# | Reqq |
|---|---|---|
| Comment | `// a note` | `-- a note` or `// a note` |
| Inferred variable | `var x = 5;` | `x = 5` |
| Typed variable | `int count;` | `count as int` (starts at 0; a `string` starts as `""`) |
| Dynamic | `dynamic d = 5;` | `d as dynamic = 5` |
| Nullable | `int? n = null;` | `n as int? = null` |
| Constant | `const int Max = 3;` | `constant Max = 3` |
| Set once | `readonly DateTime Started = DateTime.Now;` (a field) | `readonly Started = DateTime.Now` (a procedure needs `expose Started`) |
| Block | `{ … }` | `do` … `end` |

### Operators and strings

| Task | C# | Reqq |
|---|---|---|
| Compare | `==`, `!=` | `=`, `<>` |
| Logic | `!a`, `a && b`, `a \|\| b`, `a ^ b` | `not a`, `a and b`, `a or b`, `a xor b` |
| Bits | `a & b`, `a \| b`, `~a` | `a and b`, `a or b`, `not a`, on integers |
| Shift, power | `1 << 3`, `Math.Pow(2, 3)` | `1 shl 3`, `2 ** 3` (an `int`; `2.0 ** 3` for a `double`) |
| Count up | `x++` | `x += 1` |
| Join strings | `a + b` | `a \|\| b`, or `a b` for one blank between |
| Interpolate | `$"{price:N2}"`, `@"C:\temp"`, `"""…"""` | the same |
| Substring | `s[1..3]` | `s.Substring(1, 2)` |
| Last item | `xs[^1]` | `xs.Last()` |
| Print | `Console.WriteLine(x)` | `say x` |
| Print to stderr | `Console.Error.WriteLine(x)` | `warn x` |
| Read a line | `Console.ReadLine()` | `parse pull line` |

### Conditions and loops

| Task | C# | Reqq |
|---|---|---|
| `if` | `if (n > 3) Say();` | `if n > 3 then say "many"` |
| `if` with a block | `if (c) { … } else { … }` | `if c then do` … `end` `else do` … `end` |
| Else-if | `else if (n > 1)` | `else if n > 1 then` … |
| Conditional expression | `var s = n > 3 ? "big" : "small";` | `s = select when n > 3 to "big"; otherwise "small"; end` |
| `switch` | `switch (n) { case 1 or 2: …; default: … }` | `select n; when 1 or 2 then say "low"; otherwise say "high"; end` |
| `switch` expression | `var s = n switch { 1 or 2 => "low", _ => "high" };` | `s = select n; when 1 or 2 to "low"; otherwise "high"; end` |
| Pattern | `x is > 3 and < 10`, `x is not null` | the same, for types, constants and comparisons; no property or list patterns |
| Type pattern | `if (o is string s)` | `if o is string then s = string(o)` |
| `for` | `for (var i = 0; i < n; i++)` | `do i = 0 to n - 1` … `end` |
| `foreach` | `foreach (var x in xs)` | `do x over xs` … `end` |
| Keys and values | `foreach (var (k, v) in d)` | `do (k, v) over d` … `end` |
| `while` | `while (c) { … }` | `do while c` … `end` |
| `do … while` | `do { … } while (c);` | `do` … `end while c` |
| `continue`, `break` | `continue;`, `break;` | `iterate`, `leave` |

The limit of a counted loop is worked out once, before the first pass. [Loops](../../language/do.md) has the rest, such as leaving
an outer loop by name.

A `select` where nothing matches is an error ([RQ1000](../../diagnostics/RQ1000.md)), so end it with an `otherwise`, which may be
empty.

### Methods and lambdas

A method is a `procedure`. It can be called before the line that declares it.

| Task | C# | Reqq |
|---|---|---|
| A method with a result | `string Greet(string name, string punct = "!")` | `procedure greet(name as string, punct = "!") as string` |
| `void` method | `void Log(string m)` | `procedure log(m as string)` |
| Expression body | `int Twice(int x) => x * 2;` | `procedure twice(x as int)`, `return x * 2`, `end` |
| Named argument | `Greet("Bo", punct: "?")` | `greet("Bo", punct: "?")` |
| Local function | a method inside a method | a `procedure` inside a procedure ([rules](../../language/procedures.md#nested-procedures)) |
| Lambda | `x => x * 2` | `lam x to x * 2` |
| Lambda in a variable | `Func<int, int> f = x => x * 2;` | `f = lam (x as int) to x * 2` |
| Lambda with a block | `x => { … }` | `lam x do` … `end` |
| LINQ | `words.Where(w => w.Length < 5)` | `words.Where(.Length < 5)` |
| Try pattern | `int.TryParse(s, out var n)` | `int.TryParse(s, out n)` |
| Try pattern with a fallback | `int.TryParse(s, out var p) ? p : 8080` | `int.TryParse(s) otherwise 8080` |

A procedure's parameters need a type or a default value. The result type can be left out when Reqq can infer it
([RQ0114](../../diagnostics/RQ0114.md) says when it can't). There is no overloading: two procedures can't share a name.

In a method call, a leading dot, as in `.Length`, means a member of the item the lambda receives: a
[terse lambda](../../language/lambdas.md#terse-lambdas). Use `lam` when you need the item itself, and for query logic with more than one
parameter. LINQ is written with methods; there is no query syntax.

### Objects, generics, arrays and tuples

| Task | C# | Reqq |
|---|---|---|
| Make an object | `new StringBuilder()` | `StringBuilder()` |
| Generic type | `List<int>`, `Dictionary<string, int>` | `List of int`, `Dictionary of (string, int)` |
| Collection with items | `new List<int> { 1, 2 }` | `items as List of int = [1, 2]` |
| Array | `new[] { 1, 2, 3 }`, `new int[5]` | `[1, 2, 3]`, `array of int(5)` |
| Two dimensions | `new int[3, 4]` | `array 2d of int(3, 4)` |
| Tuple | `(int Code, string Name)`, `(Code: 1, Name: "x")` | `(code as int, name as string)`, `(code: 1, name: "x")` |
| Deconstruct | `var (a, b) = pair;` | `(a, b) = pair` |
| Record | `record Person(string Name, int Age);` | a tuple with names: `(name: "Ada", age: 36)` |
| Cast | `(int)d`, `(string)o` | `int(d)`, `string(o)` |
| `as` | `o as string` | `if o is string then s = string(o)` |

A cast is a call of the type's name. It converts as C#'s `checked` cast does, so a value that doesn't fit is an error, and it does
not read text: `int.Parse("5")` does that ([RQ0145](../../diagnostics/RQ0145.md)). When the type has a constructor that takes the
value, the call makes a new object: `List of int(xs)` is a copy. For an interface, go through `dynamic`: `d as dynamic = o`, then
`e as IEnumerable of int = d`.

### Null, errors and resources

| Task | C# | Reqq |
|---|---|---|
| Coalesce | `a ?? b` | `a otherwise b` |
| Member of a maybe-null | `a?.Name` | `if a is not null then` … (see [below](#null-reads-as-empty-for-strings-and-collections)) |
| Catch | `catch (FormatException e) when (…)` | `catch e as FormatException when …` |
| Throw, rethrow | `throw new ArgumentException("x");`, `throw;` | `raise ArgumentException("x")`, `raise` |
| Clean up | `finally { … }` | `finally` |
| Dispose | `using var r = …;` | `do using r = …` … `end` |

`catch` and `finally` belong to a `try` … `end` block. A .NET exception stays a .NET exception, so `catch e as FormatException`
works as you expect.

### Async, events and the program

| Task | C# | Reqq |
|---|---|---|
| Async method | `async Task<int> Work(int x)` | `async procedure work(x as int)` |
| Await | `await t` | `await t` |
| Events | `x.Changed += (s, e) => …;` | `x.Changed += lam (s, e) do` … `end` |
| `using` directive | `using System.Text;` | nothing to write: see below |
| Program | `static int Main(string[] args)` | `procedure main(args as array of string) as int` |
| Read, write a file | `File.ReadLines(f)`, `File.WriteAllText(f, text)` | the same (needs a grant) |
| Run a program | `Process.Start("git", "--version")` | `(code, output) = address capture "git --version"` |
| Code in another file | a class in another file | `requires "lib/strings.reqq"` |
| Top-level `args` | `args[0]`, `args.Length` | the same |
| Exit code | `return 1;`, `Environment.Exit(1)` | `return 1` in `main`, `exit 1` anywhere |

`await` also works outside an `async` procedure, where it blocks until the task is done. An `async procedure` runs its body on a
thread of its own; see [`async procedure`](../../language/procedures.md#async-procedure).

Every type the script may use is in scope by its simple name, so there are no `using` directives to write. A
[`use` clause](../../language/use.md) imports nothing: it states what the script needs, so that `reqq` can ask for it all at
once.

A script either has its instructions at the top level, as C#'s top-level statements do, or has none there and starts with
`main`. It can't do both: a `main` in a script that also has top-level instructions is not called, and Reqq warns you
([RQ0220](../../diagnostics/RQ0220.md)). Both ways to read [script arguments](../../language/parsing.md#script-arguments) are there.

## What will surprise you

### A lambda in a loop sees the variable, not the value

In C#, `foreach` gives each pass a variable of its own. In Reqq, the loop variable is one variable, which every lambda shares:

```rexx
readers = List of Func of int()
do n over [1, 2, 3]
	readers.Add(lam () to n)
end
do read over readers
	say read()
end
```

```output
3
3
3
```

Pass the value to a procedure and let the lambda capture the parameter:

```rexx
readers = List of Func of int()
do n over [1, 2, 3]
	readers.Add(reader(n))
end
do read over readers
	say read()
end

procedure reader(value as int) as Func of int
	return lam () to value
end
```

```output
1
2
3
```

### A blank is an operator

Two values side by side are joined into a string. It binds tighter than `=`, `<` and the like, so a line meant to print a
comparison compares the joined text instead. Reqq says so before it runs, with the hint [RQ0224](../../diagnostics/RQ0224.md):

```rexx
-- info: RQ0224
name = "Ada"
say "match:" name = "Ada"
say "match:" (name = "Ada")
```

```output
False
match: True
```

A blank before `(` or `[` also changes things. `Math.Max(1, 2)` is a call; `Math.Max (1, 2)` is the method `Max` followed by a
second value, which does not compile:

```rexx
-- invalid: RQ0134
say Math.Max (1, 2)
```

And `xs [0]` is `xs` joined to a new array that holds 0, with a warning ([RQ0205](../../diagnostics/RQ0205.md)). Write brackets
right after the name.

### Null reads as empty, for strings and collections

A null string is `""` when you write it, join it or ask its `Length`, and a null collection has a `Count` of 0 and runs a
`do over` no times. So you need `?.` less often:

```rexx
name as string = null
items as List? of int = null
say "[" || name || "]" name.Length items.Count
say (name is null) (name = "")
```

```output
[] 0 0
True True
```

`is null` still sees the difference. `name = null` does not compile; write `name is null`. Writing to a null collection, or reading
a member of another null object, is an error ([RQ1004](../../diagnostics/RQ1004.md)). The full table is in
[null and absence](../../design/language-design.md#5-null-and-absence).

### A procedure is one scope, and a block is not

A variable first assigned in a `do`, a loop or an `if` is still there after it, and so is a loop variable:

```rexx
do i = 1 to 3
	last = i
end
say last i
```

```output
3 4
```

For the same reason, a lambda parameter can't have the name of a variable already in the procedure
([RQ0104](../../diagnostics/RQ0104.md)). The exceptions are the variables of `catch` and `do using`, which end with their block.

### A procedure does not see the script's variables

A local function in C# reads the variables around it. A procedure sees only those it lists after `expose`. It can read every
`constant` without listing it.

```rexx
total = 0
bump()
say total

procedure bump expose total
	total += 1
end
```

```output
1
```

A lambda is different: it captures the variables around it, as in C#.

### Arithmetic overflow throws

C# wraps around silently unless you ask for `checked`. Reqq is checked unless you say otherwise, with `#checked off` at the top
of the file:

```rexx
x = int.MaxValue
try
	x += 1
catch as OverflowException
	say "too big"
end
say x
```

```output
too big
2147483647
```

Other number rules are C#'s: `7 / 2` is `3`, `1.5` is a `double`, `1.5m` a `decimal`, and adding a `double` to a `decimal` is an error.

### Only a call, an assignment or an instruction is a clause

`x++` and `new` do not compile, and neither does a method call without parentheses, `list.Add 1`. A call of one of your own
procedures can use the `call` instruction instead of parentheses:

```rexx
call greet "Ada"
greet("Bo")

procedure greet(who as string)
	say "hi" who
end
```

```output
hi Ada
hi Bo
```

Keywords are not reserved, so `say`, `if` or `end` can be a variable's name (but `true`, `false`, `null`, `not` and `lam` can't). Names are case-sensitive, and keywords are lowercase.

### A script needs grants

A script starts with a safe part of .NET, which includes collections, LINQ, `Regex` and dates, and leaves out files, the
environment, `Console` and more. At a console, `reqq`
[asks you](../../language/command.md#grants-a-script-asks-for) for the rest: answer `a` once, and the script has it from then on.

> [!TIP]
> **Too strict for you? Turn it off.**
>
> The question is there for scripts you didn't write. For your own, you choose:
>
> | You want | Do this |
> |---|---|
> | No more questions about this script | answer `a` (it asks again only for something new) |
> | No questions for one run | `reqq --dangerously-grant-all script.reqq` |
> | No questions, ever | `reqq --footgun-mode on` |
>
> The last two let a script do anything you can. `reqq` says so in a line at each such run, and `reqq --footgun-mode off`
> brings the questions back. More in [No sandbox](../../language/command.md#no-sandbox).

Where `reqq` cannot ask, as in a scheduled task, name the grants when you run it:

```text
> type exists.reqq
say File.Exists("notes.txt")
> reqq --allow System.IO.File exists.reqq
False
```

## What next

- [Clauses](../../language/clauses.md), for every form of a clause.
- [Parsing text](../../language/parsing.md), for `parse`, which splits text by a pattern.
- [Running programs](../../language/command.md#running-programs), with `address shell`.
