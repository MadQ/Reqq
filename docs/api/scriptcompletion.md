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

### TakesBlank

```csharp
public bool TakesBlank { get; }
```

Whether a blank is to follow when the word is picked: after a keyword that something comes after, as in `say ` or `default `. Not after one that can end its line, such as `end` or `do`, or is a value or a type, such as `null`.

An editor whose list is open as one types takes Enter for a new line only when the item would change nothing: a blank after `do` would be put in instead.

### Text

```csharp
public string Text { get; }
```

The word that replaces the one typed: a name, without the brackets of a call.

## Methods

### TextAt

```csharp
public string TextAt(string text, int caret)
```

What to put in place of the word typed before `caret` in `text`: the word, with its blank ([`TakesBlank`](scriptcompletion.md#takesblank)) where none is there yet.

- `text`: The text it is picked in.
- `caret`: Where the caret is, in UTF-16 characters.

### ToString

```csharp
public override string ToString()
```

The value as a text, for a log or a debugger.
