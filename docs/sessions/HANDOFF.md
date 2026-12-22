# Session handoff

**2026-12-22 15:27 EST (Eastern Standard Time)**

## Summary

**No GitHub issue is open.** #26 (tuples), #27 (arrays and array literals), #28 (`address capture`), #29 (`async` nested procedures) and #30 (enum members without the enum's name) are built, merged into
`dev`, pushed and closed, after #18 to #25 earlier. The last code change on `dev` is `8121d75`; only
AGENTS.md, `.gitignore` and this file changed since. No local task branch is left. All 2,320 tests passed on the code that was merged (`d88aa56`).

This file is in the repository since 2026-12-22, so that work can go on from another machine: see
*Starting on another machine*.

| Merge | What |
|---|---|
| `a1a211c` | #26: element names and `dynamic` on type arguments, array elements and nullable tuples; nullable tuples convert and compare |
| `0b1eaaa` | #27: `[..xs, 4]`, `["a": 1]`, `array 2d of int`, `[d, 1]` of `dynamic`, builders that take only a span |
| `566b4d3` | #28: `(code, output) = address capture "git status"`; a handler's tuple names and `dynamic` reach the script |
| `83b8fd6` | #29: `async procedure` inside a procedure; a waiting call holds no thread on the IL tier |
| `8121d75` | #30: `day as DayOfWeek = Monday`, `Split(",", RemoveEmptyEntries or TrimEntries)`, `if day = Friday` |

What comes next is the owner's choice: see *Next*.

## Starting on another machine

The repository has the code, the design notes, AGENTS.md and the `roslynmcp` skill. It does not have
these, which the way of working relies on and which live in the user's own setup:

- **The `cr-loop` skill** (`~/.claude/skills/cr-loop/`: `SKILL.md` and `references/`). AGENTS.md
  requires its review loop before every merge. Copy it over, or, where it is missing, run
  `code-review` on the branch against `dev`, fix, and review the fixes.
- **MadQ.RoslynMcp**, the server behind the `roslyn_*` tools, and its `madq-roslynmcp` command, which
  `.github/hooks/roslynmcp.json` runs.
- **The owner's global rules** (`~/.claude/rules/`), among them where tool friction is logged.
- **The .NET SDK** 11.0.100 or a later feature band (`global.json`), and `gh` signed in to an account
  that can reach the private repository.

The review ledgers stay behind too, but no loop is in progress, so nothing depends on them.

First: `git pull --ff-only` on `dev`, `roslyn_build_project`, then
`dotnet test --solution Reqq.slnx --no-build` (about a minute).

## Decisions made (language design §4; #28: §8 and §12)

- **#26, Breaking:** the elements of a `List of dynamic` or an `array of dynamic` are `dynamic`,
  where they were `object`.
- **#27, the spread is C#'s `..`:** the owner's exception to "words over symbols", **to be
  investigated further later**. It is the open question in §16; `over`, `all` and `each` were the
  words considered.
- **#27, dictionary literals:** keys are expressions (`[name: 1]` uses the variable `name`), and the
  last entry of a key wins. `[..a, ..b]` with no `key: value` is an array of pairs unless a
  dictionary type is declared. A `dynamic` spread in one needs a declared type.
- **#27, multi-dimensional arrays:** `array 2d of T`, up to `32d`, in messages too. No literal makes
  one. `array 2 of int` is RQ0207, which says what to write.
- **#28:** an environment of its own beside `shell`, granted with it; two values, and the program's
  errors go to the console. **Breaking:** a handler that returns `dynamic` gives `dynamic`.
- **#29:** lowered as `lam async` is (`LambdaSymbol.AsyncBody`, `BodyBinder.StartNestedBody`): the delegate takes the
  parameters and starts a second lambda, the body. No break, no new diagnostics.
- **#30:** a value of the script with the name of a member of the expected enum is RQ0208 (**Breaking**); enums only,
  not static members of other types. Binder only: `BodyBinder.EnumNames.cs`. `Convert` is for a place that expects
  its type and checks for RQ0208; `ConvertPlain` is for a type that comes from the value itself, a cast or an operator.
