using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Build.Framework;
using Microsoft.VisualStudio.LanguageServer.Client;
using Microsoft.VisualStudio.ProjectSystem;
using Microsoft.VisualStudio.ProjectSystem.VS.Build;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Shell.TableManager;
using Newtonsoft.Json.Linq;

namespace Reqq.VisualStudio;

/// <summary>
/// Takes the errors of a Reqq project's build, which Visual Studio would list as they are: a second time while their script is open, and with one more row that only says that the
/// build failed. One for each open project.
/// </summary>
/// <remarks>C# had its two kinds of errors made one in the same way, until its language server took that over.</remarks>
[Export(typeof(IVsErrorListProvider)), AppliesTo("Reqq"), Order(1000)]
sealed class ProjectErrors : IVsErrorListProvider
{
	readonly UnconfiguredProject project;
	readonly ErrorRows rows;

	[ImportingConstructor]
	public ProjectErrors(UnconfiguredProject project, ErrorRows rows)
	{
		(this.project, this.rows) = (project, rows);
		// The rows outlive the project, and Visual Studio says nothing to clear them when it is closed.
		project.ProjectUnloading += (_, _) => ClearAllAsync();
		project.ProjectRenamed += (_, e) =>
		{
			rows.Errors.Clear(e.OldFullPath);
			return Task.CompletedTask;
		};
	}

	/// <summary>Those that Visual Studio lists itself: what isn't Reqq's, and a build that failed without a word from <c>reqq</c>, which has crashed then.</summary>
	public Task<AddMessageResult> AddMessageAsync(TargetGeneratedError error)
	{
		var (file, line, column, code, text, isWarning) = error.BuildEventArgs switch
		{
			BuildErrorEventArgs e => (e.File, e.LineNumber, e.ColumnNumber, e.Code, e.Message, false),
			BuildWarningEventArgs w => (w.File, w.LineNumber, w.ColumnNumber, w.Code, w.Message, true),
			_ => default,
		};
		var target = error.GeneratingTarget ?? "";
		if (string.IsNullOrEmpty(code))
			// The <Error> after the <Exec> in Reqq.targets, which has no code.
			return Task.FromResult(text is not null && !isWarning && target == "CoreCompile" && rows.Errors.HasFailed(project.FullPath, target) ? AddMessageResult.HandledAndStopProcessing : AddMessageResult.NotHandled);
		if (!Regex.IsMatch(code, @"\ARQ[0-9]{4}\z"))
			return Task.FromResult(AddMessageResult.NotHandled);

		rows.Errors.Add(new(project.FullPath, target, FullPath(file), line, column, code, text ?? "", isWarning));
		return Task.FromResult(AddMessageResult.HandledAndStopProcessing);
	}

	/// <summary>MSBuild has the path as reqq wrote it, which may be from the project's folder. An error without a file, or with a name that is none, is the project's.</summary>
	string FullPath(string? file)
	{
		try
		{
			if (!string.IsNullOrEmpty(file) && Path.GetFullPath(Path.Combine(Path.GetDirectoryName(project.FullPath), file)) is var path && File.Exists(path))
				return path;
		}
		catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
		{
		}

		return project.FullPath;
	}

	public Task ClearMessageFromTargetAsync(string targetName)
	{
		rows.Errors.Clear(project.FullPath, targetName);
		return Task.CompletedTask;
	}

	public Task ClearAllAsync()
	{
		rows.Errors.Clear(project.FullPath);
		return Task.CompletedTask;
	}

	public void SuspendRefresh()
	{
	}

	public void ResumeRefresh()
	{
	}
}

/// <summary>Has the error list show what <see cref="BuildErrors"/> says.</summary>
[Export]
sealed class ErrorRows : ITableDataSource
{
	/// <summary>The lists that show them, each a sink: usually one.</summary>
	readonly List<ITableDataSink> sinks = [];

	[ImportingConstructor]
	public ErrorRows(ITableManagerProvider tables)
	{
		Errors.Changed += Show;
		tables.GetTableManager(StandardTables.ErrorsTable).AddSource(this, StandardTableKeyNames.ErrorSeverity, StandardTableKeyNames.ErrorCode, StandardTableKeyNames.ErrorSource,
			StandardTableKeyNames.BuildTool, StandardTableKeyNames.Text, StandardTableKeyNames.DocumentName, StandardTableKeyNames.Line, StandardTableKeyNames.Column,
			StandardTableKeyNames.ProjectName, StandardTableKeyNames.HelpLink);
	}

	public BuildErrors Errors { get; } = new();

	public string SourceTypeIdentifier => StandardTableDataSources.ErrorTableDataSource;
	public string Identifier => "Reqq.Build";
	public string DisplayName => "Reqq";

