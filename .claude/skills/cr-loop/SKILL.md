---
name: cr-loop
description: Run the code-review loop for the current branch — a local low-effort review loop before the PR exists, a confirmed PR creation, then Copilot review rounds on the PR — with findings classified as blockers (B), warnings (W) and suggestions (S), decision menus, a persistent ledger for repeat detection, and a soft cap of 4 rounds. Use when the user says "cr loop", "review loop", "copilot round", "address copilot's review", or "that review is in". Args: an optional PR number (default: the PR of the current branch, if any).
---

# Code-review loop

Take a branch from "implemented" to "ready for the user to review and merge". The user merges;
this skill never does.

Run it **inline** — judging and fixing findings needs the context of the branch. The only
delegated step is the review itself, which is the `code-review` skill.

The loop is a team effort about code quality. Verify every finding yourself, recommend a
disposition with evidence, and **push back** when you disagree with the user's choice: say so
once, with the evidence, before applying it. The user has the final say; silent compliance is a
failure of this skill. Feelings are not an input, on either side.

Reference files, read when the step needs them:
- `references/github.md` — every `gh` / GraphQL call, and the quoting gotchas.
- `references/ledger.md` — ledger format and repeat matching.
- `references/checklist.md` — what the loop's own read of the diff looks at, every round.

## Authorization

- **Commits and pushes to the PR branch:** authorized by invoking this skill, for this loop.
- **Creating the PR:** always ask first.
- **Creating issues:** ask first, with the proposed titles and groupings, unless the project's
  instructions let you file without asking.
- **Merging, force-pushing, touching other branches:** never.

## Setup — every invocation

1. Resolve owner, repo and default branch (`references/github.md`). The project's instructions
   (AGENTS.md / CLAUDE.md) win over the default branch as PR base, and they supply the tool
   rules and the **verify step** (diagnostics, tests). All of them apply to every fix made here.
   No verify step defined anywhere: ask once, record the answer in the ledger.
2. Work where the branch is checked out (`git worktree list`), not in another checkout.
3. Load the ledger `~/.claude/cr-loop/<owner>-<repo>/<branch>.md` (slashes in the branch name
   become `-`), or create it. An existing ledger means a loop is in progress: resume from its
   state, do not start over.
4. Pick the phase: no PR for the branch → **Phase A**. PR exists → **Phase B**.
5. **Set the risk tier** (new ledger only; record it, with the reason, in the ledger header):
   - **high** — the change writes or deletes files outside the build tree (user config, home
     directory), touches security, concurrency, persistence or data migration, or hand-rolls a
     primitive that is harder than it looks (atomic file replace, a tokenizer, a cache);
   - **low** — docs, comments, messages, test-only changes;
   - **normal** — everything else.

   The tier sets the review depth (see Cost). When unsure between two tiers, take the higher.
6. **Context check.** Every review forks this session, so its whole context is paid for again
   on each review, and every turn re-reads it. If the session already holds unrelated work
   (other issues, earlier PRs), say so once, before the first review: recommend a fresh session
   or `/compact` — the ledger carries the loop's state, so nothing is lost — and continue if
   the user prefers to stay. Do not ask again in the same loop.

## Cost

The loop is paid for in review runs and verify runs. Spend them where they find defects.

- **Review depth by tier.** *High*: Phase A round 1 is `code-review medium` on the whole branch
  diff — one deeper pass finds what several `low` rounds would surface one at a time. *Normal*:
  `low`, as written below. *Low*: read the diff by hand instead of running `code-review low`,
  which skips docs and test hunks and so can only answer `(none)` for such a branch (see *What
  a review checks*); fix what is real, and no Copilot re-request unless a B was found.
- **Cheap gate.** When a round's delta is small (roughly 30 changed lines or fewer, in one or
  two files), read the diff by hand instead of running the gate review, and say that this is
  what was done. Run the gate review for anything larger, or when the delta adds a new code
  path that was not part of the finding.
- **Reading a review's answer.** `code-review` runs as a background fork: its answer is the
  task notification's `result`, and the task's output file stays empty whatever it found. A
  `result` of exactly `(none)` is the review's own word for "no findings" — record the round as
  clean *for what that level checks*, however fast it came. Only an answer with no text, an
  error, or text that is neither findings nor `(none)` is "no result": record that, and read
  the delta by hand. To see what a fork did, its transcript is
  `~/.claude/projects/<project>/<session>/subagents/agent-<task-id>.jsonl`.
- **What a review checks.** `low` is one pass over the diff for runtime-correctness bugs
  visible in a hunk, at most 4 findings. It skips test and fixture hunks and does not flag
  missing tests, docs, comments, style or anything outside the hunk. On Opus 5.5 and later (and
  on Fable), every level but `max` also leaves out nits and bugs that predate the change, unless
  it is given `--include-nits` or `--include-pre-existing`. So a `(none)` from `low`
  says nothing about those: every round also gets the loop's own read of the diff for them,
  going through `references/checklist.md` and the project's *What a review checks here*
  section if it has one. Its findings are triaged like the review's, with "by hand" as the
  source.
