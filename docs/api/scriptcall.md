# ScriptCall

```csharp
public sealed class ScriptCall
```

What the call around a place in a script takes, and which argument the place is in ([`DescribeCall`](reqqengine.md#describecall)).

## Properties

### Current

```csharp
public int Current { get; }
```

The index in [`Signatures`](scriptcall.md#signatures) of the one the call is of; while the arguments fit none, the first that has room for as many.

### Signatures

```csharp
public IReadOnlyList<ScriptSignature> Signatures { get; }
```

What may be called: a procedure, or each overload of a method or a constructor, those with fewer parameters first and extension methods last. Never empty.
