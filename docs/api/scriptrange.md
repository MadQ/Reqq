# ScriptRange

```csharp
public sealed class ScriptRange
```

A piece of a script's text, by its lines and columns, as editors count them.

## Properties

### Column

```csharp
public int Column { get; }
```

The column it starts at, from 1, in UTF-16 characters.

### EndColumn

```csharp
public int EndColumn { get; }
```

The column after its last character, from 1, in UTF-16 characters.

### EndLine

```csharp
public int EndLine { get; }
```

The line it ends on, from 1.

### Line

```csharp
public int Line { get; }
```

The line it starts on, from 1.

### Path

```csharp
public string Path { get; }
```

The path of the file it is in: a module's, or the path given with the script, which may be empty.

## Methods

### ToString

```csharp
public override string ToString()
```

The form compilers use, which editors and build logs link to the place: `hello.reqq(3,5)`.
