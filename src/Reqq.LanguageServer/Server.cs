using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Reqq.Hosting;

namespace Reqq.LanguageServer;

/// <summary>
/// A language server for Reqq scripts (language design §13, <i>Editors</i>): an editor tells it what its documents hold as they
/// are typed, and gets the errors and warnings <c>reqq</c> would give, what each word is, to color it, and what it means, over the Language
/// Server Protocol 3.17. It never runs a script.
/// </summary>
/// <remarks>
/// <para>
/// Every change comes with the whole text and the whole script is compiled again: a few milliseconds for hundreds of lines,
/// so there is nothing to gain by doing less, and it could go wrong.
/// </para>
/// <para>
/// One thread reads messages and another does everything else. A document is checked only while no message waits, so of
/// several changes that came together only the last is checked. The colors come from the same check, so a request for them
/// waits for it too.
/// </para>
/// <para>
/// A script's <c>use</c>s count as grants (<see cref="ReqqEngine.Check"/>). A module that is open in the editor is taken as it
/// is there, not as it was saved, and the documents that load it are checked again when it changes.
/// </para>
/// <para>
/// Every two seconds in which nothing is asked, it looks whether a file that a check read has changed, or one that was missing is there. An editor may
/// say so too, but not of every file: Visual Studio says nothing while a project is open, and libraries lie outside the folder.
/// </para>
/// </remarks>
public sealed partial class Server
{
	const int ParseError = -32700;
	const int InvalidRequest = -32600;
	const int MethodNotFound = -32601;
	const int InternalError = -32603;
	const int NotInitialized = -32002;
	const int RequestCancelled = -32800;
	const int ContentModified = -32801;
	const int RequestFailed = -32803;

	/// <summary>The extensions' command that fetches the packages of the script in the editor.</summary>
	const string FetchCommand = "reqq.fetchPackages";

	/// <summary>What a script in no project is checked with, and what one in a project is (<see cref="EngineFor"/>).</summary>
	readonly ReqqEngine engine, projects;
	readonly string version;
	readonly MessageStream messages;
	readonly ModuleResolver? files;
	readonly Dictionary<string, Document> documents = new(StringComparer.Ordinal);
	readonly OpenFolders folders = new();
	bool initialized, shutDown, linksCodes, relates, recolors, plainHover, hasStatusBar, takesSnippets, picksByBlank, fetches, fetchesByMessage;

	/// <summary>The requests not answered yet, in order. <c>ColorsOf</c> is the document whose text the answer is only good for: one whose colors are asked for, or a name of which is to change; null for one that a change of the document leaves as it was.</summary>
	readonly List<(JsonNode Id, string? ColorsOf, Func<JsonNode?> Answer)> asked = [];
	int requests;

	/// <summary>The document being checked, which notes the modules it asks for.</summary>
	Document? current;

	/// <summary>The libraries of the document that is looked at, for its check or a request.</summary>
	DocumentLibraries? libraries;

	/// <summary>That document.</summary>
	Document? looked;

	/// <summary>Makes a server that reads from <paramref name="input"/> and answers on <paramref name="output"/>.</summary>
	/// <param name="engine">
	/// What scripts are checked with: its grants, modules, libraries and address environments. The server's alone from now on. Without
	/// <see cref="ReqqEngine.Libraries"/> the server reads libraries from disk, runs none of their code, and does not lock their files.
	/// </param>
	/// <param name="projects">
	/// What the scripts of a project (<c>.rqproj</c>) are checked with: grants and address environments as its build has them, with everything allowed. It gets the
	/// modules and libraries of <paramref name="engine"/>, and is the server's alone too.
	/// </param>
	/// <param name="version">What it tells the editor its version is.</param>
	/// <param name="input">The editor's messages.</param>
	/// <param name="output">Where the server's go.</param>
	public Server(ReqqEngine engine, ReqqEngine projects, string version, Stream input, Stream output)
	{
		this.engine = engine;
		this.projects = projects;
		this.version = version;
		messages = new(input, output);
		files = engine.Modules;
		if (files is not null)
			engine.Modules = Module;
		var find = engine.Libraries ?? LibraryResolvers.Files(load: path => libraries!.Load(path));
		engine.Libraries = (name, requiredBy) =>
		{
			var library = find(name, requiredBy);
			if (library is null)
				current?.IsMissing(name, requiredBy);
			return library;
		};
		engine.Packages ??= PackagesOf;
		projects.Packages = engine.Packages;
		projects.Modules = engine.Modules;
		projects.Libraries = engine.Libraries;
	}

	/// <summary>What was fetched of the packages that scripts require. Null, the default, when nothing is known of any.</summary>
	public KeptPackages? Packages { get; init; }

	/// <summary>How long it waits for a message before it looks whether files have changed; <see cref="Timeout.InfiniteTimeSpan"/> for never, which only tests want.</summary>
	internal TimeSpan LooksEvery { get; init; } = TimeSpan.FromSeconds(2);

	/// <summary>A document open in the editor.</summary>
	sealed class Document(string uri)
	{
		public readonly string Uri = uri;

		/// <summary>Its path, or <c>""</c> when it is no file.</summary>
		public readonly string Path = FileUris.ToPath(uri);
		public string Text = "";
		public JsonNode? Version;

		/// <summary>Whether it is to be checked.</summary>
		public bool Changed;

		/// <summary>Whether it is to be checked for what another file holds now, so that its editor does not know to ask for its colors again.</summary>
		public bool AffectedByOther;

		/// <summary>What the pieces of its text are, by its last check; null when that failed.</summary>
		public IReadOnlyList<ScriptTextSpan>? Pieces;

		/// <summary>What its last check found wrong in it, not in its modules; none when that failed.</summary>
		public IReadOnlyList<ScriptDiagnostic> Problems = [];

		/// <summary>The paths of the modules its last check loaded.</summary>
		public readonly HashSet<string> Modules = new(FileUris.Paths);

		public readonly DocumentLibraries Libraries = new();

		/// <summary>Those of its packages, apart as when it runs: another version of one of the others may be among them.</summary>
		public readonly DocumentLibraries Packages = new();

		/// <summary>The project it is in; null for none.</summary>
		public ScriptProject? Project;

		/// <summary>The files of its modules, and those its last check found missing.</summary>
		public readonly FileStamps Files = new();

