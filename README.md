# Reqq

*Pronounced "reck", rhymes with "check".*

Reqq is an interpreted, embeddable .NET scripting language inspired by Rexx and ARexx:
terse, readable, keyword-driven and brace-free, with full access to .NET, a built-in REPL,
and an execution engine that compiles hot code to IL.

#### Do we really need yet another programming language?
No, we absolutely do not. Good-bye.

---
```rexx
use System.IO

parse arg dir pattern .
if pattern = '' then pattern = '*.cs'

total = 0
do f over Directory.GetFiles(dir, pattern)
	n = File.ReadAllLines(f).Length
	total += n
	say f.PadRight(60) n
end
say 'Total:' total
```

Status: **design phase**. Nothing is implemented yet, and the language will change a lot.

## Documentation

- [Documentation map](docs/README.md)
- [Language design](docs/design/language-design.md)
- [Numeric model](docs/design/numeric-model.md)
