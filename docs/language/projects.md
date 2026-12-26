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

- **`dotnet new reqq` writes both files,** in a folder `kettle` with `--output kettle`, once `dotnet new install Reqq.Sdk` has fetched the template.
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
> Without that, a project fails to build, and to open in Visual Studio, as `The SDK 'Reqq.Sdk/0.1.0' specified could not be found`.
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
- A `requires library` works in a project as well, for a DLL that is just a file. A [`requires package`](packages.md#in-a-program) must name the version the project has.

### In an editor

Visual Studio Code and Visual Studio check a script against the libraries of its project: the `.rqproj` in the script's folder, or in the nearest folder above it.

- **Build once, with `dotnet build`.** An editor knows a project's libraries from a list that a build leaves in the project's folder `obj`. Until then a `use` of a package's namespace is an
	error there, which says so. Visual Studio makes the list itself when it opens the project.
- **After that it follows.** A few seconds after you add a package and build, or build a C# project again, the script is checked against what is there now.
- **No `use` is needed for .NET's own types,** as for the build: `File.Exists(path)` is right as it stands, because [a built program has no sandbox](command.md#building-a-program). A script that
	you also run with `reqq` itself needs its [`use`](use.md) there, and the editor doesn't remind you.
- **A project whose `obj` lies elsewhere** is not found, as with .NET's `UseArtifactsOutput`: its scripts have errors in the editor and none in the build.
- **A module outside the project's folder** is not one of the project's when you open it by itself, as nothing there says so.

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

`dotnet sln add kettle` adds the project to a solution, with C# projects or without.

## In Visual Studio

Visual Studio 2026 opens a project, by itself or in a solution, with [Reqq's extension](https://github.com/MadQ/Reqq/blob/dev/editors/README.md#visual-studio):

- **To start one,** choose *Create a new project* and look for `reqq`.
- **F5 builds the program and debugs it,** and F9 sets a breakpoint in a script. Ctrl+F5 starts it without a debugger.
- **Solution Explorer** shows the scripts in the folder, a new one too. The project needs no line for them.
- **Packages** come from *Manage NuGet Packages*, as in a C# project.
- **There is no properties page.** Double-click the project to change what it says.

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
