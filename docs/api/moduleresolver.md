# ModuleResolver

```csharp
public delegate ScriptModule? ModuleResolver(string name, string requiredBy)
```

Finds the module a script's `requires` names ([language design §7](../design/language-design.md#7-control-flow), *Modules*): `name` is the text of the `requires`, and `requiredBy` the path of the file it is in, the script's or another module's, so a name can be found relative to it: for an `interpret`'s code, the file the `interpret` is in, and empty for a REPL entry, which has no file, or its folder ([`Folder`](reqqsession.md#folder)). Returns null when there is no such module, which is the error [RQ0047](../diagnostics/RQ0047.md), or [`Refuse`](scriptmodule.md#refuse), with the reason, for one the script may not load, which is [RQ0051](../diagnostics/RQ0051.md).

A module is loaded once per [`Path`](scriptmodule.md#path), however many files require it. To know the script by the same paths, the engine also asks for the script's own path as required by itself (`name` and `requiredBy` both the script's path): a module the script requires that requires the script back is then the script, and loads nothing more. Only the answer's path is used, as that file is loaded already, so its source may be empty; a resolver that does not know the script answers null. That question is asked when the script is compiled.

The other questions are asked again each time a script the engine has compiled is run again, and the script is compiled again when an answer changed, so an edited module is not run from an old program; so are an `interpret`'s each time it runs code it ran before. A [`ReqqSession`](reqqsession.md) asks again for the modules of its earlier entries with each entry, and leaves one the resolver does not find out of that entry only. An exception the resolver throws is thrown to the caller of [`Run`](reqqengine.md#run), or of the session's run.
