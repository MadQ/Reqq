using System.Text.Json.Nodes;
using Reqq.Hosting;

namespace Reqq.LanguageServer.Tests;

/// <summary>
/// The language server as an editor meets it (language design §13, <i>Editors</i>): what it answers and what it says is wrong in a
/// document, message by message. That its errors are those of a run is the conformance suite's to show, which compares
/// <see cref="ReqqEngine.Check"/> with a run for every case.
/// </summary>
/// <remarks>Each test starts a server of its own and talks to it over pipes (<see cref="Editor"/>). Places are the protocol's, from 0.</remarks>
public class ServerTests
{
	const string Untitled = "untitled:Untitled-1";

	/// <summary>
	/// An opened script gets its errors with the place of the text they are about, so an editor can underline it: <c>totl</c>, four
	/// characters from the fifth on. The code, its page and the version checked come along. A correction clears the list, which
	/// takes an empty one: an editor keeps what it was told last.
	/// </summary>
	[Test]
	public async Task An_error_is_published_with_its_place_and_cleared_when_corrected()
	{
		using var editor = new Editor();
		editor.Open(Untitled, "say totl");
		var (uri, problems, diagnostics) = editor.Published();
		await Assert.That(uri).IsEqualTo(Untitled);
		await Assert.That(problems).IsEquivalentTo(["RQ0100 (0,4)-(0,8)"]);
		await Assert.That((int)diagnostics[0]!["severity"]!).IsEqualTo(1);
		await Assert.That((string)diagnostics[0]!["codeDescription"]!["href"]!).IsEqualTo("https://madq.github.io/Reqq/diagnostics/rq0100/");

		editor.Change(Untitled, "say \"total\"");
		await Assert.That(editor.Published().Problems).IsEmpty();
	}

	/// <summary>
	/// Visual Studio opens the page of an error for F1 when the error has a link, but doesn't announce that it takes links, and by the protocol it then gets none. So the
	/// server goes by what the extension for it says in the handshake. The second editor says neither, and must get no link: that shows the first one's comes from there.
	/// </summary>
	[Test]
	public async Task Visual_Studio_gets_links_though_it_does_not_ask_for_them()
	{
		await Assert.That((string?)Link("visualStudio")?["href"]).IsEqualTo("https://madq.github.io/Reqq/diagnostics/rq0100/");
		await Assert.That(Link("others")).IsNull();

		static JsonNode? Link(string names)
		{
			using var editor = new Editor(initialize: false);
			editor.Request("initialize", new() { ["capabilities"] = new JsonObject { ["textDocument"] = new JsonObject { ["publishDiagnostics"] = new JsonObject() } }, ["initializationOptions"] = new JsonObject { ["colorNames"] = names } });
			editor.Notify("initialized", []);
			editor.Open(Untitled, "say totl");
			return editor.Published().Diagnostics[0]!["codeDescription"];
		}
	}
	/// <summary>
	/// The fixes of the problems in the asked range come as quick fixes, each with the edit that the editor makes itself, places from 0, and the problem it is for. The request comes right after a
	/// change, before the server checked that by itself: it must be about the new text, which has the second mistake. Away from a problem there are none, nor for an editor that
	/// asks for another kind, as VS Code does when it saves. What only hides a warning is never the preferred one, which an editor may do without a menu.
	/// </summary>
	[Test]
	public async Task Fixes_come_as_quick_fixes()
	{
		using var editor = new Editor();
		editor.Open(Untitled, "x = 1");
		editor.Published();
		// Both in one write, so that the check can't come first.
		editor.Change(Untitled, "n as int = '5'\nif n == 5 then say n");
		var fixes = Ask(0, 12, []);
		await Assert.That(fixes.Select(f => $"{f!["title"]} {f["kind"]} {f["isPreferred"]}")).IsEquivalentTo(["Leave the quotes out: 5 quickfix true", "Turn RQ0230 off here, with '#warn off' quickfix "]);
		await Assert.That((string)fixes[0]!["diagnostics"]![0]!["code"]!).IsEqualTo("RQ0230");
		await Assert.That(fixes[0]!["edit"]!["changes"]![Untitled]!.ToJsonString()).IsEqualTo("""[{"range":{"start":{"line":0,"character":11},"end":{"line":0,"character":14}},"newText":"5"}]""");

		await Assert.That(Ask(1, 6, ["quickfix"]).Select(f => (string)f!["title"]!)).IsEquivalentTo(["Change '==' to '='"]);
		await Assert.That(Ask(1, 18, [])).IsEmpty();
		await Assert.That(Ask(1, 6, ["source.organizeImports"])).IsEmpty();

		JsonArray Ask(int line, int character, string[] only)
		{
			var context = new JsonObject { ["diagnostics"] = new JsonArray() };
			if (only.Length > 0)
				context["only"] = new JsonArray([.. only.Select(kind => JsonValue.Create(kind))]);
			editor.Send(new JsonObject
			{
				["jsonrpc"] = "2.0",
				["id"] = "fixes",
				["method"] = "textDocument/codeAction",
				["params"] = new JsonObject
				{
					["textDocument"] = new JsonObject { ["uri"] = Untitled },
					["range"] = new JsonObject { ["start"] = Place(), ["end"] = Place() },
					["context"] = context,
				},
			}.ToJsonString());
			// The check's diagnostics may come before the answer.
			var message = editor.Read()!;
			while (message["id"] is null)
				message = editor.Read()!;
			return message["result"]!.AsArray();

			JsonObject Place() => new() { ["line"] = line, ["character"] = character };
		}
	}

	/// <summary>
	/// Columns count UTF-16 characters, as the protocol does, not the UTF-8 bytes the compiler counts: the pirate flag is
	/// four UTF-16 characters and more bytes, so the name after it shows a mix-up. The second line shows that lines are from 0.
	/// </summary>
	[Test]
	public async Task Places_count_UTF_16_characters()
	{
		using var editor = new Editor();
		editor.Open(Untitled, "say 1\nsay \"é🏴\" totl");
		await Assert.That(editor.Published().Problems).IsEquivalentTo(["RQ0100 (1,10)-(1,14)"]);
	}

	/// <summary>
	/// A <c>use</c> counts as a grant: the script's writer sees no error for what the script says it needs. A type used without one is
	/// an error, with advice that can be followed in the script. A generic one gets none, as the message's name is not a <c>use</c>'s.
	/// </summary>
	[Test]
	public async Task A_use_counts_as_a_grant_and_a_type_without_one_is_an_error_with_advice()
	{
		using var editor = new Editor();
		editor.Open(Untitled, "use System.IO.File\nsay File.Exists(\"x\")");
		await Assert.That(editor.Published().Problems).IsEmpty();

		editor.Change(Untitled, "say File.Exists(\"x\")");
		var (_, problems, diagnostics) = editor.Published();
		await Assert.That(problems).HasSingleItem();
		await Assert.That((string)diagnostics[0]!["code"]!).IsEqualTo("RQ0133");
		await Assert.That((string)diagnostics[0]!["message"]!).EndsWith("start the script with 'use System.IO.File'.");
	}

