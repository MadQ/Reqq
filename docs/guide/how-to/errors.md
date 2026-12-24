# Errors

Short answers for when something can go wrong: catch it, clean up, report it and end the script with the right result. Errors are
.NET exceptions. The full rules are in [`try`, `catch` and `raise`](../../language/try.md).

## Try something that may fail

Put it between `try` and `catch`. `e.Message` says what went wrong.

```rexx
try
	say int.Parse("12x")
catch e
	say "failed:" e.Message
end
say "going on"
```

```output
failed: The input string '12x' was not in a correct format.
going on
```

A `try` block needs a `catch`, a `finally` or both.

## Catch one kind, or several

Name the type after `as`. For several types with one answer, use `when`. The first `catch` that fits runs.

```rexx
do text over ["20", "x", "99999999999", "0"]
	try
		say 1000 / int.Parse(text)
	catch e when e is FormatException or e is OverflowException
		say text "is not a usable number"
	catch as DivideByZeroException
		say "cannot divide by zero"
	end
end
```

```output
50
x is not a usable number
99999999999 is not a usable number
cannot divide by zero
```

A `catch` without a type takes every error, but neither `exit` nor Ctrl+C. To name a type beyond those every script may use, such as
`System.IO.FileNotFoundException`, the script needs a grant. So does `e.GetType().Name`, the name of the error's type, which
needs `System.Type`. At a console `reqq` asks: press `a`, and it does not ask about that for this script again
([grants](../../language/command.md#grants-a-script-asks-for)).

> [!TIP]
> **Too strict for you? Turn it off.**
>
> To run your own scripts without any question, see [No sandbox](../../language/command.md#no-sandbox).

## Clean up whatever happens

A `finally` clause runs however the block is left: at its end, by `return`, by `exit` or by an error.

```rexx
procedure count(text as string) as int
	try
		return int.Parse(text)
	finally
		say "done with" text
	end
end

say count("7")
try
	say count("x")
catch
	say "failed"
end
```

```output
done with 7
7
done with x
failed
```

## Close a file

[`do using`](../../language/do.md#do-address-and-do-using) disposes what it opened when the block ends, an error included. The
sample reads from text with a `StringReader`, which needs a grant; a file is read the same way.

<!--
-- grant: System.IO.StringReader
-->
```rexx
use System.IO.StringReader

try
	do using reader = StringReader("12\ntwelve")
		do forever
			line = reader.ReadLine()
			if line is null then leave
			say int.Parse(line)
		end
	end
catch as FormatException
	say "bad line; the reader is closed"
end
```

```output
12
bad line; the reader is closed
```

For a file, write `do using reader = File.OpenText(path)`, and grant `System.IO.File` and `System.IO.StreamReader`.
`File.ReadAllText` and `File.ReadAllLines` close the file themselves. More on files: [files and folders](files.md).

## Tell a missing value from a wrong one

A [try-call](../../language/arguments.md#try-calls), such as `int.TryParse` with its last argument left out, gives null instead
of an error. Test for the missing value first.

```rexx
procedure describe(text as string?)
	if text = "" then return "no port given"
	port = int.TryParse(text)
	if port is null then return "not a port: " || text
	return "port " || port
end

say describe(null)
say describe("80x")
say describe("8080")
```

```output
no port given
not a port: 80x
port 8080
```

A null string is equal to `""`, so the first test catches both. For a plain default, write `int.TryParse(text) otherwise 8080`.

## Raise an error

`raise` throws an exception that you make by calling its type.

```rexx
procedure half(n as int) as int
	if n % 2 <> 0 then raise ArgumentException($"{n} is odd")
	return n / 2
end

try
	say half(10)
	say half(7)
catch e as ArgumentException
	say e.Message
end
```

```output
5
7 is odd
```

`ArgumentException` suits a bad argument, `InvalidOperationException` something that can't be done now, and `Exception` the rest.
Text can't be raised: `raise "bad"` is an error ([RQ0171](../../diagnostics/RQ0171.md)).

## Raise it again

`raise` alone, inside a `catch`, throws what was caught, with its place. To say more, raise a new error and hand it the old one.

```rexx
procedure load(text as string) as int
	try
		return int.Parse(text)
	catch e
		say "could not load" text
		raise
	end
end

try
	try
		say load("abc")
	catch e
		raise InvalidOperationException("the settings are broken", e)
	end
catch e
	say e.Message
	say "because:" e.InnerException.Message
end
```

```output
could not load abc
the settings are broken
because: The input string 'abc' was not in a correct format.
```

## Write to standard error

`warn` writes a line as `say` does, but to standard error. It needs no grant and ends nothing.

```rexx
say "3 files copied"
warn "warning: 1 file skipped"
```

```output
3 files copied
warning: 1 file skipped
```

With `reqq copy.reqq > copied.txt`, only the first line goes into the file.

## End with an exit code

`exit` with a number ends the script with that exit code, from anywhere.

<!--
-- argument:
-->
```rexx
parse arg folder
if folder = "" then do
	warn "usage: reqq backup.reqq <folder>"
	exit 2
end
say "backing up" folder
```

```output
usage: reqq backup.reqq <folder>
```

A script that ends without a value gives 0. An error that nothing catches gives 1, and Ctrl+C gives 130. The
[whole table](../../language/command.md#exit-code) has the rest. PowerShell keeps the code in `$LASTEXITCODE`, cmd in
`%errorlevel%`, bash in `$?`.

## Try again a few times

Loop, `leave` on success, and raise again on the last try. To wait between tries, `await Task.Delay` with a time in milliseconds.
`Task` needs a grant; `a` settles it.

<!--
-- grant: System.Threading.Tasks.Task
-->
```rexx
use System.Threading.Tasks.Task

do attempt = 1 to 3
	try
		say fetch(attempt)
		leave
	catch e as TimeoutException
		if attempt = 3 then raise
		warn "attempt" attempt "failed:" e.Message
		await Task.Delay(100 * attempt)
	end
end

-- Stands in for something that fails twice.
procedure fetch(attempt as int) as string
	if attempt < 3 then raise TimeoutException("no answer")
	return "got it"
end
```

```output
attempt 1 failed: no answer
attempt 2 failed: no answer
got it
```

## Find where it went wrong

An error that nothing catches is reported with the file, line and column:

```text
boom.reqq(3,2): error FormatException: The input string 'x' was not in a correct format.
```

So while you look for a fault, take the `catch` away, or `raise` again in it. In a script, Reqq's own errors are
`ReqqException`s, which have `Id`, `Line` and `Column`.

```rexx
try
	items as List? of int = null
	items.Add(1)
catch e as ReqqException
	say e.Id "at line" e.Line "column" e.Column
end
```

```output
RQ1004 at line 3 column 2
```

Such an error's `Message` starts with the ID, the script's path and the place, so printing it says all of this at once.

An exception from .NET, such as a `FormatException`, has no line number that a script can read. To see each line as it runs, use
`reqq --trace all script.reqq` or the [`trace` instruction](../../language/trace.md).

## Not covered here

- The rules of `catch`, `when` and `finally`: [`try`, `catch` and `raise`](../../language/try.md).
- Errors found before the script runs, and their messages: [when something goes wrong](../start/when-it-goes-wrong.md).
- A program's exit code: [programs](programs.md).
- Exit codes in a scheduled task or a build: [schedule a script, or run it from CI](schedule-and-ci.md).
