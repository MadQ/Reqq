using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.LanguageServer.Client;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Threading;
using Microsoft.VisualStudio.Utilities;

namespace Reqq.VisualStudio;

/// <summary>What a <c>.reqq</c> file is to the editor: text a language server knows, which gets the grammar's colors as well.</summary>
static class ReqqContent
{
	public const string Name = "reqq";

#pragma warning disable CS0649 // Visual Studio reads the exports, not the values.
	[Export, Name(Name), BaseDefinition(CodeRemoteContentDefinition.CodeRemoteContentTypeName)]
	internal static ContentTypeDefinition? Type;

	[Export, FileExtension(".reqq"), ContentType(Name)]
	internal static FileExtensionToContentTypeDefinition? Extension;
#pragma warning restore CS0649
}

/// <summary>Starts <c>reqq --language-server</c> when the first script is opened, and has Visual Studio talk to it.</summary>
/// <remarks>
/// Not asked first whether the folder is trusted, as in Visual Studio Code: there a folder can say which program to start. Here only the
/// user can (<see cref="ReqqOptions"/>), and the server runs nothing of a script.
/// </remarks>
[Export(typeof(ILanguageClient)), Export(typeof(ReqqLanguageClient)), ContentType(ReqqContent.Name)]
[method: ImportingConstructor]
sealed class ReqqLanguageClient(ErrorRows rows) : ILanguageClient, ILanguageClientCustomMessage2
{
	string? program;
	Process? server;
	bool loaded, started;

	/// <summary>One start or restart after the other: the option may change while the server still starts. A start ends when the server has answered, or failed to.</summary>
	readonly SemaphoreSlim turn = new(1);

	public event AsyncEventHandler<EventArgs>? StartAsync;
	public event AsyncEventHandler<EventArgs>? StopAsync;

	/// <summary>The program that runs as the server; null when none does.</summary>
	public string? Running { get; private set; }

	/// <summary>Raised when another program runs or would, or none. On any thread.</summary>
	public event Action? ProgramChanged;

	public string Name => "Reqq";
	public IEnumerable<string>? ConfigurationSections => null;

	/// <summary>
	/// Asks the server to call the colors by Visual Studio's own names, to send what the status bar should show, to mark where the caret goes in a call (<see cref="CompletionPick"/>), and to offer <i>Fetch Packages</i> as a quick fix
	/// (<see cref="StatusMessages.FetchPackagesAsync"/>). An older one doesn't know the questions: most names then have the text's color, and nothing is sent, marked or offered.
	/// </summary>
	public object? InitializationOptions => new Dictionary<string, string> { ["colorNames"] = "visualStudio", ["statusBar"] = "true", ["callCaret"] = "true", ["fetchPackages"] = "message" };

	/// <summary>So that a build's errors aren't listed twice, and no menu opens that the user turned off.</summary>
	public object? MiddleLayer { get; } = new ServerMessages(rows);
	public object? CustomMessageTarget { get; } = new StatusMessages();
	public Task AttachForCustomMessageAsync(StreamJsonRpc.JsonRpc rpc) => Task.CompletedTask;

	/// <summary>Modules and libraries that another program changes.</summary>
	public IEnumerable<string> FilesToWatch => ["**/*.reqq", "**/*.dll"];

	/// <summary>No: Visual Studio's own words for it, a lost connection, don't say what to do. The bar does.</summary>
	public bool ShowNotificationOnInitializeFailed => false;

	/// <summary>Visual Studio is ready for the server.</summary>
	public async Task OnLoadedAsync()
	{
		await turn.WaitAsync();
		try
		{
			loaded = true;
			await ReqqPreferences.FollowAsync(CancellationToken.None);
			await StartServerAsync();
		}
		finally
		{
			turn.Release();
		}
	}

	/// <summary>Starts the server anew, with the program the options name now. Does nothing before a script was opened.</summary>
	public async Task RestartAsync()
	{
		// Visual Studio waits for a server that never answers, and cannot stop it. Ended, it has failed.
		while (!await turn.WaitAsync(TimeSpan.FromSeconds(5)))
			End(server);

		try
		{
			if (!loaded)
			{
				ProgramChanged?.Invoke();
				return;
			}

			if (started && StopAsync is { } stop)
				await stop.InvokeAsync(this, EventArgs.Empty);
			rows.Errors.NothingLive();
			started = false;
			await StartServerAsync();
		}
		finally
		{
			turn.Release();
		}
	}

	static void End(Process? process)
	{
		try
		{
			process?.Kill();
		}
		catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
		{
			// It has ended by itself.
		}
	}

	async Task StartServerAsync()
	{
		var options = await ReqqPackage.OptionsAsync();
		program = ReqqProgram.Find(options.Path, out var problem);
		if (program is null)
		{
			ProgramChanged?.Invoke();
			await MissingProgramBar.ShowAsync($"Reqq scripts are not checked: {problem}");
			return;
		}

		await MissingProgramBar.HideAsync();
		started = true;
		if (StartAsync is { } start)
			await start.InvokeAsync(this, EventArgs.Empty);
	}

	/// <summary>Starts the program. It ends by itself when its input does, so also when Visual Studio is gone.</summary>
	public async Task<Connection?> ActivateAsync(CancellationToken token)
	{
		await TaskScheduler.Default;
		if (program is null)
			return null;
		// One that crashed took its errors with it.
		rows.Errors.NothingLive();
		var process = server = Process.Start(new ProcessStartInfo(program, "--language-server")
		{
			UseShellExecute = false,
			CreateNoWindow = true,
			RedirectStandardInput = true,
			RedirectStandardOutput = true,
			// Not the folder of the script, which it would keep from being deleted.
			WorkingDirectory = System.IO.Path.GetDirectoryName(program),
		});
		if (process is null)
			return null;
		Running = program;
		process.Exited += (_, _) =>
		{
			// Not when the next one runs already.
			if (server != process)
				return;
			Running = null;
			ProgramChanged?.Invoke();
		};
		process.EnableRaisingEvents = true;
		ProgramChanged?.Invoke();
		return new Connection(process.StandardOutput.BaseStream, process.StandardInput.BaseStream);
	}

	public Task OnServerInitializedAsync() => Task.CompletedTask;

	public async Task<InitializationFailureContext?> OnServerInitializeFailedAsync(ILanguageClientInitializationInfo initializationState)
	{
		started = false;
		await MissingProgramBar.ShowAsync($"Reqq scripts are not checked: {program} did not start as a language server. An old reqq cannot.");
		return null;
	}
}