		/// <summary>Remembers that there is no file <paramref name="name"/>, which <paramref name="requiredBy"/> requires, as it may come.</summary>
		public void IsMissing(string name, string requiredBy)
		{
			if (System.IO.Path.IsPathFullyQualified(requiredBy) && !name.Contains('\0'))
				Files.Note(System.IO.Path.GetFullPath(name, System.IO.Path.GetDirectoryName(requiredBy) ?? requiredBy));
		}

		/// <summary>Whether a file its last check read, or missed, is another now, or it is in another project. See <see cref="FileStamps.HaveChanged"/>.</summary>
		public bool HasNewFiles(Dictionary<string, (DateTime, long)> now) => Files.HaveChanged(now) || Libraries.HaveChanged(now) || Packages.HaveChanged(now) || ScriptProject.Of(Path, Project) != Project;
	}

	/// <summary>Serves until the editor says <c>exit</c> or is gone. The exit code: 0 when it was told to shut down first, as the protocol has it.</summary>
	public int Run()
	{
		using var waiting = new BlockingCollection<(JsonNode? Message, Exception? Error)>();
		// A thread of the background: a read of standard input cannot be stopped, and must not keep the process.
		new Thread(() => ReadAll(waiting)) { IsBackground = true, Name = "Reqq language server input" }.Start();
		try
		{
			while (true)
			{
				if (!waiting.TryTake(out var next))
				{
					if (asked.Count > 0)
					{
						var (id, _, answer) = asked[0];
						asked.RemoveAt(0);
						AnswerWith(id, answer);
						continue;
					}

					if (documents.Values.FirstOrDefault(d => d.Changed) is { } changed)
					{
						Check(changed);
						continue;
					}

					if (waiting.IsCompleted)
						break;
					if (!waiting.TryTake(out next, documents.Count == 0 ? Timeout.InfiniteTimeSpan : LooksEvery))
					{
						var now = new Dictionary<string, (DateTime, long)>(FileUris.Paths);
						foreach (var document in documents.Values)
							if (document.HasNewFiles(now))
								document.Changed = document.AffectedByOther = true;
						continue; // to check them, or as nothing more comes
					}
				}

				if (next.Error is not null)
					Fail(null, ParseError, next.Error.Message);
				else if (next.Message is not JsonObject message)
					Fail(null, InvalidRequest, "A message is one JSON object.");
				else if (Text(message["method"]) == "exit")
					break;
				else
					Handle(message);
			}
		}
		catch (EditorGoneException)
		{
			return 1; // the editor is gone, and nobody reads what is written
		}

		return shutDown ? 0 : 1;
	}

	void ReadAll(BlockingCollection<(JsonNode?, Exception?)> waiting)
	{
		try
		{
			while (true)
				try
				{
					var message = messages.Read(out var ended);
					if (ended)
						break;
					waiting.Add((message, null));
				}
				catch (JsonException e)
				{
					waiting.Add((null, e));
				}
		}
		catch (Exception e) when (e is IOException or InvalidDataException or ObjectDisposedException)
		{
			// Nothing more can be read: as if the editor had gone.
		}
		finally
		{
			try
			{
				waiting.CompleteAdding();
			}
			catch (ObjectDisposedException)
			{
				// Run has ended already.
			}
		}
	}

	/// <summary>Does what <paramref name="message"/> asks, and answers it when it is a request. One that goes wrong is an error of its own, and the server goes on.</summary>
	void Handle(JsonObject message)
	{
		var id = message["id"];
		if (Text(message["method"]) is not { } method)
			return; // an answer, and the server asks nothing
		var parameters = message["params"] as JsonObject ?? [];
		try
		{
			if (id is null)
				Notified(method, parameters);
			else if (shutDown)
				Fail(id, InvalidRequest, "The server was shut down.");
			else if (method == "initialize")
				Answer(id, Initialize(parameters));
			else if (!initialized)
				Fail(id, NotInitialized, "The first request is 'initialize'.");
			else if (method == "shutdown")
			{
				shutDown = true;
				Answer(id, null);
			}
			else if (method == "textDocument/semanticTokens/full")
			{
				var uri = Text(parameters["textDocument"]?["uri"]) ?? "";
				asked.Add((id.DeepClone(), uri, () => Colors(uri)));
			}
			else if (method == "textDocument/completion")
			{
				// With the text as it is now: what is typed before the answer, the editor picks from the list itself.
				var completions = Completions(parameters);
				asked.Add((id.DeepClone(), null, completions));
			}
			else if (method == "textDocument/onTypeFormatting")
			{
				var typed = Text(parameters["ch"]);
				var about = About<JsonArray>(parameters, (_, text, at) => typed == "{" ? Dollar(text, at) : null, (edits, _) => edits);
				asked.Add((id.DeepClone(), Text(parameters["textDocument"]?["uri"]), about));
			}
			else if (method is "textDocument/hover" or "textDocument/definition")
			{
				var about = About(parameters, Describe, method == "textDocument/hover" ? Hover : Definition);
				asked.Add((id.DeepClone(), null, about));
			}
			else if (method == "textDocument/signatureHelp")
			{
				var context = parameters["context"] as JsonObject;
				var about = About(parameters, DescribeCall, (call, _) => CallHelp(call, context));
				asked.Add((id.DeepClone(), null, about));
			}
			else if (method is "textDocument/references" or "textDocument/documentHighlight")
			{
				var withDefinition = parameters["context"]?["includeDeclaration"]?.GetValue<bool>() != false;
				var everywhere = method == "textDocument/references";
				var about = About(parameters, (document, text, at) => FindReferences(document, text, at, everywhere), everywhere ? (found, document) => References(found, document, withDefinition) : Highlights);
				asked.Add((id.DeepClone(), null, about));
			}
			else if (method is "textDocument/rename" or "textDocument/prepareRename")
			{
				var renames = method == "textDocument/rename";
				var newName = renames ? Text(parameters["newName"]) ?? "" : null;
				var about = About(parameters, (document, text, at) => Rename(document, text, at, newName), renames ? Edits : (found, _) => Range(found.Place!));
				asked.Add((id.DeepClone(), Text(parameters["textDocument"]?["uri"]), about));
			}
			else if (method == "textDocument/codeAction")
			{
				var uri = Text(parameters["textDocument"]?["uri"]) ?? "";
				asked.Add((id.DeepClone(), uri, () => Fixes(uri, parameters)));
			}
			else if (method == "workspace/executeCommand" && fetchesByMessage && Text(parameters["command"]) == FetchCommand)
			{
				Notify("reqq/fetchPackages", []);
				Answer(id, null);
			}
			else if (method == "textDocument/documentSymbol")
			{
				var text = documents.GetValueOrDefault(Text(parameters["textDocument"]?["uri"]) ?? "")?.Text;
				asked.Add((id.DeepClone(), null, () => text is null ? null : Symbols(engine.Outline(text))));
			}
			else
				Fail(id, MethodNotFound, $"This server has no '{method}'.");
		}
		catch (Exception e) when (e is not EditorGoneException)
		{
			if (id is null)
				Log($"'{method}' failed: {e}");
			else
				Fail(id, InternalError, e.Message);
		}
	}

