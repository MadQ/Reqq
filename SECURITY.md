# Security policy

## Supported versions

Reqq is before its version 1.0. Only the newest state of the branch `dev` gets fixes; older ones are not patched.

## What the sandbox is for

A script can use only the .NET types that its host, or the person who runs it, grants. A way around that is a vulnerability, and so is anything
else here that lets a script, a package or a file do more than was allowed. For example:

- a script that reaches files, programs, the network, the environment or reflection without a grant;
- a denied type that can be used all the same;
- code of a library or package that runs before it was allowed, or because a script was only opened in an editor;
- an answer to `reqq`'s question that counts for more than it said, or for another script.

These are known limits, and no vulnerabilities:

- a script that hangs, fills the memory, or ends its process with a stack overflow inside .NET;
- what a script does with a grant it was given: a yes to writing files is a yes to nearly everything;
- anything with the sandbox off (`--dangerously-grant-all`, `--footgun-mode on`, `AllowEverything`);
- what building a project (`.rqproj`) runs: MSBuild and the packages of a project run code, as in every .NET project.

[What a script may do](docs/hosting/permissions.md) and [The sandbox and grants](docs/guide/concepts/sandbox.md) have the details. Scripts from people you do not trust
belong in a process of their own, with limits set by the operating system.

## Reporting a vulnerability

Please **do not** open a public issue. Use GitHub's [private report](https://github.com/MadQ/Reqq/security/advisories/new) or, where that is not available, write to the
maintainer in private through [github.com/MadQ](https://github.com/MadQ).

Say what you ran (the script, the command and the output of `reqq --version`), what happened, and what should have. One person maintains Reqq, so an answer can take some days. A fix comes before the
details are made public, and you are named in it if you like.
