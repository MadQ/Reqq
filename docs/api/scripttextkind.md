# ScriptTextKind

```csharp
public enum ScriptTextKind
```

What a piece of a script's text is, for coloring it. The kinds after [`ScriptTextKind.Operator`](scripttextkind.md) take knowing what the names mean, so only [`Classify`](reqqengine.md#classify) gives them; to [`Classify`](reqqsession.md#classify) all of them are a [`ScriptTextKind.Name`](scripttextkind.md).

## Values

- `Keyword` (0): A word the parser read as a keyword (`say`, `do`, `as`, `and`), or `true`, `false` or `null`. Reqq's keywords are not reserved, so a word that is a keyword elsewhere is a [`ScriptTextKind.Name`](scripttextkind.md) where it names a variable.
- `Name` (1): A name that is not in a type's place: a variable, a parameter, a label, and any of which nothing more is known.
- `Type` (2): A name in a type's place: after `as`, in `List of int` or `int?`, after `is`, in `use`.
- `Number` (3): A number.
- `String` (4): A string of any kind, a character, or the text of an interpolated string around its holes.
- `Comment` (5): A comment, `--` to the end of the line or `/* … */`.
- `Directive` (6): A directive line, `#abutment`, `#checked`, `#culture`, `#dijkstra` or `#warn`.
- `Operator` (7): An operator written with symbols, `+`, `||`, `=`, `<=`.
- `Constant` (8): The name of a constant, where it is declared and used.
- `Procedure` (9): The name of a procedure, where it is declared and used.
- `Method` (10): The name of a .NET method that is called, `Max` in `Math.Max(1, 2)`.
- `Member` (11): The name of any other member: a property, a field, an event, a value of an enum.
- `Namespace` (12): A namespace, or a part of one: `System` in `System.Math.Max(1, 2)`, `System.IO` in `use System.IO`.
