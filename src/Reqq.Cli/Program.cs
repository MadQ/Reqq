using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Reqq.Hosting;
using Reqq.LanguageServer;
using Reqq.Packages;
using Reqq.Programs;
using Reqq.Repl;
using Reqq.Runtime;

// The `reqq` command (language design §12, the `reqq` command): runs a script, or starts the REPL
// (§13). What a script says goes to standard output; diagnostics and errors go to standard error.
return Command.Run(args);

static class Command
{
	/// <summary>What a script read from standard input is called in its diagnostics and errors, as compilers call it.</summary>
	const string StandardInput = "<stdin>";

	const string Usage = """
		Usage: reqq [options] [<script> [arguments]]

		Runs a Reqq script. Its 'exit' value, when it is an integer, is the exit code; any
		other value is written out, and the code is 0. Errors are exit code 1. With no
		script, it starts the REPL at a console, and runs what is piped in as a script.

		  <script>                 the script's path, or - to read it from standard input
		  [arguments]              what the script's 'parse arg' reads: everything after the
		                           script, options included, goes to the script as it is
		  --tier <tier>            tiered (the default: interpreted, compiled once hot),
		                           interpreter, or compiled (the IL tier)
		  --trace <setting>        traces the script, or the REPL's entries, to standard error, as
		                           if it started with 'trace <setting>': off, labels, all or results;
		                           with a ? in front (?results), it pauses after each clause it
		                           shows and reads lines from standard input: Enter runs on, a
		                           line of Reqq runs there
		  --allow <name>           lets the script use a .NET type beyond the safe core, by its
		                           full name (assembly-qualified outside the core library), or
		                           the types of a namespace ('System.IO', or 'Acme.Tools, Acme'
		                           for those in one assembly); or a library the script requires,
		                           by its file ('lib/Acme.dll'), or a NuGet package it requires
		                           ('package:Dapper@2.1.35'), or a source of packages that only the
		                           script's nuget.config names ('feed:https://…'); repeat it for more
		  --address shell          lets the script run programs: 'address shell "git status"'
		                           runs one, directly, and gives its exit code, and 'address
		                           capture "git status"' gives its exit code and its output
		  --build                  makes a program of the script, which 'dotnet' runs without reqq and
		                           without a sandbox, and does not run it
		  --output <folder>        where --build puts the program: a folder 'bin' beside the script,
		                           unless given
		  --debug                  compiles the script, or the program of --build, for a .NET debugger: it can
		                           stop at every clause and show every variable, and the script runs slower
		  --name <name>            what --build calls the program: as the script, unless given
		  --reference <dll>        gives the program of --build a .NET library that the script can 'use'
		                           without a 'requires library'; repeat it for more, or give @<file>,
		                           a text file with the path of one in each line
		  --inputs <file>          writes the paths of the files that --build read to a text file, one in
		                           each line, for a build tool to know when to build again
		  --fetch                  gets the NuGet packages the script requires, for a later run without a
		                           network or for an editor, and does not run it
		  --dangerously-grant-all  runs the script with no sandbox: it may use all of .NET and run
		                           programs, so it can do anything you can
		  --footgun-mode on|off    runs every script so from now on, or no longer, and ends; for
		                           you, or as an administrator for the machine and elevated runs
		  --sandbox                keeps the sandbox for this run, when footgun mode is on
		  --no-ask                 fails when the script needs a grant it does not have, where
		                           reqq would ask for it at a console
		  --forget <script>        forgets what was always allowed to the script, and ends
		  --register               Windows: runs .reqq files by their name, by a double-click and
		                           from Explorer's menu, for the current user; and ends
		  --unregister             takes that back, and ends
		  --language-server        checks scripts for an editor as they are typed, over standard
		                           input and output, and runs none; an editor starts it
		  --pause                  waits for a key at the end, when the window is reqq's own and
		                           would close
		  --version                shows the version
		  -h, --help               shows this
		""";

	/// <summary>Whether <c>--pause</c> was given.</summary>
	static bool pause;

	public static int Run(string[] args)
	{
		var code = RunCommand(args);
		if (pause && !Console.IsInputRedirected && !Console.IsErrorRedirected && (OperatingSystem.IsWindows() ? Registration.OwnsWindow() : LeadsSession()))
		{
			Console.Error.Write("Press any key to close this window.");
			// Keys typed while the script ran do not close it.
			while (Console.KeyAvailable)
				Console.ReadKey(intercept: true);
			Console.ReadKey(intercept: true);
		}

		return code;
	}

	/// <summary>Forgets the keys typed so far: before a question was there, they are no answer to it.</summary>
	static void DropTyped()
	{
		while (Console.KeyAvailable)
			Console.ReadKey(intercept: true);
	}
	/// <summary>
	/// Whether a terminal of Linux or macOS runs <c>reqq</c> itself, as an editor's does, and so closes with it: it is then the first process
	/// of the terminal's session, where otherwise the shell is.
	/// </summary>
	static bool LeadsSession() => getsid(0) == Environment.ProcessId;

