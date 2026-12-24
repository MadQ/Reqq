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

	/// <summary>Starts a server for scripts with <paramref name="engine"/>'s grants, by default none and modules from disk, as <c>reqq</c> starts it.</summary>
	/// <param name="engine">The engine, or null for that default.</param>
	/// <param name="initialize">Whether to do the handshake too, as an editor that shows links and related places.</param>
	public Editor(ReqqEngine? engine = null, bool initialize = true)
	{
		var input = new AnonymousPipeClientStream(PipeDirection.In, toServer.ClientSafePipeHandle);
		var output = new AnonymousPipeClientStream(PipeDirection.Out, fromServer.ClientSafePipeHandle);
		server = Task.Factory.StartNew(() =>
		{
			using (output)
				return new Server(engine ?? new ReqqEngine { Modules = ModuleResolvers.Files() }, "1.2.3", input, output).Run();
		}, TaskCreationOptions.LongRunning);
		if (!initialize)
			return;
		Request("initialize", new() { ["capabilities"] = new JsonObject { ["textDocument"] = new JsonObject { ["publishDiagnostics"] = new JsonObject { ["codeDescriptionSupport"] = true, ["relatedInformation"] = true } } } });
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

	public void Notify(string method, JsonObject parameters) => Send(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method, ["params"] = parameters }.ToJsonString());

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

	/// <summary>The next message, which must be what is wrong in a document: its URI, and each problem as <c>RQ0101 (0,5)-(0,9)</c>, places from 0.</summary>
	public (string Uri, string[] Problems, JsonArray Diagnostics) Published()
	{
		var message = Read()!;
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
