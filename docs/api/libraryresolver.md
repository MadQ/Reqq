# LibraryResolver

```csharp
public delegate ScriptLibrary? LibraryResolver(string name, string requiredBy)
```

Finds the .NET library a script's `requires library` names ([.NET interop §1](../design/dotnet-interop.md#1-decided), *Libraries of a script's own*): `name` is the text of the clause, and `requiredBy` the path of the file it is in, as for a [`ModuleResolver`](moduleresolver.md). Returns null when there is no such library, which is the error [RQ0054](../diagnostics/RQ0054.md), or [`Refuse`](scriptlibrary.md#refuse), with the reason, for one the script may not load, which is [RQ0055](../diagnostics/RQ0055.md).

It is asked when the script is compiled, and again each time it is run again; the script is compiled again when an answer changed. An exception it throws is thrown to the caller of [`Run`](reqqengine.md#run), or of the session's run.
