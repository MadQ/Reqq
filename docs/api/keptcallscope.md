# KeptCallScope

```csharp
public readonly struct KeptCallScope : IDisposable
```

The scope [`CancelKeptCalls`](reqqengine.md#cancelkeptcalls) makes: while it lasts, its token stops the calls this flow of control makes of lambdas whose scripts' runs have ended. Dispose it to end the scope, which puts back the token of the scope outside it.

A struct, so a host that makes a scope for every call of a handler allocates nothing for it. Dispose it in the flow of control that made it, as a `using` does: the token is held in an [`AsyncLocal`](https://learn.microsoft.com/dotnet/api/system.threading.asynclocal-1).

## Methods

### Dispose

```csharp
public void Dispose()
```

Ends the scope: the token of the scope outside it, if any, stops the calls this flow of control makes from now on. The `default` value is no scope, and its `Dispose` does nothing.