	public IDisposable Subscribe(ITableDataSink sink)
	{
		lock (sinks)
			sinks.Add(sink);
		Show();
		return new Subscription(this, sink);
	}

	sealed class Subscription(ErrorRows rows, ITableDataSink sink) : IDisposable
	{
		public void Dispose()
		{
			lock (rows.sinks)
				rows.sinks.Remove(sink);
		}
	}

	void Show()
	{
		// Read in the lock too, or of two threads the one with the older rows could be the last.
		lock (sinks)
		{
			var entries = Errors.Listed.Select(ITableEntry (error) => new Entry(error)).ToArray(); // The sinks take a list.
			foreach (var sink in sinks)
				sink.AddEntries(entries, removeAllEntries: true);
		}
	}

	sealed class Entry(BuildError error) : ITableEntry
	{
		public object Identity => error;

		public bool TryGetValue(string keyName, out object? content)
		{
			content = keyName switch
			{
				StandardTableKeyNames.ErrorSeverity => error.IsWarning ? __VSERRORCATEGORY.EC_WARNING : __VSERRORCATEGORY.EC_ERROR,
				StandardTableKeyNames.ErrorCode => error.Code,
				StandardTableKeyNames.ErrorSource => ErrorSource.Build,
				StandardTableKeyNames.BuildTool => "Reqq",
				StandardTableKeyNames.Text => error.Text,
				StandardTableKeyNames.DocumentName => error.File,
				// Visual Studio counts from 0.
				StandardTableKeyNames.Line when error.Line > 0 => error.Line - 1,
				StandardTableKeyNames.Column when error.Column > 0 => error.Column - 1,
				StandardTableKeyNames.ProjectName => Path.GetFileNameWithoutExtension(error.Project),
				StandardTableKeyNames.HelpLink => BuildError.PageOf(error.Code),
				_ => null,
			};
			return content is not null;
		}

		public bool TrySetValue(string keyName, object content) => false;
		public bool CanSetValue(string keyName) => false;
	}
}

/// <summary>
/// Between the editor and the language server. Listens to what the server says is wrong in the open scripts, for <see cref="BuildErrors"/>, and holds back the questions for menus
/// that the user doesn't want to open by themselves (<see cref="ReqqPreferences"/>).
/// </summary>
/// <remarks>No export: Visual Studio cannot compose a part whose type has a <see cref="JToken"/> in it, which is a list of itself, nor one that imports it.</remarks>
sealed class ServerMessages(ErrorRows rows) : ILanguageClientMiddleLayer2<JToken>
{
	const string Published = "textDocument/publishDiagnostics", Opened = "textDocument/didOpen", Closed = "textDocument/didClose",
		Completion = "textDocument/completion", Help = "textDocument/signatureHelp";

	public bool CanHandle(string methodName) => methodName is Published or Opened or Closed or Completion or Help;

	public async Task HandleNotificationAsync(string methodName, JToken methodParam, Func<JToken, Task> sendNotification)
	{
		if (methodName is Opened or Closed && BuildErrors.PathOf((string?)methodParam["textDocument"]?["uri"]) is { } script)
		{
			if (methodName == Opened)
				rows.Errors.Opened(script);
			else
				rows.Errors.Closed(script);
		}

		await sendNotification(methodParam);
		if (methodName == Published && BuildErrors.PathOf((string?)methodParam["uri"]) is { } file && methodParam["diagnostics"] is JArray diagnostics)
			rows.Errors.Live(file, diagnostics.Select(PlaceOf));
	}

	/// <summary>The protocol counts from 0.</summary>
	static (int, int, string) PlaceOf(JToken diagnostic)
	{
		var start = diagnostic["range"]?["start"];
		return ((int?)start?["line"] + 1 ?? 0, (int?)start?["character"] + 1 ?? 0, (string?)diagnostic["code"] ?? "");
	}

	public Task<JToken?> HandleRequestAsync(string methodName, JToken methodParam, Func<JToken, Task<JToken?>> sendRequest)
	{
		var context = methodParam["context"];
		var wanted = methodName switch
		{
			// 0: Ctrl+Space. The protocol's own word for it, triggerKind 1, is sent for a typed letter too.
			Completion => ReqqPreferences.ListMembers || (int?)context?["_vs_invokeKind"] is null or 0,
			// 1: Ctrl+Shift+Space. Help that is shown goes on.
			Help => ReqqPreferences.ListParameters || (int?)context?["triggerKind"] is null or 1 || (bool?)context?["isRetrigger"] == true,
			_ => true,
		};
		return wanted ? sendRequest(methodParam) : Task.FromResult<JToken?>(null);
	}
}
