# Projects

A project is for a program that uses NuGet packages, or C# code of yours, or that you want to build together with other projects. `dotnet build` makes a program of it, as
of a C# project. A script that needs none of that needs no project: [`reqq` runs it](command.md), and [`reqq --build`](command.md#building-a-program) makes a program of it too.

## A first project

A project is a folder with a file `kettle.rqproj`:

```xml
<Project Sdk="Reqq.Sdk/0.1.0" />
```

and a script `main.reqq`:

```rexx
say "The kettle is on."
```

```output
The kettle is on.
```

```text
> dotnet build
> bin\Debug\net11.0\kettle.exe
The kettle is on.
```

- **The program is called as the project is.** An `AssemblyName` in the project gives it another name.
- **`dotnet run` builds and starts it,** and `dotnet publish` makes a folder to give away: with `--self-contained` it runs where .NET isn't installed, and with `-p:PublishSingleFile=true`
	it is one file.
- **You need the .NET 11 SDK, and no `reqq`.** The compiler is in the package `Reqq.Sdk`, so the version in the project's first line says which compiler builds it.
- **A program has no sandbox,** as [any built one](command.md#building-a-program).

> [!NOTE]
> `Reqq.Sdk` is not on nuget.org yet. Make the package from Reqq's repository, and tell NuGet where it is:
>
> ```text
> dotnet pack src/Reqq.Sdk -c Release
> dotnet nuget add source <the repository's folder>/artifacts/package/release --name reqq
> ```
>
> When you make it again later, delete the folder `.nuget/packages/reqq.sdk` in your home folder: NuGet keeps the first one it saw of a version.

## Packages and other projects

What the project references, its scripts can [`use`](use.md), with no [`requires library`](libraries.md):

```xml
<Project Sdk="Reqq.Sdk/0.1.0">
	<ItemGroup>
		<PackageReference Include="Dapper" Version="2.1.66" />
		<ProjectReference Include="../Tools/Tools.csproj" />
	</ItemGroup>
</Project>
```

```text
use Dapper, Tools

say DbString.DefaultLength
```

- `dotnet add package Dapper` writes the line for a package.
- A script can use what a package brings along too, as in C#.
- A `requires library` works in a project as well, for a DLL that is just a file.

> [!NOTE]
> An editor checks a script by itself, and doesn't know its project yet. It reports the `use` of a package's namespace as an error where the build has none.

## Which scripts are in it

The program is `main.reqq`, with the [modules](requires.md) it requires, wherever they are. Other `.reqq` files in the folder are not compiled. For another script than `main.reqq`, name it:

```xml
<Project Sdk="Reqq.Sdk/0.1.0">
	<PropertyGroup>
		<MainScript>start.reqq</MainScript>
	</PropertyGroup>
</Project>
```

## Debugging

The configuration `Debug`, the one `dotnet build` uses unless told otherwise, makes a program [for a debugger](command.md#debugging-a-program). `Release`, which `dotnet publish` uses, makes one that .NET
optimizes.

## In a solution

`dotnet sln add kettle` adds the project to a solution. Visual Studio can't open it yet.

## What does not work

- **Only console programs.** A library or a Windows app, another `OutputType`, is [RQ9010](../diagnostics/RQ9010.md).
- **Only .NET 11,** the one this version of Reqq is made for. Another `TargetFramework` is RQ9010 too.
- **A C# project can't reference a Reqq one** to call its procedures.

## Errors

A script's errors are the build's, each with its file and place. Of the project itself:

| Diagnostic | Cause |
|---|---|
| [RQ9010](../diagnostics/RQ9010.md) | the project asks for something Reqq can't build, or its program is not there |
| [RQ0227](../diagnostics/RQ0227.md) | the program's libraries can't lie in one folder |

## See also

- [The `reqq` command](command.md#building-a-program): a program of a script, without a project.
- [Libraries of your own](libraries.md): `requires library`.
