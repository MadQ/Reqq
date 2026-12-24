# Read and change a JSON file

This tutorial builds a script that shows the values of a JSON file, such as an application's `appsettings.json`, and changes
one of them. You give a value by its path, such as `Logging.LogLevel.Default`. It assumes
[Install it, and run a first script](../start/first-script.md).

The finished script is [`samples/settings.reqq`](../../../samples/settings.reqq). This is a real run of it in PowerShell, on a
small `appsettings.json`:

```text
> reqq settings.reqq appsettings.json
Logging.LogLevel.Default = Information
AllowedHosts = *
Endpoints.0.Url = http://localhost:5000
> reqq settings.reqq appsettings.json Logging.LogLevel.Default
Information
> reqq settings.reqq appsettings.json Logging.LogLevel.Default Warning
Logging.LogLevel.Default was Information and is Warning
> reqq settings.reqq appsettings.json Kestrel.Port 8080
Kestrel.Port was nothing and is 8080
```

The file it started from:

```json
{
  "Logging": { "LogLevel": { "Default": "Information" } },
  "AllowedHosts": "*",
  "Endpoints": [ { "Url": "http://localhost:5000" } ]
}
```

## Grants

The script reads and writes a file and uses .NET's JSON types. A script may not do either by default, so `reqq` asks before it
runs. Press `a` and it does not ask about that again. You can also [turn the sandbox off](../../language/command.md#no-sandbox).
Where there is no console to ask at, `reqq` prints the `--allow` options to use, and
[the samples' README](../../../samples/README.md#settings) has them ready.

Save each program below as a `.reqq` file and run it with `reqq`, with the arguments the step names.

## Read a value

.NET reads JSON with `JsonNode.Parse`, which gives a tree. An object's values are reached by name and an array's by place,
counted from 0.

<!--
-- grant: System.Text.Json.Nodes.JsonNode,System.Text.Json System.Text.Json.Nodes
-->
```rexx
use System.Text.Json.Nodes

json = """
	{
		"name": "shop",
		"port": 8080,
		"servers": [ { "host": "alpha" }, { "host": "beta" } ]
	}
	"""
root = JsonNode.Parse(json)
say root["name"]
say root["servers"][1]["host"]
say root["colour"] is null
say root["port"].GetValue of int() + 1
```

```output
shop
beta
True
8081
```

- [`use`](../../language/use.md) names the .NET namespace the script needs.
- The text between `"""` is a [raw string](../../language/strings.md#raw-strings), so the quotes inside it need no escape.
- A name that isn't there reads as [null](../../language/null.md), so `is null` finds it. Names are case-sensitive.
- A value of the tree is a `JsonNode`, not a text or a number. `say` writes it. To calculate with it, get the number out with
	`GetValue of int()`. To compare it with a text, make a text of it first: `$"{root["name"]}" = "shop"`.

## Follow a path

A path such as `servers.0.host` is a list of steps. `Split('.')` cuts it, and each step goes one level down. Run this one as
`reqq step.reqq servers.0.host`.

<!--
-- grant: System.Text.Json.Nodes.JsonNode,System.Text.Json System.Text.Json.Nodes
-- argument: servers.0.host
-->
```rexx
use System.Text.Json.Nodes

root = JsonNode.Parse("""{ "logging": { "level": "info" }, "servers": [ { "host": "alpha" } ] }""")

node = root
do step over args[0].Split('.')
	if not has(node, step) then do
		warn "there is no" args[0]
		exit 1
	end
	node = child(node, step)
end
say node

-- Whether a node has something at a step: a name in an object, or a place in an array.
procedure has(node as JsonNode?, step as string) as bool
	if node is JsonObject then return node.AsObject().ContainsKey(step)
	if node is JsonArray then return int.TryParse(step, out at) and at >= 0 and at < node.AsArray().Count
	return false
end has

procedure child(node as JsonNode?, step as string) as JsonNode?
	if node is JsonObject then return node[step]
	return node[int.Parse(step)]
end child
```

```output
alpha
```

- [`args`](../../language/parsing.md#args) holds the script's arguments. `args[0]` is the first.
- `has` asks whether a step leads anywhere. An object has its names. An array has the places from 0 up to its count, and
	`int.TryParse` refuses a step that is no number. Reading past the end of an array would be an error.
- `child` takes the step, once `has` said it is there.
- `JsonNode?` means a node or null. A JSON file may hold `null`.
- [`warn`](../../language/instructions.md#warn) writes to the error output, and `exit 1` tells whatever ran the script that it
	failed.

Try `servers.1.host`: the script says `there is no servers.1.host`.

## List every value

With no path, the script shows everything. A [procedure](../../language/procedures.md) that calls itself walks the tree: an
object or an array passes each of its values back to it, with a longer path. Anything else is written.

<!--
-- grant: System.Text.Json.Nodes.JsonNode,System.Text.Json System.Text.Json.Nodes
-- grant: System.Text.Json.JsonValueKind,System.Text.Json
-->
```rexx
use System.Text.Json.Nodes, System.Text.Json.JsonValueKind

root = JsonNode.Parse("""{ "name": "shop", "tags": [], "servers": [ { "host": "alpha", "note": null } ] }""")
list(root, "")

procedure list(node as JsonNode?, path as string)
	select
		when node is JsonObject and node.AsObject().Count > 0 then do (name, value) over node.AsObject()
			list(value, join(path, name))
		end
		when node is JsonArray and node.AsArray().Count > 0 then do i = 0 to node.AsArray().Count - 1
			list(node[i], join(path, $"{i}"))
		end
		otherwise say path "=" text(node)
	end
end list

procedure join(path as string, step as string) as string
	if path = "" then return step
	return $"{path}.{step}"
end join

procedure text(node as JsonNode?) as string
	if node is null then return "null"
	if node.GetValueKind() = JsonValueKind.String then return $"{node}"
	return node.ToJsonString()
end text
```

```output
name = shop
tags = []
servers.0.host = alpha
servers.0.note = null
```

- `do (name, value) over node.AsObject()` takes each name of an object with its value.
- An empty object or array has nothing to walk into, so it is written as a value, `tags = []`.
- `text` writes a text without its quotes, and everything else as JSON. A null node has no methods, so it is checked first.

## Change a value

Now the script takes a path and a value. It goes to what *holds* the last step, then sets that step. Run this one as
`reqq step.reqq logging.file.size 500`. It only prints the result, and writes no file.

<!--
-- grant: System.Text.Json.Nodes.JsonNode,System.Text.Json System.Text.Json.Nodes
-- grant: System.Text.Json.JsonValueKind,System.Text.Json
-- grant: System.Text.Json.JsonException,System.Text.Json
-- argument: logging.file.size
-- argument: 500
-->
```rexx
use System.Text.Json.JsonException, System.Text.Json.JsonValueKind, System.Text.Json.Nodes

root = JsonNode.Parse("""{ "name": "shop", "logging": { "level": "info" } }""")

steps = args[0].Split('.')
holder = root
do step over steps.SkipLast(1)
	if holder is JsonObject and not has(holder, step) then holder[step] = JsonObject()
	if not has(holder, step) then refuse(step)
	holder = child(holder, step)
end
last = steps[steps.Length - 1]
old = "nothing"
if has(holder, last) then old = text(child(holder, last))
new = read(args[1])
select
	when holder is JsonObject then holder[last] = new
	when has(holder, last) then holder[int.Parse(last)] = new
	otherwise refuse(last)
end

say root.ToJsonString()
say args[0] "was" old "and is" text(new)

-- Whether a node has something at a step: a name in an object, or a place in an array.
procedure has(node as JsonNode?, step as string) as bool
	if node is JsonObject then return node.AsObject().ContainsKey(step)
	if node is JsonArray then return int.TryParse(step, out at) and at >= 0 and at < node.AsArray().Count
	return false
end has

procedure child(node as JsonNode?, step as string) as JsonNode?
	if node is JsonObject then return node[step]
	return node[int.Parse(step)]
end child

procedure text(node as JsonNode?) as string
	if node is null then return "null"
	if node.GetValueKind() = JsonValueKind.String then return $"{node}"
	return node.ToJsonString()
end text

procedure read(value as string) as JsonNode?
	try
		return JsonNode.Parse(value)
	catch e as JsonException
		return JsonValue.Create(value)
	end
end read

procedure refuse(step as string)
	warn $"'{step}' cannot be set: what is there holds no names, or no such place"
	exit 1
end refuse
```

```output
{"name":"shop","logging":{"level":"info","file":{"size":500}}}
logging.file.size was nothing and is 500
```

- Objects on the way that aren't there are made: `file` is new. A value that is there is not thrown away to make room, so
	`name.first` is refused.
- In an array, only a place that exists can be set. Setting a name that holds an object or an array replaces all of it.
- `read` decides what the value is. If it reads as JSON, it is that: `500`, `true`, `null`, `[1, 2]`. If not, it is a text.
	[`catch e as JsonException`](../../language/try.md) is the second case.
- To store the text `8080`, not the number, give it its JSON quotes. In PowerShell 7, type `'"8080"'`. Windows PowerShell 5.1
	drops those quotes, and the number is stored: type `'\"8080\"'` there.
- `ToJsonString` gives the tree as JSON, on one line.

## Save the file safely

The last part reads a real file and writes it back. Reading may fail, and the script says why instead of stopping with an error:

<!-- from: samples/settings.reqq -->
```rexx
strict = JsonDocumentOptions()
strict.AllowDuplicateProperties = false -- a name twice in one object: which one would be meant?
try
	root = JsonNode.Parse(File.ReadAllText(file), null, strict)
catch e as JsonException
	warn file "is not JSON:" e.Message
	exit 1
catch e when e is IOException or UnauthorizedAccessException
	warn e.Message
	exit 1
end
```

- `catch e when e is IOException or UnauthorizedAccessException` takes either of two errors: the file isn't there, is in use,
	or may not be read.
- A file with comments is not JSON to `JsonNode.Parse`, so the script refuses it. Writing it back would lose the comments.

Writing needs more care. `File.WriteAllText` on the file itself would empty it first and then fill it. If the disk is full or
the script is stopped in between, half a file is left, and the application that reads it won't start.

So the script writes **beside the file, then replaces it**. The new text goes to a file with a name of its own:
`appsettings.json.`, some letters and digits, and `.new`. Only when all of it is written does `File.Replace` put it in the place
of the old file:

<!-- from: samples/settings.reqq -->
```rexx
-- The new text goes to a file beside it first, so that a full disk leaves the old one whole.
options = JsonSerializerOptions()
options.WriteIndented = true
options.NewLine = "\n"
options.Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping -- 'é' stays 'é'
beside = $"{file}.{Guid.NewGuid():N}.new" -- a name that no other file has
try
	File.WriteAllText(beside, root.ToJsonString(options) || "\n")
	File.Replace(beside, file, null) -- on Windows, keeps who may read and change the file
catch e when e is IOException or UnauthorizedAccessException
	warn e.Message
	if File.Exists(beside) then File.Delete(beside)
	exit 1
end
say args[1] "was" old "and is" text(new)
```

- The whole file is written anew, so its layout may change: `WriteIndented` puts each value on a line of its own, and `NewLine`
	ends the lines as on Linux, on Windows too.
- Without `Encoder`, .NET writes `é` as `\u00E9`. The `Unsafe` in its name is about JSON put into a web page, not into a file.
- Until the `Replace`, the old file has not been touched. A write that fails leaves it as it was.
- `File.Replace` swaps a whole file in. On Windows, the file keeps the permissions it had. **On Linux and macOS it does not**: it
	gets those of a new file, so one that only you could read, such as a file with passwords, may become readable by others. Set
	them again with `chmod`. A symbolic link is replaced by a file there; on Windows the script refuses to change one.
- `Guid.NewGuid()` gives a value that nothing else has, so the script never writes over another file of yours. If
	the script is stopped before the `Replace`, that `.new` file stays, and you can delete it.
- The third argument, `null`, means that no copy of the old file is kept.

Here, on Windows, the file is read-only, so the replacement fails:

```text
> reqq settings.reqq appsettings.json AllowedHosts localhost
Access to the path is denied.
```

`appsettings.json` is unchanged, and the file with the new text is gone too.

## The whole script

<!-- from: samples/settings.reqq -->
```rexx
-- settings: reads and changes the values of a JSON file.
--
--   settings file               every value, each with its path
--   settings file path          the value at a path, such as logging.level or servers.0.name
--   settings file path value    changes it, or adds it
--
-- A value that reads as JSON is taken as that: 8080, true, null, [1, 2] or "8080" with its quotes.
-- Anything else is a text. The file is written anew, indented, so its layout may change, and a file
-- with comments is refused, as they would be lost, and so is one with a name twice in an object.
--
-- The exit code is 1 when the file or the path isn't there or doesn't fit, and 2 for a wrong command line.

use System.IO.File, System.IO.IOException, System.UnauthorizedAccessException
use System.Text.Json, System.Text.Json.Nodes, System.Text.Encodings.Web.JavaScriptEncoder

if args.Length < 1 or args.Length > 3 then do
	warn "usage: settings file [path [value]]"
	exit 2
end
file = args[0]

strict = JsonDocumentOptions()
strict.AllowDuplicateProperties = false -- a name twice in one object: which one would be meant?
try
	root = JsonNode.Parse(File.ReadAllText(file), null, strict)
catch e as JsonException
	warn file "is not JSON:" e.Message
	exit 1
catch e when e is IOException or UnauthorizedAccessException
	warn e.Message
	exit 1
end

if args.Length = 1 then do
	list(root, "")
	exit
end

steps = args[1].Split('.')
if args.Length = 2 then do
	node = root
	do step over steps
		if not has(node, step) then do
			warn "there is no" args[1] "in" file
			exit 1
		end
		node = child(node, step)
	end
	say text(node)
	exit
end

-- Changing a value: go to what holds it, and make the objects on the way that aren't there yet.
holder = root
do step over steps.SkipLast(1)
	if holder is JsonObject and not has(holder, step) then holder[step] = JsonObject()
	if not has(holder, step) then refuse(step)
	holder = child(holder, step)
end
last = steps[steps.Length - 1]
old = "nothing"
if has(holder, last) then old = text(child(holder, last))
new = read(args[2])
select
	when holder is JsonObject then holder[last] = new
	when has(holder, last) then holder[int.Parse(last)] = new
	otherwise refuse(last)
end

-- The new text goes to a file beside it first, so that a full disk leaves the old one whole.
options = JsonSerializerOptions()
options.WriteIndented = true
options.NewLine = "\n"
options.Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping -- 'é' stays 'é'
beside = $"{file}.{Guid.NewGuid():N}.new" -- a name that no other file has
try
	File.WriteAllText(beside, root.ToJsonString(options) || "\n")
	File.Replace(beside, file, null) -- on Windows, keeps who may read and change the file
catch e when e is IOException or UnauthorizedAccessException
	warn e.Message
	if File.Exists(beside) then File.Delete(beside)
	exit 1
end
say args[1] "was" old "and is" text(new)

-- Whether a node has something at a step: a name in an object, or a place in an array.
procedure has(node as JsonNode?, step as string) as bool
	if node is JsonObject then return node.AsObject().ContainsKey(step)
	if node is JsonArray then return int.TryParse(step, out at) and at >= 0 and at < node.AsArray().Count
	return false
end has

procedure child(node as JsonNode?, step as string) as JsonNode?
	if node is JsonObject then return node[step]
	return node[int.Parse(step)]
end child

procedure list(node as JsonNode?, path as string)
	select
		when node is JsonObject and node.AsObject().Count > 0 then do (name, value) over node.AsObject()
			list(value, join(path, name))
		end
		when node is JsonArray and node.AsArray().Count > 0 then do i = 0 to node.AsArray().Count - 1
			list(node[i], join(path, $"{i}"))
		end
		otherwise say path "=" text(node)
	end
end list

procedure join(path as string, step as string) as string
	if path = "" then return step
	return $"{path}.{step}"
end join

procedure text(node as JsonNode?) as string
	if node is null then return "null"
	if node.GetValueKind() = JsonValueKind.String then return $"{node}"
	return node.ToJsonString()
end text

procedure read(value as string) as JsonNode? expose strict
	try
		return JsonNode.Parse(value, null, strict)
	catch e as JsonException
		return JsonValue.Create(value)
	end
end read

procedure refuse(step as string) expose file
	warn $"'{step}' cannot be set in {file}: what is there holds no names, or no such place"
	exit 1
end refuse
```

Besides the steps above:

- The first lines check the number of arguments. A wrong command line exits with 2, a missing file or path with 1.
- The number of arguments decides what happens: one lists the values, two show a value, three change it.
- `expose file` lets `refuse` see the script's variable `file`
	([variables and `expose`](../../language/procedures.md#variables-and-expose)).

> [!WARNING]
> **A name with a dot in it can't be reached.**
>
> The dot separates steps, so `Logging.LogLevel.Microsoft.AspNetCore` looks for `AspNetCore` inside `Microsoft`. The list shows
> such a name, but reading it finds nothing, and setting it leaves the old value and adds an object `Microsoft` beside it. If your
> file has such names, use [another separator](#make-it-your-own).

A file that has the same name twice in one object is refused, as `AllowDuplicateProperties` is off: programs differ in which of
the two they read.

A file it can't use is left alone:

```text
> reqq settings.reqq commented.json port 81
commented.json is not JSON: '/' is invalid after a value. Expected either ',', '}', or ']'. LineNumber: 1 | BytePositionInLine: 2.
```

## Make it your own

- **Keep a copy of the old file.** Give `File.Replace` a name as its third argument, such as `file || ".bak"`, in place of
	`null`.
- **Another separator** for names with dots: change `Split('.')` to `Split('/')`. The listing joins with a dot in `join`, so
	change that too.
- **Always store a text**: use `JsonValue.Create(args[2])` in place of `read(args[2])`.

For more on files, see [Files](../how-to/files.md). For why a script has to ask, see
[The sandbox](../concepts/sandbox.md).
