# ScriptCompletion

```csharp
public readonly struct ScriptCompletion
```

One thing a REPL can offer to complete a word with ([`Complete`](reqqsession.md#complete)).

## Constructors

### ScriptCompletion

```csharp
public ScriptCompletion(string text, ScriptCompletionKind kind, string detail)
```

One thing a REPL can offer to complete a word with ([`Complete`](reqqsession.md#complete)).

- `text`: The word that replaces the one typed.
- `kind`: What it names.
- `detail`: One line about it, as Reqq writes it: a variable's type, a member's signature.

## Properties

### Detail

```csharp
public string Detail { get; }
```

One line about it, as Reqq writes it: `total as int` for a variable, `Trim() as string` for a method, with the number of its other overloads, `class System.Text.StringBuilder` for a type.

### Kind

```csharp
public ScriptCompletionKind Kind { get; }
```

What it names.

### Text

```csharp
public string Text { get; }
```

The word that replaces the one typed: a name, without the brackets of a call.

## Methods

### ToString

```csharp
public override string ToString()
```

The value as a text, for a log or a debugger.
