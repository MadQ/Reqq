# ScriptSeverity

```csharp
public enum ScriptSeverity
```

How serious a [`ScriptDiagnostic`](scriptdiagnostic.md) is.

The hosting API's own, rather than the compiler's: a host sees what the engine reports, and the compiler stays free to change how it keeps its diagnostics.

## Values

- `Error` (0): The script cannot run.
- `Warning` (1): The script runs, but probably not as intended.
- `Info` (2): A hint.
