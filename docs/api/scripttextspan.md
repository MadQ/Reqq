# ScriptTextSpan

```csharp
public readonly struct ScriptTextSpan
```

A piece of a script's text and what it is ([`Classify`](reqqsession.md#classify), [`Classify`](reqqengine.md#classify)).

[`Start`](scripttextspan.md#start) and [`Length`](scripttextspan.md#length) count UTF-16 characters, as a [`String`](https://learn.microsoft.com/dotnet/api/system.string) and editors do.

## Constructors

### ScriptTextSpan

```csharp
public ScriptTextSpan(int start, int length, ScriptTextKind kind)
```

A piece of `length` characters from `start`, which is a `kind`.

## Properties

### Kind

```csharp
public ScriptTextKind Kind { get; }
```

What the piece is.

### Length

```csharp
public int Length { get; }
```

How long the piece is, in UTF-16 characters.

### Start

```csharp
public int Start { get; }
```

Where the piece starts, from 0, in UTF-16 characters.

## Methods

### ToString

```csharp
public override string ToString()
```

The piece as `Keyword 0..3`, for a test's message or a debugger.
