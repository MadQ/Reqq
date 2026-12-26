# PackageResolver

```csharp
public delegate ScriptPackages PackageResolver(IReadOnlyList<RequiredPackage> packages)
```

Finds the NuGet packages that a script's `requires package` clauses name, its modules' among them, all in one call, as one version of what they need has to suit all of them.

- `packages`: The packages, each once.

Returns: The files of the packages and of those they need, or why some are not loaded.

It is asked when the script is compiled, and again each time it is run again. The same object as before is the same answer; with another one the script is compiled again, and its packages are loaded again, for as long as the process lives. So a resolver keeps what it answered.

An exception it throws is thrown to the caller of [`Run`](reqqengine.md#run).
