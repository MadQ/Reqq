# Host commands: `address`

`address` sends a command to an environment the host registered, such as a database, and gives
back what the environment's handler returned. The
[language design](../design/language-design.md#8-host-commands-address) says why it works as it does, and
[Answer its commands](../hosting/commands.md) shows the host's side.

```rexx
-- address: db
user = "ada"
address db $"delete from session where user = {user}"
rows = address db $"select count(*) from session where user = {user}"
say rows
```

The samples on this page assume a host that registered `db` (the `-- address:` line), whose
handler returns an `int`.

## Environments

- Only the environments the host registered exist, each by name. A script that names another
	does not compile ([RQ0175](../diagnostics/RQ0175.md)).
- The `reqq` command offers two of its own, `shell` and `capture`, which run programs, when it is
	started with `--address shell` ([running programs](command.md#running-programs)).
- An environment's handler decides a command's type: a handler that returns an `int` makes every
	command for it an `int`, known when the script is compiled. A handler that returns nothing
	makes a command that has no value, so using one as a value is
	[RQ0118](../diagnostics/RQ0118.md). A handler's tuple keeps its element names: one that returns a
	C# `(int code, string output)` gives a value with `.code` and `.output`.
- The host registers an environment with `ReqqEngine.Address`: `Address<TResult>(name,
	Func<FormattableString, TResult> handler)`, or `Address(name, Action<FormattableString>
	handler)` for one that gives nothing. Each has an overload whose handler also takes a
	`CancellationToken` (see [Handlers that answer later](#handlers-that-answer-later)).

## Commands

- A command is a string literal or an interpolated string, and nothing else: text built with
	`||`, by abutment or held in a variable is [RQ0176](../diagnostics/RQ0176.md). The values of
	an interpolated string reach the handler as values, not as text, so a database environment can
	pass them on as parameters, and a value cannot change what the command says. (Text that a script runs with
	[`interpret`](interpret.md) is a program of its own, and says what it was built to say.)
- The handler gets the command as a `FormattableString`. Its format has a hole per value,
	`{0}`, `{1}`, … in order, with the alignment and format the script wrote (`{n,8:N2}` becomes
	`{0,8:N2}`), and the script's own braces doubled, as a format writes them. A literal command has
	no values. Formatting the values, and in which culture, is the handler's choice.
- A command's value is what the handler returned. As a clause, the value is discarded.
- In an expression, a command takes the rest of the expression, so a value computed from one
	puts the command in brackets:

	```rexx
	-- address: db
	total = (address db "select count(*) from session") + 1
	```

## Input

`with input` gives a command a text beside what it says, such as what a program reads from its standard input:

```rexx
-- address: sort
names = ["pear", "fig", "apple"]
sorted = address sort "ascending" with input names
say sorted
```

- **A string** is given as it is. **A sequence** (an array, a list, a query) is a line for each value, written as
	`say` writes it, and each ended by a line feed, the last one too. Null is an empty text.
- Any other type is [RQ0210](../diagnostics/RQ0210.md), bytes too; write `$"{n}"` for a number's text. A
	`dynamic` value or an `object` is looked at when the command runs ([RQ1019](../diagnostics/RQ1019.md)).
- The environment's host decides whether it takes an input. For one that does not, `with input` is
	[RQ0209](../diagnostics/RQ0209.md). The host registers one that does with a handler that gets the input between the
	command and the token, `Address(name, (command, input, token) => …)`; the input is null for a command without one.
- It is evaluated after the command's own values, and takes the rest of the expression. It works for a command
	in a `do address` block too.
- After `parse value`, `with` is the template's, so a command with an input goes in brackets there:
	`parse value (address sort "ascending" with input names) with first .`.

## `do address`

Inside `do address environment` … `end`, a clause that starts with a string is a command for that
environment, and its value is discarded. Every other clause is ordinary Reqq, including a command
for another environment written out with `address`.

```rexx
-- address: db
user = "ada"
do address db
	$"insert into log values ({user})"
	"update stats set runs = runs + 1"
	say "logged"
end
```

- Blocks nest, and the inner one's environment wins.
- A lambda written in a block sends its commands to the block's environment. A procedure called
	from a block is not in it.
- Rexx's `address environment` alone, which made it the default for every later command, is
	[RQ0039](../diagnostics/RQ0039.md): `do address` says where the commands go.

## Failures

A command fails when its handler throws. The exception reaches the script as any .NET exception
does, with the command's place, and a `catch` may handle it. There is no return code: a handler
that treats a result as a failure throws, and one that treats it as data returns it.

```rexx
-- address: db
try
	address db "drop table archive"
catch e as InvalidOperationException
	say "not dropped:" e.Message
end
```

The handler runs on the script's thread, while the command waits for it. A lambda the host keeps
past its run sends its commands to the handlers that run had.

## Handlers that answer later

A handler may return a task, or anything else `await` takes: a `Task<T>`, a `ValueTask<T>`, a
`Task`, a `ValueTask`, or any type with a `GetAwaiter()`, its own or a granted extension
method's. The command then waits for it, as `await` would, and its value is the task's result. A
result that `await` would refuse for its `GetAwaiter()` (two extension methods that take it
equally well, say) is [RQ0168](../diagnostics/RQ0168.md) here too. The script is written the
same either way:

- A command is done when its clause ends, as a clause, in an expression and in a `do address`
	block, so the next clause never runs beside it.
- A command whose task gives nothing (a `Task`, a `ValueTask`) has no value, and using one as a
	value is [RQ0118](../diagnostics/RQ0118.md), as for a handler that returns nothing.
- A task that fails fails the command, with the task's own exception, at the command's place.
- The wait is an `await`'s: the host's cancellation ends it, and so does an `exit` asked on
	another thread; a run without script threads cannot wait for a task that is not done yet
	([RQ1017](../diagnostics/RQ1017.md)); and in an `async` procedure, a command is a place where
	the procedure hands back to its caller.

Granting an extension `GetAwaiter()` therefore changes what a command gives when its result is of
a type the extension takes: the command waits, and gives what the awaiter gives.

A handler that takes a `CancellationToken` gets the token that stops the run: the one the host
gave the run, or, in a lambda the host keeps past its run, the one its scope gives the call. So a
cancelled run stops the work a command started, not only the script's wait for it. An `exit` does
not cancel it: the `exit` ends the script, not the command.

## What the parser takes

`address environment command` sends a command to an environment the host registered:
[host commands](address.md) says what it does. Here is what the parser takes.

- The environment is a name, and the command an expression. As a clause it is the instruction;
	in an expression, `address` is the keyword only when a name and a string follow it on the same
	line, and otherwise it is a name. In an expression it takes the rest of the expression:
	`(address db "…") + 1`.
- `with input expression` may follow the command: the text it is given ([input](address.md#input)).
- `address environment` with no command is [RQ0039](../diagnostics/RQ0039.md), except as the
	header of a `do` block, below.
