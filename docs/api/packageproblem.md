# PackageProblem

```csharp
public sealed class PackageProblem
```

Why a package that a script requires is not loaded.

## Properties

### Id

```csharp
public string Id { get; }
```

The package's name.

### IsRefused

```csharp
public bool IsRefused { get; }
```

Whether the host refuses it, by [`Refuse`](packageproblem.md#refuse).

### Reason

```csharp
public string Reason { get; }
```

Why it is not loaded.

## Methods

### NotFound

```csharp
public static PackageProblem NotFound(string id, string reason)
```

The package `id` can't be had: the error [RQ0057](../diagnostics/RQ0057.md), whose message ends in `reason`.

- `id`: The name of a package the script requires.
- `reason`: Why, as the end of a sentence, without a period.

### Refuse

```csharp
public static PackageProblem Refuse(string id, string reason)
```

The script may not load the package `id`: the error [RQ0058](../diagnostics/RQ0058.md), whose message ends in `reason`.

- `id`: The name of a package the script requires.
- `reason`: Why, as the end of a sentence, without a period: `it was not allowed`.