	/// <summary>Answers request <paramref name="id"/> with what <paramref name="answer"/> gives, or with the error it ends in.</summary>
	void AnswerWith(JsonNode id, Func<JsonNode?> answer)
	{
		JsonNode? given;
		try
		{
			given = answer();
		}
		catch (RefusedException e)
		{
			if (hasStatusBar)
				Notify("reqq/status", new() { ["message"] = e.Message });
			Fail(id, RequestFailed, e.Message);
			return;
		}
		catch (Exception e) when (e is not EditorGoneException)
		{
			Fail(id, InternalError, e.Message);
			return;
		}

		Answer(id, given);
	}

	/// <summary>Whether the editor takes a parameter's place in its signature, and not only its text.</summary>
	bool marksByPlace;

	/// <summary>The names of the overloads and their parameters in the last help with a call, the one that was marked, and whether it was the user who went to it.</summary>
	string helpedNames = "";
	int markedSignature;
	bool hasPicked;
	JsonObject Initialize(JsonObject parameters)
	{
		initialized = true;
		folders.Start(parameters);
		var publishes = (parameters["capabilities"] as JsonObject)?["textDocument"]?["publishDiagnostics"];
		relates = publishes?["relatedInformation"]?.GetValue<bool>() == true;
		recolors = (parameters["capabilities"] as JsonObject)?["workspace"]?["semanticTokens"]?["refreshSupport"]?.GetValue<bool>() == true;
		// The formats the editor takes, the one it likes best first. Without a list it gets Markdown, as editors did before there was one.
		plainHover = (parameters["capabilities"] as JsonObject)?["textDocument"]?["hover"]?["contentFormat"] is JsonArray { Count: > 0 } formats && Text(formats[0]) == "plaintext";
		// Visual Studio puts a snippet's marks into the text. Its extension knows the one there is, and asks for it.
		picksByBlank = Text((parameters["initializationOptions"] as JsonObject)?["callCaret"]) == "true";
		takesSnippets = picksByBlank || (parameters["capabilities"] as JsonObject)?["textDocument"]?["completion"]?["completionItem"]?["snippetSupport"]?.GetValue<bool>() == true;
		marksByPlace = (parameters["capabilities"] as JsonObject)?["textDocument"]?["signatureHelp"]?["signatureInformation"]?["parameterInformation"]?["labelOffsetSupport"]?.GetValue<bool>() == true;
		// The protocol wants the longer answer only for an editor that says it asks first whether there can be another name.
		var asksFirst = (parameters["capabilities"] as JsonObject)?["textDocument"]?["rename"]?["prepareSupport"]?.GetValue<bool>() == true;
		// Ours, from the extension for Visual Studio: that editor says nowhere what it is.
		var inVisualStudio = Text((parameters["initializationOptions"] as JsonObject)?["colorNames"]) == "visualStudio";
		// Visual Studio takes links, and doesn't say so.
		linksCodes = inVisualStudio || publishes?["codeDescriptionSupport"]?.GetValue<bool>() == true;
		// It doesn't show the error a request is refused with, either, so the extension puts the reason in the status bar. Others show the error.
		hasStatusBar = Text((parameters["initializationOptions"] as JsonObject)?["statusBar"]) == "true";
		// The extensions have the command 'Fetch Packages', which a quick fix can name. Visual Studio brings a fix's command to the server, whatever it is, so the server has to tell the extension.
		var fetching = Text((parameters["initializationOptions"] as JsonObject)?["fetchPackages"]);
		fetchesByMessage = fetching == "message";
		fetches = fetchesByMessage || fetching == "command";
		var answer = new JsonObject
		{
			["capabilities"] = new JsonObject
			{
				["positionEncoding"] = "utf-16",
				["textDocumentSync"] = new JsonObject { ["openClose"] = true, ["change"] = 1 }, // 1: the whole text
				["semanticTokensProvider"] = new JsonObject { ["legend"] = SemanticTokens.Legend(inVisualStudio), ["full"] = true },
				["completionProvider"] = new JsonObject { ["triggerCharacters"] = new JsonArray(".") },
				["documentOnTypeFormattingProvider"] = new JsonObject { ["firstTriggerCharacter"] = "{" },
				// ')' only while help is shown: the caret is then in the call around the one it ends, or in none.
				["signatureHelpProvider"] = new JsonObject { ["triggerCharacters"] = new JsonArray("(", ","), ["retriggerCharacters"] = new JsonArray(")") },
				["hoverProvider"] = true,
				["definitionProvider"] = true,
				["referencesProvider"] = true,
				["documentHighlightProvider"] = true,
				["renameProvider"] = asksFirst ? new JsonObject { ["prepareProvider"] = true } : true,
				["codeActionProvider"] = new JsonObject { ["codeActionKinds"] = new JsonArray("quickfix") },
				["documentSymbolProvider"] = true,
				["workspace"] = new JsonObject { ["workspaceFolders"] = new JsonObject { ["supported"] = true, ["changeNotifications"] = true } },
			},
			["serverInfo"] = new JsonObject { ["name"] = "reqq", ["version"] = version },
		};
		// Not to Visual Studio Code: it would make a command of that name, which its extension has made.
		if (fetchesByMessage)
			answer["capabilities"]!["executeCommandProvider"] = new JsonObject { ["commands"] = new JsonArray(FetchCommand) };
		return answer;
	}