	/// <summary>
	/// What is wrong in a module is said in the script at the <c>requires</c> that names it, not at the module's line numbers in
	/// the script's text: one entry for both errors, with the module as a related place. With the module open too, its text in the editor
	/// counts, not the one on disk, and correcting it there clears the script, though the script did not change.
	/// </summary>
	/// <remarks>The script requires a good module first, so that "the first <c>requires</c>" would be the wrong place.</remarks>
	[Test]
	public async Task A_modules_errors_show_at_its_requires_and_follow_the_editors_text()
	{
		using var folder = new Folder();
		folder.Write("good.reqq", "constant one = 1");
		var module = folder.Write("bad one.reqq", "procedure f()\n\tsay totl\n\tsay totl2\nend");
		var script = folder.Write("script.reqq", "");
		using var editor = new Editor();

		editor.Open(FileUris.FromPath(script), "requires \"good.reqq\"\nrequires \"bad one.reqq\"\nsay one");
		var (_, problems, diagnostics) = editor.Published();
		await Assert.That(problems).IsEquivalentTo(["RQ0100 (1,9)-(1,23)"]);
		await Assert.That((string)diagnostics[0]!["message"]!).StartsWith("In bad one.reqq(2,6): ").And.EndsWith("(1 more in that file)");
		var related = diagnostics[0]!["relatedInformation"]![0]!["location"]!;
		await Assert.That(FileUris.ToPath((string)related["uri"]!)).IsEqualTo(module);
		await Assert.That((int)related["range"]!["start"]!["line"]!).IsEqualTo(1);

		editor.Open(FileUris.FromPath(module), "procedure f()\n\tsay 1\nend");
		(string Uri, string[] Problems, JsonArray)[] both = [editor.Published(), editor.Published()];
		await Assert.That(both.Select(p => p.Uri)).IsEquivalentTo([FileUris.FromPath(script), FileUris.FromPath(module)]);
		await Assert.That(both.SelectMany(p => p.Problems)).IsEmpty();
	}

	/// <summary>
	/// A module that is missing, RQ0047, and then made by another program: the editor says that files changed, and the script is
	/// checked again.
	/// </summary>
	[Test]
	public async Task A_file_changed_outside_the_editor_has_scripts_checked_again()
	{
		using var folder = new Folder();
		var uri = FileUris.FromPath(folder.Write("script.reqq", ""));
		using var editor = new Editor();
		editor.Open(uri, "requires \"late.reqq\"\nsay one");
		await Assert.That(editor.Published().Problems).Contains("RQ0047 (0,9)-(0,20)");

		folder.Write("late.reqq", "constant one = 1");
		editor.Notify("workspace/didChangeWatchedFiles", new() { ["changes"] = new JsonArray() });
		await Assert.That(editor.Published().Problems).IsEmpty();
	}

	/// <summary>
	/// A check that fails, here by an engine whose resolver throws the <see cref="IOException"/> that a closed connection also gives, is written to the
	/// editor's log, and the server goes on: the next change is checked. A server that ended would leave every open script without errors.
	/// </summary>
	[Test]
	public async Task A_check_that_fails_does_not_end_the_server()
	{
		using var editor = new Editor(new ReqqEngine { Modules = (_, _) => throw new IOException("locked") });
		editor.Open(Untitled, "requires \"m.reqq\"");
		var message = editor.Read()!;
		await Assert.That((string)message["method"]!).IsEqualTo("window/logMessage");
		await Assert.That((string)message["params"]!["message"]!).Contains("locked");
		editor.Change(Untitled, "say totl");
		await Assert.That(editor.Published().Problems).HasSingleItem();
	}

	/// <summary>
	/// The words of a script get their colors, each at its place, which the numbers give from the word before: two on a line, one
	/// after an emoji (two UTF-16 characters), lines without a word between, and every kind of line end. What the grammar gets right by
	/// itself, the string, the number and the comment, is not sent. The kinds of keyword are those the extension has shades for.
	/// </summary>
	[Test]
	[Arguments("\n")]
	[Arguments("\r\n")]
	[Arguments("\r")]
	public async Task Words_get_their_colors(string lineEnd)
	{
		var text = "constant top = 1 -- one\n\nsay \"🏴\" top Math.Max(top, 2)\nx as object = null\nif x is null and not false then call f\nsay \"\"\"\n\ta\n\t\"\"\" x\nprocedure f(); end".Replace("\n", lineEnd);
		using var editor = new Editor();
		editor.Open(Untitled, text);
		await Assert.That(string.Join(", ", editor.Colors(Untitled, text))).IsEqualTo(
			"constant keyword, top variable readonly, say keyword, top variable readonly, Math type, Max method, top variable readonly, "
			+ "x variable, as keyword typeWord, object type, null keyword literal, if keyword, x variable, is keyword wordOperator, null keyword literal, "
			+ "and keyword wordOperator, not keyword wordOperator, false keyword literal, then keyword, call keyword, f function, "
			+ "say keyword, x variable, procedure keyword declarator, f function, end keyword");
	}

