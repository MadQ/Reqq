using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;
using Reqq.Hosting;

namespace Reqq.LanguageServer.Tests;

/// <summary>
/// An editor's side of the protocol, for the tests: it starts a <see cref="Server"/> on a thread, over two pipes, and writes and
/// reads the bytes an editor would. Nothing of the server is replaced; the framing is written out here again, so that a mistake
/// in the server's own cannot cancel itself out.
/// </summary>
sealed class Editor : IDisposable
{
	readonly AnonymousPipeServerStream toServer = new(PipeDirection.Out);
	readonly AnonymousPipeServerStream fromServer = new(PipeDirection.In);
	readonly Task<int> server;
	int requests;

	/// <summary>What the numbers of the server's colors mean, as it said when it started.</summary>
	JsonNode? Legend { get; }

	/// <summary>Starts a server for scripts with <paramref name="engine"/>'s grants, by default none and modules from disk, as <c>reqq</c> starts it. A project's scripts may use everything, as there too.</summary>
	/// <param name="engine">The engine, or null for that default.</param>
	/// <param name="initialize">Whether to do the handshake too, as an editor that shows links and related places.</param>
	/// <param name="options">The <c>initializationOptions</c> of the handshake, which an extension of ours may send; null for none.</param>
	/// <param name="looksAtFiles">
	/// Whether the server looks by itself for files that changed, as it does in use, and here every 50 ms. A test that says what changed does without: it would get the same
	/// diagnostics once or twice, by chance.
	/// </param>
	/// <param name="packages">What was fetched for scripts, which <c>reqq</c> has from <c>Reqq.Packages</c>; null for none.</param>
	public Editor(ReqqEngine? engine = null, bool initialize = true, JsonObject? options = null, bool looksAtFiles = false, KeptPackages? packages = null)
	{
		var input = new AnonymousPipeClientStream(PipeDirection.In, toServer.ClientSafePipeHandle);
		var output = new AnonymousPipeClientStream(PipeDirection.Out, fromServer.ClientSafePipeHandle);
		var projects = new ReqqEngine();
		projects.AllowEverything();
		server = Task.Factory.StartNew(() =>
		{
			using (output)
				return new Server(engine ?? new ReqqEngine { Modules = ModuleResolvers.Files() }, projects, "1.2.3", input, output) { LooksEvery = looksAtFiles ? TimeSpan.FromMilliseconds(50) : Timeout.InfiniteTimeSpan, Packages = packages }.Run();
		}, TaskCreationOptions.LongRunning);
		if (!initialize)
			return;
		Legend = Request("initialize", new() { ["capabilities"] = new JsonObject { ["textDocument"] = new JsonObject { ["publishDiagnostics"] = new JsonObject { ["codeDescriptionSupport"] = true, ["relatedInformation"] = true } }, ["workspace"] = new JsonObject { ["semanticTokens"] = new JsonObject { ["refreshSupport"] = true } } }, ["initializationOptions"] = options })["result"]!["capabilities"]!["semanticTokensProvider"]!["legend"];
		Notify("initialized", []);
	}

	/// <summary>The server's exit code, once it has ended.</summary>
	public Task<int> Exit => server.WaitAsync(TimeSpan.FromSeconds(30));

	public void Send(string body)
	{
		var bytes = Encoding.UTF8.GetBytes(body);
		// One write, so that several messages can be waiting at once.
		toServer.Write([.. Encoding.ASCII.GetBytes($"Content-Length: {bytes.Length}\r\n\r\n"), .. bytes]);
	}

	public static JsonObject Notification(string method, JsonObject parameters) => new() { ["jsonrpc"] = "2.0", ["method"] = method, ["params"] = parameters };

	public void Notify(string method, JsonObject parameters) => Send(Notification(method, parameters).ToJsonString());

