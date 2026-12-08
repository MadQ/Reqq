---
name: roslynmcp
description: "C# and .NET work with the roslyn_* tools (MadQ.RoslynMcp): reading, searching, editing, renaming or refactoring .cs files; solutions and projects (.sln, .slnx, .csproj, .props, .targets, Directory.Build.*, NuGet references); compiler errors and warnings, builds and restores. Load before the first read, search or edit of such a file, and before running dotnet build, grep or sed on one."
---

# C# and .NET work with the roslyn_* tools

The MadQ.RoslynMcp server answers from the Roslyn compiler: a symbol is what the compiler resolves it to, diagnostics need no build, and a replacement that adds a syntax error is refused before it is written. For `.cs` files, and for solution, project and props files, use its tools instead of Read, Grep, Glob, Edit and the shell.

`projectPath` is optional on most tools: it defaults to the solution of the session's root, and a tool that names a file or a symbol finds the project itself. Paths are relative to the workspace root, or the unique end of a file's path.

## When the tools are listed by name only

Claude Code defers most MCP tools. The server has it load `roslyn_read_file`, `roslyn_get_file_outline`, `roslyn_get_member_body`, `roslyn_search_files`, `roslyn_replace_in_file` and `roslyn_multi_edit` from the start; where they show as deferred, load them as well. Load the others a task needs in one ToolSearch call, with the names as the session lists them: `select:mcp__<server>__roslyn_get_diagnostics,mcp__<server>__roslyn_replace_in_code,…`, where `<server>` is the server's key in this session.

## Reading

- `roslyn_get_file_outline`: a file's types and members without bodies. Start here in a file not seen before.
- `roslyn_get_member_body`: one member or type by name, instead of the whole file.
- `roslyn_read_file`: a line range of any text file.

## Finding

- Text: `roslyn_search_files` (regex). Each hit comes under the declaration it is in, with the `lines` to read that member and the `at` to edit it. C# source by default; name other files in `filePattern` (`*.csproj`, `Directory.Build.*`, `*.md`, `*`).
- A symbol: `roslyn_get_symbol_definition` for where it is declared, `roslyn_find_references` and `roslyn_find_callers` for its uses, `roslyn_find_implementations` for what implements it, each by `symbolName`, with `containingType` to pick one of several symbols of a name. The first two take several names in one call (`symbolName: "A|B"`). `roslyn_get_type_hierarchy` answers a type's bases and derived types by `typeName`.
- Only in comments, strings or identifiers: `roslyn_semantic_search`; string values: `roslyn_find_string_literal`.
- What a referenced package offers: `roslyn_search_metadata`.
- Files by name: `roslyn_list_files`.

## Editing

Pick by the size of the change:

- A few lines: `roslyn_replace_in_file`, quoting the old lines. A literal snippet that matches several times replaces nothing and lists the places; say which with `inMember`, or set `replaceAll`.
- A whole member or type: `roslyn_replace_in_code`, by `nodeKind` and name, with nothing of the old text to quote. It keeps the comments and blank lines around the node.
- New lines at a place: `roslyn_insert_lines`. A new file, or a file rewritten whole: `roslyn_write_file`.
- More than one edit, in one file or several: `roslyn_multi_edit`, one call. Every position is that of the files before the batch, and nothing is written when any edit cannot be made. A write that fails after others succeeded is reported file by file: go on from those states and their backup tokens, do not send the batch again.

The two replace tools and a batch check the C# they leave, and an edit refused for a syntax error quotes the parser: correct the text, do not turn the check off. `roslyn_write_file` and `roslyn_insert_lines` alone write what they are given: check new code with `roslyn_check_syntax` first, or with `roslyn_get_diagnostics` after. An edit answers a backup token for each file it wrote over (a newly created file has none). `roslyn_local_history` restores a file from its token, and lists a file's snapshots when no token is at hand, as after a rename or a refactoring.

## Before retyping code

Each is a preview that answers a diff and a token, then an apply that takes the token:

- Rename: `roslyn_preview_rename`, then `roslyn_apply_rename`. Every reference in the loaded solution is updated; a `_caution` on the preview names other solutions that hold the symbol's project, which the rename does not reach.
- Move a type to its own file, extract a method, introduce a local, invert an `if`: `roslyn_list_refactorings` at the place, `roslyn_preview_refactoring` for one action at the same place, `roslyn_apply_refactoring`.
- A fix for a diagnostic: `roslyn_preview_code_fix`, then `roslyn_apply_code_fix`.
- A new parameter with callers kept working: `roslyn_change_signature`, then `roslyn_apply_signature_change`.

## Checking

- After an edit: `roslyn_get_diagnostics`. It says whether the code compiles, without a build. In a project with standing warnings add `changedOnly: true`, which lists warnings only for the files the git working tree changes; errors are always listed.
- `roslyn_build_project` only when the binaries are needed, such as before running tests: one call for the solution, never one per project, and not `dotnet build` in the shell. Without `projectPath` that is the session's solution; for code in another solution, or where the session's root holds several, pass that solution's `.sln` or `.slnx`. `roslyn_restore_packages` restores.
- A project's properties as MSBuild evaluates them, and where each is set: `roslyn_get_project_info`.

## Paging

An answer with `has_more` carries a `page_token`. Pass it back with the same arguments and without `skip` or `take`.

## When an answer looks wrong

- A file "not found": the hint names the directory the path was looked for in. Give the path relative to it, or in full; for a file in another solution, that solution as `projectPath`.
- A symbol "not found": the answer's `did_you_mean` lists near names, and a candidate list means the name is declared more than once.
- Hundreds of errors for types and namespaces after a small edit, or results that look stale: `roslyn_check_drift`. Its hint names the remedy, usually `roslyn_restore_packages` or `roslyn_reload`.
- Which workspace an omitted `projectPath` stands for, and what is loaded: `roslyn_info`.

<!-- Written by madq-roslynmcp setup-project, which rewrites this file when a later version brings another text. A file edited by hand is left alone. [text r2 3b77d3bbeb1f27cd] -->