	void Notified(string method, JsonObject parameters)
	{
		if (!initialized || shutDown)
			return;
		var named = parameters["textDocument"];
		var uri = Text(named?["uri"]) ?? "";
		switch (method)
		{
			case "textDocument/didOpen":
				var opened = documents[uri] = new(uri) { Text = Text(named?["text"]) ?? "", Version = named?["version"]?.DeepClone(), Changed = true };
				Affected(opened);
				break;
			case "textDocument/didChange" when documents.TryGetValue(uri, out var changed) && parameters["contentChanges"] is JsonArray { Count: > 0 } changes:
				changed.Text = Text(changes[^1]?["text"]) ?? "";
				changed.Version = named?["version"]?.DeepClone();
				changed.Changed = true;
				// Its editor would take the new text's colors for the old one's, and move them by what was typed since.
				GiveUp(request => request.ColorsOf == uri, ContentModified, "The document has changed.");
				Affected(changed);
				break;
			case "textDocument/didClose" when documents.Remove(uri, out var closed):
				// What is wrong in a file that is not open is not for its editor to list.
				Publish(closed, []);
				closed.Libraries.Forget();
				closed.Packages.Forget();
				Affected(closed);
				break;
			case "workspace/didChangeWatchedFiles":
				// A module or a library may be there now that was missing, so any of them.
				foreach (var document in documents.Values)
					document.Changed = document.AffectedByOther = true;
				break;
			case "workspace/didChangeWorkspaceFolders":
				folders.Change(parameters["event"]?["added"] as JsonArray, parameters["event"]?["removed"] as JsonArray);
				break;
			case "$/cancelRequest":
				GiveUp(request => JsonNode.DeepEquals(request.Id, parameters["id"]), RequestCancelled, "The request was cancelled.");
				break;
		}
	}

	/// <summary>Answers those of the requests that nobody wants the answer of any more, with an error, as each has to be answered.</summary>
	void GiveUp(Predicate<(JsonNode Id, string? ColorsOf, Func<JsonNode?> Answer)> which, int code, string message)
	{
		foreach (var request in asked.FindAll(which))
		{
			asked.Remove(request);
			Fail(request.Id, code, message);
		}
	}

	/// <summary>Has the other documents checked again that load <paramref name="module"/>.</summary>
	void Affected(Document module)
	{
		if (module.Path.Length > 0)
			foreach (var document in documents.Values)
				if (document.Modules.Contains(module.Path))
					document.Changed = document.AffectedByOther = true;
	}

	const string NotFetched = "the script's packages are not fetched yet: run it, or choose 'Fetch Packages' in the editor";
	/// <summary>The engine's resolver of packages: those of the project of the document that is looked at, or else what was fetched for the script. It fetches none, as nobody can be asked here.</summary>
	ScriptPackages PackagesOf(IReadOnlyList<RequiredPackage> packages)
	{
		var document = looked!;
		if (document.Project is { } project)
			return project.Libraries is { } files ? ProjectPackages.Find(packages, files, project.Packages, document.Libraries.Load)
				: new(packages.Select(package => PackageProblem.NotFound(package.Id, $"the editor doesn't know the packages of '{Path.GetFileName(project.File)}' yet: build it once, with 'dotnet build'")));
		if (Packages is not null)
		{
			// Before it is asked: what is fetched after that then counts as a change.
			document.Files.Note(Packages.Folder);
			if (Packages.Find(document.Path, packages) is { } found)
				return found.Problems.Count > 0 ? found : document.Packages.Load(found);
		}

		return new(packages.Select(package => PackageProblem.NotFound(package.Id, NotFetched)));
	}

	/// <summary>The engine's resolver: the module on disk, with the editor's text when it is open there.</summary>
	ScriptModule? Module(string name, string requiredBy)
	{
		var module = files!(name, requiredBy);
		if (module is null)
			current?.IsMissing(name, requiredBy);
		// None, a refused one, or the script itself, of which only the path counts.
		if (module is not { Refused: null } || name == requiredBy)
			return module;
		current?.Modules.Add(module.Path);
		if (current is not null)
		{
			// Asked again, which costs a look at the file: as it is from when it is noted, or as it was read before.
			current.Files.Note(module.Path);
			module = files(name, requiredBy) ?? module;
		}

		foreach (var document in documents.Values)
			if (FileUris.Paths.Equals(document.Path, module.Path))
				return new(module.Path, document.Text);
		return module;
	}

	// ── Checking ──────────────────────────────────────────────────────────────────

	/// <summary>
	/// Has the engine use the libraries of <paramref name="document"/>, as their files are now. To be called before it is given its text. The answer is those of
	/// its project, and in <paramref name="changed"/> whether any are others than the last time.
	/// </summary>
	IReadOnlyList<ScriptLibrary> LookAt(Document document, out bool changed)
	{
		var project = ScriptProject.Of(document.Path, document.Project);
		changed = project != document.Project;
		document.Project = project;
		looked = document;
		libraries = document.Libraries;
		libraries.References = project?.Libraries ?? [];
		changed |= libraries.Refresh() | document.Packages.Refresh();
		return libraries.LoadReferences();
	}

	/// <summary>The same for a request about <paramref name="document"/>: when it finds libraries changed, the document's errors are of the old ones.</summary>
	IReadOnlyList<ScriptLibrary> LookAt(Document document)
	{
		var references = LookAt(document, out var changed);
		if (changed)
			document.Changed = document.AffectedByOther = true;
		return references;
	}

	/// <summary>What <paramref name="document"/> is checked with: in a project, what its build allows, where nobody asks for a grant. To be asked after <see cref="LookAt(Document)"/>, which finds the project.</summary>
	ReqqEngine EngineFor(Document document) => document.Project is null ? engine : projects;
	void Check(Document document)
	{
		document.Changed = false;
		document.Modules.Clear();
		document.Files.Clear();
		var before = document.Pieces;
		document.Pieces = null;
		document.Problems = [];
		current = document;
		try
		{
			var references = LookAt(document, out _);
			document.Pieces = EngineFor(document).Classify(document.Text, out var check, document.Path, grantUses: true, references);
			if (document.Libraries.IsInTheWay)
			{
				document.Libraries.Forget();
				document.Pieces = EngineFor(document).Classify(document.Text, out check, document.Path, grantUses: true, document.Libraries.LoadReferences());
			}

			var found = check.Diagnostics;
			document.Problems = [.. found.Where(IsOwn)];
			var published = new JsonArray([.. document.Problems.Select(diagnostic => Shown(diagnostic, document))]);
			foreach (var module in found.Where(d => !IsOwn(d)).GroupBy(d => d.Path, FileUris.Paths))
				published.Add(InModule(document, [.. module]));
			Publish(document, published);
		}
		catch (Exception e) when (e is not EditorGoneException)
		{
			// A bug of Reqq's: said, and the next change is another chance.
			Log($"Checking {document.Uri} failed: {e}");
		}
		finally
		{
			current = null;
		}

		// A name that another file gives a meaning has another color now. The editor asks for a document's colors when its text changes.
		if (document.AffectedByOther && recolors && document.Pieces is { } after && before?.SequenceEqual(after) != true)
			messages.Write(new() { ["jsonrpc"] = "2.0", ["id"] = $"reqq-{++requests}", ["method"] = "workspace/semanticTokens/refresh" });
		document.AffectedByOther = false;

		bool IsOwn(ScriptDiagnostic diagnostic) => FileUris.Paths.Equals(diagnostic.Path, document.Path);
	}

