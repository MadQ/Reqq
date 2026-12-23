# The loop's own read: a checklist

What to look at when reading a branch's diff by hand, in every round. `code-review low` looks for
runtime bugs in the changed code and nothing else; this read covers the rest, the part a
reviewer like Copilot used to catch.

This list is a starting point, not a law. It may be incomplete, out of date or simply wrong for a
given change. The project's own instructions (AGENTS.md, CLAUDE.md, and their *What a review
checks here* section, if there is one) win wherever they disagree. Skip an item that doesn't fit
the change, and say why if it isn't obvious. Most items are "worth a look when…", not rules.

---

## How to judge what you find

These matter more than the items below. They keep a finding worth reading, and they map onto the
loop's classes: B (must not merge like this), W (should fix), S (a suggestion).

- **A warning names a failure.** What breaks, for whom, and the fix. "Maybe confirm X" with no
  failure in sight is a suggestion, or nothing.
- **A missing safeguard is usually a warning.** When validation, a null path, a timeout, error
  handling or a disposal is absent and the failure can really happen here, it is at least a W. If
  it can't happen (the input is always valid, the loop always ends), it's an S at most.
- **Maintainability is a suggestion** (duplicated logic, an API that's easy to misuse, a fragile
  but correct construct), unless you can name a failure this change causes.
- **Read before judging.** A finding that depends on code outside the diff (a caller, a config
  value, a truncated hunk) needs those lines read first. If they can't be read, say what wasn't
  checked rather than guessing.
- **Rate each finding on its own.** A round full of real problems doesn't make the next one less
  real.
- **Each issue once,** at its highest class.
- **Zero findings is a fine result.** Don't add findings, or praise, to look thorough.

---

## What to look at

### The change does what it says

- **Contracts and callers.** When the meaning of a parameter, a flag, a return value or a public
  member changes, look at its callers (`roslyn_find_references` makes this cheap). "No caller
  needs to change" is worth checking, not assuming.
- **Removed safeguards.** Deleted validation, fallbacks, error handling or checks that something
  still needs.
- **Edge cases.** Null, empty, the first and the last element, a value at the edge of its range,
  the input that ends early.
- **Cross-file assumptions.** Something another file relies on that the change quietly altered:
  an order, a format, a default.

### Runtime hygiene

- **Async:** a thread that blocks until a task is done, where it could await it; a file or network
  call that blocks on an async path; a method that returns `void` where its caller needs the `Task`.
- **Exceptions:** an empty or bare `catch` that swallows errors with no trace; a new path that can
  fail with nothing to handle it.
- **Shared state:** a field that several threads can write, a static one above all, with nothing
  that keeps them apart.
- **Resources:** an `IDisposable` never disposed; an event handler subscribed and never removed.
- **Leftovers:** debug output, a `TODO` or `HACK` that doesn't say what it's about.

### Security, the parts that apply

- **Secrets** in any tracked file: config, scripts, tests, tool settings. "Only for dev" doesn't
  make it fine. Placeholders and empty values aren't secrets.
- **Boundaries:** a path that can escape the folder it should stay in, or a permission check
  (a sandbox, a workspace boundary, a grant) removed or loosened.
- **Outside input** parsed with no failure path (`int.Parse` on a file's or a user's text where
  `TryParse` belongs).
- **Personal data:** no real names, emails, or user names inside paths in tests, docs, logs or
  messages. Use clearly made-up values.

### Tests

- **A false green.** Would the test still pass with the fix reverted? For a bug fix, that's worth
  actually checking once: revert the code, run the test, see it fail, put the code back.
- **A missing test for observable behaviour** is a W: the project's instructions usually say
  where it belongs (a conformance case, a unit test).
- **Shared state left behind:** an environment variable, a file, a setting that the next test or
  person would trip on.
- Flakiness, hard-coded data or a loose but sound assertion: suggestions.

### Texts that can go stale

The two findings this list exists for: what the code says about itself, and what the docs say
about the code.

- **Comments and doc comments** near the change that name a type, member, file or setting that no
  longer exists, or describe behaviour the code no longer has.
- **Docs** the change made wrong: the reference, design notes, a diagnostic's page, the README,
  a change log that should have a line and doesn't.
- **Texts an agent or a user reads:** messages, hints, tool descriptions, help text. Does the
  text still match what the code does?
- **Claims** in docs or commit messages that nobody checked ("today X does Y"). Check, or
  narrow the claim to what is known.
- **Dead code:** something the change left unused (`roslyn_find_unused` on the changed files),
  and a suppression (`#pragma warning disable`, `[SuppressMessage]`, `NoWarn`) that's no longer
  needed or doesn't say why.

### Performance

- **Name the cost:** allocation, CPU, I/O, and a rough size. "Might be slow" isn't a finding.
- **The usual suspects:** work repeated inside a loop, a regex built on every call, string
  concatenation in a loop, a substring where a span would do, the same `IEnumerable` enumerated
  more than once.
- **Materializing:** `.ToList()` or `.ToArray()` at the end of a query is worth a question unless
  the result really has to be a list, or is enumerated several times.
- **The allocation-free choice** is worth suggesting when it reads just as well
  (`path.AsSpan().StartsWith(root)`); not when it costs readability.
- **A claim of speed** comes with numbers. If the project has benchmarks, a change made for speed
  shows before and after.

### Project files

- `LangVersion`, `Nullable`, `AllowUnsafeBlocks`, `DefineConstants` or the target framework changed
  on purpose, or by accident?
- A version number reset, a package pinned below what its parent wants, a binary (`.dll`, `.jar`)
  committed to the repo.
- An older API or language feature where a newer one the project already targets fits better:
  worth a suggestion.

---

## Not this list's job

Style and formatting (never restyle someone's code), naming taste, refactoring for its own sake,
and new features. Those are opinions, not findings.
