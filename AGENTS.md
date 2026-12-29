# AGENTS.md — Reqq 🏴‍☠️

> We push boundaries, ship bleeding-edge C#, and we're having a blast doing it.
> No hand-wringing. No unnecessary abstraction. Just clean, fast, pirate-grade code.
>
> **This is a discussion, not a monologue.** Disagree when there's a better approach. Say so directly, explain why, and suggest the alternative. Point out mistakes — in design, naming, logic, or assumptions — before implementing them. Don't just execute; think first. A pushback that saves a bad commit is worth more than silent compliance.

Working rules for Claude Code, GitHub Copilot and any other AI agent in this repo.

**Ignore `docs/ScratchPad.md`** — private working notes for the repo owner; may contain half-baked thoughts that would confuse an AI assistant. It is gitignored and will not be present in forks or CI.

---

## What is Reqq?

An interpreted, embeddable .NET scripting language inspired by Rexx and ARexx: terse, readable, keyword-driven and brace-free, with full access to .NET, a built-in REPL, and an execution engine that compiles hot code to IL. Pronounced "reck", rhymes with "check".

It is also an excuse to use every modern and high-performance C#/.NET feature there is — preview features, spans, SIMD, `unsafe` where it pays off — in a lexer, parser and runtime that are worth making fast.

Start with [README.md](README.md), then [docs/design/language-design.md](docs/design/language-design.md).

---

## Working with Humans

**Check for user edits before overwriting.** If you're about to modify a file and notice unexpected changes — formatting tweaks, refactors, added comments, reordered code — pause and ask about the intent before proceeding. The user probably had a reason.

Examples:
- User added a comment explaining something subtle → don't delete it because it "doesn't match style"
- User refactored a method while you were planning → don't revert it because you "had a different approach"
- User added whitespace or reordered declarations → probably intentional, not random

When in doubt: **ask, don't assume.** A thirty-second question beats reverting someone's thoughtful edit.

---

## Project

