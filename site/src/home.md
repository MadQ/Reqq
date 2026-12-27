---
title: Reqq
description: A small scripting language for .NET.
editUrl: false
tableOfContents: false
---

Reqq is a scripting language for .NET, after Rexx and ARexx: terse, readable, and with words where others have symbols. It is
pronounced "reck".

```reqq
do name over ["Ada", "Grace"]
	say "Hello," name
end
```

It is young: nobody except its author has used it so far, and the language will still change. [What Reqq is, and when to use something else](/guide/start/what-reqq-is/)
says what it is good for.

- **[The language](/language/clauses/)**: what each instruction does, and the rules.
- **[The `reqq` command](/language/command/)**: running scripts, and what they may reach.
- **[The REPL](/repl/)**: trying things out, a line at a time.
- **[Diagnostics](/diagnostics/)**: what an error means, by its number.
