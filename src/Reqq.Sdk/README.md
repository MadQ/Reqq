# Reqq.Sdk

Builds projects of [Reqq](https://github.com/MadQ/Reqq) scripts with `dotnet build`, for a script that uses NuGet packages or C# projects, or that is part of a
solution. The compiler is in the package, so you need nothing but the .NET 11 SDK.

```text
dotnet new install Reqq.Sdk
dotnet new reqq --output kettle
cd kettle
dotnet run
```

That makes a project, `kettle.rqproj`:

```xml
<Project Sdk="Reqq.Sdk/0.1.1" />
```

and a script beside it, `main.reqq`:

```rexx
say "Ahoy!"
```

```output
Ahoy!
```

Reqq is young. Its tests pass on Windows, Linux and macOS, but it has hardly been used outside Windows. Until version 1.0, a new version may break your scripts.

[Projects](https://github.com/MadQ/Reqq/blob/dev/docs/language/projects.md) · [A tour of Reqq](https://github.com/MadQ/Reqq/blob/dev/docs/guide/start/tour.md)
