# GitHub calls for cr-loop

Replace `OWNER`, `REPO`, `NNN` (PR number). Snippets are written for PowerShell and also run in
bash unless noted.

## Quoting

**Single-quote every body and query, and keep backticks out of inline bodies.** In a
double-quoted PowerShell string a backtick is the escape character, and `gh` turns `\r`, `\n`,
`\v`, `\f` in inline text into control characters — a backticked name starting with r, n or v
loses its first letter. For anything longer than a sentence, or containing backticks, write the
text to a file in the scratchpad and pass it with `--body-file path` or `-F body=@path`.

## Repo, base branch, PR

```powershell
gh repo view --json owner,name,defaultBranchRef --jq '.owner.login, .name, .defaultBranchRef.name'
gh pr view --json number,baseRefName,headRefName,url
```

`gh pr view` fails when the branch has no PR — that is the Phase A signal. The project's
instructions override the default branch as PR base.

## Create the PR (after the user confirms)

```powershell
gh pr create --base BASE --title '...' --body-file path\to\body.md
```

## Is the review in?

The newest `reviewed` event must be later than the newest `review_requested`:

```powershell
gh api 'repos/OWNER/REPO/issues/NNN/timeline' --paginate --jq '.[] | select(.event == "reviewed" or .event == "review_requested") | .event' | Select-Object -Last 1
```

`reviewed` → in. `review_requested` → pending. Nothing → no review was ever requested. (bash:
`| tail -n 1`.) A human review also produces `reviewed`; check the author when it matters.

## Unresolved threads

REST does not report whether a thread is resolved; GraphQL does. Keep the thread `id` (to
resolve) and the first comment's `databaseId` (to reply).

```powershell
$q = 'query { repository(owner: "OWNER", name: "REPO") { pullRequest(number: NNN) { reviewThreads(first: 100) { nodes { id isResolved isOutdated comments(first: 10) { nodes { databaseId author { login } path line originalLine body } } } } } } }'
gh api graphql -f query=$q --jq '.data.repository.pullRequest.reviewThreads.nodes[] | select(.isResolved == false)'
```

## Review overview — thread-less findings

```powershell
gh api 'repos/OWNER/REPO/pulls/NNN/reviews' --jq '.[-1].body'
```

Copilot reports some findings only here — for example a "Previously missed" section under a
header that says "Findings: None". Treat them like any other finding. There is no thread to
reply to, so record each one's outcome in a single PR comment per round (SKILL.md, Phase B
step 6), and in the final report:

```powershell
gh pr comment NNN --body-file path\to\overview-comment.md
```

## Reply, then resolve

```powershell
gh api 'repos/OWNER/REPO/pulls/NNN/comments/DATABASE_ID/replies' -f body='Fixed in abc1234: ...'
gh api graphql -f query='mutation($id: ID!) { resolveReviewThread(input: { threadId: $id }) { thread { isResolved } } }' -f id=THREAD_ID
```

## Request a Copilot review

`gh pr edit --add-reviewer "@copilot"` fails on some `gh` versions; use the API, then confirm
through GraphQL — the REST `requested_reviewers` list does not show the bot.

```powershell
gh api -X POST 'repos/OWNER/REPO/pulls/NNN/requested_reviewers' -f 'reviewers[]=copilot-pull-request-reviewer[bot]'
gh api graphql -f query='query { repository(owner: "OWNER", name: "REPO") { pullRequest(number: NNN) { reviewRequests(first: 10) { nodes { requestedReviewer { __typename ... on Bot { login } } } } } } }'
```

## Wait for the review (run in the background)

PowerShell, 15 minutes, checks every 30 seconds:

```powershell
$deadline = (Get-Date).AddMinutes(15); $state = 'timeout'; while((Get-Date) -lt $deadline) { $last = gh api 'repos/OWNER/REPO/issues/NNN/timeline' --paginate --jq '.[] | select(.event == "reviewed" or .event == "review_requested") | .event' | Select-Object -Last 1; if($last -eq 'reviewed') { $state = 'review in'; break }; Start-Sleep -Seconds 30 }; $state
```

bash:

```bash
end=$((SECONDS+900)); state=timeout; while [ $SECONDS -lt $end ]; do last=$(gh api 'repos/OWNER/REPO/issues/NNN/timeline' --paginate --jq '.[] | select(.event == "reviewed" or .event == "review_requested") | .event' | tail -n 1); [ "$last" = reviewed ] && { state='review in'; break; }; sleep 30; done; echo "$state"
```

## Issues for deferred findings (after the user confirms, unless the project lets you file without asking)

```powershell
gh issue create --title '...' --body-file path\to\body.md
```

Never pass the body inline. Link the PR and the finding IDs in the body.
