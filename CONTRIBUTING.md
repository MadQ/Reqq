# Contributing to Reqq

Thank you for looking into Reqq! Bug reports, ideas, corrections to the documentation and code are all welcome. By taking part you agree to the [code of conduct](CODE_OF_CONDUCT.md).
What you contribute is under the project's [MIT License](LICENSE).

Report a hole in the sandbox [in private](SECURITY.md), not in an issue.

## Reporting a bug

Look for it among the [issues](https://github.com/MadQ/Reqq/issues) first. The best report is a short script that shows the bug, with what it writes and what you expected. If the tiers disagree
(`reqq --tier interpreter` and `reqq --tier compiled`), say so: that is always a bug.

## Suggesting something

The language is still being designed, and every decision is written down with its reason. Before you suggest a change, see whether it was thought about already: in the
[language design](docs/design/language-design.md), whose last sections have the open questions, and among the [dumb ideas](docs/design/dumb-ideas.md), adopted and rejected ones. Then open an issue.

## Your first pull request

1. **Say what you plan.** A typo needs no issue. For anything bigger, open one or comment on it first. A change to the language is a design question, which is settled before the code is written.
2. **Fork the repository and make a branch off `dev`:** `feat/short-description`, or `fix/…` or `docs/…`.
3. **Build and test.** You need the .NET SDK that [`global.json`](global.json) names.

	```
	dotnet build Reqq.slnx
	dotnet test --solution Reqq.slnx --no-build
	```

	The tests need no network once the packages are restored. `Reqq.Interpreter.Tests` is still empty, and ends with exit code 8.
4. **Write in your own style.** Nobody's formatting is the rule here. The one rule: don't restyle code that you are not otherwise changing.
5. **Add a test.** The primary ones are Reqq programs with their expected output, in [`tests/Reqq.Conformance/cases`](tests/Reqq.Conformance/cases/README.md), which run on every tier. A new feature has
	one, and a fix has one that fails without it.
6. **Move the documentation along.** A change in behavior updates the pages that describe it. Their code samples are run by the tests.
7. **Open a pull request against `dev`.**

[AGENTS.md](AGENTS.md) has the rest: how the projects may refer to each other, what counts as fast enough and how it is measured, and what a review looks at. Its workflow, with its review loops and Git
rules, is the maintainer's own; you can skip that part. If you work with an AI agent, point it at that file.