	/// <summary>
	/// The colors of the document <paramref name="uri"/>, as an answer; null without one, or when its check failed, which leaves
	/// the editor its own.
	/// </summary>
	JsonNode? Colors(string uri)
	{
		if (!documents.TryGetValue(uri, out var document))
			return null;
		if (document.Changed)
			Check(document);
		return document.Pieces is { } pieces ? new JsonObject { ["data"] = SemanticTokens.Of(document.Text, pieces) } : null;
	}

	/// <summary>
	/// The quick fixes for what is wrong in a request's range (<see cref="ScriptDiagnostic.Fixes"/>), as an answer; null without its document. A fix for all of a file is there once,
	/// though each of its problems has it.
	/// </summary>
	JsonArray? Fixes(string uri, JsonObject parameters)
	{
		if (!documents.TryGetValue(uri, out var document) || parameters["range"] is not { } range)
			return null;
		// An editor that asks for one kind only, to organize a file's imports as it is saved, say, wants no fixes. '' is every kind.
		if (parameters["context"]?["only"] is JsonArray only && !only.Any(kind => Text(kind) is "" or "quickfix"))
			return [];
		if (document.Changed)
			Check(document);
		var start = Place(range["start"]!);
		var end = Place(range["end"]!);
		var actions = new JsonArray();
		var titles = new HashSet<(string, string)>();
		foreach (var problem in document.Problems.Where(p => (p.Line, p.Column).CompareTo(end) <= 0 && (p.EndLine, p.EndColumn).CompareTo(start) >= 0))
		{
			// One command for all of the script's packages, which the editor runs for the script it shows.
			if (fetches && problem.Id == "RQ0057" && problem.Message.Contains(NotFetched, StringComparison.Ordinal) && titles.Add((FetchCommand, "")))
				actions.Add(new JsonObject
				{
					["title"] = "Fetch the script's packages",
					["kind"] = "quickfix",
					["diagnostics"] = new JsonArray(Shown(problem, document)),
					["command"] = new JsonObject { ["title"] = "Fetch Packages", ["command"] = FetchCommand },
					["isPreferred"] = true,
				});

			foreach (var (index, fix) in problem.Fixes.Index())
			{
				var edits = new JsonArray([.. fix.Edits.Select(edit => new JsonObject { ["range"] = Range(edit.Place), ["newText"] = edit.NewText })]);
				if (!titles.Add((fix.Title, edits.ToJsonString())))
					continue;
				var action = new JsonObject
				{
					["title"] = fix.Title,
					["kind"] = "quickfix",
					["diagnostics"] = new JsonArray(Shown(problem, document)),
					["edit"] = new JsonObject { ["changes"] = new JsonObject { [document.Uri] = edits } },
				};
				// What an editor's 'fix this' does without a menu: never to hide a warning.
				if (index == 0 && !fix.Title.StartsWith("Turn ", StringComparison.Ordinal))
					action["isPreferred"] = true;
				actions.Add(action);
			}
		}

		return actions;

		static (int, int) Place(JsonNode place) => (place["line"]!.GetValue<int>() + 1, place["character"]!.GetValue<int>() + 1);
	}

	/// <summary>
	/// What can complete the word at a request's place (<see cref="ReqqEngine.Complete"/>), as an answer to it; null without its document. The
	/// range to replace is left out: it is the word before the caret, as the editor sees it too.
	/// </summary>
	Func<JsonNode?> Completions(JsonObject parameters)
	{
		if (!documents.TryGetValue(Text(parameters["textDocument"]?["uri"]) ?? "", out var document) || parameters["position"] is not { } position)
			return () => null;
		// Visual Studio asks when a character was deleted too (2), which no other editor does: Backspace in an empty line would open the menu.
		if ((parameters["context"] as JsonObject)?["_vs_invokeKind"] is JsonValue invoked && invoked.TryGetValue<int>(out var how) && how == 2)
			return () => null;
		var text = document.Text;
		var path = document.Path;
		var caret = Offset(text, position["line"]!.GetValue<int>(), position["character"]!.GetValue<int>());
		return () =>
		{
			var items = new JsonArray();
			var references = LookAt(document);
			// As in C# there, but only after a dot: elsewhere the word may be a new variable's, as in 't = 1', which must not become 'total = 1'.
			var word = caret;
			while (word > 0 && (text[word - 1] == '_' || char.IsLetterOrDigit(text[word - 1])))
				word--;
			var blankPicks = picksByBlank && word > 0 && text[word - 1] == '.';
			foreach (var item in EngineFor(document).Complete(text, caret, path, grantUses: true, references).Items)
			{
				// Of names that fit what is typed as well, the script's own come first and .NET's many types last.
				var (kind, rank) = item.Kind switch
				{
					ScriptCompletionKind.Method => (2, 0),
					ScriptCompletionKind.Procedure => (3, 0),
					ScriptCompletionKind.Field => (5, 0),
					ScriptCompletionKind.Variable => (6, 0),
					ScriptCompletionKind.Property => (10, 0),
					ScriptCompletionKind.Constant => (21, 0),
					ScriptCompletionKind.Keyword => (14, 1),
					ScriptCompletionKind.Type => (7, 2),
					_ => (9, 2), // a namespace, which the protocol calls a module
				};
				var shown = new JsonObject { ["label"] = item.Text, ["kind"] = kind, ["detail"] = item.Detail, ["sortText"] = $"{rank}{item.Text}" };
				var (inserted, at) = item.TextAt(text, caret);
				// The caret can only be put between the brackets by a snippet, so an editor without them gets the name alone.
				if (inserted != item.Text && (at == inserted.Length || takesSnippets))
				{
					if (at < inserted.Length)
					{
						inserted = inserted.Insert(at, "$0");
						shown["insertTextFormat"] = 2;
					}

					shown["insertText"] = inserted;
					// Only Tab and Enter pick it: a blank or a bracket that did would be a second one.
					shown["commitCharacters"] = new JsonArray();
				}

				// A typed bracket picks what it can call. The extension puts in the name for it, without the brackets.
				var called = picksByBlank && inserted != item.Text && inserted.EndsWith(')');
				if (blankPicks || called)
					shown["commitCharacters"] = new JsonArray([.. blankPicks ? [" "] : Array.Empty<JsonNode>(), .. called ? ["("] : Array.Empty<JsonNode>()]);
				items.Add((JsonNode)shown);
			}

			return items;
		};
	}

