# ScriptCompletionKind

```csharp
public enum ScriptCompletionKind
```

What a [`ScriptCompletion`](scriptcompletion.md) names.

## Values

- `Variable` (0): A variable of the session.
- `Constant` (1): A constant of the session.
- `Procedure` (2): A procedure of the session.
- `Keyword` (3): A keyword: `say`, `do`, `parse`.
- `Type` (4): A .NET type the script may use: a keyword type such as `int`, a granted type, or a type nested in one.
- `Namespace` (5): A namespace that holds a type the script may use.
- `Method` (6): A method, with all its overloads.
- `Property` (7): A property.
- `Field` (8): A field, a constant of a type or a value of an enum.