	[System.Runtime.InteropServices.DllImport("libc")]
	static extern int getsid(int process);
	static int RunCommand(string[] args)
	{
		ProgramConsole.UseUtf8();

		string? script = null;
		var tier = ExecutionTier.Tiered;
		var trace = ScriptTrace.Off;
		var pauses = false;
		var shell = false;
		var ask = true;
		var grantAll = false;
		var sandbox = false;
		var build = false;
		var fetch = false;
		var debug = false;
		string? folder = null;
		string? programName = null;
		string? inputs = null;
		List<string> references = [];
		List<(string Name, Action<ReqqEngine> Grant)> allowed = [];
		var libraries = new LibraryGrants();
		var packages = new PackageGrants();
		string[] arguments = [];

		for (var i = 0; i < args.Length; i++)
		{
			var arg = args[i];
			// A script that is built gets no arguments, so what comes after it is reqq's: 'reqq --build main.reqq --output bin'.
			if (script is not null && !build && !fetch)
			{
				// The rest is the script's, options and '--' included: 'reqq s.reqq --tier x' passes '--tier x' on.
				arguments = args[i..];
				break;
			}

			switch (arg)
			{
				case "-h" or "--help" or "-?":
					Console.Out.WriteLine(Usage);
					return 0;
				case "--version":
					Console.Out.WriteLine($"reqq {Version()}");
					return 0;
				case "--tier" or "--allow" or "--trace" or "--address" or "--forget" or "--footgun-mode" or "--output" or "--name" or "--reference" or "--inputs" when i + 1 == args.Length:
					return Fail(BadOption, $"'{arg}' needs a value");
				case "--tier":
					if (!TryTier(args[++i], out tier))
						return Fail(BadOption, $"no tier '{args[i]}': it is 'tiered', 'interpreter' or 'compiled'");
					break;
				case "--trace":
					// The words a script's 'trace' takes, and no empty one: 'off' says it. A '?' in front pauses, as 'trace ?' does;
					// a lone one pauses at 'all'.
					pauses = args[++i].StartsWith('?');
					ScriptTrace? setting = (pauses ? args[i][1..] : args[i]) switch
					{
						"" when pauses => ScriptTrace.All,
						"off" => ScriptTrace.Off,
						"labels" => ScriptTrace.Labels,
						"all" => ScriptTrace.All,
						"results" => ScriptTrace.Results,
						_ => null,
					};
					if (setting is null)
						return Fail(BadOption, $"no trace setting '{args[i]}': it is off, labels, all or results, with a ? in front to pause");
					trace = setting.Value;
					// '?off' is 'off', as 'trace ?off' is 'trace off'.
					pauses &= trace != ScriptTrace.Off;
					break;
				case "--allow" when PackageGrants.IsName(args[i + 1]):
					if (packages.Allow(args[++i]) is { } unnamed)
						return Fail(CannotGrant, unnamed);
					break;
				case "--allow":
					if (LibraryGrants.IsName(args[i + 1]))
					{
						if (libraries.AllowFile(args[++i]) is { } absent)
							return Fail(CannotGrant, absent);
						break;
					}

					var (grant, refusal) = Grantable(args[++i]);
					if (grant is null)
						return Fail(CannotGrant, refusal!);
					allowed.Add((args[i], grant));
					break;
				case "--address":
					if (args[++i] != ShellEnvironment.Name)
						return Fail(BadOption, $"no address environment '{args[i]}': the command offers '{ShellEnvironment.Name}', which adds '{ShellEnvironment.CaptureName}' too");
					shell = true;
					break;
				case "--dangerously-grant-all":
					grantAll = true;
					break;
				case "--build":
					build = true;
					break;
				case "--fetch":
					fetch = true;
					break;
				case "--debug":
					debug = true;
					break;
				case "--output":
					folder = args[++i];
					break;
				case "--name":
					programName = args[++i];
					break;
				case "--reference":
					references.Add(args[++i]);
					break;
				case "--inputs":
					inputs = args[++i];
					break;
				case "--sandbox":
					sandbox = true;
					break;
				case "--footgun-mode":
					return args[++i] switch
					{
						"on" => SetFootgunMode(on: true),
						"off" => SetFootgunMode(on: false),
						_ => Fail(BadOption, $"no footgun mode '{args[i]}': it is 'on' or 'off'"),
					};
				case "--no-ask":
					ask = false;
					break;
				case "--forget":
					return Forget(args[++i]);
				case "--register":
					return Register(register: true);
				case "--unregister":
					return Register(register: false);
				case "--language-server":
					return ServeLanguage();
				case "--pause":
					pause = true;
					break;
				case "-":
					script = arg;
					break;
				case "--":
					if (i + 1 < args.Length)
						script = args[++i];
					break;
				default:
					if (arg.StartsWith('-'))
						return Fail(BadOption, $"no option '{arg}'; 'reqq --help' lists them");
					if (script is not null)
						return Fail(BadOption, $"'{(build ? "--build' builds" : "--fetch' is for")} one script, and '{arg}' is a second");
					script = arg;
					break;
			}
		}

		if (grantAll && sandbox)
			return Fail(BadOption, "'--dangerously-grant-all' and '--sandbox' ask for opposite things");
		if (fetch && build)
			return Fail(BadOption, "'--build' fetches the script's packages itself, without '--fetch'");
		if (fetch && script is null or "-")
			return Fail(BadOption, "'--fetch' needs a script's file");
		if (folder is not null && !build)
			return Fail(BadOption, "'--output' says where '--build' puts a program, and there is no '--build'");
		if (debug && !build && script is null or "-")
			return Fail(BadOption, "'--debug' needs a script's file, where a debugger finds its clauses");
		if (debug && tier == ExecutionTier.Interpreter)
			return Fail(BadOption, "'--debug' compiles the script, and '--tier interpreter' does not");
		if (programName is not null && !build)
			return Fail(BadOption, "'--name' names the program of '--build', and there is no '--build'");
		if (references.Count > 0 && !build)
			return Fail(BadOption, "'--reference' gives the program of '--build' a library, and there is no '--build': a script that runs has 'requires library'");
		if (inputs is not null && !build)
			return Fail(BadOption, "'--inputs' writes what '--build' read, and there is no '--build'");
		if (build)
			return sandbox ? Fail(BadOption, "'--build' makes a program, which has no sandbox to keep")
				: trace != ScriptTrace.Off ? Fail(BadOption, "'--trace' is for a script that runs: to trace a program, write 'trace' in its script")
				: script is null or "-" ? Fail(BadOption, "'--build' needs a script's file")
				: Build(script, folder, programName, debug, references, inputs, packages);
		// Why there is no sandbox, for the warning; null when there is one.
		var unboxed = sandbox ? null : grantAll ? "--dangerously-grant-all" : FootgunModeReason();
		shell |= unboxed is not null;
		if (fetch)
			return Fetch(script!, packages, ask, unboxed is not null);

		if (script is null)
		{
			// Typed at a console: the REPL. Piped in: a script, as with '-'.
			if (!Console.IsInputRedirected)
				return Repl(allowed, libraries, packages, trace, pauses, shell, unboxed);
			script = "-";
		}

		string path, source;
		// The full path a grant can be remembered for; null for a script that has none.
		string? file = null;
		try
		{
			// Reqq source is UTF-8, from a pipe as from a file: Console.In would decode it in the
			// console's code page, which on Windows garbles every character outside ASCII.
			if (script == "-")
				(path, source) = (StandardInput, new StreamReader(Console.OpenStandardInput(), Encoding.UTF8).ReadToEnd());
			else
			{
				using var stream = File.OpenRead(script);
				if (stream.CanSeek && RememberedGrants.CanHold(Path.GetFullPath(script)))
					file = Path.GetFullPath(script);
				(path, source) = (script, new StreamReader(stream, Encoding.UTF8).ReadToEnd());
			}
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
		{
			return Fail(CannotRead, $"cannot read '{script}': {e.Message}");
		}

		// Trace lines to standard error, beside the diagnostics: 'reqq s.reqq > out' keeps only what the script says.
		// Modules from disk, relative to the file that requires them (language design §7, Modules): the command runs its
		// user's own scripts, which could read those files anyway.
		// 'parse pull' reads standard input, which a script read from it has used up: it reads the end at once.
		// The code of an interpret can make its paths as it runs, so it loads from the script's folder alone (§12), unless
		// the sandbox is off, where the script could read any file itself.
		var modules = ModuleResolvers.Files(shares: unboxed is not null);
		var interpretModules = unboxed is not null ? modules : ModuleResolvers.FilesWithin(script == "-" ? "." : Path.GetDirectoryName(Path.GetFullPath(script)) ?? ".");
		// An elevated run's answers are for the files as they are, so it keeps count of them.
		var files = Environment.IsPrivilegedProcess && unboxed is null ? new ApprovedFiles() : null;
		if (file is not null)
			files?.Add(file, source);
		// Fetched before the question, as only then is it known what else a package brings; but not for a question that can't be asked.
		var canAsk = ask && unboxed is null && !Console.IsInputRedirected && !Console.IsErrorRedirected;
		var fetcher = new PackageFetcher(script == "-" ? null : Path.GetDirectoryName(Path.GetFullPath(script)), StatePath("packages"))
		{
			Fetching = WriteFetching,
			Refuse = unboxed is null ? packages.Refuse : null,
			RefuseToFetch = unboxed is null && !canAsk ? packages.RefuseToFetch : null,
			AllowSources = sources => unboxed is not null || packages.AllowSources(sources, canAsk ? others =>
			{
				DropTyped();
				return GrantPrompt.AskSources(Console.In, Console.Error, others);
			} : null),
		};
		var engine = new ReqqEngine
		{
			Packages = Packages(fetcher),
			Output = Console.Out, ErrorOutput = Console.Error, Input = script == "-" ? TextReader.Null : new StandardInputReader(), Tier = tier, Debug = debug, Trace = trace,
			TracePauses = pauses, TraceOutput = Console.Error, Modules = files is null ? modules : files.Resolver(modules),
			InterpretModules = files is null ? interpretModules : files.Resolver(interpretModules),
			// An interpret's code too: what the user allowed is all it can load.
			Libraries = LibraryResolvers.Files(shares: unboxed is not null, refuse: unboxed is not null ? null : libraries.Refuse),
			// Before the script starts, so they are there when it fails, and above what it says.
			Warned = WriteAll,
			AsyncErrorDropped = ProgramConsole.WriteDropped,
		};
		if (Apply(engine, allowed) is { } refused)
			return Fail(CannotGrant, refused);

		if (unboxed is not null)
		{
			engine.AllowEverything();
			WarnUnboxed("the script", unboxed);
		}

		// What the user always allows this script, as if the command line said it. One that is no longer there, a type of
		// a newer .NET say, is passed over: the script's own error says what it misses.
		var remembered = file is null || unboxed is not null ? null : Remembered();
		var always = remembered?.Of(file!) ?? [];
		// In an elevated run, only while the script and its modules are what they were.
		var changed = files is not null && always.Count > 0 ? files.Approve(always, file!) : [];
		always = changed.Count > 0 ? [] : [.. always.Where(line => !ApprovedFiles.IsFile(line))];
		foreach (var name in always)
		{
			if (name == RememberedGrants.Shell)
				shell = true;
			else if (LibraryGrants.IsLine(name))
				libraries.AllowLine(name);
			else if (PackageGrants.IsLine(name))
				packages.AllowLine(name);
			else if (Grantable(name).Grant is { } grant)
				Apply(engine, [(name, grant)]);
		}

		if (shell)
			AddShell(engine);

		RunResult result;
		// Runs once, and again after each question for grants the user says yes to: a script that misses one does not
		// compile, so nothing of it has run by then. What it needs may show only once other grants are given.
		HashSet<string> asked = [];
	run:
		libraries.Clear();
		packages.Clear();
		try
		{
			using var interrupt = new Interrupt();
			fetcher.Cancellation = interrupt.Token;
			result = engine.Run(source, path, arguments, interrupt.Token);
		}
		catch (FetchStoppedException e)
		{
			return WriteStopped(e);
		}
		catch (Exception e)
		{
			var code = ProgramConsole.WriteError(e, path, e is UnapprovedModuleException ? NotApproved : null);
			// Code an interpret gave is compiled as it runs: what it needs is found then (RQ1009).
			if (e is ReqqException failed)
				WriteAllowHint(failed.MissingGrants, failed.MissingNamespaces, failed.Description.Contains(LibraryGrants.NotAllowed) ? FileNames(libraries.Missing) : []);
			return code;
		}

		if (ask && unboxed is null && !result.Ran && Granted())
			goto run;

		// The warnings of a script that ran were written before it did.
		if (!result.Ran)
			WriteAll(result.Diagnostics);
		// Said in the question, when there was one.
		if (!result.Ran && asked.Count == 0 && changed.Count > 0)
			Console.Error.WriteLine($"reqq: what was always allowed to the script does not count, as this changed since: {string.Join(", ", changed)}");
		if (!result.Ran && asked.Count == 0 && (string[])[.. libraries.Changed, .. packages.Changed] is { Length: > 0 } others)
			Console.Error.WriteLine($"reqq: {(libraries.Changed.Length > 0 ? "a library" : "a package")} that was always allowed changed since: {string.Join(", ", others)}");
		if (!result.Ran)
			WriteAllowHint(MissingTypes(), result.MissingNamespaces, FileNames(libraries.Missing).Concat(packages.MissingNames));
		// RQ0175 for 'shell' or 'capture', which the command has and was not asked for.
		if (!shell && result.Diagnostics.Any(NeedsShell))
			Console.Error.WriteLine($"reqq: to let the script run programs, run it with --address {ShellEnvironment.Name}");
		if (!result.Ran)
			return 1;

		return ProgramConsole.ExitCode(result.ExitValue);

		// The types the script misses. A name of one no 'use' asks for (RQ0133) may be a type of a library that is not loaded
		// yet, and the .NET type of that name a wrong guess: then none, until the library is.
		IReadOnlyList<Type> MissingTypes() =>
			(libraries.Missing.Length > 0 || packages.MissingNames.Any()) && result.Diagnostics.Any(d => d.Id == "RQ0133") ? [] : result.MissingGrants;

		// Whether the user was asked for what the script misses, and gave it. Not asked when a grant would not make the
		// script run, as it has other errors too; when there is no console to ask on and answer at; or when what it misses
		// was given already, which would ask for ever. Without a library, the names of its types are errors, which are no
		// such others: all the binder's, from RQ0100 on, may be.
		bool Granted()
		{
			var missing = libraries.Missing;
			var unloaded = packages.Missing;
			if (Console.IsInputRedirected || Console.IsErrorRedirected
				|| result.Diagnostics.Any(d => d.Severity == ScriptSeverity.Error && d.Id is not ("RQ0133" or "RQ0177") && !NeedsShell(d)
					&& !(missing.Length + unloaded.Length > 0 && (string.CompareOrdinal(d.Id, "RQ0100") >= 0 || d.Message.Contains(LibraryGrants.NotAllowed)))))
				return false;
			// As --allow takes them, without the quotes a shell needs.
			string[] names = [.. AllowNames(MissingTypes(), result.MissingNamespaces).Select(name => name.Trim('\'', '"'))];
			var needsShell = !shell && result.Diagnostics.Any(NeedsShell);
			string[] all = needsShell ? [.. names, RememberedGrants.Shell] : names;
			var before = asked.Count;
			asked.UnionWith(all);
			asked.UnionWith(missing);
			asked.UnionWith(packages.MissingNames);
			if (asked.Count == before)
				return false;

			var onlyOnce = file is null ? "the script has no path to remember it for"
				: remembered is null ? "there is nowhere to remember it"
				: files?.Paths.Any(path => !RememberedGrants.CanHold(path)) == true ? "a module has no path to remember it for"
				: missing.Any(path => !RememberedGrants.CanHold(path)) ? "a library has no path to remember it for"
				// What a library loads is not known before it runs, so there is no telling whether it is still the same.
				: files is not null && missing.Length > 0 ? "an elevated run asks for a library each time"
				// Any program of the user's can write to the folder they are in.
				: files is not null && unloaded.Length > 0 ? "an elevated run asks for a package each time"
				: null;
			DropTyped();
			var answer = GrantPrompt.Ask(Console.In, Console.Error, file ?? path, names, needsShell, onlyOnce, untilChanged: files is not null, [.. changed, .. libraries.Changed, .. packages.Changed], missing, unloaded);
			if (answer == GrantPrompt.Answer.No)
				return false;

			foreach (var name in names)
			{
				var (grant, refusal) = Grantable(name);
				if (grant is null || Apply(engine, [(name, grant)]) is not null)
				{
					Console.Error.WriteLine($"reqq: cannot grant '{name}'{(refusal is null ? "" : $": {refusal}")}");
					return false;
				}
			}

			if (needsShell)
			{
				shell = true;
				AddShell(engine);
			}

			// What was read before the question is what the answer is for: the script compiles again from now on.
			files?.Approve(strict: answer == GrantPrompt.Answer.Always || always.Count > 0);
			changed = [];
			var lines = libraries.AllowMissing();
			var packageLines = packages.AllowMissing();
			if (answer == GrantPrompt.Answer.Always)
			{
				always = [.. PackageGrants.Without(LibraryGrants.Without(always, lines), packageLines).Union(all), .. lines, .. packageLines];
				try
				{
					remembered!.Set(file!, [.. always, .. files?.Lines ?? []]);
				}
				catch (Exception e) when (e is IOException or UnauthorizedAccessException)
				{
					Console.Error.WriteLine($"reqq: the answer could not be remembered: {e.Message}");
				}
			}

			return true;
		}
	}

	/// <summary>
	/// <c>--build</c>: the script at <paramref name="script"/> as a program in <paramref name="folder"/> (docs/design/compiler.md), or in
	/// a folder <c>bin</c> beside it. It may do anything, as the program has no sandbox, and nothing is asked, as nothing of it runs here:
	/// its libraries too are only looked at. It is called <paramref name="name"/>, or as the script, and has the libraries of
	/// <paramref name="references"/>: files, and <c>@</c> with a file that lists some, as there can be more than a command line holds.
	/// The files that were read are listed in <paramref name="inputs"/>: only the script says which modules it requires, so a build tool can't know.
	/// Its packages are fetched, from a source that is not the user's own only when <paramref name="grants"/> allows that.
	/// </summary>
	static int Build(string script, string? folder, string? name, bool debug, List<string> references, string? inputs, PackageGrants grants)
	{
		try
		{
			string source;
			try
			{
				source = File.ReadAllText(script, Encoding.UTF8);
			}
			catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
			{
				return Fail(CannotRead, $"cannot read '{script}': {e.Message}");
			}

			List<string> files = [];
			foreach (var reference in references)
				try
				{
					if (reference.StartsWith('@'))
						files.AddRange(File.ReadLines(reference[1..], Encoding.UTF8).Where(line => !string.IsNullOrWhiteSpace(line)).Select(Path.GetFullPath));
					else
						files.Add(Path.GetFullPath(reference));
				}
				catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
				{
					return Fail(CannotRead, $"cannot read '{reference.TrimStart('@')}': {e.Message}");
				}

			// NuGet's list of a project's packages, which its build passes too: a package that only needs others has no library that would tell of it.
			string[] lists = [.. files.Where(file => Path.GetFileName(file).Equals(ProjectPackages.List, StringComparison.OrdinalIgnoreCase))]; // before they are taken out of it
			files.RemoveAll(lists.Contains);
			HashSet<string> resolved = new(StringComparer.OrdinalIgnoreCase);
			foreach (var list in lists)
				try
				{
					resolved.UnionWith(ProjectPackages.Read(list));
				}
				catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
				{
					return Fail(CannotRead, $"cannot read '{list}': {e.Message}");
				}

			var loader = new DocumentLibraries { References = files };
			List<ScriptLibrary> libraries = [];
			foreach (var file in files)
				try
				{
					libraries.Add(new(loader.Load(file)) { File = file });
				}
				catch (BadImageFormatException)
				{
					return Fail(CannotRead, $"cannot read '{file}': it is not a library of .NET code");
				}
				catch (FileLoadException)
				{
					return Fail(CannotRead, $"cannot read '{file}': another reference is a library of the same name");
				}
				catch (Exception e) when (e is IOException or UnauthorizedAccessException)
				{
					return Fail(CannotRead, $"cannot read '{file}': {e.Message}");
				}

			var read = new HashSet<string>([.. files, .. lists]) { Path.GetFullPath(script) };
			var modules = ModuleResolvers.Files(shares: true);
			using var interrupt = new Interrupt();
			var fetcher = new PackageFetcher(Path.GetDirectoryName(Path.GetFullPath(script)), StatePath("packages"))
			{
				Fetching = WriteFetching, AllowSources = sources => grants.AllowSources(sources, ask: null), Cancellation = interrupt.Token,
			};
			var engine = new ReqqEngine
			{
				// Only a project's build says what was read: its packages are the project's own, and the libraries of those are among the references.
				Packages = inputs is not null ? asked => ProjectPackages.Find(asked, files, resolved, loader.Load) : asked =>
				{
					var found = Packages(fetcher)(asked);
					// Apart from the script's other libraries, as when it runs.
					return found.Problems.Count > 0 ? found : new DocumentLibraries().Load(found);
				},
				Modules = (module, requiredBy) =>
				{
					var found = modules(module, requiredBy);
					if (found is not null)
						read.Add(Path.GetFullPath(found.Path));
					return found;
				},
				Libraries = LibraryResolvers.Files(shares: true, load: file =>
				{
					read.Add(file);
					return loader.Load(file);
				}),
			};
			engine.AllowEverything();
			AddShell(engine);
			var result = engine.Build(source, script, name ?? Path.GetFileNameWithoutExtension(script), debug, libraries);
			WriteAll(result.Diagnostics);
			if (!result.Built)
			{
				WriteAllowHint([], [], grants.MissingNames);
				return 1;
			}

			if (inputs is not null)
				File.WriteAllLines(inputs, read);
			Console.Out.WriteLine(result.WriteTo(folder ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(script))!, "bin")));
			return 0;
		}
		catch (FetchStoppedException e)
		{
			return WriteStopped(e);
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidOperationException)
		{
			return Fail(CannotBuild, $"the program can't be written: {e.Message}");
		}
	}

	/// <summary>
	/// <c>--fetch</c>: gets the packages that the script at <paramref name="script"/> requires, its modules' among them, and runs nothing. It allows nothing either: a run still asks about them. Only a source that is not the
	/// user's own is asked about here, when <paramref name="ask"/>, as what comes from it stays.
	/// </summary>
	static int Fetch(string script, PackageGrants grants, bool ask, bool unboxed)
	{
		string source;
		try
		{
			source = File.ReadAllText(script, Encoding.UTF8);
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
		{
			return Fail(CannotRead, $"cannot read '{script}': {e.Message}");
		}

		using var interrupt = new Interrupt();
		var fetcher = new PackageFetcher(Path.GetDirectoryName(Path.GetFullPath(script)), StatePath("packages"))
		{
			Fetching = WriteFetching, Cancellation = interrupt.Token,
			AllowSources = sources => unboxed || grants.AllowSources(sources, ask && !Console.IsInputRedirected && !Console.IsErrorRedirected ? others =>
			{
				DropTyped();
				return GrantPrompt.AskSources(Console.In, Console.Error, others);
			} : null),
		};
		ScriptPackages? found = null;
		// Looked at as a build does: nothing of a library runs.
		var engine = new ReqqEngine
		{
			Modules = ModuleResolvers.Files(shares: unboxed), Libraries = LibraryResolvers.Files(shares: unboxed, load: new DocumentLibraries().Load),
			Packages = asked => (found = Packages(fetcher)(asked)).Problems.Count > 0 ? found : new DocumentLibraries().Load(found),
		};
		engine.AllowEverything();
		try
		{
			// Of what else is wrong, only what may hide a package: a syntax error, a module that is not there. The rest a run says.
			ScriptDiagnostic[] wrong = [.. engine.Check(source, script).Diagnostics.Where(d => d.Severity == ScriptSeverity.Error && string.CompareOrdinal(d.Id, "RQ0100") < 0)];
			WriteAll(wrong);
			WriteAllowHint([], [], grants.MissingNames);
			if (found is { Problems.Count: 0 })
				Console.Out.WriteLine($"Fetched for {script}: {string.Join(", ", found.Packages.Select(package => $"{package.Id} {package.Version}"))}");
			else if (wrong.Length == 0)
				Console.Out.WriteLine($"{script} requires no packages.");
			return wrong.Length == 0 ? 0 : 1;
		}
		catch (FetchStoppedException e)
		{
			return WriteStopped(e);
		}
	}

	/// <summary>The resolver of <paramref name="fetcher"/>, whose stop by Ctrl+C is told from an error of a script's own.</summary>
	static PackageResolver Packages(PackageFetcher fetcher) => asked =>
	{
		try
		{
			return fetcher.Resolve(asked);
		}
		catch (OperationCanceledException)
		{
			throw new FetchStoppedException();
		}
	};

	/// <summary>Says that packages are fetched, which can take a while: a source that does not answer is given up on after some 20 seconds.</summary>
	static void WriteFetching(IReadOnlyList<RequiredPackage> packages) =>
		Console.Error.WriteLine($"reqq: getting {string.Join(", ", packages.Select(package => $"{package.Id} {package.Version}"))} from NuGet (Ctrl+C stops)");

	/// <summary>Says that Ctrl+C stopped a fetch, and gives the exit code of a script it stops.</summary>
	static int WriteStopped(FetchStoppedException e)
	{
		Console.Error.WriteLine($"reqq: {e.Message}");
		return 130;
	}

	/// <summary>
	/// The language server (language design §13, <i>Editors</i>) on standard input and output, until the editor ends it. It has
	/// no grants of the user's and asks for none: a script's <c>use</c>s count, for its check alone. Programs, which a script can't
	/// ask for with a <c>use</c>, count as allowed: it runs nothing.
	/// </summary>
	static int ServeLanguage()
	{
		using var output = Console.OpenStandardOutput();
		// Anything written in passing would garble what the editor reads.
		Console.SetOut(Console.Error);
		var engine = new ReqqEngine { Modules = ModuleResolvers.Files() };
		AddShell(engine);
		// A project's scripts, as Build has them: its program has no sandbox.
		var projects = new ReqqEngine();
		projects.AllowEverything();
		AddShell(projects);
		// What a run, or --fetch, found for the script. It fetches none itself.
		var kept = StatePath("packages") is not { } folder ? null
			: new KeptPackages(folder, (script, asked) => script.Length == 0 ? null : new PackageFetcher(Path.GetDirectoryName(script), folder).Find(asked));
		return new Server(engine, projects, Version(), Console.OpenStandardInput(), output) { Packages = kept }.Run();
	}

	/// <summary>Writes <paramref name="diagnostics"/> to standard error, a line each.</summary>
	static void WriteAll(IReadOnlyList<ScriptDiagnostic> diagnostics)
	{
		foreach (var diagnostic in diagnostics)
			Console.Error.WriteLine(diagnostic);
	}

	/// <summary>Gives <paramref name="engine"/>'s scripts <c>address shell</c> and <c>address capture</c>.</summary>
	static void AddShell(ReqqEngine engine)
	{
		engine.Address<Task<int>>(ShellEnvironment.Name, ShellEnvironment.Run);
		engine.Address<Task<(int code, string output)>>(ShellEnvironment.CaptureName, ShellEnvironment.Capture);
	}

	/// <summary>Whether <paramref name="diagnostic"/> is RQ0175 for <c>shell</c> or <c>capture</c>, which the command has and was not asked for.</summary>
	static bool NeedsShell(ScriptDiagnostic diagnostic) => diagnostic.Id == "RQ0175"
		&& (diagnostic.Message.Contains($"'{ShellEnvironment.Name}'") || diagnostic.Message.Contains($"'{ShellEnvironment.CaptureName}'"));

	/// <summary><c>--forget</c>: the script at <paramref name="script"/>, which need not exist any more, is asked about again.</summary>
	/// <remarks>In the answers of runs like this one, elevated or not; the line says which when it is.</remarks>
	static int Forget(string script)
	{
		try
		{
			var path = Path.GetFullPath(script);
			var where = Environment.IsPrivilegedProcess ? " in elevated runs" : "";
			Console.Out.WriteLine(Remembered()?.Forget(path) == true ? $"Forgot what was always allowed to {path}{where}." : $"Nothing was always allowed to {path}{where}.");
			return 0;
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
		{
			return Fail(CannotRead, $"cannot forget '{script}': {e.Message}");
		}
	}

	/// <summary>The user's footgun mode, null when there is nowhere to keep it.</summary>
	static FootgunMode? UsersFootgunMode() => StatePath("footgun-mode") is { } file ? new FootgunFile(file) : null;

	/// <summary>Which footgun mode this run has, and how to turn it off; null for none. An elevated run does not believe the user's.</summary>
	static string? FootgunModeReason() =>
		!Environment.IsPrivilegedProcess && UsersFootgunMode()?.IsOn == true ? "footgun mode is on; 'reqq --footgun-mode off' turns it off"
		: FootgunMode.Machine().IsOn ? "footgun mode is on for this machine; 'reqq --footgun-mode off', as an administrator, turns it off"
		: null;

	/// <summary>Says on standard error, in every run without one, that <paramref name="what"/> has no sandbox, and <paramref name="why"/>.</summary>
	static void WarnUnboxed(string what, string why) =>
		Console.Error.WriteLine($"reqq: warning: no sandbox: {what} can do anything {(Environment.IsPrivilegedProcess ? "an administrator" : "you")} can ({why})");

	/// <summary><c>--footgun-mode</c>: the machine's in an elevated run, the user's in any other.</summary>
	static int SetFootgunMode(bool on)
	{
		var elevated = Environment.IsPrivilegedProcess;
		try
		{
			if ((elevated ? FootgunMode.Machine() : UsersFootgunMode()) is not { } mode)
				return Fail(CannotSetMode, "there is nowhere to keep footgun mode for this user");
			mode.Set(on);
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			return Fail(CannotSetMode, $"footgun mode cannot be changed: {e.Message}");
		}

		Console.Out.WriteLine((on, elevated) switch
		{
			(true, true) => """
				Footgun mode is on for this machine: every script anyone runs from now on, by a double-click too, can do
				anything they can, and in an elevated run anything at all. No question is asked first.
				""",
			(true, false) => """
				Footgun mode is on: every script you run from now on, by a double-click too, can do anything you can.
				No question is asked first. Elevated runs keep the sandbox.
				""",
			(false, true) => "Footgun mode is off for this machine. Users may still have it on for themselves.",
			_ when FootgunMode.Machine().IsOn => "Footgun mode is off for you, but still on for this machine, which an administrator can turn off.",
			_ => "Footgun mode is off.",
		});
		return 0;
	}

	/// <summary>
	/// <c>--register</c> and <c>--unregister</c>, and the REPL's <c>#register</c> and <c>#unregister</c>: whether Windows runs
	/// <c>.reqq</c> files with this <c>reqq</c>. Asks which editor the menu's <c>Edit</c> opens, when there is a choice and a
	/// console to ask at.
	/// </summary>
	static int Register(bool register)
	{
		if (!OperatingSystem.IsWindows())
			return Fail(CannotRegister, "only Windows runs files by their extension: elsewhere, start a script with the line '#!/usr/bin/env reqq' and make it executable");
		// 'dotnet reqq.dll': the program is dotnet, which runs no script by itself.
		if (Environment.ProcessPath is not { } program || Path.GetFileNameWithoutExtension(program).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
			return Fail(CannotRegister, "Windows needs a program to run scripts with: run this with reqq.exe, not 'dotnet reqq.dll'");

		try
		{
			var registration = new Registration(Microsoft.Win32.Registry.CurrentUser, program);
			if (!register)
			{
				var found = registration.Unregister();
				if (found)
					Registration.Announce();
				Console.Out.WriteLine(found ? "Windows no longer runs .reqq files with reqq." : ".reqq files were not registered.");
				return 0;
			}

			// Not the program's folder: a dotnet tool's program is a small one in another folder than its libraries.
			var previewer = Registration.FindPreviewer(AppContext.BaseDirectory);
			registration.Register(ChooseEditor(Registration.Editors()), previewer);
			Registration.Announce();
			Console.Out.WriteLine($"Windows now runs .reqq files with {program}.");
			Console.Out.WriteLine("In a terminal you open from now on, a script runs by its name: 'tool x' runs tool.reqq.");
			Console.Out.WriteLine($"Explorer's preview pane shows them with {previewer.Name}.");
			if (Registration.ChosenInstead() is { } other)
				Console.Out.WriteLine($"""

					But {other} still opens them, as it was chosen for .reqq files, and only you can change that:
					right-click a .reqq file, then 'Open with', 'Choose another app', 'Reqq' and 'Always'.
					""");
			return 0;
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
		{
			return Fail(CannotRegister, $"the registry cannot be changed: {e.Message}");
		}
	}

	/// <summary>The editor the user picks of <paramref name="editors"/>; the first without a console to ask at, for Enter, and at the end of the input.</summary>
	[System.Runtime.Versioning.SupportedOSPlatform("windows")]
	static Registration.Editor ChooseEditor(IReadOnlyList<Registration.Editor> editors)
	{
		if (editors.Count == 1 || Console.IsInputRedirected || Console.IsErrorRedirected)
			return editors[0];
		Console.Error.WriteLine("Which editor should 'Edit' open, in the menu of a .reqq file?");
		for (var i = 0; i < editors.Count; i++)
			Console.Error.WriteLine($"  {i + 1}  {editors[i].Name}");
		while (true)
		{
			Console.Error.Write("Its number, or Enter for 1: ");
			var answer = Console.In.ReadLine()?.Trim();
			if (string.IsNullOrEmpty(answer))
				return editors[0];
			if (int.TryParse(answer, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= 1 && number <= editors.Count)
				return editors[number - 1];
		}
	}

	/// <summary>
	/// The answers this run believes and adds to: the administrators' when it is elevated, the user's otherwise; null when
	/// there is nowhere to keep them. Never the user's in an elevated run, not even to write (<c>sudo</c> may keep their
	/// folders): any program of theirs could have written an answer there, or laid a link to be written through.
	/// </summary>
	static RememberedGrants? Remembered() =>
		Environment.IsPrivilegedProcess ? RememberedGrants.Elevated()
		: StatePath("grants") is { } grants ? new GrantFile(grants)
		: null;

	/// <summary>
	/// The REPL (language design §13), when the command is given no script at a console. Its entries
	/// have the command line's grants, and run on the interpreter whatever <c>--tier</c> says, as every
	/// session's do. An entry's <c>exit</c> ends it with that value as the exit code; the end of the input
	/// ends it with 0. Its user may grant more types with <c>#allow</c>, as they could start it with
	/// more <c>--allow</c> options. The entries start with the <c>--trace</c> setting, pausing at the console with a
	/// <c>?</c>; trace lines go to standard error, dimmed at a console.
	/// </summary>
	static int Repl(List<(string Name, Action<ReqqEngine> Grant)> allowed, LibraryGrants libraries, PackageGrants packages, ScriptTrace trace, bool pauses, bool shell, string? unboxed)
	{
		var traceOutput = Console.IsErrorRedirected ? Console.Error : new ReplTraceWriter(Console.Error);
		// Fetched before '#allow', which runs nothing, so that the refusal can say what a package brings.
		ReplLoop? loop = null;
		var fetcher = new PackageFetcher(kept: StatePath("packages"))
		{
			Fetching = WriteFetching, Refuse = unboxed is null ? packages.Refuse : null, AllowSources = sources => unboxed is not null || packages.AllowSources(sources, ask: null),
		};
		// The code of an interpret may load modules of the folders its user has been in, the one the REPL started in first, and of no others: a script loaded in one
		// still finds its own after a '#cd'.
		var start = Directory.GetCurrentDirectory();
		var visited = new System.Collections.Concurrent.ConcurrentDictionary<string, ModuleResolver>();
		Func<string> folder = () =>
		{
			var now = Directory.GetCurrentDirectory();
			visited.GetOrAdd(now, now => ModuleResolvers.FilesWithin(now, start));
			return now;
		};
		folder();
		ModuleResolver interpretModules = (name, requiredBy) =>
		{
			ScriptModule? found = null;
			foreach (var within in visited.Values)
				if ((found = within(name, requiredBy)) is not { Refused: not null })
					break;
			return found;
		};
		Func<string, string?> changeFolder = path =>
		{
			try
			{
				Directory.SetCurrentDirectory(path);
				return null;
			}
			catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
			{
				return e.Message;
			}
		};
		// An entry's requires count from the folder the REPL started in, or the one its user went to, which the loop tells the session, as it has no file of its own.
		// An entry's 'parse pull' reads the console, as the REPL does: at a console only, so typed by its user.
		var engine = new ReqqEngine { Output = Console.Out, ErrorOutput = Console.Error, Input = new StandardInputReader(Console.In), Trace = trace, TracePauses = pauses, TraceOutput = traceOutput, Modules = ModuleResolvers.Files(shares: unboxed is not null),
			Packages = asked =>
			{
				fetcher.Cancellation = loop!.EntryCancellation;
				try
				{
					return fetcher.Resolve(asked);
				}
				catch (OperationCanceledException)
				{
					return new(PackageProblem.NotFound(asked[^1].Id, "fetching it was stopped"));
				}
			},
			InterpretModules = unboxed is not null ? null : interpretModules, AsyncErrorDropped = ProgramConsole.WriteDropped,
			Libraries = LibraryResolvers.Files(shares: unboxed is not null, refuse: unboxed is not null ? null : libraries.Refuse) };
		if (Apply(engine, allowed) is { } refused)
			return Fail(CannotGrant, refused);
		if (unboxed is not null)
			engine.AllowEverything();
		if (shell)
			AddShell(engine);
		var session = new ReqqSession(engine);
		// The banner and the prompts go to standard error, as Python's do: 'reqq > log' keeps only what the entries say.
		Console.Error.WriteLine($"reqq {Version()}, the Reqq REPL: '#help' lists its commands, 'exit' ends it.");
		if (unboxed is not null)
			WarnUnboxed("an entry", unboxed);

		Func<string, string?> allow = name =>
		{
			if (PackageGrants.IsName(name))
				return packages.Allow(name);
			if (LibraryGrants.IsName(name))
				return libraries.AllowFile(name);
			var (grant, refusal) = Grantable(name);
			return grant is null ? refusal : Apply(engine, [(name, grant)]);
		};
		// '#address shell' adds what '--address shell' would have, 'capture' included; the command offers no other environment.
		Func<string, string?> address = name =>
		{
			if (name != ShellEnvironment.Name)
				return $"No address environment '{name}': the reqq command offers '{ShellEnvironment.Name}', which adds '{ShellEnvironment.CaptureName}' too.";
			AddShell(engine);
			shell = true;
			return null;
		};
		// '!git status': what 'address shell' may run could be the shell itself, so the same yes is for both.
		Func<string, CancellationToken, int?> command = (line, cancellationToken) => shell ? ShellEnvironment.RunLine(line, cancellationToken).GetAwaiter().GetResult() : null;
		Action<bool> register = on => Register(on);
		string? types = null;
		ReplEditor? suggests = null;
		Action<IReadOnlyList<Type>, IReadOnlyList<string>> hint = (missing, namespaces) => types = $"#allow {string.Join(" ", AllowNames(missing, namespaces))}";
		Action<string> failed = errors =>
		{
			// The library first: a name may be one of its, and the .NET type of that name a wrong guess. Told by the errors, as an entry
			// before this one may have caught a refusal.
			if (errors.Contains(LibraryGrants.NotAllowed) && libraries.Missing is { Length: > 0 } missing)
				Console.Error.WriteLine($"reqq: if you trust it, type #allow {string.Join(" ", missing.Select(path => $"\"{GrantPrompt.Printable(path)}\""))} and then the entry again");
			else if (packages.MissingNames.Any())
			{
				if (packages.Missing.Length > 0)
					Console.Error.WriteLine("reqq: the entry asks:");
				foreach (var package in packages.Missing)
					GrantPrompt.WritePackage(Console.Error, package);
				Console.Error.WriteLine($"reqq: if you trust that, type #allow {string.Join(" ", packages.MissingNames)} and then the entry again");
			}
			else if (types is not null)
			{
				Console.Error.WriteLine($"reqq: to grant what the entry needs, type {types}");
				// Not a library or a package, whose code can do anything: that much is typed.
				suggests?.Suggest(types);
			}
			types = null;
			libraries.Clear();
			packages.Clear();
		};

		// The editor draws on standard output, so only at a console on both ends; otherwise plain lines. So too in a terminal that says
		// it has no lines or columns, as one does that a build or a container made and nobody looks at: the editor can't draw there, and fails.
		// Ctrl+C while an entry runs stops the entry (RQ1010), and the REPL reads the next one. A second
		// Ctrl+C, for an entry that waits in a .NET call and so never stops, ends reqq.
		object? value;
		if (Console.IsOutputRedirected || Console.WindowWidth == 0 || Console.WindowHeight == 0)
		{
			loop = new ReplLoop(session, Console.In, Console.Error, Console.Error) { Allow = allow, Address = address, Folder = folder, ChangeFolder = changeFolder, Shell = command, Register = register, MissingGrants = hint, Failed = failed };
			Console.CancelKeyPress += (_, e) => e.Cancel = loop.IsInCommand || loop.CancelEntry();
			value = loop.Run();
		}
		else
		{
			using var editor = new ReplEditor(session, StatePath("history"), settingsPath: StatePath("settings"));
			suggests = editor;
			loop = new ReplLoop(session, editor, Console.Error) { Links = !Console.IsErrorRedirected, Allow = allow, Address = address, Folder = folder, ChangeFolder = changeFolder, Shell = command, Register = register, MissingGrants = hint, Failed = failed };

			// Added after the editor's handler (see ReplEditor), so this one decides. Ending reqq gives the
			// console back as it was first. At the prompt Ctrl+C is a key press, so this never sees it there.
			Console.CancelKeyPress += (_, e) =>
			{
				// A command of a '!' got the key too, and does with it what it does.
				if (loop.IsInCommand || loop.CancelEntry())
				{
					e.Cancel = true;
					return;
				}

				editor.Dispose();
				e.Cancel = false;
			};
			value = loop.Run();
		}

		return session.Ended ? ProgramConsole.ExitCode(value) : 0;
	}

	/// <summary>The file or folder <paramref name="name"/> the command keeps for its user (<see cref="Store"/>); null for nothing kept.</summary>
	static string? StatePath(string name) => Store.PathOf(name);

	/// <summary>
	/// The line that tells the user which <c>--allow</c> options grant <paramref name="types"/>, <paramref name="namespaces"/> and
	/// <paramref name="others"/>, as the option names them; none for none of them.
	/// </summary>
	static void WriteAllowHint(IReadOnlyList<Type> types, IReadOnlyList<string> namespaces, IEnumerable<string> others)
	{
		string[] names = [.. AllowNames(types, namespaces), .. others];
		if (names.Length > 0)
			Console.Error.WriteLine($"reqq: to grant what the script needs, run it with {string.Join(" ", names.Select(n => $"--allow {n}"))}");
	}

	/// <summary>How <c>--allow</c> names the libraries at <paramref name="paths"/>.</summary>
	static IEnumerable<string> FileNames(string[] paths) => paths.Select(path => $"\"{GrantPrompt.Printable(path)}\"");

	/// <summary>How <c>--allow</c> and <c>#allow</c> name <paramref name="types"/>, then <paramref name="namespaces"/>.</summary>
	static IEnumerable<string> AllowNames(IReadOnlyList<Type> types, IReadOnlyList<string> namespaces) =>
		types.Select(AllowName).Concat(namespaces.Select(AllowNamespaceName));

	/// <summary>
	/// How <c>--allow</c> names namespace <paramref name="ns"/>: by itself when the core library has types in it, which a
	/// grant then finds, as reqq always loads it; otherwise with the name of a loaded assembly that has, in quotes,
	/// since an assembly that may not be loaded when the next run grants the namespace must be named.
	/// </summary>
	static string AllowNamespaceName(string ns)
	{
		if (Reqq.Runtime.AssemblyTypes.Find(typeof(object).Assembly, ns: ns).Any())
			return ns;
		foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
			if (!assembly.IsDynamic && !assembly.IsCollectible && Reqq.Runtime.AssemblyTypes.Find(assembly, ns: ns).Any())
				return $"\"{ns}, {assembly.GetName().Name}\"";
		return ns;
	}

	/// <summary>
	/// Applies the grants <c>--allow</c> named to <paramref name="engine"/>: null, or why one cannot be granted, which is
	/// found only now for a namespace, as the engine looks for its types.
	/// </summary>
	static string? Apply(ReqqEngine engine, List<(string Name, Action<ReqqEngine> Grant)> allowed)
	{
		foreach (var (name, grant) in allowed)
		{
			try
			{
				grant(engine);
			}
			catch (ArgumentException)
			{
				return $"no type or namespace '{name}'; one outside the core library needs its assembly's name after a comma: 'Acme.Tools, Acme'";
			}
		}

		return null;
	}

	/// <summary>
	/// How <c>--allow</c> names <paramref name="type"/>, as <see cref="Grantable"/> reads it: its full
	/// name, with its assembly's when the name alone does not find it. In double quotes when it holds a
	/// blank, which every shell reads, cmd.exe included; in single ones when it holds a backtick (<c>List`1</c>), which
	/// PowerShell and the POSIX shells would read in double quotes. (cmd.exe knows no single quotes, but a backtick alone needs none there.)
	/// </summary>
	static string AllowName(Type type)
	{
		var name = type.FullName ?? type.Name;
		if (Type.GetType(name, throwOnError: false) != type)
			name = $"{name}, {type.Assembly.GetName().Name}";
		if (type.IsNested)
			name = name.Replace('+', '.'); // as a script writes it, and the error above
		return name.Contains('`') ? $"'{name}'" : name.Contains(' ') ? $"\"{name}\"" : name;
	}

	/// <summary>
	/// The grant <c>--allow</c> names, or why it cannot be granted: a type, by its full name, assembly-qualified outside the
	/// core library; or else a namespace, with the assembly to look in after a comma (<c>Acme.Tools, Acme</c>), whose types
	/// are found when the grant is applied (<see cref="Apply"/>).
	/// </summary>
	static (Action<ReqqEngine>? Grant, string? Refusal) Grantable(string name)
	{
		Type? type;
		try
		{
			type = Type.GetType(name, throwOnError: false);
		}
		// throwOnError: false covers a type that is not there, not a name that cannot be used: a
		// malformed assembly name or version still throws (FileLoadException is an IOException).
		catch (Exception e) when (e is IOException or BadImageFormatException or TypeLoadException or ArgumentException)
		{
			return (null, $"no type or namespace '{name}': {e.Message}");
		}

		// A nested type as a 'use' writes it, 'System.Environment.SpecialFolder', which .NET calls 'System.Environment+SpecialFolder'.
		var end = name.IndexOf(',') is >= 0 and var at ? at : name.Length;
		var nested = name;
		for (var dot = name.AsSpan(0, end).LastIndexOf('.'); type is null && dot > 0; dot = name.AsSpan(0, dot).LastIndexOf('.'))
			type = Type.GetType(nested = $"{nested[..dot]}+{nested[(dot + 1)..]}", throwOnError: false);

		if (type is not null)
		{
			// What ReqqEngine.Allow refuses with an ArgumentException, refused here in the command's words.
			if (type.IsConstructedGenericType || type.IsGenericParameter || type.IsPointer || type.IsByRef || type.IsArray)
				return (null, $"'{name}' cannot be granted: grant a generic type by its definition (System.Collections.Generic.List`1), an array by its element type");
			return (engine => engine.Allow(type), null);
		}

		// Not a type: a namespace, in the loaded assemblies or in the one named.
		var comma = name.IndexOf(',');
		var ns = (comma < 0 ? name : name[..comma]).Trim();
		if (comma < 0)
			return (engine => engine.AllowNamespace(ns), null);
		Assembly assembly;
		try
		{
			assembly = Assembly.Load(name[(comma + 1)..].Trim());
		}
		catch (Exception e) when (e is IOException or BadImageFormatException or ArgumentException)
		{
			return (null, $"no type or namespace '{name}': {e.Message}");
		}

		return (engine => engine.AllowNamespace(ns, assembly), null);
	}

	static bool TryTier(string name, out ExecutionTier tier)
	{
		if (name.Equals("tiered", StringComparison.OrdinalIgnoreCase))
			tier = ExecutionTier.Tiered;
		else if (name.Equals("interpreter", StringComparison.OrdinalIgnoreCase))
			tier = ExecutionTier.Interpreter;
		else if (name.Equals("compiled", StringComparison.OrdinalIgnoreCase))
			tier = ExecutionTier.Compiled;
		else
		{
			tier = default;
			return false;
		}

		return true;
	}

	static string Version() =>
		typeof(Command).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "(unknown)";

	/// <summary>
	/// Reports a command line or a file the command cannot use, with its ID, as a compiler reports its command line's
	/// (<c>reqq: error RQ9005: …</c>): exit code 1. The IDs are RQ9000 and up, which the command shares with the REPL
	/// (language design §12): RQ9002 and RQ9003 are the errors <c>#allow</c> and <c>#load</c> report for the same reasons.
	/// </summary>
	static int Fail(string id, string message)
	{
		Console.Error.WriteLine($"reqq: error {id}: {message}");
		return 1;
	}

	/// <summary>An option written wrong: one there is not, a missing value, a value the option does not take.</summary>
	const string BadOption = "RQ9005";

	/// <summary>A type or namespace <c>--allow</c> cannot grant, as <c>#allow</c> cannot.</summary>
	const string CannotGrant = "RQ9002";

	/// <summary>A script that cannot be read, as <c>#load</c>'s.</summary>
	const string CannotRead = "RQ9003";

	/// <summary>A module an elevated run may not load, as it is not one of those the script was always allowed something with.</summary>
	const string NotApproved = "RQ9006";

	/// <summary><c>--register</c> or <c>--unregister</c> where it cannot work.</summary>
	const string CannotRegister = "RQ9007";

	/// <summary><c>--footgun-mode</c> where it cannot be kept.</summary>
	const string CannotSetMode = "RQ9008";

	/// <summary>A program whose files <c>--build</c> can't write.</summary>
	const string CannotBuild = "RQ9009";
}