	/// <summary>
	/// What <paramref name="shown"/> makes of what <paramref name="ask"/> says of the word at a request's place, as an answer to it, with the text as it
	/// is now; null without its document, or where no word means anything.
	/// </summary>
	Func<JsonNode?> About<T>(JsonObject parameters, Func<Document, string, int, T?> ask, Func<T, Document, JsonNode?> shown) where T : class
	{
		if (!documents.TryGetValue(Text(parameters["textDocument"]?["uri"]) ?? "", out var document) || parameters["position"] is not { } position)
			return () => null;
		var text = document.Text;
		var at = Offset(text, position["line"]!.GetValue<int>(), position["character"]!.GetValue<int>());
		return () => ask(document, text, at) is { } found ? shown(found, document) : null;
	}

	ScriptWord? Describe(Document document, string text, int at)
	{
		var references = LookAt(document);
		return EngineFor(document).Describe(text, at, document.Path, grantUses: true, references);
	}

	ScriptCall? DescribeCall(Document document, string text, int at)
	{
		var references = LookAt(document);
		return EngineFor(document).DescribeCall(text, at, document.Path, grantUses: true, references);
	}
	/// <summary>Every place of the name, with <paramref name="everywhere"/> in the scripts of the open folders and those that are open too.</summary>
	ScriptReferences? FindReferences(Document document, string text, int at, bool everywhere)
	{
		LookAt(document); // finds its project, which says which engine
		using var others = everywhere ? new OtherScripts(this, andOpened: true) : null;
		return EngineFor(document).FindReferences(text, at, document.Path, grantUses: true, LibrariesOf(new(document)), others?.All());
	}

	/// <summary>The changes, in the document and in the open folders. For a file that is in none of these nobody knows which scripts use it.</summary>
	/// <exception cref="RefusedException">The name can't be changed, or not to this one.</exception>
	ScriptRename Rename(Document document, string text, int at, string? newName)
	{
		LookAt(document); // finds its project, which says which engine
		// One that was never saved, with no path, no script can require: what it names may still be a module's.
		using var others = folders.Any && (document.Path.Length == 0 || folders.Hold(document.Path)) ? new OtherScripts(this, andOpened: false) : null;
		var rename = EngineFor(document).Rename(text, at, newName, document.Path, grantUses: true, LibrariesOf(new(document)), others?.All());
		if ((rename.Refusal ?? others?.Unread) is { } why)
			throw new RefusedException(why);
		return rename;
	}

	/// <summary>The libraries that <paramref name="document"/> has by its project, after the engine is told to use those it requires itself: every time they are asked for, as that is before a script is compiled (<see cref="ScriptFile.References"/>).</summary>
	IEnumerable<ScriptLibrary> LibrariesOf(Lazy<Document> document)
	{
		foreach (var library in LookAt(document.Value))
			yield return library;
	}

	/// <summary>The scripts of the open folders, for one request: as the editor has them where they are open, and else from disk.</summary>
	/// <param name="server">The server.</param>
	/// <param name="andOpened">Whether those that are open but in no such folder are among them.</param>
	sealed class OtherScripts(Server server, bool andOpened) : IDisposable
	{
		/// <summary>Those that are not open and were compiled, whose libraries are let go of at the end.</summary>
		readonly List<Document> compiled = [];

		/// <summary>That a script or a folder could not be read, so that nobody knows whether it has the name, in a sentence to show; null when all could.</summary>
		public string? Unread { get; private set; }

		public IEnumerable<ScriptFile> All()
		{
			var opened = new Dictionary<string, Document>(FileUris.Paths);
			foreach (var document in server.documents.Values)
				if (document.Path.Length > 0)
					opened[document.Path] = document;
			foreach (var path in server.folders.Scripts(IsUnread))
			{
				if (opened.Remove(path, out var document))
					yield return new(path, document.Text) { References = server.LibrariesOf(new(document)) };
				else if (Read(path) is { } text)
					yield return new(path, text) { References = server.LibrariesOf(new(() => Compiled(path))) };
			}

			if (andOpened)
				foreach (var (path, document) in opened)
					yield return new(path, document.Text) { References = server.LibrariesOf(new(document)) };
		}

		Document Compiled(string path)
		{
			var document = new Document(FileUris.FromPath(path));
			compiled.Add(document);
			return document;
		}

		void IsUnread(string path, Exception why) => Unread ??= $"{path} may have the name too, and can't be read: {why.Message}";

		string? Read(string path)
		{
			try
			{
				return File.ReadAllText(path);
			}
			catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
			{
				return null; // deleted a moment ago
			}
			catch (Exception e) when (e is IOException or UnauthorizedAccessException)
			{
				IsUnread(path, e);
				return null;
			}
		}

		public void Dispose()
		{
			foreach (var document in compiled)
			{
				document.Libraries.Forget();
				document.Packages.Forget();
			}
		}
	}

