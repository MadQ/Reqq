# Get data from a web API

This tutorial builds a script that asks GitHub for the latest release of each project you name: an HTTP request, JSON to read,
several requests at the same time, and errors that say what went wrong.

The finished script is [`samples/releases.reqq`](../../../samples/releases.reqq). This is a real run of it, at the time this
page was written:

```text
> reqq releases.reqq PowerShell/PowerShell cli/cli no-such-owner-zz/nothing
PowerShell/PowerShell    v7.7.1  2026-12-08
cli/cli                  v2.108.0  2026-12-16
no-such-owner-zz/nothing no such project, or it has no releases
```

You need [the `reqq` command](../start/first-script.md) and, for the steps that ask GitHub, a connection to the internet. No
GitHub account is needed, but without one GitHub answers 60 requests an hour from one internet address, and each project is one
request.

A script reaches the network only with a *grant*, your yes to a .NET type or namespace. At a console `reqq` asks for what the
script's `use` names: press `a`, and it doesn't ask about that again.

> [!TIP]
> **Too strict for you? Turn it off.**
>
> `reqq --dangerously-grant-all` runs a script with no questions, and `reqq --footgun-mode on` does so for every run.
> Either way the script can do anything you can. See [No sandbox](../../language/command.md#no-sandbox).

Save each step as `step.reqq` and run it as the text says.

## Read the project names

The words after the script's path are in `args`. The script refuses to run without a name, or with one that isn't an owner and a
project with a `/` between them, because the name becomes part of a web address.

Run this as `reqq step.reqq PowerShell/PowerShell cli/cli`:

<!--
-- argument: PowerShell/PowerShell
-- argument: cli/cli
-->
```rexx
if args.Length = 0 or not args.All(lam name to Regex.IsMatch(name, "^[\\w-]+/(?!\\.+$)[\\w.-]+$")) then do
	warn "usage: releases owner/project [owner/project …]"
	exit 2
end

width = args.Max(.Length)
do project over args
	say project.PadRight(width) "(not asked yet)"
end
```

```output
PowerShell/PowerShell (not asked yet)
cli/cli               (not asked yet)
```

- `args.All` is true when every name passes the test. [`lam name to …`](../../language/lambdas.md) is a small function without
	a name, and `Regex.IsMatch` tests a text against a regular expression. It refuses a project of dots alone, as `..` would change
	the address.
- `warn` writes to the error output, and `exit 2` ends the script with that exit code.
- `args.Max(.Length)` is the length of the longest name. `PadRight` fills each name to it, so the answers line up.

## Read the JSON

GitHub answers in JSON. Before asking it, try the reading part on a text in the script, shaped like a small part of GitHub's
answer. `JsonDocument` is .NET's reader, and `use` names what the script needs:

<!--
-- grant: System.Text.Json.JsonDocument,System.Text.Json System.Text.Json
-->
```rexx
use System.Text.Json

json = """
	{
		"tag_name": "v2.1.0",
		"published_at": "2026-03-04T17:20:00Z"
	}
	"""
do using document = JsonDocument.Parse(json)
	release = document.RootElement
	day = release.GetProperty("published_at").GetDateTime()
	say $"{release.GetProperty("tag_name").GetString()}  {day:yyyy-MM-dd}"
end
```

```output
v2.1.0  2026-03-04
```

- Three quotes start a [raw string](../../language/strings.md#raw-strings), which holds quotes and line breaks as they are.
- `do using` releases the document when the block ends.
- `GetProperty` finds a value by its name. `GetString` and `GetDateTime` read it as what it is. A name that isn't there is an
	error, a `KeyNotFoundException`.
- In `$"…"`, `{day:yyyy-MM-dd}` writes the date as year, month and day. The time in the JSON is UTC, so the day is too. The year is
	that of your machine's culture, such as 2569 on one set to Thai; [`#culture invariant`](../../language/source.md#directives) as
	the script's first line makes it 2026 everywhere, and the finished script has it.

## Ask GitHub

`HttpClient` is .NET's way to make web requests. Its `GetStringAsync` gives a *task*, the promise of a text that is still on its
way, and [`await`](../../language/expressions.md#await) waits for it. GitHub refuses a request that doesn't say who it is from,
so the script sends a `User-Agent` header.

This is a real run of a small script that asks for one project. It isn't the next step of the whole script, but shows the request
and the reading together:

```text
> type ask.reqq
use System.Net.Http, System.Net.Http.Headers.HttpRequestHeaders, System.Text.Json

do using client = HttpClient()
	client.DefaultRequestHeaders.Add("User-Agent", "reqq-releases")
	json = await client.GetStringAsync("https://api.github.com/repos/cli/cli/releases/latest")
	do using document = JsonDocument.Parse(json)
		release = document.RootElement
		say release.GetProperty("tag_name").GetString()
		say release.GetProperty("html_url").GetString()
	end
end
> reqq ask.reqq
v2.108.0
https://github.com/cli/cli/releases/tag/v2.108.0
```

The `use` line names `HttpRequestHeaders` too, the type of `client.DefaultRequestHeaders`. It is in another namespace,
`System.Net.Http.Headers`, so `System.Net.Http` alone doesn't cover it.

## Ask for all of them at once

Asking one project after another takes as long as all the answers together. It is quicker to send every request first, and then
read the answers.

An [`async procedure`](../../language/procedures.md#async-procedure) gives a task when it is called. It runs until it has to
wait, then its caller goes on. This step stands in for the request with `Task.Delay`, which waits a number of milliseconds:

<!--
-- grant: System.Threading.Tasks.Task
-->
```rexx
use System.Threading.Tasks.Task

names = ["alpha", "beta", "gamma"]
answers = names.Select(lam name to ask(name)).ToArray() -- asks for them all now
do (name, answer) over names.Zip(answers)
	say name || ":" await answer
end

async procedure ask(name as string) as string
	say "asking about" name
	await Task.Delay(name.Length * 20)
	return "answered"
end ask
```

```output
asking about alpha
asking about beta
asking about gamma
alpha: answered
beta: answered
gamma: answered
```

All three were asked before the first answer was written. `Zip` pairs each name with its task, so the answers come out in the
order of the names, whichever arrives first.

The `.ToArray()` matters. `Select` is lazy: it calls `ask` for a name only when something reaches that item. Without
`.ToArray()`, the loop would reach the first item, start its request and wait for it, and only then start the second:

<!--
-- grant: System.Threading.Tasks.Task
-->
```rexx
use System.Threading.Tasks.Task

names = ["alpha", "beta", "gamma"]
answers = names.Select(lam name to ask(name)) -- asks only when the loop gets there
do (name, answer) over names.Zip(answers)
	say name || ":" await answer
end

async procedure ask(name as string) as string
	say "asking about" name
	await Task.Delay(name.Length * 20)
	return "answered"
end ask
```

```output
asking about alpha
alpha: answered
asking about beta
beta: answered
asking about gamma
gamma: answered
```

`.ToArray()` works through the whole list at once, so every request is on its way before the loop starts.

## Say what went wrong

A project may not exist, or GitHub may refuse or not answer. One such project shouldn't stop the others. So the procedure catches
the errors it expects and returns two texts, the release and the problem, one of them empty.

A request that GitHub turns down raises an `HttpRequestException`, whose `StatusCode` says why. This step raises one itself, so
that it needs no network:

<!--
-- grant: System.Net.Http.HttpRequestException,System.Net.Http System.Net.Http System.Net.HttpStatusCode,System.Net.Primitives
-->
```rexx
use System.Net.Http, System.Net.HttpStatusCode

failures = 0
do project over ["me/tool", "me/gone", "me/busy"]
	(release, problem) = await latest(project)
	if problem <> "" then failures += 1
	say project release || problem
end
say failures "failed"

async procedure latest(project as string) as (release as string, problem as string)
	try
		if project = "me/gone" then raise HttpRequestException("Not found.", null, HttpStatusCode.NotFound)
		if project = "me/busy" then raise HttpRequestException("The server is busy.")
	catch e as HttpRequestException
		if e.StatusCode = HttpStatusCode.NotFound then return ("", "no such project, or it has no releases")
		return ("", e.Message)
	end
	return ("v2.1.0", "")
end latest
```

```output
me/tool v2.1.0
me/gone no such project, or it has no releases
me/busy The server is busy.
2 failed
```

- `(release, problem) = …` takes the two parts of the [tuple](../../language/tuples.md) that the procedure returns.
- `release || problem` writes whichever isn't empty.
- [`try … catch`](../../language/try.md) takes the errors of the type named after `as`. Others still end the script, so a mistake
	in the script isn't hidden as "no answer".

The finished script also catches `TaskCanceledException`, which is what `HttpClient` raises when an answer takes longer than its
`Timeout`.

## Put it together

The finished script makes one `HttpClient` for all requests, gives each 20 seconds, starts them all and then reads the answers:

<!-- from: samples/releases.reqq -->
```rexx
failures = 0
do using client = HttpClient()
	client.Timeout = TimeSpan.FromSeconds(20)
	client.DefaultRequestHeaders.Add("User-Agent", "reqq-releases") -- GitHub refuses a question from nobody
	width = args.Max(.Length)
	answers = args.Select(lam project to latest(client, project)).ToArray() -- asks for them all now, not one by one below
	do (project, answer) over args.Zip(answers)
		(release, problem) = await answer
		if problem <> "" then failures += 1
		say project.PadRight(width) release || problem
	end
end
if failures > 0 then exit 1
```

GitHub's *latest* release leaves out drafts and pre-releases, so a project that has only those counts as having none.

Every `await` is inside the `do using`, so the client isn't released while a request still needs it. The script counts the
projects it couldn't answer and ends with `exit 1` when there were any, so that whatever ran it can tell.

The procedure asks, catches, and reads the JSON:

<!-- from: samples/releases.reqq -->
```rexx
-- The release's name and day, or what went wrong.
async procedure latest(client as HttpClient, project as string) as (release as string, problem as string)
	try
		json = await client.GetStringAsync($"{Api}/repos/{project}/releases/latest")
	catch e as HttpRequestException
		if e.StatusCode = HttpStatusCode.NotFound then return ("", "no such project, or it has no releases")
		return ("", e.Message)
	catch e as TaskCanceledException
		return ("", "no answer in time")
	end
	do using document = JsonDocument.Parse(json)
		release = document.RootElement
		day = release.GetProperty("published_at").GetDateTime()
		return ($"{release.GetProperty("tag_name").GetString()}  {day:yyyy-MM-dd}", "")
	end
end latest
```

`constant Api` holds the address in one place. In `$"{Api}/repos/{project}/releases/latest"`, the values of `Api` and `project`
go where the braces are.

## The whole script

<!-- from: samples/releases.reqq -->
```rexx
-- releases: the latest release of projects on GitHub.
--
--   releases owner/project [owner/project …]
--
--   reqq releases.reqq PowerShell/PowerShell cli/cli
--
-- It asks GitHub's web API for all of them at the same time. No account is needed, but without one GitHub answers 60
-- questions an hour. The exit code is 1 when one could not be answered, and 2 for a wrong command line.

#culture invariant

use System.Net.Http, System.Net.Http.Headers.HttpRequestHeaders, System.Net.HttpStatusCode
use System.Text.Json, System.Threading.Tasks.TaskCanceledException

constant Api = "https://api.github.com"

if args.Length = 0 or not args.All(lam name to Regex.IsMatch(name, "^[\\w-]+/(?!\\.+$)[\\w.-]+$")) then do
	warn "usage: releases owner/project [owner/project …]"
	exit 2
end

failures = 0
do using client = HttpClient()
	client.Timeout = TimeSpan.FromSeconds(20)
	client.DefaultRequestHeaders.Add("User-Agent", "reqq-releases") -- GitHub refuses a question from nobody
	width = args.Max(.Length)
	answers = args.Select(lam project to latest(client, project)).ToArray() -- asks for them all now, not one by one below
	do (project, answer) over args.Zip(answers)
		(release, problem) = await answer
		if problem <> "" then failures += 1
		say project.PadRight(width) release || problem
	end
end
if failures > 0 then exit 1

-- The release's name and day, or what went wrong.
async procedure latest(client as HttpClient, project as string) as (release as string, problem as string)
	try
		json = await client.GetStringAsync($"{Api}/repos/{project}/releases/latest")
	catch e as HttpRequestException
		if e.StatusCode = HttpStatusCode.NotFound then return ("", "no such project, or it has no releases")
		return ("", e.Message)
	catch e as TaskCanceledException
		return ("", "no answer in time")
	end
	do using document = JsonDocument.Parse(json)
		release = document.RootElement
		day = release.GetProperty("published_at").GetDateTime()
		return ($"{release.GetProperty("tag_name").GetString()}  {day:yyyy-MM-dd}", "")
	end
end latest
```

Save it as `releases.reqq` and run `reqq releases.reqq PowerShell/PowerShell cli/cli`. Where `reqq` has no console to ask at, as
in a scheduled task, give the grants as options. In PowerShell:

```powershell
reqq --allow "System.Net.Http, System.Net.Http" --allow "System.Net.Http.Headers.HttpRequestHeaders, System.Net.Http" `
	--allow "System.Net.HttpStatusCode, System.Net.Primitives" --allow "System.Text.Json, System.Text.Json" `
	--allow System.Threading.Tasks.TaskCanceledException releases.reqq PowerShell/PowerShell cli/cli
```

## Make it your own

**Another field.** Read any other value of the answer with `release.GetProperty`, such as `"html_url"`, the release's web page,
and add it to the text that `latest` returns.

**Another API.** Change `Api`, the path in `GetStringAsync`, and the names given to `GetProperty`. Change the pattern that checks
the names to match what the new address takes.

**Fewer requests at once.** The script sends one for every name you give. For a long list, keep only a few on their way, as
[Run programs at the same time](programs-at-once.md) does with a queue.