	/// <summary>Sends a request, and gives the next message, which must be its answer.</summary>
	public JsonNode Request(string method, JsonObject parameters)
	{
		var id = ++requests;
		Send(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = parameters }.ToJsonString());
		var answer = Read()!;
		return (int?)answer["id"] == id ? answer : throw new InvalidOperationException($"Not the answer to {method}: {answer.ToJsonString()}");
	}

	/// <summary>The next message from the server; null when it has closed its end.</summary>
	public JsonNode? Read()
	{
		var header = new StringBuilder();
		while (!header.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
		{
			var b = fromServer.ReadByte();
			if (b < 0)
				return null;
			header.Append((char)b);
		}

		var body = new byte[int.Parse(header.ToString().Split(':')[1])];
		fromServer.ReadExactly(body);
		return JsonNode.Parse(body);
	}

	public void Open(string uri, string text, int version = 1) =>
		Notify("textDocument/didOpen", new() { ["textDocument"] = new JsonObject { ["uri"] = uri, ["languageId"] = "reqq", ["version"] = version, ["text"] = text } });

	public void Change(string uri, string text, int version = 2) =>
		Notify("textDocument/didChange", new() { ["textDocument"] = new JsonObject { ["uri"] = uri, ["version"] = version }, ["contentChanges"] = new JsonArray(new JsonObject { ["text"] = text }) });

	public void Close(string uri) => Notify("textDocument/didClose", new() { ["textDocument"] = new JsonObject { ["uri"] = uri } });

	/// <summary>
	/// Asks for the colors of <paramref name="uri"/> and reads the numbers of the answer back, as <c>word type modifier</c> for each,
	/// <paramref name="text"/> being what the editor holds: a place that is off gives another word. Messages before the answer, such as
	/// the check's diagnostics, are passed over.
	/// </summary>
	public string[] Colors(string uri, string text)
	{
		var id = ++requests;
		Send(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = "textDocument/semanticTokens/full", ["params"] = new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = uri } } }.ToJsonString());
		JsonNode answer;
		do
			answer = Read()!;
		while (answer["id"] is not JsonValue value || !value.TryGetValue<int>(out var answered) || answered != id);

		var data = answer["result"]!["data"]!.AsArray().Select(n => (int)n!).ToArray();
		var types = Legend!["tokenTypes"]!.AsArray();
		var modifiers = Legend["tokenModifiers"]!.AsArray();
		var lines = text.ReplaceLineEndings("\n").Split('\n');
		var (line, column) = (0, 0);
		var words = new List<string>();
		foreach (var token in data.Chunk(5))
		{
			(line, column) = (line + token[0], token[0] == 0 ? column + token[1] : token[1]);
			words.Add(string.Join(" ", [lines[line].Substring(column, token[2]), (string)types[token[3]]!, .. modifiers.Where((_, bit) => (token[4] & 1 << bit) != 0).Select(m => (string)m!)]));
		}

		return [.. words];
	}

	/// <summary>
	/// The next message, which must be what is wrong in a document: its URI, and each problem as <c>RQ0101 (0,5)-(0,9)</c>, places from 0.
	/// A request to ask for the colors again is passed over: after a file changed, the server sends one or not, as its timing has it.
	/// </summary>
	public (string Uri, string[] Problems, JsonArray Diagnostics) Published()
	{
		var message = Read()!;
		while ((string?)message["method"] == "workspace/semanticTokens/refresh")
			message = Read()!;
		if ((string?)message["method"] != "textDocument/publishDiagnostics")
			throw new InvalidOperationException($"Not diagnostics: {message.ToJsonString()}");
		var diagnostics = message["params"]!["diagnostics"]!.AsArray();
		return ((string)message["params"]!["uri"]!, [.. diagnostics.Select(d => $"{d!["code"]} {Place(d["range"]!["start"]!)}-{Place(d["range"]!["end"]!)}")], diagnostics);

		static string Place(JsonNode place) => $"({place["line"]},{place["character"]})";
	}

	public void Dispose()
	{
		toServer.Dispose();
		// The server ends when its input does, and may still write until then.
		while (Read() is not null)
			;
		fromServer.Dispose();
	}
}
