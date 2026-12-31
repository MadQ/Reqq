# API reference

The types a .NET program uses to run Reqq scripts, made from the comments in the source. Start with
[Run a script from C#](../hosting/run-a-script.md) to see them at work.

The types are in the namespace `Reqq.Hosting`, but for the two exceptions, which are in `Reqq.Runtime`.

| Type | |
|---|---|
| [`BuildResult`](buildresult.md) | What [`Build`](reqqengine.md#build) made of a script. |
| [`ExecutionTier`](executiontier.md) | Which execution tier runs a script ([language design §11](../design/language-design.md#11-execution-architecture)). |
| [`KeptCallScope`](keptcallscope.md) | The scope [`CancelKeptCalls`](reqqengine.md#cancelkeptcalls) makes. |
| [`LibraryResolver`](libraryresolver.md) | Finds the .NET library a script's `requires library` names ([.NET interop §1](../design/dotnet-interop.md#1-decided), *Libraries of a script's own*). |
| [`LibraryResolvers`](libraryresolvers.md) | Ready-made [`LibraryResolver`](libraryresolver.md)s. |
| [`ModuleResolver`](moduleresolver.md) | Finds the module a script's `requires` names ([language design §7](../design/language-design.md#7-control-flow), *Modules*). |
| [`ModuleResolvers`](moduleresolvers.md) | Ready-made [`ModuleResolver`](moduleresolver.md)s. |
| [`PackageFiles`](packagefiles.md) | The files of one package. |
| [`PackageProblem`](packageproblem.md) | Why a package that a script requires is not loaded. |
| [`PackageResolver`](packageresolver.md) | Finds the NuGet packages that a script's `requires package` clauses name, its modules' among them, all in one call, as one version of what they need has to suit all of them. |
| [`ReqqCanceledException`](reqqcanceledexception.md) | The end of a run its host cancelled with a [`CancellationToken`](https://learn.microsoft.com/dotnet/api/system.threading.cancellationtoken), [RQ1010](../diagnostics/RQ1010.md) ([language design §7](../design/language-design.md#7-control-flow), *Cancellation*), with the place the run had got to when it stopped. |
| [`ReqqEngine`](reqqengine.md) | Runs Reqq scripts. |
| [`ReqqException`](reqqexception.md) | One of Reqq's own run-time errors, with an ID like a diagnostic's ([RQ1000](../diagnostics/RQ1000.md) and up) and the place in the script ([language design §7](../design/language-design.md#7-control-flow), run-time errors). |
| [`ReqqSession`](reqqsession.md) | A REPL session ([language design §13](../design/language-design.md#13-repl)). |
| [`RequiredPackage`](requiredpackage.md) | A NuGet package that a script requires. |
| [`RunResult`](runresult.md) | What [`Run`](reqqengine.md#run) made of a script. |
| [`ScriptCall`](scriptcall.md) | What the call around a place in a script takes, and which argument the place is in ([`DescribeCall`](reqqengine.md#describecall)). |
| [`ScriptCompletion`](scriptcompletion.md) | One thing a REPL can offer to complete a word with ([`Complete`](reqqsession.md#complete)). |
| [`ScriptCompletionKind`](scriptcompletionkind.md) | What a [`ScriptCompletion`](scriptcompletion.md) names. |
| [`ScriptCompletions`](scriptcompletions.md) | What [`Complete`](reqqsession.md#complete) offers. |
| [`ScriptDiagnostic`](scriptdiagnostic.md) | A problem the compiler found in a script, with its place ([language design §12](../design/language-design.md#12-embedding)). |
| [`ScriptEdit`](scriptedit.md) | A piece of a script to put another text in place of ([`ScriptRename`](scriptrename.md), [`ScriptFix`](scriptfix.md)). |
| [`ScriptFile`](scriptfile.md) | A script or a module beside the one an editor asks about, which may name what that one declares ([`FindReferences`](reqqengine.md#findreferences), [`Rename`](reqqengine.md#rename)). |
| [`ScriptFix`](scriptfix.md) | A change to a script that takes away what a diagnostic is about ([`Fixes`](scriptdiagnostic.md#fixes)), such as `default` in place of `otherwise`. |
| [`ScriptLibrary`](scriptlibrary.md) | A .NET library a [`LibraryResolver`](libraryresolver.md) found. |
| [`ScriptModule`](scriptmodule.md) | A module a [`ModuleResolver`](moduleresolver.md) found. |
| [`ScriptOutlineItem`](scriptoutlineitem.md) | A procedure or a constant in the outline of a script ([`Outline`](reqqengine.md#outline)). |
| [`ScriptPackages`](scriptpackages.md) | What a [`PackageResolver`](packageresolver.md) found. |
| [`ScriptParameter`](scriptparameter.md) | A parameter of a [`ScriptSignature`](scriptsignature.md), and where it is in its text. |
| [`ScriptPlace`](scriptplace.md) | Where in a script a run-time error happened ([language design §7](../design/language-design.md#7-control-flow), run-time errors). |
| [`ScriptRange`](scriptrange.md) | A piece of a script's text, by its lines and columns, as editors count them. |
| [`ScriptReferences`](scriptreferences.md) | Every place a script, its modules and the others given with it name one variable, constant, procedure, parameter or label ([`FindReferences`](reqqengine.md#findreferences)). |
| [`ScriptRename`](scriptrename.md) | What gives a name of a script another one, or why nothing does ([`Rename`](reqqengine.md#rename)). |
| [`ScriptSeverity`](scriptseverity.md) | How serious a [`ScriptDiagnostic`](scriptdiagnostic.md) is. |
| [`ScriptSignature`](scriptsignature.md) | A procedure, a method or a constructor that a call may be of ([`ScriptCall`](scriptcall.md)). |
| [`ScriptTextGroup`](scripttextgroup.md) | A group of a condition in a script's text ([`Groups`](reqqsession.md#groups)). |
| [`ScriptTextKind`](scripttextkind.md) | What a piece of a script's text is, for coloring it. |
| [`ScriptTextSpan`](scripttextspan.md) | A piece of a script's text and what it is ([`Classify`](reqqsession.md#classify), [`Classify`](reqqengine.md#classify)). |
| [`ScriptTrace`](scripttrace.md) | What a script's run traces before its own `trace` says otherwise ([language design §7](../design/language-design.md#7-control-flow), *Tracing*), from least to most. |
| [`ScriptWord`](scriptword.md) | What a word of a script means ([`Describe`](reqqengine.md#describe)). |
