using Reqq.VisualStudio;

namespace Reqq.LanguageServer.Tests;

/// <summary>
/// Which of a build's errors the extension for Visual Studio lists (<c>BuildErrors</c>, a file of <c>editors/visualstudio</c>), beside those the language server says of the open
/// scripts. The list itself needs a Visual Studio with a user, so this is the part that decides.
/// </summary>
/// <remarks>No mocks: the calls are the ones that Visual Studio's project system and the server's messages make, in the orders in which they can come.</remarks>
public class BuildErrorsTests
{
	const string Project = "/work/tool/tool.rqproj", Main = "/work/tool/main.reqq", Parts = "/work/tool/parts.reqq";

	static BuildError Error(string file, int line, string code = "RQ0100", string project = Project, string target = "CoreCompile", bool isWarning = false) =>
		new(project, target, file, line, 5, code, "text", isWarning);

	/// <summary>The rows as <c>main.reqq:2</c>, in a line.</summary>
	static string Listed(BuildErrors errors) => string.Join(" ", errors.Listed.Select(error => $"{Path.GetFileName(error.File)}:{error.Line}"));

	/// <summary>
	/// A mistake is one row whichever comes first: the script is open while it is built, or it is opened after, by a double click on the row say. An error that only the build finds
	/// stays listed, though it is in the same line, and so does one in a script that isn't open. Windows writes one path in more ways, so its case doesn't count.
	/// </summary>
	[Test]
	public async Task A_mistake_is_listed_once_in_either_order()
	{
		var errors = new BuildErrors();
		errors.Opened(Main);
		errors.Live(Main, [(2, 5, "RQ0100")]);
		errors.Add(Error(Main.ToUpperInvariant(), 2));
		errors.Add(Error(Main, 2, "RQ0227"));
		errors.Add(Error(Parts, 7));
		await Assert.That(string.Join(" ", errors.Listed.Select(error => error.Code))).IsEqualTo("RQ0227 RQ0100");

		errors.Opened(Parts);
		errors.Live(Parts, [(7, 5, "RQ0100")]);
		await Assert.That(Listed(errors)).IsEqualTo("main.reqq:2");
	}

	/// <summary>
	/// Once the open script is corrected, the build's error is not to appear while it is open. After it is closed it depends on whether the correction was saved: if so, the error was about
	/// a text that is gone, and if not, it still stands on the disk and is listed again. The same when a line above it moved the mistake, which the server then says at another place. An
	/// undo brings the mistake back, and it is one row still. Real files, as the time they were written is what tells.
	/// </summary>
	[Test]
	[Arguments(true, "")]
	[Arguments(false, "main.reqq:2 parts.reqq:7")]
	public async Task A_corrected_mistake_comes_back_only_when_it_was_not_saved(bool saved, string listed)
	{
		var folder = Directory.CreateTempSubdirectory("reqq-rows-");
		try
		{
			string main = Path.Combine(folder.FullName, "main.reqq"), parts = Path.Combine(folder.FullName, "parts.reqq");
			var errors = new BuildErrors();
			foreach (var (file, line) in new[] { (main, 2), (parts, 7) })
			{
				File.WriteAllText(file, "say nothere");
				File.SetLastWriteTimeUtc(file, new(2026, 1, 1));
				errors.Add(Error(file, line));
				errors.Opened(file);
				errors.Live(file, [(line, 5, "RQ0100")]);
			}

			errors.Live(main, []);
			errors.Live(main, [(2, 5, "RQ0100")]);
			errors.Live(main, []);
			errors.Live(parts, [(8, 5, "RQ0100")]);
			await Assert.That(Listed(errors)).IsEqualTo("");

			if (saved)
			{
				File.WriteAllText(main, "say 1");
				File.WriteAllText(parts, "\nsay nothere");
			}

			errors.Closed(main);
			errors.Closed(parts);
			await Assert.That(Listed(errors)).IsEqualTo(listed);
		}
		finally
		{
			folder.Delete(recursive: true);
		}
	}

