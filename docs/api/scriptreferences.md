# ScriptReferences

```csharp
public sealed class ScriptReferences
```

Every place a script, its modules and the others given with it name one variable, constant, procedure, parameter or label ([`FindReferences`](reqqengine.md#findreferences)).

## Properties

### Definition

```csharp
public ScriptRange? Definition { get; }
```

The place that declares it, as [`Definition`](scriptword.md#definition). `null` for a variable that is exposed and that nothing gives a value, which is an error.

### Places

```csharp
public IReadOnlyList<ScriptRange> Places { get; }
```

Where the name is, the one that declares it included: those in the script first, then those in each other file, each in the order of its text.