	/// <summary>
	/// The <c>$</c> before a string whose first character is the <c>{</c> just typed, before <paramref name="at"/>; null where there is none to put in. The string is
	/// <c>"{"</c> and no more, or <c>"{}"</c> where the editor has closed the brace: a longer one is a text, which can have a brace of its own.
	/// </summary>
	JsonArray? Dollar(string text, int at)
	{
		var start = at - 2;
		if (start < 0 || !text.AsSpan(start).StartsWith("\"{"))
			return null;
		var length = text.AsSpan(at).StartsWith("}") ? 4 : 3;
		if (!new ReqqSession(engine).Classify(text).Any(span => span.Kind == ScriptTextKind.String && span.Start == start && span.Length == length))
			return null;
		var before = text.AsSpan(0, start);
		var line = before.Count('\n') + 1;
		var column = start - (before.LastIndexOf('\n') + 1) + 1;
		return [new JsonObject { ["range"] = Range(line, column, line, column), ["newText"] = "$" }];
	}
	/// <summary>The changes of a rename, by the file each is in.</summary>
	JsonObject Edits(ScriptRename rename, Document document)
	{
		var changes = new JsonObject();
		foreach (var file in rename.Edits.GroupBy(edit => edit.Place.Path == document.Path ? document.Uri : UriOf(edit.Place.Path)))
			changes[file.Key] = new JsonArray([.. file.Select(edit => new JsonObject { ["range"] = Range(edit.Place), ["newText"] = edit.NewText })]);
		return new() { ["changes"] = changes };
	}

	/// <summary>What was asked for can't be done, for a reason the editor shows.</summary>
	sealed class RefusedException(string why) : Exception(why);
	/// <summary>Every place that names the same, in the document and its modules, without the one that declares it when the editor wants it so.</summary>
	JsonArray References(ScriptReferences found, Document document, bool withDefinition)
	{
		var places = new JsonArray();
		foreach (var place in found.Places)
			if (withDefinition || place.ToString() != found.Definition?.ToString())
				places.Add((JsonNode)Location(place, document));
		return places;
	}

	/// <summary>Those in the document alone, which the editor marks while the caret is on one.</summary>
	static JsonArray Highlights(ScriptReferences found, Document document)
	{
		var marks = new JsonArray();
		foreach (var place in found.Places)
			if (place.Path == document.Path)
				marks.Add((JsonNode)new JsonObject { ["range"] = Range(place) });
		return marks;
	}

	/// <summary>What is shown under the mouse: one line of Reqq, which an editor that takes Markdown colors as it does a script.</summary>
	JsonNode Hover(ScriptWord word, Document document) => new JsonObject
	{
		["contents"] = plainHover
			? new JsonObject { ["kind"] = "plaintext", ["value"] = word.Detail }
			: new JsonObject { ["kind"] = "markdown", ["value"] = $"```reqq\n{word.Detail}\n```" },
		["range"] = Range(word.Place),
	};

	/// <summary>
	/// What the call at the caret takes, as the protocol has it. The overload the user went to with the arrow keys stays marked while they type on in the same call:
	/// the editor sends back what it shows, and it is the user's when the server had marked another.
	/// </summary>
	JsonObject CallHelp(ScriptCall call, JsonObject? context)
	{
		var signatures = call.Signatures;
		var current = call.Current;
		var isPicked = false;
		// By the names, as a generic method's types are known only once an argument is there.
		var names = string.Join('\n', signatures.Select(s => $"{s.Text.AsSpan(0, s.Text.IndexOf('('))}({string.Join(", ", s.Parameters.Select(p => p.Name))})"));
		if (context?["isRetrigger"]?.GetValue<bool>() == true && context["activeSignatureHelp"] is JsonObject shown && names == helpedNames
			&& shown["activeSignature"]?.GetValue<int>() is { } marked && marked >= 0 && marked < signatures.Count
			&& (hasPicked || marked != markedSignature) && signatures[marked].Current is not null)
			(current, isPicked) = (marked, true);
		(helpedNames, markedSignature, hasPicked) = (names, current, isPicked);

		return new()
		{
			["signatures"] = new JsonArray([.. signatures.Select(Shown)]),
			["activeSignature"] = current,
			["activeParameter"] = Marked(signatures[current]),
		};

		JsonObject Shown(ScriptSignature signature) => new()
		{
			["label"] = signature.Text,
			["parameters"] = new JsonArray([.. signature.Parameters.Select(parameter => new JsonObject
			{
				["label"] = marksByPlace ? new JsonArray(parameter.Start, parameter.Start + parameter.Length) : signature.Text.Substring(parameter.Start, parameter.Length),
			})]),
			["activeParameter"] = Marked(signature),
		};

		// One past the last where no parameter takes the argument: without a number, the first would be marked.
		static int Marked(ScriptSignature signature) => signature.Current ?? signature.Parameters.Count;
	}
	/// <summary>Where the word is declared, in the document or a module of it.</summary>
	JsonNode? Definition(ScriptWord word, Document document) => word.Definition is { } place ? Location(place, document) : null;

	JsonObject Location(ScriptRange place, Document document) => new()
	{
		["uri"] = place.Path == document.Path ? document.Uri : UriOf(place.Path),
		["range"] = Range(place),
	};

	/// <summary>The outline of a document, as the protocol has it: 12 a function, 14 a constant.</summary>
	static JsonArray Symbols(IReadOnlyList<ScriptOutlineItem> items)
	{
		var symbols = new JsonArray();
		foreach (var item in items)
			symbols.Add((JsonNode)new JsonObject
			{
				["name"] = item.Name,
				["kind"] = item.Kind == ScriptTextKind.Constant ? 14 : 12,
				["range"] = Range(item.Place),
				["selectionRange"] = Range(item.NamePlace),
				["children"] = Symbols(item.Items),
			});
		return symbols;
	}

	/// <summary>The name an editor has for the file at <paramref name="path"/>: that of its document when it is open.</summary>
	string UriOf(string path) => documents.Values.FirstOrDefault(d => FileUris.Paths.Equals(d.Path, path))?.Uri ?? FileUris.FromPath(path);
	/// <summary>Where character <paramref name="character"/> of line <paramref name="line"/> is in <paramref name="text"/>, both from 0; the line's end past it, as the protocol has it.</summary>
	static int Offset(string text, int line, int character)
	{
		var start = 0;
		for (; line > 0; line--)
		{
			var end = text.AsSpan(start).IndexOfAny('\r', '\n');
			if (end < 0)
				return text.Length;
			start += end + (text.AsSpan(start + end).StartsWith("\r\n") ? 2 : 1);
		}

		var length = text.AsSpan(start).IndexOfAny('\r', '\n');
		return start + Math.Clamp(character, 0, length < 0 ? text.Length - start : length);
	}

