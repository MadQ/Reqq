# Reqq documentation

| Folder | Purpose | Status |
|---|---|---|
| [design/](design/) | **Why**: design notes and decisions | in progress |
| language/ | **What**: the normative language reference | not started |
| guide/ | **How**: tutorials and walkthroughs | not started |
| hosting/ | Embedding Reqq in a .NET application | not started |
| repl/ | Using the REPL and its meta-commands | not started |
| diagnostics/ | One page per diagnostic ID (`RQ0001`, …) | not started |

## Design notes

- [Language design](design/language-design.md): goals, principles, syntax, semantics,
  architecture, solution and documentation structure.
- [Numeric model](design/numeric-model.md): literals, conversions, operators, overflow,
  and the `ReqqValue` runtime representation.
- [Dumb ideas](design/dumb-ideas.md): ideas that might be brilliant or terrible, before
  they are adopted or rejected.

## Conventions

- A decision lands in `design/` first, and moves into `language/` once it is implemented.
- Every code sample in the documentation is extracted and run by the conformance tests.
- Every diagnostic the compiler can report has a page in `diagnostics/`.