- New diagnostics: RQ0208 (#30), RQ0206 (no entry in a dictionary literal), RQ0207 (no rank).

## How the literals are built (for the next change nearby)

- `src/Reqq.Semantics/Binding/BodyBinder.Collections.cs` lowers every literal to nodes that both tiers
  already run; neither tier has code of its own for it. `src/Reqq.Runtime/CollectionLiterals.cs` has
  the helpers they call.
- A literal with no spread and no entry keeps the path it had before #27.
- A spread that needs a conversion is walked by a lambda the binder makes, whose body is a `do over`.
  That is what lets a host cancel it (`cases/cancel/spread`).
- A lowered literal is wrapped in an identity `BoundConversion` with `CollectionElements`: overload
  resolution reads the elements from there.
- `..` is two adjacent `.` tokens, not a token of its own, so `..5` lexes as `.` and `.5` (RQ0019).
- **Every assignment path calls `NoteAssigned`,** and a delegate's `Invoke` takes .NET types, so
  `InvokeNested` converts (both from #25; still true for a change near nested procedures).
- Cases: `tests/Reqq.Conformance/cases/types/array-literal-*`, `dictionary-literal*`,
  `array-multi-dimensional*`. Cases are copied at build time, so rebuild after editing one.
- To run one case on one tier: `artifacts/bin/Reqq.Cli/debug/reqq.exe --tier compiled <file>`. It
  ignores `-- grant:` lines (use `--allow`).

## Known limits

- On Linux and macOS, Ctrl+C doesn't reach a process that a program left running when it ended itself
  (#28). From how .NET works; not run on either.
- An uncaught RQ1016 from an `async` nested procedure or a `lam async` names its declaration, not the call (#29; on its page).
- A tuple value's elements and a tuple used as a key (`grid[Monday, 1]`) need an enum member's full name, as do
  compound assignments (`d -= Monday`); a deconstruction into typed targets doesn't (#30).
- The RQ0208 check is made on the overload that was chosen, so a new string variable `Monday` can still
  change which overload a call takes (#30).
- `frozen["a"]` on a `FrozenDictionary`, or any type whose indexer returns a
  reference is RQ0030; `frozen.TryGetValue("a") otherwise 0` works.
- The element names a .NET class gives in its own base type (`class Points : List<(int X, int Y)>`)
  are not read (#26).
- Not built, each noted where it belongs in the design notes: an
  extension method as a delegate, `op_True`/`op_False` ([.NET interop](../design/dotnet-interop.md)),
  overload help in the REPL, an `interpret` that returns its variables.
- Not measured: no benchmarks were run for #26 to #30.
- Not checked by any test: that a sample's output matches what the prose around it says.

## Next

No issue is waiting. Candidates, none decided:

- **The spread's spelling** (§16), when the owner wants to return to it.
- **Raw ideas** in [dumb-ideas.md](../design/dumb-ideas.md): terminal escapes (2), raising a text (5), `clip` (7).

## The review loop, to keep an eye on

The critic passes were removed from AGENTS.md in `5c949bf`; the review loop is meant to cover them.
Since then: #26's review (`medium`) found three real bugs, all fixed; #27's (`low`) found nothing; #28's (`medium`) found a hang, fixed, and a
wrong sentence in the docs; #29's (`medium`) found nothing; #30's found three real bugs, all fixed: two in the first pass (`medium`), one in the last (`low`). If
bugs of the kind the critics caught turn up later in merged work, bring a pass back.

A second prompt audit (2026-12-22) corrected AGENTS.md: which subagents load it, the *Terminal*
section, the array exception to the LINQ rule, what "the owner's session" is, and that follow-up
issues need no asking. It also changed `cr-loop`'s `SKILL.md` on this machine, so copy the skill
from here. Still open:

- Nobody has tested whether RoslynMcp's default workspace follows a session that switches into a
  worktree (AGENTS.md says it doesn't).
- `cr-loop` says `code-review low` gives at most 4 findings and skips docs and tests; not confirmed.
- The local `context7-mcp` skill repeats the global `context7.md` rule and a skill the Context7
  server now supplies itself.
- The Bright Data plugin's `bright-data-mcp` skill says it must replace all web tools; its server
  isn't connected here.

## Outside the repository

Only on the machine this was written on (the checkout in `J:\Projects\Reqq`):

- `J:\Projects\RoslynMcp`: a change to its `AGENTS.md` is uncommitted, left for the owner.
- `~/.claude/rules/agent-feedback.md` is a reconstruction of an original on another machine: compare
  the two, and append this machine's log (`~/.claude/agent-feedback.md`, four entries) to that one's.
- `.madq_roslynmcp.json` in the checkout is untracked and not part of any task; leave it.
- Review ledgers: `~/.claude/cr-loop/MadQ-Reqq/*.md`.

On GitHub: five old branches, all fully merged into `dev`, are still there (`docs/grammar-decisions`,
`feat/binder-core`, `feat/interop-slice-4b`, `feat/lexer`, `feat/parser`). Deleting them is the owner's call.

Anywhere:

- `git merge` doesn't read its message from standard input (`-F -` fails): write it to a file.