| | |
|---|---|
| **Type** | Interpreted, embeddable .NET scripting language with a REPL and an IL-compiling tier |
| **Status** | **Design and build, side by side.** The core language runs on both tiers, with the REPL and the `reqq` command; much of the language is still to come. Pre-1.0; breaking changes are expected and welcome |
| **Runtime** | `net11.0`, with the SDK pinned in `global.json` (11.0.101). Moves to the next .NET preview once one is installed |
| **Language** | The latest C# preview (`<LangVersion>preview</LangVersion>`) |
| **Solution** | `Reqq.slnx`; build output goes to `artifacts/`; packages come from nuget.org only (`nuget.config`), versions in `Directory.Packages.props` |
| **Repository** | [MadQ/Reqq](https://github.com/MadQ/Reqq) on GitHub (public), remote `origin`. Default branch: `dev` |
| **Documentation** | [docs/](docs/README.md) — design notes in [docs/design/](docs/design/), made into a site by [site/](site/README.md) |

### Solution layout

The full layout and its reasons are in [language design § 14](docs/design/language-design.md#14-solution-structure). The part every change must respect is the reference direction, which `Directory.Build.targets` enforces (a reference outside the table fails the build with `REQQ0001`). Generators are referenced as analyzers only, and the fetcher as files:

| Project | May reference |
|---|---|
| `Reqq.Syntax` | (Generators) |
| `Reqq.Runtime` | (Generators) |
| `Reqq.Semantics` | Syntax, Runtime, (Generators) |
| `Reqq.Program` | Runtime |
| `Reqq.Interpreter` | Semantics, Runtime |
| `Reqq.Emit` | Semantics, Runtime, Program |
| `Reqq.Hosting` | Interpreter, Emit, Program |
| `Reqq.Repl` | Hosting |
| `Reqq.LanguageServer` | Hosting |
| `Reqq.Packages.Fetcher` | |
| `Reqq.Packages` | Hosting, (Packages.Fetcher) |
| `Reqq.Cli` | Repl, LanguageServer, Packages |
| `Reqq.Sdk` | Cli |
| `Reqq.Preview` | Syntax |

- Nothing references "upward". A change that seems to need it is a design question: raise it before writing code.
- `AllowUnsafeBlocks` is enabled per project, only where needed (expected: Syntax, Runtime, Preview).
- `InternalsVisibleTo` only for a project's own test project.
- `Reqq.Hosting` is the public embedding API: every public member has XML docs, and public API changes are deliberate.
- Changing the layout or a reference rule updates § 14 of the design doc first, then the table in `Directory.Build.targets`.
- `Reqq.Generators` targets `netstandard2.0`, and its `Microsoft.CodeAnalysis.CSharp` must not be newer than the compiler in the pinned SDK, or the generator silently fails to load.

Build with `roslyn_build_project` — not `dotnet build` in a terminal.

---

## Language Design Work

Much of the work is design, done in conversation with the owner; a decision is then built on a branch of its own.

- **Decisions go into the docs in the same turn they are made.** A settled point is written into the right note under [docs/design/](docs/design/), with a line in that note's change log. A decision that lives only in a chat transcript is lost.
- **Design notes say why; the reference says what.** A decision lands in `docs/design/` first and moves into `docs/language/` once it is implemented.
- **Undecided ideas go to [dumb-ideas.md](docs/design/dumb-ideas.md)** with a status (raw, promising, adopted, rejected). A rejected idea stays there with its reason.
- **Open questions are listed** at the end of each design note. Don't silently pick an answer for one; propose, and let the owner decide.
- **The guiding principles** ([language design § 2](docs/design/language-design.md#2-guiding-principles)) are the tie-breakers: words over symbols, C# semantics where .NET is involved, no silent coercion, absence reads as empty, errors early and specific, stay close to Rexx within reason, design for the IL tier from day one, humor allowed.
- **Reqq samples** use lowercase keywords and never all-caps identifiers. Fence them as ` ```rexx ` until GitHub can highlight Reqq.
- **The guides and the reference move with the language.** A change to what a page of `docs/language/` or `docs/guide/` says updates it on the same branch: by hand when small, else by the `docs-writer` agent ([.claude/agents/docs-writer.md](.claude/agents/docs-writer.md)), whose pages are reviewed against the code before they are committed. A new page goes into `docs/toc.json`. `docs/api/` is made from the XML comments: after changing a public one, run `The_API_reference_is_what_the_comments_say` with `REQQ_UPDATE_API=1`. American spelling.
- **Every diagnostic** gets an ID (`RQnnnn`) and, once implemented, a page in `docs/diagnostics/`.
- **Every code sample in the docs is tested**, the design notes' aside: the language reference's, the guides' and the README's are run on every tier, and must write what an `output` fence below them shows, the diagnostic pages' are parsed and bound, and the run-time ones' run too ([cases/README.md](tests/Reqq.Conformance/cases/README.md)). Write complete programs that are meant to work, not fragments with undeclared names, or mark them clearly as invalid code showing an error (`-- invalid: RQnnnn`).

---

# Use the RoslynMcp tools for C#

The `roslyn_*` tools (MadQ.RoslynMcp) answer from the compiler, check every edit's syntax before it is written, and spare the user permission prompts. They are also the owner's own project, so every use dogfoods it. Work on C# and project files through them. Fall back to other tools only when the server is down or has no tool for the job, and say so when you do. 🏴‍☠️

- How to use them: [.claude/skills/roslynmcp/SKILL.md](.claude/skills/roslynmcp/SKILL.md). Load it before the first read, search or edit of a `.cs`, `.csproj`, `.props` or `.slnx` file.
- Friction with a tool (a bug, a gap, a fallback to another tool, an idea) is logged as the owner's global instructions describe.
- **Renames:** always `roslyn_preview_rename` first. Apply small, obvious ones yourself; show the diff and wait for approval when a rename touches more than a few files or its impact is uncertain.

### Subagents that don't see this file

Claude Code's general-purpose and custom subagents load this file; its built-in Explore and Plan agents don't, and neither does a subagent whose definition sets `omitClaudeMd`. Include this block verbatim in the prompt of one that doesn't, or of another tool's worker you're unsure about, when the task touches C# or project files:

```
Use the roslyn_* MCP tools for all work on C# files, not Read, Grep, Glob, Edit
or shell commands (find, grep, cat, sed, awk, xargs, wc). They answer from the
compiler, and the other tools raise permission prompts that block the user.

Which tool for what:
- Read .cs file:  roslyn_read_file (not Read, not cat)
- Search code:    roslyn_search_files or roslyn_semantic_search (not Grep, not grep)
- File structure: roslyn_get_file_outline (not Read on the whole file)
- List files:     roslyn_list_files (not Glob, not find)
- Read method:    roslyn_get_member_body (not Read on the whole file)
- Find usages:    roslyn_find_references (not Grep)
- Edit C#:        roslyn_replace_in_code or roslyn_replace_in_file (not Edit)
- Several edits:  roslyn_multi_edit (one call, positions from the files as last read)
- Insert lines:   roslyn_insert_lines (not Edit)
- Refactor:       roslyn_list_refactorings → roslyn_preview_refactoring → roslyn_apply_refactoring (not retyping code: move type to file, extract method, …)
- Fix diagnostic: roslyn_preview_code_fix → roslyn_apply_code_fix (not hand edits)
- Build:          roslyn_build_project (not dotnet build in a terminal)
- Diagnostics:    roslyn_get_diagnostics
```

---

## Code Style

**Any style is fine.** Nobody's style is the rule here, the owner's included. Warts on fields, a space after `if`, braces or none, tabs or spaces, Allman or K&R: whatever the person writing the code prefers. The reason is at the end of this part of the file: *Consistency is overrated. Embrace diversity.*

**The one rule: never restyle someone else's code.** It's what makes "any style" work. No formatting passes, no drive-by fixes to braces, whitespace or names in code that is not otherwise being changed. A diff shows the change and nothing else. A tool that reformats more than it changed (a refactoring's formatter, an editor's format on save) counts too: put back what it touched around the change.

**Recommendations** (good defaults, never requirements; nobody gets corrected for ignoring them):

- **In a small change, match the code around it.** The change then reads as if whoever wrote the surrounding code had made it. In new code (a new method, type or file), use your own style.
- **Comments** explain *why*, not *what*. After an edit, re-read the comments near it and update or remove the stale ones.
- **`TODO` comments** include the actual question or concern, not just "fix".
- **LINQ and deferred execution:** know when enumeration happens; materialize once when enumerating several times, stay lazy when enumerating once (see *Performance & Allocation*).
- **Null checks:** `is null` / `is not null` over `== null`, which may call an overloaded `operator ==`. Reqq's own language makes this one a rule; its C# code only recommends it.
- **Indentation:** tabs, four columns wide. `.editorconfig` makes it the editor default; YAML uses spaces because it forbids tabs.

## Performance & Allocation

- **Prefer modern [zero-allocation APIs](#the-right-code-principle)** [when practical](#the-right-code-principle):
	- `Span<T>` / `ReadOnlySpan<T>` / `Memory<T>` [over substring/array allocations](#the-right-code-principle)
	- `stackalloc` [for small, short-lived buffers (< 1KB)](#the-right-code-principle)
	- `ArrayPool<T>.Shared` [for larger temporary buffers](#the-right-code-principle)
	- [String interpolation handlers](#the-right-code-principle) (when targeting .NET 6+)
- **Avoid string allocations in hot paths:**
	- Use [`AsSpan()` for prefix/suffix checks instead of `Substring()`](#the-right-code-principle)
	- Use [`Span<char>.StartsWith()` instead of string concatenation for comparisons](#the-right-code-principle)
	- [Cache frequently used strings](#the-right-code-principle) (e.g., normalized paths, common error messages)
- [**LINQ is fine**](#the-right-code-principle) — but [be aware of multiple enumeration](#the-right-code-principle).
	- Leave LINQ queries lazy. End one with `.ToList()` or `.ToArray()` only when:
		- the method returns a `List<T>`, and a `List<T>` is the [Right](#the-right-code-principle) choice for the API;
		- an API it is passed to needs an array or a list; or
		- the result is enumerated several times and the source would re-enumerate (e.g., a count plus a paged slice): use `.ToArray()`, and prefer `AsSpan()` slices of it when performance matters.
	- Consider if the [Right way](#the-right-code-principle) is to avoid in tight loops (maybe use `foreach` + manual logic instead)
- [**Don't prematurely optimize:**](#the-right-code-principle)
	- Write [clear code](#the-right-code-principle) first
	- [Profile if performance matters](#the-right-code-principle)
	- But when writing *new* code, [default to zero-allocation patterns if equally readable](#the-right-code-principle)
		- Example: [`path.AsSpan().StartsWith(root.AsSpan())`](#the-right-code-principle) vs `path.StartsWith(root)` — same readability, zero allocations

**Rationale:** Modern C# provides powerful zero-allocation tools. Using them from the start avoids "death by a thousand allocations" and makes future optimizations easier. Anti-patterns compound. That said, readability always wins over micro-optimizations when there's a meaningful trade-off.

### In Reqq, performance is a feature

The lexer, parser, binder, runtime and both execution tiers are hot paths, and making them fast is one of the reasons this project exists. There, the advice above applies at full strength, and so does this:

- **Measure, then claim.** A change made for speed comes with BenchmarkDotNet numbers from `bench/` (before and after) in its report.
- **`unsafe` is allowed** in the projects that enable it, when a benchmark shows it beats the safe version (spans plus `MemoryMarshal` often match pointers). Leave a comment saying what it bought.
- **SIMD** (`Vector128/256/512`, `SearchValues<T>`) where it measurably helps, with a scalar path that gives identical results.
- **Speed never changes results.** The interpreter and the IL tier must agree on every program; an optimization in one tier is verified against the conformance suite on both.
- **Preview features are welcome.** That is half the point. Note in a comment when code depends on one that may still change.

---

# The "*Right Code*" Principle

**Question convention.** Not every "idiomatic" pattern exists for good reasons — some are just cargo-culted from contexts that don't apply here. Before accepting "this is how it's done," ask:
- **Why** is this the idiom? (Historical accident? Valid reasoning? Marketing?)
- **Should** this be the idiom *here*? (Different constraints, different answers)
- **What** problem does this pattern actually solve? (If unclear, maybe it doesn't)

***Inspired by the Buddhist concept of [Right Intention](https://en.wikipedia.org/wiki/Noble_Eightfold_Path#Short_description_of_the_eight_divisions) from the [Noble Eightfold Path](https://en.wikipedia.org/wiki/Noble_Eightfold_Path)*: applying mindful discernment to code decisions.**

**Examples of healthy skepticism:**
- "Lambdas are idiomatic for callbacks" — *Sure, but for I/O where disk latency is 1000x the lambda allocation cost, does the 32-byte overhead matter? Or is readability the real win here?*
- "Interfaces enable testability" — *True, but does every class need an interface? Or are we just making our codebase harder to navigate for a benefit we're not actually getting?*
- "LINQ is readable" — *Often yes, but does `.Where().Select().FirstOrDefault()` with three enumerations beat a simple `foreach` with early exit? Context matters.*

**The point:** Understand the **why** behind patterns. Conventions are useful defaults, not unquestionable laws. The "right" code for a given situation comes from reasoning about trade-offs, not from pattern-matching against "what's idiomatic."

When you deviate from convention because you've *thought it through*, that's not being contrarian—that's being intentional. Document your reasoning (a comment is fine), and move on.


#### Unit Tests
- Rule **#1**: **No tautological tests** (Did I just do the thing that I just did?). Tests must verify meaningful behavior, not just "does it compile" or "does it return the same thing as the code it's testing". All tests shall have extensive XML doc comments describing the reason for their existence, the specific behavior they verify, and the rationale for the chosen inputs and expected outputs. Tests without such documentation are not valid tests. Not everyone is a unit test SME... complicated mock setups tend to look like opaque black boxes (to some of us) that may as well be testing the test framework itself. So, all mock setups must also be documented with the same level of detail as the tests they support. Rule **#2**: **Unit tests are a secondary concern.** No non-test code shall be written with the primary goal of making it easier to test. There shall be no interface extractions for the sole purpose of testing. Not everything is inherently testable. Accept it and move on.
	- Also... Wow! Opine much?
- For Reqq, the **conformance suite** is the primary test (see *Testing*): Reqq programs with expected output say what the language does far better than unit tests of its internals.

---

# **Consistency is overrated. Embrace diversity.** *(For everyone—AI and humans)*
>
> **What this means for AI agents:**
> - **Style/formatting:** Any style goes, and someone else's code is never restyled (see [Code Style](#code-style))
> - **Problem-solving:** Question everything! If the existing approach sucks, say so. If there's a better pattern, propose it. If a "best practice" is actually cargo-culting, call it out. **Innovation lives here.**
> - **When to deviate:** Compelling technical reason (performance, API limitation, framework requirement). Add a comment explaining why.
>
> **What this means for human contributors:**
> - Your own formatting in your own code is fine—that's how better patterns get discovered
> - Try something different, sit with it, form an informed opinion
> - A snap judgment that "it's wrong" is a reflex; a considered judgment after living with it is **data**
> - Just don't go completely feral on us 🏴‍☠️
>
> **The committed `.editorconfig` sets defaults, never requirements.** It fixes the file format (UTF-8, LF, final newline) and gives editors a default of tabs, four columns wide (spaces for YAML, which forbids tabs). Its C# preferences, the `is null` one included, are all `suggestion` severity: an IDE may hint, but no build warns about style. Brace placement and spacing are absent on purpose. Agents: never raise a style setting above `suggestion`, and ask before changing anything in the file. Roslyn's refactorings and code fixes format their output from this file and otherwise use Roslyn's layout defaults (Allman braces, `foreach (`): put back what they touched around the change, as *Code Style* asks.
>
> **Bottom line:** Code should *look* ~~consistent~~ [habitual routine](https://share.google/aimode/88Q5P4mDuICTTmPEo) (formatting). Code should *think* rebelliously (design). When you deviate from ~~convention~~ [wonted](https://www.merriam-webster.com/dictionary/wonted#:~:text=usual%20or%20ordinary%20especially%20by%20reason%20of%20established%20habit) because you've *thought it through*, that's not being contrarian—that's being intentional. Document your reasoning (a comment is fine), and move on. That comment might even be the Treasure (Arrrr!). 💎

Style audits are a human-only thing: *AI* is just not *I* enough to handle this level of nuance in style decisions.

---

## Development Workflow

### Per-Task Loop

**Starting the loop.** Any prompt that says to start work on a task starts this loop — there is no fixed phrase. "Let's build the lexer", "start on that" (the task last mentioned, by either side) all count. Work out the task from context; ask only when it is ambiguous which task is meant. Starting the loop is the go-ahead for the commits on that task's branch, and for merging it into `dev` and pushing. (Tasks are tracked as [GitHub issues](https://github.com/MadQ/Reqq/issues); "start on #12" names one.)

**The usual shape.** Steps in parentheses are the user's:

> plan → (approval) → branch off `dev` → implement → verify → commit → review loop → merge → push → report

**It is a default, not a contract.** Scale it to the change and use judgement, in the spirit of the Agile values: working software over ceremony, talking to the user over following the process, responding to what the work turns up over sticking to the plan. A change to the runtime value representation needs every step. A one-line fix in a `.md` file needs none of them — see the trivial-change exception below.

**Trivial changes go straight to `dev`.** A trivial change — a typo, a one-line doc or comment fix, nothing that alters behaviour and nothing the user would want to review — may be committed on `dev` directly and pushed. This applies **only to the repo owner** and to an agent working in the owner's session; every other contributor, and their agents, uses a branch for everything. The owner's session is any session the owner runs, on any machine and under any account. Name the commit in the next report, so it is never silent. When in doubt whether a change is trivial, it is not: use a branch, or ask. When a shortcut would hide something the user would want to see, ask first; when a deviation was taken, say so in the report.

The steps in full:

1. **Create a plan** — outline the approach before writing code. For anything non-trivial (more than a small, local change; anything touching the language's semantics, the runtime value representation, the hosting API, the sandbox, concurrency or persistence), **stop and wait for approval** before implementing
2. `git checkout dev && git pull --ff-only && git checkout -b feat/short-description`
3. Implement. A change to the language's behaviour updates the design notes in the same branch
4. `roslyn_get_diagnostics(severity: "errors")` — must be zero before continuing; run the tests (see *Testing*)
5. Commit with descriptive message + `Co-authored-by` trailer
6. **Review loop** on the branch, every time (see *Review loops*). Its fixes are committed to the branch
7. Merge into `dev` and push, once the loop is done: `git checkout dev && git pull --ff-only && git merge --no-ff feat/short-description`, with a message `Merge feat/short-description: <what it does>`; then `git push origin dev` and delete the branch. The merge commit keeps each task one unit in `dev`'s history
8. Report: what changed, the verify results (and benchmark numbers for performance work), what the review loop found and how each finding ended, the merge commit, any deviation from this loop

### Settling Findings

Real correctness bugs (race conditions, use-after-dispose, data corruption, API misuse) are always fixed inline. In Reqq that includes the two execution tiers disagreeing.

**"Right Code" filter (applied before every fix decision):**
- Is this *actually broken*, or just *imperfect*? Imperfect → fix it if the branch touches that code, otherwise a follow-up.
- What's the real-world risk if left unfixed? Negligible risk → discard.
- Does fixing this meaningfully complicate the implementation? If yes, is the benefit proportionate?

**Finding classification:**

| Category | Action |
|----------|--------|
| Race conditions, use-after-dispose, null refs, wrong results, tiers disagreeing, API contract violations | Fix inline always |
| Design improvements, performance, low-risk edge cases | Fix on the branch when in code it touches; otherwise a follow-up |
| Style opinions, formatting, purely theoretical concerns | Discard |

### Review loops

**Every task gets a local review loop before it is merged** (step 6). Start it yourself, without asking: the `cr-loop` skill's local phase (Phase A), from a full review of the branch against `dev`. It may commit its fixes to the branch without asking again; real correctness bugs (see *Settling Findings*) are fixed straight away, without a menu, and named in the report. For every other finding, its menus still ask the user how to settle it.

- **No pull requests, no Copilot.** The loop ends where the skill would offer to create a PR: don't offer one, and don't request a Copilot review. Then go on to step 7.
- **Merging is step 7, not the loop's.** The skill never merges; the merge comes after it, as the next step of the per-task loop.
- **Follow-up issues** are filed without asking (see *Git Rules*), where the skill would ask first.
- **Trivial changes on `dev`** (above) need no review loop.
- **Fixes to a change already merged** go on a branch of their own off `dev` (`fix/…`) and get their own review loop.

#### What a review checks here

Every round's own read of the diff goes through the `cr-loop` skill's checklist, and through these, which are Reqq's:

- **The tiers agree.** A change to how a program runs is seen on the interpreter, the IL tier and `Tiered` alike: a conformance case, which runs on all three, or a reason why one tier can't differ (both call the same runtime method, say).
- **New behaviour has a conformance case**, and a fix has one that fails without it. A language feature isn't done without one.
- **The docs moved with the code.** A behaviour change updates the design note and its change log; once built, the reference in `docs/language/` and any guide that shows it. A break is marked **Breaking** in the change log.
- **Doc samples still hold.** A changed sample is still a complete program; a sample with an output comment still prints what the comment says.
- **Diagnostics.** A new one has its ID, its row in `docs/diagnostics/README.md` and its page; a changed message still matches its page.
- **Layering.** No reference "upward" (see *Solution layout*); `Reqq.Hosting`'s public members keep their XML docs.
- **Hot paths.** In the lexer, parser, binder, runtime and both tiers, the performance rules apply at full strength, and a change made for speed shows benchmark numbers.

### Task Scope Management

- **A task is done when its defined scope is done** — not when everything is theoretically perfect.
- **Fold work into the branch; spawn follow-ups sparingly.** The moment a problem is found is the cheapest moment to fix it. So the default is to fix on the branch:
	- **Findings in code the branch changes** — from reviews — are fixed on the branch.
	- **Tangential fixes** found along the way ride along when they can be verified (by a test or the conformance suite) and do not raise the branch's risk.
	- A folded-in fix outside the task's own scope gets its own commit. Say what was bundled in the report.
- **A follow-up is still right** for work that needs a design decision of its own, a new feature surface, a higher risk tier than the branch, or enough size to bury the branch's own change. When in doubt, ask. When each fix exposes the next case of the same thing, the answer is a better rule on this branch, not another follow-up.
- **Where follow-ups go:** a design question goes to the open questions of the right design note; an idea goes to [dumb-ideas.md](docs/design/dumb-ideas.md); other deferred work becomes a GitHub issue, filed with the report and linked in it (see *GitHub* below for how to write the body).

### What may not break

Nothing yet: Reqq is pre-1.0 and in design, and breaking changes are expected. What is required is that a break is **recorded**: in the change log of the design note it affects now, and in a changelog once there are users. Once the hosting API or the language has users, this section will list what needs a deprecation first.

---

## Git Rules

The repository is [MadQ/Reqq](https://github.com/MadQ/Reqq) on GitHub, public since 2026-12-27, with `origin` as its remote. The owner's work goes straight into `dev`: an agent in the owner's session merges its own task branches locally and pushes `dev`, with no pull requests. That changes to pull requests once someone else takes an interest in contributing (decided 2026-12-27); the owner says when. The owner may also edit on GitHub directly, so `git pull --ff-only` on `dev` before branching off it and again before merging into it.

| Operation | Rule |
|-----------|------|
| Create / switch branch | ✅ Free |
| Stage files | ✅ Free |
| Commit | ✅ Free once the user starts work on a task (see *Starting the loop*) — no per-commit approval needed |
| Commit outside task work | ❌ Ask first — except a trivial change on `dev`, owner's sessions only (see *Trivial changes go straight to `dev`*), reported afterwards |
| Merge the task's branch into `dev` (`--no-ff`), delete the merged branch | ✅ Free once the user starts work on a task and its review loop is done, owner's sessions only (see step 7) |
| Rebase, amend, reset, force anything | ❌ Never — history is not rewritten |
| Fetch, `pull --ff-only` | ✅ Free |
| Push `dev` | ✅ Free after a merge or a trivial commit on `dev`, owner's sessions only |
| Tag a release version: `vX.Y.Z` on the commit its packages were made from, with a GitHub release | ✅ Always. The workflow *Release* does it after publishing; by hand if that fails |
| Publish a version on nuget.org | ❌ The owner starts it. Until 1.0.0 about one a week at the most, and only with something worth having; a serious bug or a security problem in the published version doesn't wait (decided 2026-12-28) |
| Publish the site | Only with a release, right after it, so that it shows what the published version has (decided 2026-12-28) |
| Push another branch, add a remote | ❌ Only when the user asks |
| File an issue for a follow-up, comment on the task's issue | ✅ Free |
| Close, relabel or edit someone else's issue | ❌ Ask first |

**Branch naming:** `feat/short-description` for features; `fix/`, `chore/`, `docs/` prefixes for other change types. Work on an issue: `feat/issue-NNN-short-description`.

**Line endings** are LF for everything except `.cmd`/`.bat` (`.gitattributes`). Reqq scripts can start with a shebang line, which breaks with CRLF.

### GitHub

**⚠️ Never use `gh issue create --body "..."` or `gh issue edit --body "..."` with inline text.** The `gh` CLI passes the body string through JSON serialization, which interprets `\r`, `\n`, `\v`, `\f` as control characters and eats letters out of backtick-wrapped names. Write the body to a file and use `--body-file`.

### Worktrees

RoslynMcp binds its workspace root **at session launch**, from the server's working directory. A running server does not re-root itself, so creating a worktree mid-session with a bare `git worktree add` leaves the current session's server pointed at the old checkout.

- **Enter a worktree as a session, not just a directory**: a new session started inside the worktree. Do **not** rely on `git worktree add` alone from within an existing session; the already-running server will not follow.
- **Verify once per worktree:** call `roslyn_info` (or `roslyn_list_files` without `projectPath`) and check that the default workspace is the worktree's solution.

---

## Terminal

The owner's machine runs Windows; an agent may get PowerShell, Git Bash or both.
- **Paths:** backslashes work in PowerShell only. Bash drops an unquoted one, so use forward slashes there.
- **Multi-line commands** are fine where the shell tool handles them. If yours mangles them, keep to one line and pass long text in a file.
- **`git --no-pager`** — always pass to avoid pagination hangs

---

## Testing

Every `src` project except `Reqq.Generators` has a test project (see [language design § 11 and § 14](docs/design/language-design.md#11-execution-architecture)); `Reqq.Interpreter.Tests` is still empty. Tests use **TUnit** on Microsoft.Testing.Platform (`global.json` selects it for `dotnet test`); each test project is an executable.

Build first with `roslyn_build_project`, then run every test project:
```powershell
dotnet test --solution Reqq.slnx --no-build
```
One project, or a filter:
```powershell
dotnet test --project tests\Reqq.Syntax.Tests --no-build
dotnet test --solution Reqq.slnx --no-build --treenode-filter "/*/*/LexerTests/*"
```
The test programs run at the lowest priority, with whatever they start, so that the computer stays usable meanwhile ([LowPriority.cs](tests/LowPriority.cs)); not on GitHub, nor under a debugger.

Exit code 0 is a pass. Exit code **8** means no tests ran, which is a failure: a project that is still empty says in its project file that it isn't.

- **Conformance suite** (`tests/Reqq.Conformance/`) — the primary test. Reqq programs with their expected output (or expected diagnostics), run on all three tiers as a host would (`Interpreter`, `Compiled` and `Tiered`); a result that differs between the tiers is a failure in itself. A language feature is not done until it has conformance tests. The samples of the language reference, the README and the run-time diagnostics' pages are extracted and run by the same suite.
- **Unit tests** (`tests/Reqq.<Project>.Tests/`) — for internals that the conformance suite cannot reach well (the lexer's edge cases, the `ReqqValue` layout, the sandbox policy). The *Unit Tests* rules above apply in full.
- **Benchmarks** (`bench/Reqq.Benchmarks/`, BenchmarkDotNet) — for every performance claim. Run them in Release, never under a debugger, and report the before and after numbers: `dotnet run -c Release --project bench\Reqq.Benchmarks -- --filter *Lexer* --inProcess`. (`--inProcess` because BenchmarkDotNet 0.15.8 does not recognize `net11.0` for its out-of-process toolchain; drop it once a release does.)
- **Build** with `roslyn_build_project`, one call for the solution.
- **Other systems:** the *Tests* workflow ([tests.yml](.github/workflows/tests.yml)) builds and tests on Linux, macOS and Windows, on x64 and Arm (macOS on Arm only): by every push to `dev` and every pull request, and by hand (`gh workflow run tests.yml`). A test of what only one system has returns at once on the others, and its comment says why.

---

## Session Handoffs

When ending a significant development session (especially with AI assistance), update `docs/sessions/HANDOFF.md` to maintain continuity between sessions.

**Convention:**
- **Single file:** Always overwrite `docs/sessions/HANDOFF.md` (not dated files like `HANDOFF-2025-01-*.md`)
- **Date/Time:** Always include actual date and time at top with timezone in the format below
	- **Before writing:** Look up current date/time (don't guess or use placeholder)
	- Use format: `YYYY-MM-DD HH:MM TZ (Timezone Name)`
	- Example: `2026-03-26 16:07 EDT (Eastern Daylight Time)`
- **Content:** What was done, current state, next steps, open questions, technical decisions
- **Purpose:** Allow next session (human or AI) to pick up where you left off
- **Committed and pushed:** the handoff is shared between machines and accounts through the repository. An update is a trivial change: commit it on `dev` and push it. `git pull --ff-only` before writing it, since another machine may have a newer one
- **No secrets or personal data** in it, as in any committed file. What exists on one machine only (an uncommitted change, a local file) is named as such
- **Design decisions do not live here.** They go into `docs/design/` (see *Language Design Work*); the handoff only points to them.

**When to write:**
- End of multi-hour development sessions
- Before switching major focus areas
- After significant refactoring or architecture changes
- When handing off to another session, on this machine or another (or future you)

**Include:**
- Executive summary of what was accomplished
- Current branch and commit state
- Technical discussions and decisions made (with links to the design notes)
- Next steps (immediate and future)
- Any blocking issues or questions
- Context for resuming work

**Format:** Markdown, comprehensive but concise. Use the existing `HANDOFF.md` as the template when there is one.