	/// <summary>
	/// What to do about a type that is not granted (RQ0133), which nobody but the script's writer can say here: state it. Not for a
	/// generic one, whose name in the message (<c>Lazy`1</c>) is not what a <c>use</c> takes.
	/// </summary>
	static string Advice(ScriptDiagnostic diagnostic) =>
		diagnostic.Id == "RQ0133" && diagnostic.Message.Split('\'') is ["", var type, ..] && type.Contains('.') && !type.Contains('`')
			? $" To ask for it, start the script with 'use {type}'." : "";

	/// <summary>
	/// What to do about a <c>use</c> of a name nobody knows (RQ0019, RQ0101), or only another document's libraries (RQ0177), in a project whose libraries
	/// the server does not have, though a build would: build it.
	/// </summary>
	static string Advice(ScriptDiagnostic diagnostic, Document document)
	{
		if (diagnostic.Id is not ("RQ0019" or "RQ0101" or "RQ0177") || document.Project is not { } project
			|| document.Text.AsSpan(Offset(document.Text, diagnostic.Line - 1, 0)).TrimStart(" \t") is not ['u', 's', 'e', ' ' or '\t', ..])
			return "";
		var name = Path.GetFileName(project.File);
		return project.Libraries is not { } listed ? $" The editor doesn't know the libraries of '{name}' yet: build it once, with 'dotnet build'."
			: listed.FirstOrDefault(library => !File.Exists(library)) is { } missing ? $" '{Path.GetFileName(missing)}', a library of '{name}', is not there: build the project."
			: "";
	}

	/// <summary>A problem of <paramref name="document"/>'s own, as its editor gets it.</summary>
	JsonObject Shown(ScriptDiagnostic diagnostic, Document document) =>
		Diagnostic(diagnostic, Range(diagnostic.Line, diagnostic.Column, diagnostic.EndLine, diagnostic.EndColumn), diagnostic.Message + Advice(diagnostic) + Advice(diagnostic, document));

	/// <summary>What is wrong in a module, one line for all of it: at the <c>requires</c> of <paramref name="document"/>, which cannot run for it.</summary>
	JsonObject InModule(Document document, ScriptDiagnostic[] found)
	{
		var worst = found.MinBy(d => d.Severity switch { ScriptSeverity.Error => 0, ScriptSeverity.Warning => 1, _ => 2 })!;
		var more = found.Length == 1 ? "" : $" ({found.Length - 1} more in that file)";
		var shown = Diagnostic(worst, Requires(document, worst.Path), $"In {Path.GetFileName(worst.Path)}({worst.Line},{worst.Column}): {worst.Message}{more}");
		if (relates)
			shown["relatedInformation"] = new JsonArray(new JsonObject
			{
				["location"] = new JsonObject
				{
					["uri"] = UriOf(worst.Path),
					["range"] = Range(worst.Line, worst.Column, worst.EndLine, worst.EndColumn),
				},
				["message"] = worst.Message,
			});
		return shown;
	}

	[GeneratedRegex("""^[ \t]*requires[ \t].*$""", RegexOptions.Multiline)]
	private static partial Regex RequiresLine { get; }

	[GeneratedRegex(""" "[^"\r\n]*"|'[^'\r\n]*' """, RegexOptions.IgnorePatternWhitespace)]
	private static partial Regex Quoted { get; }

	/// <summary>
	/// Where <paramref name="document"/> requires the module at <paramref name="path"/>: the name there, or its first
	/// <c>requires</c>, when another module requires that one.
	/// </summary>
	JsonObject Requires(Document document, string path)
	{
		(int Start, int Length)? first = null;
		foreach (Match line in RequiresLine.Matches(document.Text))
			foreach (Match name in Quoted.Matches(line.Value))
			{
				var at = (line.Index + name.Index, name.Length);
				first ??= at;
				if (FileUris.Paths.Equals(files!(name.Value[1..^1], document.Path)?.Path, path))
					return At(at);
			}

		return At(first ?? (0, 0));

		JsonObject At((int Start, int Length) place)
		{
			var before = document.Text.AsSpan(0, place.Start);
			var line = before.Count('\n') + 1;
			var column = place.Start - (before.LastIndexOf('\n') + 1) + 1;
			return Range(line, column, line, column + place.Length);
		}
	}

	JsonObject Diagnostic(ScriptDiagnostic diagnostic, JsonObject range, string message)
	{
		var shown = new JsonObject
		{
			["range"] = range,
			["severity"] = diagnostic.Severity switch { ScriptSeverity.Error => 1, ScriptSeverity.Warning => 2, _ => 3 },
			["code"] = diagnostic.Id,
			["source"] = "reqq",
			["message"] = message,
		};
		if (linksCodes)
			shown["codeDescription"] = new JsonObject { ["href"] = ScriptDiagnostic.HelpLink(diagnostic.Id) };
		return shown;
	}

	/// <summary>A range as the protocol has it, from 0, of places as Reqq has them, from 1. Both count UTF-16 characters.</summary>
	static JsonObject Range(int line, int column, int endLine, int endColumn) => new()
	{
		["start"] = new JsonObject { ["line"] = line - 1, ["character"] = column - 1 },
		["end"] = new JsonObject { ["line"] = endLine - 1, ["character"] = endColumn - 1 },
	};

	static JsonObject Range(ScriptRange place) => Range(place.Line, place.Column, place.EndLine, place.EndColumn);
	// ── Messages ──────────────────────────────────────────────────────────────────

	void Publish(Document document, JsonArray diagnostics)
	{
		var published = new JsonObject { ["uri"] = document.Uri, ["diagnostics"] = diagnostics };
		if (document.Version is { } checkedVersion)
			published["version"] = checkedVersion.DeepClone();
		Notify("textDocument/publishDiagnostics", published);
	}

	/// <summary>Writes an error to the editor's log.</summary>
	void Log(string text) => Notify("window/logMessage", new() { ["type"] = 1, ["message"] = text });

	void Notify(string method, JsonObject parameters) => messages.Write(new() { ["jsonrpc"] = "2.0", ["method"] = method, ["params"] = parameters });

	void Answer(JsonNode id, JsonNode? result) => messages.Write(new() { ["jsonrpc"] = "2.0", ["id"] = id.DeepClone(), ["result"] = result });

	void Fail(JsonNode? id, int code, string message) =>
		messages.Write(new() { ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone(), ["error"] = new JsonObject { ["code"] = code, ["message"] = message } });

	static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
