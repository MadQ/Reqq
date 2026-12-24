# ScriptTrace

```csharp
public enum ScriptTrace
```

What a script's run traces before its own `trace` says otherwise ([language design §7](../design/language-design.md#7-control-flow), *Tracing*), from least to most: each shows what the ones before it do. See [`Trace`](reqqengine.md#trace).

The hosting API's own, rather than the runtime's: an embedder depends on this enum alone, and the runtime stays free to change how it keeps the setting.

## Values

- `Off` (0): Nothing, as after `trace off`.
- `Labels` (1): Each label passed or jumped to, and each procedure entered, as after `trace labels`.
- `All` (2): Each clause, before it runs, as after `trace all`.
- `Results` (3): Each clause, and what it computed, as after `trace results`.
