# ScriptTextGroup

```csharp
public readonly struct ScriptTextGroup
```

A group of a condition in a script's text ([`Groups`](reqqsession.md#groups)).

[`Start`](scripttextgroup.md#start) and [`Length`](scripttextgroup.md#length) count UTF-16 characters, as a [`String`](https://learn.microsoft.com/dotnet/api/system.string) and editors do.

## Constructors

### ScriptTextGroup

```csharp
public ScriptTextGroup(int start, int length, int depth)
```

A group of `length` characters from `start`, inside `depth` others.

## Properties

### Depth

```csharp
public int Depth { get; }
```

How many other groups it is inside of: 0 for an outermost one.

### Length

```csharp
public int Length { get; }
```

How long the group is, in UTF-16 characters.

### Start

```csharp
public int Start { get; }
```

Where the group starts, from 0, in UTF-16 characters.

## Methods

### ToString

```csharp
public override string ToString()
```

The group as `0..12 depth 0`, for a test's message or a debugger.