- **Verify output.** Reduce the verify step's output to the failures and the one summary line
  (use the project's quiet switch if it has one, else filter). Never page through passing
  lines, and never paste them.
- **Second-platform verify.** When the project defines an extra run for platform-sensitive
  changes (another OS, a container, WSL), run it for a round whose delta qualifies under the
  project's own rule, and whenever a test in the delta skips itself on this platform. Report
  the two results separately. If that run is not available on this machine, say that the
  platform-only tests did not run — never report them as passed.
- **One loop per session** where possible. Finishing a loop and starting the next branch in the
  same session carries the first loop's whole transcript into every review of the second.

## Phase A — local loop, before the PR

Review scope follows a fixed shape: **full → delta → … → final full**.

1. **Round 1: full review.** `code-review` on the whole branch diff against the base — `low`,
   or `medium` for a high-risk branch (see Cost).
2. **Triage** (see below). Nothing actionable: no prompt — go to step 6.
3. **Menu → pushback check → fix → verify → commit.** One commit per round unless the fixes are
   unrelated.
4. **Next round: delta review.** `code-review low` on what changed since the previous round —
   pass the changed paths as the target. A finding outside that delta is *late* (see
   Convergence). Triage; if anything is actionable, back to step 3.
5. **Final full review**, once, when a delta round comes back clean. Skip it when round 1 was
   clean (nothing changed since). It is a **gate, not a restart**: fix its valid B and W
   findings (then one delta check of those fixes), hold its S for the S menu, and tag what it
   found as *late* in the ledger.
6. **S menu** if any suggestions are held (see Menus), then apply, verify, commit.
7. **Ask before creating the PR.** Body via a file. Creating it normally triggers the first
   Copilot review; if no review request appears, request one. No Copilot on the repo: batch the
   deferred issues, report, stop.
8. Push happened with the PR; wait for the review (Phase B step 8).

## Phase B — Copilot loop, on the PR

A PR that never went through Phase A (no ledger, or no local round in it) gets one full local
`code-review` first — `low`, or `medium` for a high-risk branch; its findings join round 1.

1. **Fetch.** Confirm the review is in, then get the unresolved threads **and** the overview
   body of the latest review — Copilot reports some findings only there, with no thread.
2. **Triage**, including repeat detection against the ledger.
3. Nothing actionable: reply to and resolve the repeats, post the overview comment (step 6) if
   any overview-only finding was refuted or dismissed, run the S menu if suggestions are held,
   batch the deferred issues, report, stop. Do not re-request.
4. **Menu → pushback check → fix → verify → commit.** Update nearby comments, docs and the
   changelog the fix makes stale; add a test when the behaviour is observable.
5. **Pre-push gate.** `code-review low` on the round's delta — or a read of the diff by hand
   when the delta is small (see Cost). Fix what is real, verify, commit separately. Show a menu
   only if something needs a decision. The gate is not a round.
6. **Push.** Reply to each thread — name the commit, one or two sentences — then resolve it:
   fixed, refuted and dismissed threads right away (the reason goes in the reply); deferred
   threads once the issue exists. A thread stays open only when the user asked for that, or
   when a fix was partial and the rest is undecided.
   **Overview-only findings get one PR comment per round**, since they have no thread to reply
   to: a table of each point (file, gist) and its outcome — the fix commit, or the reason it
   was refuted, dismissed or deferred (with the issue link). Otherwise nothing on the PR says
   what became of them, and the next review may raise a dismissed one again. Body via a file
   (`references/github.md`).
7. **Re-request Copilot**, unless another review would add nothing: the delta is docs/comments
   only, or exactly the fixes Copilot suggested, and the gate was clean. State the decision and
   the reason either way.
8. **Wait.** Run the poll from `references/github.md` in the background. Review arrives → step
   1. Timeout → say the review has not landed and that re-invoking `cr-loop` resumes.

## Triage

For every finding, **read the code it points at** before deciding anything. Then:

1. **Verdict:** valid, partly valid (name the real part), or wrong (name the evidence —
   a code path, a test, a documented contract).
2. **Class** — this skill's judgement, not the reviewer's wording:
   - **B — blocker:** wrong results, data loss, security, a violated contract, a broken build
     or failing tests. Must not merge like this.
   - **W — warning:** a real defect with a small blast radius, a missing test for observable
     behaviour, a doc that misleads. Should fix.
   - **S — suggestion:** design preference, unmeasured performance, naming, nits.
3. **ID:** `B1`, `W1`, `S1`… sequential per letter for the whole loop, never reused. A repeat
   that came back at a higher class gets a new ID, marked e.g. "was W3, round 1".
4. **Repeat check** against the ledger (`references/ledger.md`), then record the finding.

A finding judged wrong is still shown, with Refute recommended and the evidence. Never drop a
finding silently; suppressed repeats are listed in one line under the table.

## Dispositions

| | Meaning | Thread |
|---|---|---|
| **Fix** | Valid; change the code now. | reply with the commit, resolve |
| **Refute** | The finding is wrong. Needs a stated reason; on a B, a written one with evidence. | reply with the reason, resolve |
| **Defer** | Valid, but not in this PR: it needs a design decision of its own, is a new feature surface, carries a higher risk tier than the branch, or is big enough to bury the PR's own change. Candidate for an issue. | reply with the issue link, resolve |
| **Dismiss** | Valid-ish, not worth an issue. | reply with the reason, resolve |

**Fold, don't spawn.** The default for a valid finding is **Fix in this PR**: the moment it is
found is the cheapest moment to fix it, and a loop that turns its findings into follow-up issues
moves the work instead of doing it. This holds in every round and phase, for late findings, and
for small tangential fixes the review turns up in code the branch touches. Recommend Defer only
for the reasons in the table, and name the reason. The project's own instructions win where they
say otherwise.

Anything else the user types ("fix it differently: …", "investigate first") is honoured as
given.

## Menus

Always print the findings table first — ID, `file:line`, subject, source, verdict with
evidence, recommended disposition — then ask with `AskUserQuestion`.

- **B and W first.** Suggestions are held and shown in **one S menu** once no B or W is open.
  Re-verify held suggestions before showing them; earlier fixes may have made them moot.
  A handful of trivial S with no B/W in the round may ride along in the same menu.
- **Up to 4 findings or groups:** one question each, options Fix / Refute / Defer / Dismiss
  (drop the ones that make no sense), recommendation first and marked.
- **More than that:** one question with 2–4 bundled plans, the recommended one first, e.g.
  `Fix W2 (null root path), W3 (stale cache tag), W5 (missing test); Refute W1 (lock is held); Defer W4 (retry policy)`.
  Every referenced ID carries its subject.
- **Group** findings that share a cause or a fix, and say so.
- The tool adds the free-text choice itself; do not add an "Other" option.

**Pushback check, before applying:** if a choice contradicts the verdict — fixing something
judged wrong, refuting or dismissing something judged a real defect — state the disagreement
and the evidence once, and re-confirm. Then do what the user decides and record it.

## Convergence

Low reviews sample: each pass surfaces a different handful. Without these rules the loop never
ends.

- **Measure by class, not by count.** A reviewer tends to report about one finding per review
  whatever the state of the code, so "one finding again" says nothing. What converges is the
  class: defects (B, correctness W) give way to suggestions. Record the highest class per round
  in the ledger.
- **Stop signal.** A round whose findings are all S — after triage, whatever the reviewer
  called them — means the reviews have stopped finding defects: recommend finishing. A round
  that found a real defect is a reason to recommend one more round, also past the cap, also
  when the finding was *late*. "Late" is not evidence that nothing is left.
- **Late findings.** From round 2 on, a finding in code unchanged since the previous round is
  tagged *late*. The tag is for the ledger and the stuck check — it says the earlier reviews
  missed it — and does not lower the finding's class or change its disposition: a late finding
  in code the branch changes defaults to Fix like any other. A late finding in code the branch
  does not touch (pre-existing) defaults to Fix when it is small and verifiable, else Defer.
- **Rising bar.** From round 3 on, keep fixing real W in this PR, but watch the cluster check:
  when each fix exposes the next case of the same thing, recommend one better rule or helper in
  this PR, not another patch and not an issue.
- **Cluster check — every round, not only at the cap.** Three or more findings on the same
  symbol, across rounds and sources, mean the code hand-rolls something harder than it looks,
  and further rounds will keep finding its edge cases one at a time. Say so, name the symbol
  and the findings, and offer instead of another round:
  - one targeted `medium` review of that symbol, to get its remaining edge cases in one pass;
  - moving it onto a shared, tested helper, or one rule that covers the cases — in this PR
    (recommended); an issue only when it needs a design of its own.
- **Soft cap: 4 rounds per phase.** After the 4th, say so plainly ("That was the 4th round")
  and run the stuck check on the ledger:
  - the same fingerprint keeps coming back;
  - oscillation — the fix for one finding produces the next, in the same region;
  - the highest class per round is not trending down.

  Then offer the breakouts that fit, as a menu, with the recommendation the stop signal gives:
  - one more round — recommended when the last round found a real defect;
  - fix everything still open in this PR and finish without another review round;
  - a why-comment or a test for a refuted finding that reviewers keep tripping on;
  - defer what needs its own design into one issue and finish;
  - one targeted `medium` review of the contested area, to settle it;
  - stop: the area needs a redesign, not another patch — say what and why.

  Continuing past the cap is the user's call, one round at a time.

## Deferred findings → issues

Batched at the end of the loop, so groupings are sensible and a finding fixed later leaves no
orphan. Propose issues — combine findings that belong together — with title and a one-line
scope each, and ask once, unless the project's instructions let you file without asking. Create
with a body file, link back to the PR, then reply to and resolve the deferred threads with the
links. Not approved: leave those threads open and say so.

## Report

End with: the findings table with dispositions and commits; the verify result, including any
test that could not check anything on this machine (a platform-only test on the wrong
platform); what each review found, and which gates were read by hand; suppressed repeats;
threads left open and why; issues created; whether Copilot was re-requested and why. Then
stop — the user reviews and merges.
