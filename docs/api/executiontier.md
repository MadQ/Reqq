# ExecutionTier

```csharp
public enum ExecutionTier
```

Which execution tier runs a script ([language design §11](../design/language-design.md#11-execution-architecture)).

## Values

- `Tiered` (0): The default: a run starts on the interpreter, and a run that gets hot has its program compiled to IL off its thread. Once that is done, the run's procedure calls go to the compiled code, and the program's later runs start on the IL tier. A short script never pays for compiling. Where the process cannot run generated code (Native AOT), or has no thread to compile on (a browser, WASI), every run is interpreted. The results are the same on every tier.
- `Interpreter` (1): The interpreter, for the whole run, however hot it gets. It needs no `Reflection.Emit`, so it is also the tier for Native AOT hosts.
- `Compiled` (2): The IL tier: the script compiles to an assembly in a collectible load context, unloaded after the run. Typed code runs as the IL C# would produce for it. Not available without dynamic code (Native AOT): [`Run`](reqqengine.md#run) throws [`PlatformNotSupportedException`](https://learn.microsoft.com/dotnet/api/system.platformnotsupportedexception).
