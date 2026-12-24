# Names the host exposes

A host can give its scripts values of its own by name: an application object, a setting, or a
property that does something when it is read or assigned. A script uses such a name as it uses a
variable, but the name is the host's. This page says what a script can do with one;
[Give it values, and get results back](../hosting/values.md) shows the host's side, and
[the language design](../design/language-design.md#12-embedding) says why.

```rexx
-- expose: greeting = "ahoy"
-- expose: count = 3
say greeting count + 1
say shout()

procedure shout() as string
	return greeting || "!"
end shout
```

The samples on this page assume a host that exposed what their `-- expose:` and `-- property:`
lines say: here a string `greeting` and an `int` `count`.

## Reading

- An exposed name is read as a variable is, in every body of the script: its top level, its
	procedures (which see it without listing it in an `expose`), its lambdas, the modules it
	requires and the code it interprets. A REPL session's entries see it too, and its completion
	offers it as a variable.
- It has the type the host gave it, known when the script is compiled: `count + 1` above is
	`int` arithmetic, with nothing converted. A delegate the host exposes is called by its name,
	as a delegate variable is.
- A procedure does not list an exposed name in its `expose` ([RQ0117](../diagnostics/RQ0117.md)),
	and an `interpret` need not list it in `using`, as the code it runs sees the name already.
- A value is read as it was when the run started. A property calls the host's getter on every
	read, so two reads may give two values.
- An exception the host's getter throws reaches the script as any .NET exception does, at the
	clause that read the name, and a `catch` may handle it.

## Assigning

- A name the host exposed as a value cannot be assigned
	([RQ0202](../diagnostics/RQ0202.md)). Neither can a property the host gave no setter.
- A property with a setter is assigned with `=`, a compound assignment such as `+=` (which reads
	it, then assigns it), a deconstruction or a `parse` template. Each calls the host's setter:

	```rexx
	-- property: total = 1
	total += 2
	(total, other) = (total * 10, 1)
	say total other
	```

- A property is not a variable, so it cannot be a loop's control variable, be passed with
	`ref` or `out`, or be given to an `interpret` with `expose` (RQ0202). Assign a variable, then
	the property; the interpreted code may assign the property itself.

## The name is the host's

- A script cannot declare an exposed name for anything of its own: not as a variable, a
	constant, a parameter, a lambda's parameter, or the variable of a `catch` or a `do using`
	([RQ0104](../diagnostics/RQ0104.md)). So a name means the host's value in every body.
- Exposing does not grant the value's type. A script can hold the value and pass it on, but uses
	its members, operators and conversions included, only when the host grants its type
	([RQ0133](../diagnostics/RQ0133.md) until then). Two things need no grant: writing the value as text, which calls its
	`ToString`, and `do using`, which calls its `Dispose`.
- A host may expose an object as an interface it grants, so the script calls what the interface declares. That is not a
	wall around the class: what it has from other granted types, such as a base class `List of string`, can be reached too.
- A value of a type that is not public is seen as its nearest public base class the host
	granted, `object` at the last.

## In the host

- `ReqqEngine.Expose<T>(name, value)` exposes a value; `ReqqEngine.ExposeProperty<T>(name, get,
	set)` a property, with `set` null for one scripts only read. `T` is the type scripts see.
- Exposing a name again replaces it, and a script compiled before is compiled again on its next
	run. So a value that changes from run to run, as a request's, belongs in a property's getter,
	not in an `Expose` before each run.
