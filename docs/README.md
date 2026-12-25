# Reqq documentation

| Folder | Purpose | Status |
|---|---|---|
| [design/](design/) | **Why**: design notes and decisions | in progress |
| [language/](language/) | **What**: the normative language reference | [source text](language/source.md), [clauses](language/clauses.md), [loops](language/do.md), [parsing text](language/parsing.md), [host commands](language/address.md), [names the host exposes](language/expose.md), [the `reqq` command](language/command.md) |
| [guide/](guide/) | **How**: first steps, coming from another language, tutorials, how-to, concepts | [first script](guide/start/first-script.md), [coming from bash](guide/from/bash.md), [renaming files](guide/tutorials/rename-files.md), [files and folders](guide/how-to/files.md), [the sandbox](guide/concepts/sandbox.md) |
| [api/](api/) | The API reference, made from the comments in the source | [ReqqEngine](api/reqqengine.md), [ReqqSession](api/reqqsession.md) |
| [hosting/](hosting/) | Embedding Reqq in a .NET application | [run a script](hosting/run-a-script.md), [values](hosting/values.md), [permissions](hosting/permissions.md) |
| [repl/](repl/README.md) | Using the REPL and its meta-commands | [the REPL](repl/README.md): entries, variables, procedures |
| [diagnostics/](diagnostics/README.md) | One page per diagnostic ID (`RQ0001`, …) | lexer and parser diagnostics |

[toc.json](toc.json) is the order of the pages and the words of the index, for the [site](../site/README.md) made of these files. A new
page goes into it.

## Design notes

- [Language design](design/language-design.md): goals, principles, syntax, semantics,
	architecture, solution and documentation structure.
- [Numeric model](design/numeric-model.md): literals, conversions, operators, overflow,
	and the `ReqqValue` runtime representation.
- [.NET interop](design/dotnet-interop.md): naming .NET types, making objects, calling
	members, and what the host grants a script.
- [Compiling to disk](design/compiler.md): programs that run without `reqq`, with `reqq --build`; partly built.
- [NuGet packages](design/packages.md): a plan for `requires package`.
- [Visual Studio](design/visual-studio.md): what an extension for it would take, and Reqq projects.
- [Documentation plan](design/documentation-plan.md): the site, the guides and tutorials, and who writes them.
- [Dumb ideas](design/dumb-ideas.md): ideas that might be brilliant or terrible, before
	they are adopted or rejected.

## Conventions

- A decision lands in `design/` first, and moves into `language/` once it is implemented.
- Every code sample in the documentation is tested, except the design notes', which are often
	proposals: the reference's (`language/`), the guides' and the README's are run on every tier, and the
	diagnostic pages' are parsed and bound, those of run-time errors run too.
- An `output` fence below a sample is exactly what the sample writes; that is tested too, as is every link.
- American spelling: color, behavior.
- Every diagnostic the compiler can report has a page in `diagnostics/`.
