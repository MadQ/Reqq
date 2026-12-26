using System.Globalization;
using System.Reflection;
using System.Reflection.Metadata;
using System.Runtime.Loader;
using System.Text.RegularExpressions;
using Reqq.Hosting;
using Reqq.Programs;
using Reqq.Runtime;

namespace Reqq.Conformance;

/// <summary>
/// The fourth way to run a conformance case: built into a program (<see cref="ReqqEngine.Build"/>), written to a folder, loaded from
/// its file there, and run by its own entry's <see cref="BuiltScript"/>, which must do what the tiers do.
/// </summary>
/// <remarks>
/// It runs in this process, with writers and a culture of the case's in place of the console's: a process for each of some 400
/// cases would take minutes. What only a process has (the exit code, standard error, the .NET it starts on, the
/// folder's copy of Reqq) is tested by the command's tests, on a few.
/// </remarks>
static partial class BuiltPrograms
{
	/// <summary>Builds <paramref name="source"/> on the engine its lines ask for, and writes nothing: the diagnostics, and whether there is a program.</summary>
	public static BuildResult Build(string source, string path) =>
		ConformanceRunner.Engine(source, ExecutionTier.Compiled, configure: null, out _, out _).Build(source, path, "case");

	/// <summary>
	/// Builds and runs <paramref name="source"/>, on the engine its lines ask for: what it gave, as <see cref="ConformanceRunner.Run"/>
	/// says it. Null when it can't be built (RQ0227), or asks where its own file is, which is another one here,
	/// or interprets code that needs what only the run can tell it needs, and that a program lacks: an environment of the host's, or files beside it.
	/// </summary>
	public static Outcome? Run(string source, string path)
	{
		if (OwnFile().IsMatch(source) || CodeWithNeeds().IsMatch(source))
			return null;
		var engine = ConformanceRunner.Engine(source, ExecutionTier.Compiled, configure: null, out var output, out var cancel);
		var result = engine.Build(source, path, "case");
		if (result.Diagnostics.Any(d => d.Id == "RQ0227"))
			return null;
		var diagnostics = string.Join(" ", result.Diagnostics.Select(d => d.Id));
		if (!result.Built)
			return new("", diagnostics, false, null);

		var folder = Directory.CreateTempSubdirectory("reqq-built-");
		var context = new ProgramContext(folder.FullName);
		try
		{
			// The entry's own method, which its Main calls too: what it makes knows the script's places, files, culture and environments.
			var program = result.WriteTo(folder.FullName);
			CheckPoints(source, Path.ChangeExtension(program, ".pdb"));
			var script = (BuiltScript)context.LoadBytes(program).GetType("<Program>", throwOnError: true)!
				.GetMethod("Script")!.Invoke(null, null)!;
			try
			{
				var exit = ReqqValue.Null;
				var threads = engine.ScriptThreads ? ScriptThreads.ForAsyncCallsWith(engine.AsyncCallLimit) : null;
				void Start() => exit = script.Run(ConformanceRunner.Arguments(source), output, engine.ErrorOutput, engine.Input, CultureInfo.InvariantCulture, output, threads, null, cancel.Token);
				if (engine.ScriptThreads)
					ScriptThreads.Run(Start);
				else
					Start();
				ConformanceRunner.WriteExit(output, exit.ToObject());
				return new(output.ToString(), diagnostics, false, null);
			}
			catch (Exception e)
			{
				var place = ConformanceRunner.WriteFailure(output, e);
				return new(output.ToString(), "", true, place);
			}
		}
		finally
		{
			context.Unload();
			folder.Delete(recursive: true);
		}
	}

	/// <summary>
	/// Throws when the PDB <paramref name="file"/> has a point that a debugger could not show, or would show at the wrong place: outside the text of <paramref name="source"/>, or
	/// one that starts or ends in the space between two clauses. A method starts with hidden code, so a step into it goes on to its first clause.
	/// </summary>
	/// <remarks>Of a program with modules it checks only that each method is of one file, as their texts are not at hand. Which clause has which point, <c>Reqq.Hosting.Tests</c> says, on a few programs.</remarks>
	static void CheckPoints(string source, string file)
	{
		using var provider = MetadataReaderProvider.FromPortablePdbStream(File.OpenRead(file));
		var pdb = provider.GetMetadataReader();
		// No debugger finds a method whose points are in two files. Its document is then not in the method's row.
		if (pdb.MethodDebugInformation.Select(pdb.GetMethodDebugInformation).Any(method => !method.SequencePointsBlob.IsNil && method.Document.IsNil))
			throw new InvalidDataException("A method has points in two files.");
		if (pdb.Documents.Count > 1)
			return;
		var lines = source.Split('\n');
		foreach (var handle in pdb.MethodDebugInformation)
		{
			var method = pdb.GetMethodDebugInformation(handle);
			if (method.SequencePointsBlob.IsNil)
				continue;
			var first = true;
			foreach (var point in method.GetSequencePoints())
			{
				if (first && (point.Offset != 0 || !point.IsHidden))
					throw new InvalidDataException($"A method's first point is at line {point.StartLine}, and not hidden.");
				first = false;
				if (!point.IsHidden && (point.EndLine > lines.Length || !Holds(point.StartLine, point.StartColumn - 1) || !Holds(point.EndLine, point.EndColumn - 2)))
					throw new InvalidDataException($"The point ({point.StartLine},{point.StartColumn})-({point.EndLine},{point.EndColumn}) is not the place of a clause.");
			}
		}

		bool Holds(int line, int index) => index >= 0 && index < lines[line - 1].Length && !char.IsWhiteSpace(lines[line - 1][index]);
	}

	[GeneratedRegex(@"\bscript\.(path|folder)\b")]
	private static partial Regex OwnFile();

	/// <summary>A string that starts with such a clause: the code of an <c>interpret</c>.</summary>
	[GeneratedRegex("\"(requires|address)\\b")]
	private static partial Regex CodeWithNeeds();

	/// <summary>Loads a program and its libraries from its folder, as its process would, but for Reqq's own, which are this process's.</summary>
	sealed class ProgramContext(string folder) : AssemblyLoadContext(isCollectible: true)
	{
		protected override Assembly? Load(AssemblyName name) =>
			name.Name is { } library && !library.StartsWith("Reqq.", StringComparison.Ordinal) && Path.Combine(folder, library + ".dll") is var file && File.Exists(file)
				? LoadBytes(file) : null;

		/// <summary>The bytes of the file, not the file: loaded by its path, each new DLL waits for the system's virus scanner, and can't be deleted after.</summary>
		public Assembly LoadBytes(string file) => LoadFromStream(new MemoryStream(File.ReadAllBytes(file)));
	}
}
