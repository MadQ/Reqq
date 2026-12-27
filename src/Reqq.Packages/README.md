# Reqq.Packages

Lets the [Reqq](https://github.com/MadQ/Reqq) scripts that your program runs with [Reqq.Hosting](https://www.nuget.org/packages/Reqq.Hosting) use NuGet
packages: a script names one, and this fetches it, with what it needs, from where your other .NET programs get theirs.

```csharp
using Reqq.Hosting;
using Reqq.Packages;

var engine = new ReqqEngine { Packages = new PackageFetcher().Resolve };
var result = engine.Run("""
	requires package "Humanizer.Core" "2.14.1"
	use Humanizer

	say "the_kettle_is_on".Humanize()
	""");

foreach (var diagnostic in result.Diagnostics)
	Console.WriteLine(diagnostic);
```

```output
the kettle is on
```

- **A package's code is not in the sandbox,** and like this, a script may name any package. Unless you wrote the script, decide for each package with `RefuseToFetch` and `Refuse`.
- **Reference it from the program itself,** and not only from a library the program uses: NuGet's own code is a small program that has to lie beside yours.
- **It needs an installed .NET 11,** so a program published as self-contained can't fetch.

Reqq is young. Its tests pass on Windows, Linux and macOS, but it has hardly been used outside Windows. Until version 1.0, a new version may break your scripts, and your code that uses this API.

[Packages in a host](https://github.com/MadQ/Reqq/blob/dev/docs/hosting/permissions.md#packages) · [Packages in a script](https://github.com/MadQ/Reqq/blob/dev/docs/language/packages.md)
