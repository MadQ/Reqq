# Try things in the REPL

The REPL runs what you type as soon as you press Enter, so you can try Reqq without writing a file. This page is a first session:
values, variables, blocks, procedures, .NET objects, and the few commands that start with `#`.

It needs the `reqq` command: see [Install it, and run a first script](first-script.md).

## Start it

Run `reqq` with no script, in a terminal:

```powershell
reqq
```

It greets you and waits at its prompt. Your version number differs:

```text
reqq 0.1.0+b7c56565c634046db8cad6ebadd7e7adbe34ed74, the Reqq REPL: '#help' lists its commands, 'exit' ends it.
reqq>
```

In the sessions below, what follows `reqq>` is what you type. The lines without it are what `reqq` answers.

## Type an expression

An entry that is an expression says its value. You don't need `say`:

```text
reqq> 1 + 2
3
```

## Keep values

An assignment says nothing. The variable stays for the entries after it:

```text
reqq> price = 40
reqq> price * 3
120
```

A variable made like this may later take a value of another type. One you declare with a type, such as `count as int = 1`,
keeps that type.

## Write a block over several lines

A `do` needs its `end`, so Enter adds a line until the block is whole. Then the entry runs:

```text
reqq> total = 0
reqq> do i = 1 to 4
      	total += i
      end
reqq> total
10
```

The same happens after an open bracket, or a `then` with nothing after it. **Shift+Enter** always adds a line.

## Write a procedure

A procedure is a function with a name. Once an entry defines it, later entries can call it:

```text
reqq> procedure double(n as int) as int
      	return n * 2
      end
reqq> double(21)
42
```

To change it, define it again. A procedure has variables of its own; to use the session's, it names them after
[`expose`](../../language/expose.md).

## Look at a .NET object

Reqq's values are .NET objects, with their properties and methods. A date, for one:

At a console, a list of what can complete a word opens as you type it, and typing a dot lists the members of what is before it.
**Tab** picks the marked one. **Enter** runs the entry, whether the list is open or not.

```text
reqq> day = DateTime(2026, 7, 4)
reqq> day.DayOfWeek
Saturday
reqq> day.AddDays(30).ToString("yyyy-MM-dd")
2026-08-03
```

So is a string:

```text
reqq> name = "Ada Lovelace"
reqq> name.Length
12
reqq> name.ToUpper()
ADA LOVELACE
```

You don't have to know the members by heart: the list after the dot has them. **Up** and **Down** move in it, and then **Enter** picks one too.
**Esc** closes the list, and **Ctrl+Space** opens it again. If you would rather have it only when you ask, and after a dot, type `#complete off`. For a list that waits until you
pause, type `#complete on 400ms`. The next session remembers either.

Nor what a method takes: after the `(` you see its parameters, with the one underlined that you are typing. `DateTime(` can be called in several ways, so **Up** and
**Down** go through them, and **Esc** closes the help.

## When an entry is wrong

The error names the place in your entry, and an ID. An entry with a mistake like this one runs nothing, and your variables are as
they were:

```text
reqq> totl + 1
(1,1): error RQ0100: 'totl' has not been declared or assigned before this.
reqq> total
10
```

Press **Up** to bring the entry back, fix it and run it again. **Ctrl+C** clears what you are typing, and stops a loop that runs
too long. The [keys for editing](../../repl/README.md#editing) are all listed in the reference.

## The commands that start with `#`

A few lines are orders to the REPL itself, not Reqq. Start with `#help`, which lists them:

```text
reqq> #help
Type Reqq: an entry runs when it is whole, and an expression says its value.
  #allow <type> …   grant .NET types or namespaces by their full names, or a library (.dll) by
                    its path, as --allow does
  #address <name>   add an address environment, as --address does
  #cd <folder>      go to a folder, for what comes after; '#cd' alone says where you are
  #load <path>      run a script in the session; its variables and procedures stay
  #register         run .reqq files by their name, on Windows; #unregister takes it back
  #help             this list
  !<command>        run a command in the system's shell, once '#address shell' allows it
  exit              end the REPL
```

Below that it lists the keys.

The one you will need soon is `#allow`. Text, numbers, dates and collections are free to use. Files, programs and the network are
yours to give, and each thing you give is a *grant*. An entry that needs one says which line to type:

```text
reqq> File.Exists("tools.reqq")
(1,1): error RQ0133: 'System.IO.File' is not granted to this script; the host decides which .NET types a script may use.
reqq: to grant what the entry needs, type #allow System.IO.File
reqq> #allow System.IO.File
reqq> File.Exists("tools.reqq")
False
```

It is `False` as there is no such file yet: the next section makes it. To run programs, type `#address shell` instead. Then a line such as
`!git status` goes to [your system's shell](../../repl/README.md#commands-for-your-shell).

The grant lasts until you leave. (A script file is different: there `reqq` asks, and `a` settles it for that script.) If you want
no grants at all, start the REPL [without the sandbox](../../language/command.md#no-sandbox); then it can do anything you can.

## Load a script

`#load` runs a script file in the session, and keeps its variables, constants and procedures. Save this as `tools.reqq` in the
folder where you started `reqq`:

```rexx
-- A constant and a procedure to load into a session.
constant greeting = "Ahoy"

procedure greet(name as string) as string
	return greeting || ", " || name || "!"
end
```

Then load it and use what it has:

```text
reqq> #load tools.reqq
reqq> greet("Ada")
Ahoy, Ada!
reqq> greeting
Ahoy
```

Loading a script needs no grant, but what the script uses may: then `reqq` names the `#allow` to type first. After you edit the file, `#load` it again.

## Leave

```text
reqq> exit
```

**Ctrl+Z** on Windows, or **Ctrl+D**, at an empty prompt does the same. Your earlier entries are kept, so **Up** finds them next
time.

## What next

- [The REPL](../../repl/README.md) has every key, every `#` command and how entries differ from a script.
- [Run scripts by name, by double-click and in the preview pane](run-scripts.md) once you have saved some.
- [A tour of the language](tour.md).
