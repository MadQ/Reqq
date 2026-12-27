# Documentation plan

**Status:** agreed (2026-12-23), the outline and the pilot's four pages included. The pilot and phases 2 to 4 are built (2026-12-23), and the API reference (2026-12-24).

Extensive documentation for Reqq's users, with tutorials for scripts that are useful in real life, written and kept current mostly
by an agent on a cheaper model, and a site to read it on: a tree of pages, sections within a page, an index and a search.

## Agreed

- **The site is made with [Starlight](https://starlight.astro.build),** not DocFX.
- **It is local for now.** The repository is private; hosting it is a decision for later.
- **American spelling,** as the code and .NET have: color, not colour.
- **It is for people who know some scripting.** Short pages help those who come from PowerShell, C#, Rexx, cmd.exe and bash.

## What there is

About 18,000 words: a reference of six pages, a page for the REPL and 194 diagnostic pages, all correct and tested, but written to be complete
rather than to be learned from. `syntax.md` alone has 7,700 words. There is no tutorial, no guide to embedding and no index.

## How it works

**The Markdown in `docs/` stays the source,** readable on GitHub as it is. `site/` has the site's configuration, its
components and a small script that copies the pages in, and takes each page's title from its heading. The copies, `node_modules` and the
built site are gitignored. Building Reqq and its tests doesn't need Node.js; the site does.

**`docs/toc.json` is the tree:** the order of the pages, their short names, and each page's words for the index. A page
that is missing from it, or an entry without a page, fails a test.

A trial on 2026-12-23 (Starlight 0.43, Astro 7.5, today's 202 pages, in a scratch folder) showed:

| Question | Answer |
|---|---|
| Time to build, and size | 10 seconds; 14 MB, and 175 MB of `node_modules` |
| Colors of Reqq code | Work, with the grammar the editors use |
| Hovering over a keyword in a sample | Works, with a small plugin of our own |
| Search without a service | Works, in the built site through a local web server; not tried in the development server |
| Another language's word finds our page | **Not yet:** with `foreach` hidden on the syntax page, three diagnostic pages still came first. Needs the index page below, or a lower rank for diagnostics |
| Links to other `.md` files | Work once the script rewrites them. A check of all but those to the design notes found one that was broken (RQ0174, fixed) |

Starlight calls itself beta and is before 1.0, so its versions are pinned.

### The reader's page

- **Left:** the tree, which opens at the current page, with the diagnostics and design notes closed.
- **Right:** the page's sections, the current one marked as one scrolls.
- **Top:** search, and the theme: light, dark or Parchment, a warm one for long reading (from the owner, 2026-12-23).
- **In a sample:** exact text to copy, its output below it, and a keyword's meaning and link on hover and on keyboard focus.
- **Below:** the pages before and after, and related ones: a diagnostic links to what explains the rule, and that page back to it.
- **The index:** an A to Z of keywords, functions, symbols (`||`, `..`) and other languages' words (`foreach`, `grep`, `$?`).

The design notes are in the tree too, at its end and out of the search, as today's pages link to them.

## Keeping it true

A model that never saw Reqq writes Rexx or C# by habit. What stops that, cheapest first:

1. **Every sample runs,** on every tier, as the reference's do today. The suite takes in `docs/guide/`, `docs/hosting/` and the REPL's page too.
2. **Shown output is compared.** A new rule: a fence ` ```output ` under a sample must be exactly what it writes. Today
	nothing checks what a page says a sample prints. It comes first, as everything after relies on it.
3. **A tutorial's finished script is a file in `samples/`,** with a test, and the page shows that file's text.
4. **Links, anchors, the tree and the index** are checked by a test.
5. **Prose is reviewed** against the code by a stronger model than the one that wrote it. Nothing automatic checks it, so
	this is where the effort goes.

## Who writes

An agent, `.claude/agents/docs-writer.md`, holds the rules: what to trust, and in which order (the code and the conformance cases, then
`docs/language/`, then the design notes, which also describe things never built), the page templates, the tone, and that it changes no code.
When it finds that Reqq and its documentation disagree, it reports that and doesn't choose.

| Work | Model |
|---|---|
| Templates, the outline, hard pages (patterns, numbers, the sandbox, async), and the review of prose | Opus |
| Most pages and tutorials | Sonnet |
| Index words, short descriptions, links between pages, lists of what is missing | Haiku |

- A page goes up a model when it fails its checks twice, or its review finds a wrong statement twice.
- A model writes from a brief: the page's purpose, the sources to read, and what it must not cover. One page or a few related ones at a time.
- **Upkeep is a step of the task loop** in AGENTS.md: a change to the language gives the agent the diff, and it updates the pages the
	change touches, on the same branch. *Rejected:* an agent that goes over the documentation on a schedule, which rewrites what
	is right and costs the most.
- Pages about parts that still change stay short until those settle.

## Outline

Existing text is marked *(have)*, or *(split)* where it is a part of a page today. The rest is new. Tutorials are candidates: each is tried in
Reqq before its page is written, and one that Reqq can't do well yet becomes an issue instead.

1. **Start here** (`guide/start/`)
	- What Reqq is, and when to use something else
	- Install it, and run a first script
	- A tour in ten minutes
	- Try things in the REPL
	- Run scripts by name, by double-click and in the preview pane
	- When something goes wrong: reading a diagnostic, `trace`
2. **Coming from…** (`guide/from/`): the same table of tasks side by side, then what will surprise you
	- PowerShell
	- C#
	- Rexx and ARexx
	- cmd.exe
	- bash
3. **Tutorials** (`guide/tutorials/`), from easy to hard
	- A guessing game: input, loops, conditions (`guess`)
	- Rename many files safely (`rename`)
	- Find the largest files in a folder
	- Find duplicate files
	- What a log says (`logsummary`)
	- From CSV to a report
	- Read and change a JSON file
	- Back up a folder, and delete old backups
	- Get data from a web API
	- Run programs at the same time
	- A tool others can use: arguments, help, exit codes, grants, modules (`fp`)
4. **How do I…** (`guide/how-to/`): short answers, one task each
	- Text: split, join, search and replace, format, encodings
	- Files and folders: read, write, list, paths
	- Programs: run one, capture its output, give it input, check its exit code
	- Collections: filter, sort, group, count
	- Dates, numbers and money
	- Errors: catch, clean up, exit codes
	- Schedule a script; use one from CI
5. **Understand it** (`guide/concepts/`)
	- Clauses, keywords that aren't reserved, and line ends
	- Values and types; when a type is worth writing
	- Null and absence
	- Numbers: why nothing is rounded silently
	- The sandbox and grants
	- .NET from Reqq
	- Async and threads
	- How Reqq runs: the interpreter and compiled code
6. **Reference** (`language/`): one page per subject, all with the same parts (what it is, its form, samples, rules, errors, see also)
	- Text of a script: source and comments, clauses, directives, names, numbers, strings, characters, operators *(split: lexical structure)*
	- Declarations: variables, constants, read-only variables, labels *(split: syntax)*
	- Instructions: `say`, `warn`, `call`, `exit`, `use`, `requires`, `interpret`, `trace` *(split: syntax)*
	- Blocks: `if`, `do`, `select`, `try`, `procedure` *(split: syntax)*
	- Expressions: operators, concatenation, patterns, `is same as`, enum members, types, lambdas, arguments by reference *(split: syntax)*
	- `parse` *(have)*, `address` *(have)*, `expose` *(have)*
	- What .NET brings: conversions and casts, null, arguments and try-calls, events and delegates. *No page of built-in functions:* Reqq has none of its
		own, and *Coming from Rexx* says what .NET has for each of Rexx's
	- The `reqq` command: options, grants, running programs, exit codes *(split: command)*
7. **The REPL** (`repl/`): entries, editing, `#` commands *(have, split)*
8. **Embedding Reqq** (`hosting/`)
	- Run a script from C#
	- Give it values and names; get results back
	- What a script may do: `Allow` and `Deny`
	- Answer its commands: `address` handlers
	- Errors, cancelling, threads
	- A session, for a REPL of your own
	- The API, from its XML comments (`api/`)
9. **Diagnostics** (`diagnostics/`): a page each *(have)*, grouped by subject in the tree
10. **Index** and **Glossary**
11. **Design notes** *(have)*

That is about 50 new pages, and about 40 made by splitting what there is.

## Phases

Each is a branch of its own, with its review, and ends with a look by the owner.

1. **Pilot.** The output check, `docs/toc.json`, the site with every page there is, the agent, and four pages: *Install it, and run a first
	script*, *Coming from bash*, *Rename many files safely*, and `do` split out of the reference. The report has each page's cost in
	tokens, how often it failed its checks, and what the review found wrong, by model. **Go on only if the pages are good and the cost is acceptable.**

	**Its result (2026-12-23).** Each page passed the suite's checks at its first run. The checks don't see prose, and there a review by
	Opus, trying each statement, found this:

	| Page | Model | Tokens | Wrong | Misleading or missing |
	|---|---|---|---|---|
	| First script | Sonnet | 121,000 | 0 | 4 |
	| Coming from bash | Sonnet | 153,000 | 3 | 9 |
	| Rename many files | Sonnet | 151,000 | 4 | 8 |
	| `do` | Haiku | 130,000 | 4 | 10 |
	| Tooltips (68) and index words (231) | Haiku | 198,000 | 1 | – |

	The two reviews took 122,000 and 150,000 tokens, about as much as the pages, and can't be left out: one found that
	`samples/rename.reqq` itself could lose a file (a new name `NUL`), which its own test had missed. The last row was read by the
	main session, not by a reviewer.
2. **Learn it.** The rest of *Start here* and *Coming from…*, and the first five tutorials.

	**Its result (2026-12-23).** 14 pages, written by Sonnet two or three at a time and each reviewed by Opus, which tried what the
	pages say. Haiku was not needed: the writers gave the index words. Tokens, a writer's corrections included:

	| Pages | Written | Reviewed |
	|---|---|---|
	| What Reqq is, the tour | 166,000 | 149,000 |
	| The REPL, running scripts | 152,000 | 167,000 |
	| When something goes wrong, the guessing game | 179,000 | 154,000 |
	| Coming from PowerShell, cmd.exe | 186,000 | 131,000 |
	| Coming from C#, Rexx | 241,000 | 195,000 |
	| Largest files, duplicate files | 239,000 | 132,000 |
	| Read a log, a CSV report | 222,000 | 126,000 |

	The reviews found bugs in more than the pages: `samples/sales.reqq` read `1250.50` as 125,050 on a machine with a decimal comma,
	`samples/duplicates.reqq` would have downloaded files that are only online, and Ctrl+C at a `parse pull` counted as the
	end of the input. **LINQ stays lazy in samples** (the owner, 2026-12-23): `.ToArray()` only where it is needed, with the reason
	behind it, and `.ToList()` only for a `List of T` that is used as one.
3. **Reference.** The splits, four new pages, the index and hovers. Old addresses are updated in the diagnostics and design notes.

	**Its result (2026-12-23).** `syntax.md` and `lexical-structure.md` were split by a script, which moved each sentence and link unchanged, into 21 pages; three
	are new. Sonnet gave them all the template's parts and Opus tried what they say. Tokens, and what the reviews found and corrected:

	| Pages | Written | Reviewed | Wrong | Misleading or missing |
	|---|---|---|---|---|
	| Source text, clauses, numbers, strings | 194,000 | 198,000 | 3 | 17 |
	| Variables, types, collections, tuples, enum members | 210,000 | 221,000 | 4 | 19 |
	| Expressions, patterns, lambdas, instructions, conditions | 235,000 | 205,000 | 10 | 24 |
	| `try`, procedures, `use`, `requires`, `interpret`, `trace` | 194,000 | 278,000 | 4 | 29 |
	| Conversions, null | 167,000 | 164,000 | 9 | 25 |
	| Arguments, delegates and events | 162,000 | 142,000 | 4 | 13 |

	The reviews found bugs in Reqq again, a script that ends the process by its nesting among them.
4. **The rest.** Tutorials, how-to, concepts, embedding. **Built 2026-12-23,** 27 pages of 41,000 words, with four new samples for
	the tutorials and `samples/Embed`, whose C# the tests run and compare with the pages on embedding.

	| Pages | Written, tokens | Reviewed, tokens | Wrong | Misleading or missing |
	|---|---|---|---|---|
	| Tutorials (6) | 488,000 | 288,000 | 6 | 33 |
	| How-to (7) | 587,000 | 449,000 | 9 | 31 |
	| Concepts (8; five of them by Opus) | 421,000 | 492,000 | 17 | 31 |
	| Embedding (6) | 404,000 | 392,000 | 6 | 25 |

	Opus wrote the pages with the most that was wrong: they make the broadest statements. The worst ones promised more
	safety than there is. The reviews also found that a sample could delete another folder's backups, and that operators of a
	type ran without its grant (both fixed), and more that is in [#32](https://github.com/MadQ/Reqq/issues/32),
	[#33](https://github.com/MadQ/Reqq/issues/33) and [#34](https://github.com/MadQ/Reqq/issues/34).
5. **Upkeep.** The step in AGENTS.md, from the pilot on for the pages that exist.

## Open questions

- Does the search put a guide's page above the diagnostics, for a word like `foreach`? **Yes, answered by the pilot**, with the
	index words on each page, less weight for a diagnostic's text and title, and no penalty for a long page.
- The API reference: DocFX's output linked from the site, or pages made from the XML file by our own script? **Our own** (*agreed and
	built 2026-12-24*), so it has the site's look, search and links. A test makes the pages, `docs/api/`, one for each public type of
	`Reqq.Hosting` and for the two exceptions a host catches. They are in Git, so GitHub shows them and the link tests cover them, and
	the test fails when a comment changes and its page doesn't. A public comment can't name what is internal: that fails too.
- Running a sample in the page needs Reqq in the browser: an idea for much later.
- 2026-12-26: the site can be published on GitHub Pages, by a workflow started by hand ([`site.yml`](../../.github/workflows/site.yml)). It is to be public with the repository, at `madq.github.io/Reqq` until
	it has a domain of its own. An error's ID will link to it then, instead of to the file on GitHub, so that files can be moved: what was published keeps the address it was built with.