	/// <summary>
	/// Asked by the extension for Visual Studio, the server names the kinds of words as that editor does, so that they get the colors C#
	/// has there: a procedure and a method alike, a constant apart from a variable, and <c>if</c> apart from <c>say</c>.
	/// </summary>
	/// <remarks>
	/// The names are Visual Studio's classification types; that they have colors was seen in Visual Studio itself. The modifiers
	/// (<c>readonly</c>, <c>typeWord</c>) come along, and it passes them over.
	/// </remarks>
	[Test]
	public async Task Visual_Studio_gets_its_own_names_for_the_colors()
	{
		const string text = "constant top = 1\nx = System.Math.Max(top, 2)\nif x is 1 then say f(\"a\".Length)\nprocedure f(n as int); return n; end";
		using var editor = new Editor(options: new() { ["colorNames"] = "visualStudio" });
		editor.Open(Untitled, text);
		await Assert.That(string.Join(", ", editor.Colors(Untitled, text))).IsEqualTo(
			"constant keyword, top constant name readonly, x local name, System namespace name, Math class name, Max method name, top constant name readonly, "
			+ "if keyword - control, x local name, is keyword wordOperator, then keyword - control, say keyword, f method name, Length property name, "
			+ "procedure keyword declarator, f method name, n local name, as keyword typeWord, int class name, return keyword - control, n local name, end keyword - control");
	}
	/// <summary>
	/// A request for colors that is overtaken is answered with an error, as the protocol has every request answered: −32801 when the
	/// text changed after it, since an editor would lay the new text's colors over the old one, and −32800 when the editor took it back.
	/// </summary>
	/// <remarks>
	/// The server answers when no message waits, so all of them have to be there before it looks. It is held in a check, by a
	/// resolver that waits, until it has read them: the last is longer than a pipe holds, so writing it ends only once it is being read.
	/// </remarks>
	[Test]
	public async Task An_overtaken_request_for_colors_is_an_error()
	{
		using var held = new ManualResetEventSlim();
		using var hold = new ManualResetEventSlim();
		using var editor = new Editor(new ReqqEngine { Modules = (_, _) => { held.Set(); hold.Wait(TimeSpan.FromSeconds(30)); return null; } });
		editor.Open(Untitled, "requires \"m.reqq\"");
		await Assert.That(held.Wait(TimeSpan.FromSeconds(30))).IsTrue();
		Ask("a");
		editor.Change(Untitled, "say 2");
		Ask("b");
		editor.Notify("$/cancelRequest", new() { ["id"] = "b" });
		editor.Notify("$/long", new() { ["text"] = new string('x', 1 << 20) });
		hold.Set();

		await Assert.That(editor.Published().Problems).HasSingleItem(); // the module that is not there
		await Assert.That(new[] { editor.Read()!, editor.Read()! }.Select(a => $"{a["id"]} {a["error"]?["code"]}")).IsEquivalentTo(["a -32801", "b -32800"]);
		await Assert.That(editor.Published().Problems).IsEmpty();

		void Ask(string id) => editor.Send(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = "textDocument/semanticTokens/full", ["params"] = new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = Untitled } } }.ToJsonString());
	}

	/// <summary>
	/// A name that a module gives its meaning changes color with the module, not with the script, so the server tells the editor to
	/// ask again: here <c>one</c> turns from a constant into nothing known. A change that leaves the colors alone asks for nothing, which
	/// the messages after it show.
	/// </summary>
	[Test]
	public async Task A_change_of_a_module_has_the_colors_asked_for_again()
	{
		using var folder = new Folder();
		var module = FileUris.FromPath(folder.Write("m.reqq", "constant one = 1"));
		var script = FileUris.FromPath(folder.Write("script.reqq", ""));
		const string text = "requires \"m.reqq\"\nsay one";
		using var editor = new Editor();
		editor.Open(script, text);
		await Assert.That(editor.Colors(script, text)).Contains("one variable readonly");

		editor.Open(module, "constant one = 2");
		await Assert.That(new[] { editor.Published().Uri, editor.Published().Uri }).IsEquivalentTo([script, module]);

		editor.Change(module, "constant two = 2");
		string[] methods = [.. new[] { editor.Read()!, editor.Read()!, editor.Read()! }.Select(m => (string)m["method"]!)];
		await Assert.That(methods).Contains("workspace/semanticTokens/refresh");
		await Assert.That(editor.Colors(script, text)).Contains("one variable");
	}

	/// <summary>
	/// Completion as an editor asks for it: a string's members after a dot, with the protocol's kinds (2 a method, 10 a property), and at a
	/// word the script's own names sorted before the keywords and the types. The place is a line and a UTF-16 character, on the second line here,
	/// after a line that ends as Windows ends one. A place past the line's end is its end, and a document that isn't open has nothing.
	/// </summary>
	[Test]
	public async Task Completion_offers_what_fits_at_the_place()
	{
		using var editor = new Editor();
		await Assert.That((string)editor.Request("initialize", [])["result"]!["capabilities"]!["completionProvider"]!["triggerCharacters"]![0]!).IsEqualTo(".");
		editor.Open(Untitled, "s = \"🏴\"\r\nsay s.\r\nsay s");
		editor.Published();

		var members = Complete(Untitled, 1, 6);
		await Assert.That(members).Contains("2 0ToUpper ToUpper").And.Contains("10 0Length Length");
		await Assert.That(Complete(Untitled, 1, 99)).IsEquivalentTo(members);
		await Assert.That(Complete(Untitled, 2, 5)).Contains("6 0s s").And.Contains("14 1say say").And.Contains("7 2string string");
		await Assert.That(editor.Request("textDocument/completion", At("untitled:Other", 0, 0))["result"]).IsNull();

		string[] Complete(string uri, int line, int character) =>
			[.. editor.Request("textDocument/completion", At(uri, line, character))["result"]!.AsArray().Select(i => $"{i!["kind"]} {i["sortText"]} {i["label"]}")];
	}

	/// <summary>
	/// A request for completion is answered with the text as it was when it was sent, though a change arrives before the answer: people go on
	/// typing, and an editor narrows the list it gets by itself. A request for colors is given up then (<see cref="An_overtaken_request_for_colors_is_an_error"/>).
	/// </summary>
	/// <remarks>Held in a check until all the messages are there, as in that test.</remarks>
	[Test]
	public async Task Typing_on_does_not_give_up_completion()
	{
		using var held = new ManualResetEventSlim();
		using var hold = new ManualResetEventSlim();
		using var editor = new Editor(new ReqqEngine { Modules = (_, _) => { held.Set(); hold.Wait(TimeSpan.FromSeconds(30)); return null; } });
		editor.Open(Untitled, "requires \"m.reqq\"\nsay script.");
		await Assert.That(held.Wait(TimeSpan.FromSeconds(30))).IsTrue();
		editor.Send(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = "a", ["method"] = "textDocument/completion", ["params"] = At(Untitled, 1, 11) }.ToJsonString());
		editor.Change(Untitled, "say 1");
		editor.Notify("$/long", new() { ["text"] = new string('x', 1 << 20) });
		hold.Set();

		editor.Published();
		var answer = editor.Read()!;
		while (answer["id"] is null)
			answer = editor.Read()!;
		await Assert.That(answer["result"]!.AsArray().Select(i => (string)i!["label"]!)).IsEquivalentTo(["folder", "path"]);
	}

	/// <summary>
	/// A method that takes something is put in as a snippet, whose <c>$0</c> is where the caret goes: between its brackets. An editor that knows no snippets can't be told
	/// where, so it gets the name alone. One that takes nothing needs no snippet: its brackets are plain text. No typed character picks either, as a typed <c>(</c> would come twice.
	/// </summary>
	[Test]
	[Arguments(true, "say int.TryPa|", "TryParse", "TryParse($0)", 2)]
	[Arguments(false, "say int.TryPa|", "TryParse", null, null)]
	[Arguments(true, "say \"a\".ToUpperI|", "ToUpperInvariant", "ToUpperInvariant()", null)]
	[Arguments(false, "say \"a\".ToUpperI|", "ToUpperInvariant", "ToUpperInvariant()", null)]
	public async Task A_call_brings_its_brackets(bool snippets, string text, string word, string? inserted, int? format)
	{
		using var editor = new Editor(initialize: false);
		editor.Request("initialize", new() { ["capabilities"] = new JsonObject { ["textDocument"] = new JsonObject { ["completion"] = new JsonObject { ["completionItem"] = new JsonObject { ["snippetSupport"] = snippets } } } } });
		var caret = text.IndexOf('|');
		editor.Open(Untitled, text.Remove(caret, 1));
		editor.Published();

		var item = editor.Request("textDocument/completion", At(Untitled, 0, caret))["result"]!.AsArray().Single(item => (string)item!["label"]! == word)!;
		await Assert.That((string?)item["insertText"]).IsEqualTo(inserted);
		await Assert.That((int?)item["insertTextFormat"]).IsEqualTo(format);
		await Assert.That(item["commitCharacters"]?.AsArray().Count).IsEqualTo(inserted is null ? null : 0);
	}

	/// <summary>
	/// What the extension for Visual Studio asks for with <c>callCaret</c>. That editor doesn't announce snippets, and puts their marks into the text: the extension
	/// looks for <c>$0</c> itself, so it has to be sent there. A blank picks a member, and <c>(</c> anything that can be called, as in C# there.
	/// </summary>
	/// <remarks>
	/// The last two rows, and the procedure's, are why the blank does so only after a dot: <c>tot</c> may be the start of a new variable's name, which <c>total</c> must not replace,
	/// and a keyword that brings its blank would have two. <c>null</c> is for no list of characters at all.
	/// </remarks>
	[Test]
	[Arguments("say int.TryPa|", "TryParse", "TryParse($0)", " (")]
	[Arguments("say \"a\".ToUpperI|", "ToUpperInvariant", "ToUpperInvariant()", " (")]
	[Arguments("greet \"you\"\nprocedure greet(name as string)\n\tsay name\nend\nx = gre|", "greet", "greet($0)", "(")]
	[Arguments("say \"a\".Len|", "Length", null, " ")]
	[Arguments("total = 1\ntot|", "total", null, null)]
	[Arguments("sa|", "say", "say ", "")]
	public async Task Visual_Studio_picks_a_member_by_a_blank(string text, string word, string? inserted, string? picks)
	{
		using var editor = new Editor(initialize: false);
		editor.Request("initialize", new() { ["initializationOptions"] = new JsonObject { ["callCaret"] = "true" } });
		var caret = text.IndexOf('|');
		editor.Open(Untitled, text.Remove(caret, 1));
		editor.Published();

		var line = text.Count(c => c == '\n');
		var item = editor.Request("textDocument/completion", At(Untitled, line, caret - (text.LastIndexOf('\n') + 1)))["result"]!.AsArray().Single(item => (string)item!["label"]! == word)!;
		await Assert.That((string?)item["insertText"]).IsEqualTo(inserted);
		await Assert.That(item["commitCharacters"] is JsonArray characters ? string.Concat(characters.Select(c => (string)c!)) : null).IsEqualTo(picks);
	}

	/// <summary>
	/// Visual Studio asks for completions when a character is deleted, too, and says so (<c>_vs_invokeKind</c> 2): Backspace in an empty line listed everything there is.
	/// </summary>
	/// <remarks>1 is a typed character and 0 is Ctrl+Space, at the same place, which both must get the list.</remarks>
	[Test]
	[Arguments(0, true)]
	[Arguments(1, true)]
	[Arguments(2, false)]
	public async Task A_deleted_character_opens_no_menu(int kind, bool listed)
	{
		using var editor = new Editor();
		editor.Open(Untitled, "total = 1\n");
		editor.Published();

		var asked = At(Untitled, 1, 0);
		asked["context"] = new JsonObject { ["triggerKind"] = 1, ["_vs_invokeKind"] = kind };
		await Assert.That(editor.Request("textDocument/completion", asked)["result"] is JsonArray).IsEqualTo(listed);
	}
	/// <summary>
	/// A hover comes in the format the editor names first of those it takes, as the protocol has it. One that names plain text would show the marks of
	/// Markdown as they are; Visual Studio and Visual Studio Code name Markdown first, and color what is in it.
	/// </summary>
	[Test]
	[Arguments("plaintext", "markdown", "n as int")]
	[Arguments("markdown", "plaintext", "```reqq\nn as int\n```")]
	public async Task A_hover_is_in_the_format_the_editor_likes_best(string first, string second, string expected)
	{
		using var editor = new Editor(initialize: false);
		editor.Request("initialize", new() { ["capabilities"] = new JsonObject { ["textDocument"] = new JsonObject { ["hover"] = new JsonObject { ["contentFormat"] = new JsonArray(first, second) } } } });
		editor.Open("untitled:One", "n = 1\nsay n");
		editor.Published();

		var contents = editor.Request("textDocument/hover", At("untitled:One", 1, 4))["result"]!["contents"]!;
		await Assert.That((string)contents["kind"]!).IsEqualTo(first);
		await Assert.That((string)contents["value"]!).IsEqualTo(expected);
	}

	/// <summary>
	/// Hover and <i>go to definition</i> as an editor asks for them. The hover is a line of Reqq in Markdown, with the range of the word. The
	/// definition is in the document itself, under the name the editor gave it, or in a module: under its file's name, and once it is
	/// open, under the editor's own name for it, with its text there, a line further down, counting. A word without a meaning has neither.
	/// </summary>
	[Test]
	public async Task Hover_and_definition_say_what_a_word_is()
	{
		using var folder = new Folder();
		var module = folder.Write("m.reqq", "constant one = 1");
		var script = FileUris.FromPath(folder.Write("script.reqq", ""));
		using var editor = new Editor();
		editor.Open(script, "requires \"m.reqq\"\nn = one\nsay n");
		editor.Published();

		var hover = editor.Request("textDocument/hover", At(script, 2, 4))["result"]!;
		await Assert.That((string)hover["contents"]!["value"]!).IsEqualTo("```reqq\nn as int\n```");
		await Assert.That(Place(hover["range"]!)).IsEqualTo("2,4-2,5");
		await Assert.That(Definition(2, 4)).IsEqualTo($"{script} 1,0-1,1");
		await Assert.That(Definition(1, 5)).IsEqualTo($"{FileUris.FromPath(module)} 0,9-0,12");
		await Assert.That(editor.Request("textDocument/hover", At(script, 2, 1))["result"]).IsNull();
		await Assert.That(editor.Request("textDocument/definition", At("untitled:Other", 0, 0))["result"]).IsNull();

		var opened = FileUris.FromPath(module).Replace("m.reqq", "%6D.reqq"); // the same file, by a name only the editor would give it
		editor.Open(opened, "\nconstant one = 1");
		editor.Published();
		editor.Published();
		await Assert.That(Definition(1, 5)).IsEqualTo($"{opened} 1,9-1,12");

		string Definition(int line, int character)
		{
			var found = editor.Request("textDocument/definition", At(script, line, character))["result"]!;
			return $"{found["uri"]} {Place(found["range"]!)}";
		}
	}

	/// <summary>
	/// Help with a call's arguments as an editor asks for it: the signatures, the marked one, and its marked parameter. An editor that takes places gets a parameter as
	/// its start and end in the signature, one that doesn't gets its text. Outside a call there is none.
	/// </summary>
	[Test]
	[Arguments(true, "[12,20]")]
	[Arguments(false, "\"b as int\"")]
	public async Task Help_with_a_call_marks_the_argument(bool byPlace, string expected)
	{
		using var editor = new Editor(initialize: false);
		var takes = new JsonObject { ["signatureInformation"] = new JsonObject { ["parameterInformation"] = new JsonObject { ["labelOffsetSupport"] = byPlace } } };
		editor.Request("initialize", new() { ["capabilities"] = new JsonObject { ["textDocument"] = new JsonObject { ["signatureHelp"] = takes } } });
		editor.Open(Untitled, "n = f(1, 2)\nprocedure f(a as int, b as int) as int\n\treturn a + b\nend");
		editor.Published();

		var help = editor.Request("textDocument/signatureHelp", At(Untitled, 0, 9))["result"]!;
		var signature = help["signatures"]!.AsArray().Single()!;
		await Assert.That((string)signature["label"]!).IsEqualTo("f(a as int, b as int) as int");
		await Assert.That((int)help["activeSignature"]!).IsEqualTo(0);
		await Assert.That((int)help["activeParameter"]!).IsEqualTo(1);
		await Assert.That(signature["parameters"]![1]!["label"]!.ToJsonString()).IsEqualTo(expected);
		await Assert.That(editor.Request("textDocument/signatureHelp", At(Untitled, 0, 2))["result"]).IsNull();
	}

	/// <summary>
	/// The overload the user went to with the arrow keys stays while they type in the call, also at the request after the next, where the editor sends back what the server
	/// marked. A new request, not one while help is shown, starts afresh. Otherwise each letter would take the user back to the server's choice.
	/// </summary>
	[Test]
	public async Task The_overload_the_user_went_to_stays()
	{
		using var editor = new Editor();
		editor.Open(Untitled, "say \"abc\".IndexOf()");
		editor.Published();
		var first = Ask(null);
		var marked = (int)first["activeSignature"]!;
		var other = marked + 2;

		var shown = first.DeepClone();
		shown["activeSignature"] = other;
		var second = Ask(shown);
		await Assert.That((int)second["activeSignature"]!).IsEqualTo(other);
		await Assert.That((int)Ask(second.DeepClone())["activeSignature"]!).IsEqualTo(other);
		var afresh = Ask(null);
		await Assert.That((int)afresh["activeSignature"]!).IsEqualTo(marked);
		await Assert.That((int)Ask(afresh.DeepClone())["activeSignature"]!).IsEqualTo(marked);

		JsonNode Ask(JsonNode? shown)
		{
			var asked = At(Untitled, 0, 18);
			asked["context"] = new JsonObject { ["triggerKind"] = 3, ["isRetrigger"] = shown is not null, ["activeSignatureHelp"] = shown };
			return editor.Request("textDocument/signatureHelp", asked)["result"]!;
		}
	}
	/// <summary>
	/// The user's overload stays also when an argument says what the types of a generic method are, which changes the text of one: <c>Take(range as Range)</c> is picked, then
	/// a <c>1</c> makes the other a <c>Take(count as int) as IEnumerable of int</c>.
	/// </summary>
	[Test]
	public async Task The_overload_the_user_went_to_stays_when_types_become_known()
	{
		using var editor = new Editor();
		editor.Open(Untitled, "xs = [1, 2]\nsay xs.Take()");
		editor.Published();
		var shown = Ask(null);
		var before = Labels(shown);
		var other = 1 - (int)shown["activeSignature"]!;
		shown = shown.DeepClone();
		shown["activeSignature"] = other;

		editor.Change(Untitled, "xs = [1, 2]\nsay xs.Take(1)");
		editor.Published();
		var typed = Ask(shown);
		await Assert.That(Labels(typed)).IsNotEqualTo(before);
		await Assert.That((int)typed["activeSignature"]!).IsEqualTo(other);

		static string Labels(JsonNode help) => string.Join("; ", help["signatures"]!.AsArray().Select(s => (string)s!["label"]!));

		JsonNode Ask(JsonNode? shown)
		{
			var asked = At(Untitled, 1, 12);
			asked["context"] = new JsonObject { ["triggerKind"] = 3, ["isRetrigger"] = shown is not null, ["activeSignatureHelp"] = shown };
			return editor.Request("textDocument/signatureHelp", asked)["result"]!;
		}
	}

	/// <summary>The outline as the protocol has it, with its kinds (12 a function, 14 a constant), and a nested procedure under the one it is in.</summary>
	[Test]
	public async Task The_outline_is_a_tree_of_symbols()
	{
		using var editor = new Editor();
		editor.Open(Untitled, "constant top = 1\nprocedure f()\n\tprocedure g()\n\tend\nend");
		editor.Published();
		var symbols = editor.Request("textDocument/documentSymbol", new() { ["textDocument"] = new JsonObject { ["uri"] = Untitled } })["result"]!.AsArray();
		await Assert.That(symbols.Select(s => Show(s!))).IsEquivalentTo(["14 top 0,0-0,16 0,9-0,12 []", "12 f 1,0-4,3 1,10-1,11 [12 g 2,1-3,4 2,11-2,12 []]"]);

		static string Show(JsonNode symbol) =>
			$"{symbol["kind"]} {symbol["name"]} {Place(symbol["range"]!)} {Place(symbol["selectionRange"]!)} [{string.Join(", ", symbol["children"]!.AsArray().Select(s => Show(s!)))}]";
	}

	static string Place(JsonNode range) =>
		$"{range["start"]!["line"]},{range["start"]!["character"]}-{range["end"]!["line"]},{range["end"]!["character"]}";

	/// <summary>
	/// A <c>{</c> typed in a string that is still empty is for a value, and the server puts in the <c>$</c> that takes. Editors differ in whether they have closed the brace by
	/// then. Anywhere else nothing changes: another <c>$</c> or a string that has a text would be broken by it. The rows with a line before pin the place, which counts from 0.
	/// </summary>
	[Test]
	[Arguments("say \"{|}\"", "0,4-0,4")]
	[Arguments("say \"{|\"", "0,4-0,4")]
	[Arguments("x = 1\r\nsay int.TryParse(\"{|}\")", "1,17-1,17")]
	[Arguments("say $\"{|}\"", null)]
	[Arguments("say \"a{|}\"", null)]
	[Arguments("say \"{|}a\"", null)]
	[Arguments("-- \"{|}\"", null)]
	[Arguments("{|", null)]
	public async Task A_brace_in_an_empty_string_brings_the_dollar(string text, string? place)
	{
		using var editor = new Editor(initialize: false);
		var can = editor.Request("initialize", new() { ["capabilities"] = new JsonObject() })["result"]!["capabilities"]!;
		await Assert.That((string?)can["documentOnTypeFormattingProvider"]!["firstTriggerCharacter"]).IsEqualTo("{");
		var caret = text.IndexOf('|');
		editor.Open(Untitled, text.Remove(caret, 1));
		editor.Published();

		var line = text.AsSpan(0, caret).Count('\n');
		var asked = At(Untitled, line, caret - text.LastIndexOf('\n', caret) - 1);
		asked["ch"] = "{";
		asked["options"] = new JsonObject { ["tabSize"] = 4, ["insertSpaces"] = false };
		var edits = editor.Request("textDocument/onTypeFormatting", asked)["result"]?.AsArray();
		await Assert.That(edits is null ? null : string.Join("; ", edits.Select(edit => Place(edit!["range"]!)))).IsEqualTo(place);
		await Assert.That((string?)edits?[0]!["newText"]).IsEqualTo(place is null ? null : "$");
	}
	/// <summary>
	/// <i>Find references</i> gives places in the document and in its module, each under its file's name, and leaves out the declaration when the editor
	/// says so; an editor that says nothing of it gets all. The marks at the other uses are the document's alone, as the protocol's have no file. Where a word
	/// is declared by no script, both are null. The server says that it has the two, or no editor would ask.
	/// </summary>
	[Test]
	public async Task References_and_highlights_are_the_places_of_a_name()
	{
		using var folder = new Folder();
		var module = FileUris.FromPath(folder.Write("m.reqq", "constant one = 1\nconstant two = one + 1"));
		var script = FileUris.FromPath(folder.Write("script.reqq", ""));
		using var editor = new Editor(initialize: false);
		var can = editor.Request("initialize", new() { ["capabilities"] = new JsonObject() })["result"]!["capabilities"]!;
		await Assert.That((bool)can["referencesProvider"]! && (bool)can["documentHighlightProvider"]!).IsTrue();
		editor.Open(script, "requires \"m.reqq\"\nn = one\nsay n one");
		editor.Published();

		await Assert.That(References(true)).IsEqualTo($"{script} 1,4-1,7; {script} 2,6-2,9; {module} 0,9-0,12; {module} 1,15-1,18");
		await Assert.That(References(null)).IsEqualTo(References(true));
		await Assert.That(References(false)).IsEqualTo($"{script} 1,4-1,7; {script} 2,6-2,9; {module} 1,15-1,18");
		var marks = editor.Request("textDocument/documentHighlight", At(script, 1, 5))["result"]!.AsArray();
		await Assert.That(string.Join("; ", marks.Select(mark => Place(mark!["range"]!)))).IsEqualTo("1,4-1,7; 2,6-2,9");
		await Assert.That(editor.Request("textDocument/references", At(script, 2, 1))["result"]).IsNull();
		await Assert.That(editor.Request("textDocument/documentHighlight", At(script, 2, 1))["result"]).IsNull();

		string References(bool? withDeclaration)
		{
			var asked = At(script, 1, 5);
			if (withDeclaration is { } with)
				asked["context"] = new JsonObject { ["includeDeclaration"] = with };
			return string.Join("; ", editor.Request("textDocument/references", asked)["result"]!.AsArray().Select(found => $"{found!["uri"]} {Place(found["range"]!)}"));
		}
	}

	/// <summary>
	/// Another name for a variable is an edit of each place, for the document's own address. An editor that asks first gets the word's place, to put its box
	/// there. What can't be renamed is an error with the reason, which editors show: an empty answer would look as if it had been done. The longer form of
	/// the capability is only for an editor that knows it.
	/// </summary>
	[Test]
	public async Task A_rename_is_edits_or_a_reason()
	{
		using var editor = new Editor(initialize: false);
		var can = editor.Request("initialize", new() { ["capabilities"] = new JsonObject { ["textDocument"] = new JsonObject { ["rename"] = new JsonObject { ["prepareSupport"] = true } } } });
		await Assert.That((bool)can["result"]!["capabilities"]!["renameProvider"]!["prepareProvider"]!).IsTrue();
		editor.Open(Untitled, "total = 1\npair = (total, 2)\nsay pair.total Math.PI");
		editor.Published();

		await Assert.That(Place(editor.Request("textDocument/prepareRename", At(Untitled, 1, 9))["result"]!)).IsEqualTo("1,8-1,13");
		var edits = Rename(1, 9, "sum")["result"]!["changes"]![Untitled]!.AsArray();
		await Assert.That(string.Join("; ", edits.Select(edit => $"{Place(edit!["range"]!)} {edit["newText"]}"))).IsEqualTo("0,0-0,5 sum; 1,8-1,13 total: sum");
		await Assert.That(Error(editor.Request("textDocument/prepareRename", At(Untitled, 2, 17)))).IsEqualTo("-32803 The script does not declare 'Math', so it can't be renamed.");
		await Assert.That(Error(Rename(0, 0, "pair"))).StartsWith("-32803 'pair' has a meaning already");

		using var plain = new Editor(initialize: false);
		await Assert.That((bool)plain.Request("initialize", new() { ["capabilities"] = new JsonObject() })["result"]!["capabilities"]!["renameProvider"]!).IsTrue();

		JsonNode Rename(int line, int character, string newName)
		{
			var asked = At(Untitled, line, character);
			asked["newName"] = newName;
			return editor.Request("textDocument/rename", asked);
		}

		static string Error(JsonNode answer) => $"{answer["error"]!["code"]} {answer["error"]!["message"]}";
	}

	/// <summary>
	/// Visual Studio does not show the error a rename is refused with (tried 2026-12-28): nothing changes, and nobody hears why. Its extension
	/// has a status bar for the reason, says so, and gets it in a message of ours, before the error, which still ends the request. Other editors show the
	/// error and don't know that message: there the next one is the answer, as in the test above.
	/// </summary>
	[Test]
	public async Task Visual_Studio_is_told_why_a_name_stays()
	{
		using var editor = new Editor(initialize: false);
		editor.Request("initialize", new() { ["capabilities"] = new JsonObject(), ["initializationOptions"] = new JsonObject { ["statusBar"] = "true" } });
		editor.Open(Untitled, "total = 1\npair = 2");
		editor.Published();

		var asked = At(Untitled, 0, 0);
		asked["newName"] = "2x";
		editor.Send(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 7, ["method"] = "textDocument/rename", ["params"] = asked }.ToJsonString());
		var shown = editor.Read()!;
		await Assert.That((string?)shown["method"]).IsEqualTo("reqq/status");
		await Assert.That((string)shown["params"]!["message"]!).StartsWith("'2x' is not a name");
		var answer = editor.Read()!;
		await Assert.That((int)answer["id"]!).IsEqualTo(7);
		await Assert.That((int)answer["error"]!["code"]!).IsEqualTo(-32803);
	}

	/// <summary>
	/// With a folder open, a module's name is found and renamed in every script of it, at any depth: in one that is open, by its text there and not on disk, and in one that
	/// is not. Not in <c>bin</c>, nor outside the folder. The module that a script outside it requires keeps its name, since nobody knows who else uses that, and so it does
	/// once the folder is closed; without one, only what is open is looked through. A script that can't be read is a reason not to rename. An editor says which folders it has as
	/// it starts, in one of three ways, and when they change.
	/// </summary>
	[Test]
	[Arguments("workspaceFolders")]
	[Arguments("rootUri")]
	[Arguments("rootPath")]
	public async Task A_modules_name_is_that_of_every_script_in_the_folder(string named)
	{
		using var folder = new Folder();
		using var elsewhere = new Folder();
		foreach (var inside in new[] { "lib", "bin" })
			Directory.CreateDirectory(Path.Combine(folder.Path, inside));
		var module = FileUris.FromPath(folder.Write(Path.Combine("lib", "m.reqq"), "constant one = 1\nprocedure main()\n\tsay one\nend"));
		var script = FileUris.FromPath(folder.Write("script.reqq", ""));
		var closedPath = folder.Write("closed.reqq", "requires \"lib/m.reqq\"\nsay one");
		var closed = FileUris.FromPath(closedPath);
		folder.Write(Path.Combine("bin", "built.reqq"), "requires \"../lib/m.reqq\"\nsay one");
		var outside = FileUris.FromPath(elsewhere.Write("o.reqq", "constant far = 1"));
		var inUri = FileUris.FromPath(folder.Path);

		using var editor = new Editor(initialize: false);
		var can = editor.Request("initialize", new()
		{
			["capabilities"] = new JsonObject(),
			[named] = named switch { "workspaceFolders" => new JsonArray(new JsonObject { ["uri"] = inUri, ["name"] = "x" }), "rootUri" => inUri, _ => folder.Path },
		});
		await Assert.That((bool)can["result"]!["capabilities"]!["workspace"]!["workspaceFolders"]!["changeNotifications"]!).IsTrue();
		editor.Open(script, "requires \"lib/m.reqq\"\nn = 1\nsay one n");
		editor.Published();

		const string InModule = "0,9-0,12; {m} 2,5-2,8";
		var everywhere = new[] { $"{script} 2,4-2,7", $"{module} {InModule.Replace("{m}", module)}", $"{closed} 1,4-1,7" }.SelectMany(places => places.Split("; ")).ToArray();
		await Assert.That(References()).IsEquivalentTo(everywhere);
		await Assert.That(Renamed()).IsEquivalentTo(everywhere);

		// Exclusively open elsewhere, on Windows; other systems let anybody read it.
		if (OperatingSystem.IsWindows())
			using (File.Open(closedPath, FileMode.Open, FileAccess.Read, FileShare.None))
				await Assert.That(Refusal(script)).StartsWith($"{closedPath} may have the name too, and can't be read");

		editor.Open(outside, "constant one = 1");
		editor.Published();
		await Assert.That(Refusal(outside, 0, 10)).StartsWith("This file is a module");

		editor.Notify("workspace/didChangeWorkspaceFolders", new() { ["event"] = new JsonObject { ["added"] = new JsonArray(), ["removed"] = new JsonArray(new JsonObject { ["uri"] = inUri }) } });
		await Assert.That(Refusal(script)).Contains("which other scripts may use");
		editor.Open(closed, "requires \"lib/m.reqq\"\n\nsay one");
		editor.Published();
		await Assert.That(References()).IsEquivalentTo([$"{script} 2,4-2,7", $"{module} 0,9-0,12", $"{closed} 2,4-2,7"]);

		string[] References() => [.. editor.Request("textDocument/references", At(script, 2, 5))["result"]!.AsArray().Select(found => $"{found!["uri"]} {Place(found["range"]!)}")];

		string[] Renamed() => [.. Rename(script, 2, 5)["result"]!["changes"]!.AsObject().SelectMany(file => file.Value!.AsArray().Select(edit => $"{file.Key} {Place(edit!["range"]!)}"))];

		string Refusal(string uri, int line = 2, int character = 5) => (string)Rename(uri, line, character)["error"]!["message"]!;

		JsonNode Rename(string uri, int line, int character)
		{
			var asked = At(uri, line, character);
			asked["newName"] = "first";
			return editor.Request("textDocument/rename", asked);
		}
	}
	/// <summary>
	/// Where capitals don't tell files apart, a module that is required as <c>LIB/M.reqq</c> is still the folder's <c>lib/m.reqq</c>: its places, one found through the script and
	/// one in its own <c>main</c>, are under one address, as the folder spells it. With two, an editor could make half of the changes.
	/// </summary>
	[Test]
	public async Task A_file_has_one_address_however_it_is_required()
	{
		if (!OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS())
			return; // two files there
		using var folder = new Folder();
		Directory.CreateDirectory(Path.Combine(folder.Path, "lib"));
		var module = FileUris.FromPath(folder.Write(Path.Combine("lib", "m.reqq"), "constant one = 1\nprocedure main()\n\tsay one\nend"));
		var script = FileUris.FromPath(folder.Write("script.reqq", ""));
		using var editor = InFolder(folder);
		editor.Open(script, "requires \"LIB/M.reqq\"\nsay one");
		editor.Published();

		var asked = At(script, 1, 5);
		asked["context"] = new JsonObject { ["includeDeclaration"] = true };
		var found = editor.Request("textDocument/references", asked)["result"]!.AsArray().Select(place => (string)place!["uri"]!);
		await Assert.That(found).IsEquivalentTo([script, module, module]);
		asked = At(script, 1, 5);
		asked["newName"] = "first";
		var changes = editor.Request("textDocument/rename", asked)["result"]!["changes"]!.AsObject();
		await Assert.That(changes.Select(file => (file.Key, file.Value!.AsArray().Count))).IsEquivalentTo([(script, 1), (module, 2)]);
	}

	/// <summary>
	/// A folder that can't be listed may have scripts with the name, so a rename says so instead of leaving them behind. A variable is no other script's, and is renamed.
	/// The folder is closed to this user for the test, and opened again to be deleted.
	/// </summary>
	[Test]
	public async Task A_folder_that_cant_be_read_keeps_the_name()
	{
		using var folder = new Folder();
		var closed = Directory.CreateDirectory(Path.Combine(folder.Path, "closed")).FullName;
		folder.Write("m.reqq", "constant one = 1");
		var script = FileUris.FromPath(folder.Write("script.reqq", ""));
		using var editor = InFolder(folder);
		editor.Open(script, "requires \"m.reqq\"\nn = one");
		editor.Published();
		Close(closed, true);
		try
		{
			if (IsListed(closed))
				return; // root lists everything, and so does what an administrator's Git Bash starts, with the right to make backups
			var asked = At(script, 1, 5);
			asked["newName"] = "first";
			await Assert.That((string)editor.Request("textDocument/rename", asked)["error"]!["message"]!).StartsWith($"{closed} may have the name too, and can't be read");
			asked = At(script, 1, 0);
			asked["newName"] = "count";
			await Assert.That(editor.Request("textDocument/rename", asked)["result"]).IsNotNull();
		}
		finally
		{
			Close(closed, false);
		}

		static bool IsListed(string path)
		{
			try
			{
				return Directory.GetFiles(path).Length == 0;
			}
			catch (UnauthorizedAccessException)
			{
				return false;
			}
		}

		static void Close(string path, bool closed)
		{
			if (!OperatingSystem.IsWindows())
			{
				File.SetUnixFileMode(path, closed ? UnixFileMode.None : UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
				return;
			}

			var info = new DirectoryInfo(path);
			var rights = info.GetAccessControl();
			var rule = new System.Security.AccessControl.FileSystemAccessRule(System.Security.Principal.WindowsIdentity.GetCurrent().User!,
				System.Security.AccessControl.FileSystemRights.ListDirectory, System.Security.AccessControl.AccessControlType.Deny);
			if (closed)
				rights.AddAccessRule(rule);
			else
				rights.RemoveAccessRule(rule);
			info.SetAccessControl(rights);
		}
	}

	/// <summary>An editor that has <paramref name="folder"/> open.</summary>
	static Editor InFolder(Folder folder)
	{
		var editor = new Editor(initialize: false);
		editor.Request("initialize", new() { ["capabilities"] = new JsonObject(), ["rootUri"] = FileUris.FromPath(folder.Path) });
		return editor;
	}

	static JsonObject At(string uri, int line, int character) =>
		new() { ["textDocument"] = new JsonObject { ["uri"] = uri }, ["position"] = new JsonObject { ["line"] = line, ["character"] = character } };

	/// <summary>A closed document's errors are taken back, as its editor would list them for a file nobody has open.</summary>
	[Test]
	public async Task Closing_a_document_takes_its_errors_back()
	{
		using var editor = new Editor();
		editor.Open(Untitled, "say totl");
		await Assert.That(editor.Published().Problems).HasSingleItem();
		editor.Close(Untitled);
		await Assert.That(editor.Published().Problems).IsEmpty();
	}

	/// <summary>
	/// Nothing of a script runs, whatever it says: this one would write a file, with every type it needs asked for by a
	/// <c>use</c>, which the server takes for a grant. The most important promise the server makes, as an editor checks scripts
	/// that were only opened.
	/// </summary>
	[Test]
	public async Task Nothing_of_a_script_runs()
	{
		using var folder = new Folder();
		var target = Path.Combine(folder.Path, "ran.txt").Replace('\\', '/');
		using var editor = new Editor();
		editor.Open(Untitled, $"use System.IO.File\nFile.WriteAllText(\"{target}\", \"ran\")\ninterpret \"say 1\"");
		await Assert.That(editor.Published().Problems).IsEmpty();
		await Assert.That(File.Exists(target)).IsFalse();
	}

	/// <summary>
	/// The life of a connection as the protocol has it: a request before <c>initialize</c> is refused with −32002, an unknown one
	/// with −32601, what is no JSON with −32700, and the server goes on after each. After <c>shutdown</c> it refuses requests,
	/// and <c>exit</c> ends it with 0. An unknown notification has no answer, which the next answer being the right one shows.
	/// </summary>
	[Test]
	public async Task The_protocols_life_cycle_is_kept()
	{
		using var editor = new Editor(initialize: false);
		await Assert.That(Code(editor.Request("shutdown", []))).IsEqualTo(-32002);
		var hello = editor.Request("initialize", new() { ["capabilities"] = new JsonObject() });
		await Assert.That((string)hello["result"]!["serverInfo"]!["version"]!).IsEqualTo("1.2.3");
		editor.Notify("$/setTrace", new() { ["value"] = "off" });
		await Assert.That(Code(editor.Request("textDocument/formatting", []))).IsEqualTo(-32601);
		editor.Send("{ not json");
		await Assert.That(Code(editor.Read()!)).IsEqualTo(-32700);

		var bye = editor.Request("shutdown", []);
		await Assert.That(bye["error"]).IsNull();
		await Assert.That(bye.AsObject().ContainsKey("result")).IsTrue();
		await Assert.That(Code(editor.Request("initialize", []))).IsEqualTo(-32600);
		editor.Notify("exit", []);
		await Assert.That(await editor.Exit).IsEqualTo(0);

		static int? Code(JsonNode answer) => (int?)answer["error"]?["code"];
	}

	/// <summary>An editor that is gone without a word, as after a crash, ends the server, with 1: a server left behind would hold its <c>reqq</c> for ever.</summary>
	[Test]
	public async Task The_server_ends_when_the_editor_is_gone()
	{
		var editor = new Editor();
		editor.Dispose();
		await Assert.That(await editor.Exit).IsEqualTo(1);
	}

	/// <summary>
	/// A keyword that something follows is put in with a blank, so that typing goes on at once. A key that types a character doesn't pick it, as a blank would come twice.
	/// None for <c>end</c> and <c>do</c>, after which the line can be over, for a name, or where a blank is there already. With one, Enter after a <c>do</c> typed in full would
	/// pick it in Visual Studio Code, and start no line.
	/// </summary>
	[Test]
	[Arguments("say int.TryParse(\"x\") d|", "default", "default ")]
	[Arguments("sa|", "say", "say ")]
	[Arguments("sa| 1", "say", null)]
	[Arguments("do forever\n\tleave\nen|", "end", null)]
	[Arguments("if true then d|", "do", null)]
	[Arguments("try\n\tsay 1\ncat|", "catch", null)]
	[Arguments("n = 1\nselect\n\twhen n = 1 then say 1\n\tdef|", "default", null)]
	[Arguments("say Mat|", "Math", null)]
	public async Task A_keyword_brings_its_blank(string text, string word, string? inserted)
	{
		using var editor = new Editor();
		var caret = text.IndexOf('|');
		editor.Open(Untitled, text.Remove(caret, 1));
		editor.Published();
		var item = editor.Request("textDocument/completion", At(Untitled, text[..caret].Count(c => c == '\n'), caret - text[..caret].LastIndexOf('\n') - 1))["result"]!
			.AsArray().Single(item => (string)item!["label"]! == word)!;
		await Assert.That((string?)item["insertText"]).IsEqualTo(inserted);
		await Assert.That(item["commitCharacters"]?.AsArray().Count).IsEqualTo(inserted is null ? null : 0);
	}

	/// <summary>
	/// Document names as Visual Studio Code writes them on Windows, with a small drive letter and its colon escaped, and as others
	/// do; a blank, <c>#</c> and <c>%</c> in a name; a share. Back again, each is a URI of the same path.
	/// </summary>
	[Test]
	[Arguments("file:///c%3A/My%20Scripts/a%23b%25.reqq", @"c:\My Scripts\a#b%.reqq")]
	[Arguments("file:///C:/x.reqq", @"C:\x.reqq")]
	[Arguments("file://server/share/x.reqq", @"\\server\share\x.reqq")]
	public async Task A_files_uri_is_its_path_on_Windows(string uri, string path)
	{
		if (!OperatingSystem.IsWindows())
			return; // these are Windows' paths
		await Assert.That(FileUris.ToPath(uri)).IsEqualTo(path);
		await Assert.That(FileUris.ToPath(FileUris.FromPath(path))).IsEqualTo(path);
		await Assert.That(new Uri(FileUris.FromPath(path)).IsFile).IsTrue();
	}

	/// <summary>A new folder in the temporary one, deleted afterwards.</summary>
	sealed class Folder : IDisposable
	{
		public string Path { get; } = Directory.CreateTempSubdirectory("reqq-ls-").FullName;

		public string Write(string name, string text)
		{
			var path = System.IO.Path.Combine(Path, name);
			File.WriteAllText(path, text);
			return path;
		}

		public void Dispose() => Directory.Delete(Path, recursive: true);
	}
}