	/// <summary>
	/// A script that is closed with its mistake takes the server's row along, and the build's is listed again. The server's last words come after that: what it was about to say, and that
	/// the script has no errors. Neither may hide the row or take it away. Opened once more, the mistake is still one row.
	/// </summary>
	[Test]
	public async Task A_closed_script_has_the_builds_error_again()
	{
		var errors = new BuildErrors();
		errors.Opened(Main);
		errors.Live(Main, [(2, 5, "RQ0100")]);
		errors.Add(Error(Main, 2));
		errors.Closed(Main);
		errors.Live(Main, [(2, 5, "RQ0100")]);
		await Assert.That(Listed(errors)).IsEqualTo("main.reqq:2");
		errors.Live(Main, []);
		await Assert.That(Listed(errors)).IsEqualTo("main.reqq:2");
		errors.Opened(Main);
		errors.Live(Main, [(2, 5, "RQ0100")]);
		await Assert.That(Listed(errors)).IsEqualTo("");
	}

	/// <summary>
	/// A server that is started anew, as the options name another <c>reqq</c>, or one that crashed, takes its errors along without a word. The build's must not stay hidden behind them,
	/// also when no new server comes. One that does come says its errors again, and nothing it says counts as a correction of what the old one had said.
	/// </summary>
	[Test]
	public async Task A_server_that_is_gone_hides_nothing()
	{
		var errors = new BuildErrors();
		errors.Opened(Main);
		errors.Live(Main, [(2, 5, "RQ0100")]);
		errors.Add(Error(Main, 2));
		errors.NothingLive();
		await Assert.That(Listed(errors)).IsEqualTo("main.reqq:2");
		errors.Opened(Main);
		errors.Live(Main, [(2, 5, "RQ0100")]);
		await Assert.That(Listed(errors)).IsEqualTo("");
	}

	/// <summary>
	/// Whether the row that says that the build failed is left out: only when the same target of the same project said why, also when that isn't listed as the server says it. Not after a
	/// warning, with which <c>reqq</c> can still crash, and not for what an earlier build said.
	/// </summary>
	[Test]
	public async Task A_failed_build_is_known_until_the_next()
	{
		var errors = new BuildErrors();
		errors.Add(Error(Main, 1, isWarning: true));
		await Assert.That(errors.HasFailed(Project, "CoreCompile")).IsFalse();
		errors.Opened(Main);
		errors.Live(Main, [(2, 5, "RQ0100")]);
		errors.Add(Error(Main, 2));
		await Assert.That(errors.HasFailed(Project, "CoreCompile")).IsTrue();
		await Assert.That(errors.HasFailed(Project, "ReqqPrepare")).IsFalse();
		await Assert.That(errors.HasFailed("/work/other/other.rqproj", "CoreCompile")).IsFalse();
		errors.Clear(Project);
		await Assert.That(errors.HasFailed(Project, "CoreCompile")).IsFalse();
	}

	/// <summary>
	/// A new build takes away the rows of its own project only, and one target's when Visual Studio names it, as it does for what it runs without a build, such as when references
	/// change. Each change is said, or the list would show the old rows on.
	/// </summary>
	[Test]
	public async Task A_new_build_forgets_its_own_rows()
	{
		var errors = new BuildErrors();
		var changes = 0;
		errors.Changed += () => changes++;
		errors.Add(Error(Main, 2));
		errors.Add(Error(Project, 0, "RQ9010", target: "ReqqCheckProject"));
		errors.Add(Error(Parts, 7, project: "/work/other/other.rqproj"));
		errors.Clear(Project, "ReqqCheckProject");
		await Assert.That(Listed(errors)).IsEqualTo("main.reqq:2 parts.reqq:7");
		errors.Clear(Project);
		await Assert.That(Listed(errors)).IsEqualTo("parts.reqq:7");
		await Assert.That(changes).IsEqualTo(5);
	}

	/// <summary>
	/// The server says an address, and the build a path: they must come out the same, with a blank and an accent, which an address writes in its own way, and with the drive's colon as
	/// some editors write it. A new text that has no file yet has no path.
	/// </summary>
	[Test]
	public async Task An_address_is_the_builds_path()
	{
		var path = Path.Combine(Path.GetTempPath(), "a é", "main.reqq");
		await Assert.That(BuildErrors.PathOf(new Uri(path).AbsoluteUri)).IsEqualTo(path);
		if (OperatingSystem.IsWindows())
			await Assert.That(BuildErrors.PathOf("file:///e%3A/work/main.reqq")).IsEqualTo(@"e:\work\main.reqq");
		await Assert.That(BuildErrors.PathOf("untitled:Untitled-1")).IsNull();
		await Assert.That(BuildErrors.PathOf(null)).IsNull();
	}
}
