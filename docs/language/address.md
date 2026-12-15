# Host commands: `address`

`address` sends a command to an environment the host registered, such as a database, and gives
back what the environment's handler returned. This page says what a command does;
[syntax](syntax.md#address) says how it is written, and the
[language design](../design/language-design.md#8-host-commands-address) why.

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
- An environment's handler decides a command's type: a handler that returns an `int` makes every
	command for it an `int`, known when the script is compiled. A handler that returns nothing
	makes a command that has no value, so using one as a value is
	[RQ0118](../diagnostics/RQ0118.md).
- The host registers an environment with `ReqqEngine.Address`: `Address<TResult>(name,
	Func<FormattableString, TResult> handler)`, or `Address(name, Action<FormattableString>
	handler)` for one that gives nothing.

## Commands

- A command is a string literal or an interpolated string, and nothing else: text built with
	`||`, by abutment or held in a variable is [RQ0176](../diagnostics/RQ0176.md). The values of
	an interpolated string reach the handler as values, not as text, so a database environment can
	pass them on as parameters, and a value cannot change what the command says.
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
