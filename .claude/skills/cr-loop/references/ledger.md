# The cr-loop ledger

One Markdown file per repo and branch: `~/.claude/cr-loop/<owner>-<repo>/<branch>.md`
(slashes in the branch name become `-`). It lives outside the repo so it can never be
committed. It is the loop's memory across rounds, context compaction and sessions — update it
at every triage, every decision and every commit, not at the end.

## Format

```markdown
# cr-loop ledger — OWNER/REPO — BRANCH

- PR: #NNN (or "none yet")
- Base: dev
- Risk: high — rewrites files in the user's home directory (or normal / low, with the reason)
- Verify: <the project's verify step, as resolved in Setup>
- Highest class per round: A1 W, B1 W, B2 W, B3 S
- Phase A rounds: 2 (final full review: done)
- Phase B rounds: 1
- Last reviewed commit: abc1234
- State: waiting for Copilot review (requested 2026-10-04 14:10)

## Findings

| ID | Rnd | Source | File | Symbol | Gist | Verdict | Disposition | Commit | Thread | Issue | Status |
|----|-----|--------|------|--------|------|---------|-------------|--------|--------|-------|--------|
| B1 | A1 | local-full | src/Foo.cs | Foo.Load | null root path dereferenced | valid | Fix | abc1234 | – | – | closed |
| W1 | A1 | local-full | src/Foo.cs | Foo.Save | lock not held during write | wrong: caller holds it (Bar.Flush) | Refute | – | – | – | closed |
| W2 | B1 | copilot | src/Baz.cs | Baz.Retry | no backoff cap | valid | Defer | – | PRRT_x | #412 | closed |
| B2 | B2 | copilot | src/Foo.cs | Foo.Save | lock not held during write (was W1, round A1) | valid: second caller added in abc1234 | Fix | def5678 | PRRT_y | – | closed |

## Suppressed repeats

- B2 round: Copilot re-raised W2 (deferred, #412) — replied with the link, resolved.

## Decisions and pushback

- A1: user chose Fix for W1 against the Refute verdict; disagreement stated (caller holds the
  lock); user confirmed Refute.
```

- **Rnd:** phase letter + round number. **Source:** `local-full`, `local-delta`, `local-final`,
  `gate`, `copilot`, `copilot-overview`.
- **Status:** `open`, `held` (an S waiting for the S menu), `closed`.
- Late findings carry `(late)` in the Gist column.

## Repeat matching

Match on **file + symbol + gist** — the same concern about the same code. Never on line
numbers, which move with every fix, and not on wording, which differs between reviewers.

| The earlier finding was | Then the repeat |
|---|---|
| **Fixed** | The fix was incomplete or regressed. Surface it, re-verify from scratch, and raise the class if the evidence supports it — new ID, "was …". |
| **Refuted / Dismissed** | Re-check the earlier reason against the current code. Still holds: suppress, list under "Suppressed repeats", reply to the thread with the earlier reason and resolve. A **second, independent reviewer** raising it means the code misleads readers — surface it and recommend a why-comment (or a test) as the fix. No longer holds: surface as new, "was …". |
| **Deferred** | Suppress; reply with the issue link (or "tracked, issue to follow") and resolve once the issue exists. |

A repeat that moved up a class — S to W, W to B — is always shown, never suppressed, with the
earlier ID and what changed.

## Stuck check input

At the soft cap, read the Findings table for: fingerprints that appear in three or more rounds;
chains where a finding's file and symbol match the previous round's fix commit; and the count
of B + W per round. Those three decide which breakout to offer.
