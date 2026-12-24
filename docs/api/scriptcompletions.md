# ScriptCompletions

```csharp
public sealed class ScriptCompletions
```

What [`Complete`](reqqsession.md#complete) offers: the word to replace, and what it may be replaced with.

## Properties

### Items

```csharp
public IReadOnlyList<ScriptCompletion> Items { get; }
```

What the word may be replaced with, each name once, those that start with the part typed, ignoring case. Empty where nothing is to be completed: in a string or a comment, in a number, or after a dot whose left side has no type the script may use.

### Length

```csharp
public int Length { get; }
```

The length of the word to replace, in UTF-16 characters: the part of it before the caret. 0 when none is typed yet.

### Start

```csharp
public int Start { get; }
```

Where the word to replace starts, in UTF-16 characters from the start of the text.
