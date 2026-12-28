using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;

namespace Reqq.Hosting.Tests;

/// <summary>
/// The PDB of a built program (docs/design/compiler.md, <i>Debug information</i>): where a debugger can stop, and what it calls the variables. No debugger runs
/// here: these tests read what one reads. The conformance suite checks the places of every program it builds, and these which clause has which.
/// </summary>
public class DebugInformationTests
{
	/// <summary>
	/// Builds <paramref name="source"/> as the file <paramref name="path"/>, and gives <paramref name="read"/> the program's metadata and its PDB's.
	/// </summary>
	static T Read<T>(string source, string path, Func<MetadataReader, MetadataReader, T> read, bool debug = false)
	{
		var folder = Directory.CreateTempSubdirectory("reqq-debug-").FullName;
		try
		{
			var engine = new ReqqEngine();
			engine.AllowEverything();
			var result = engine.Build(source, path, "main", debug);
			if (!result.Built)
				throw new InvalidOperationException(string.Join("\n", result.Diagnostics));
			var program = result.WriteTo(folder);
			using var pe = new PEReader(File.OpenRead(program));
			using var pdb = MetadataReaderProvider.FromPortablePdbStream(File.OpenRead(Path.ChangeExtension(program, ".pdb")));
			return read(pe.GetMetadataReader(), pdb.GetMetadataReader());
		}
		finally
		{
			Directory.Delete(folder, recursive: true);
		}
	}

	/// <summary>
	/// Each method of <paramref name="source"/>'s program that has points, a line for each: its name, and what <paramref name="describe"/> says of it.
	/// </summary>
	static string Methods(string source, Func<MetadataReader, MethodDefinitionHandle, IEnumerable<string>> describe) => Read(source, "main.reqq", (metadata, pdb) =>
		string.Join("\n", metadata.MethodDefinitions
			.Where(method => !pdb.GetMethodDebugInformation(method).SequencePointsBlob.IsNil)
			.Select(method => $"{metadata.GetString(metadata.GetMethodDefinition(method).Name)}: {string.Join(" | ", describe(pdb, method))}")));

	/// <summary>
	/// A <c>change</c> is several statements of the binder's: the value is read into a hidden variable, and a <c>select</c> tests it. A debugger is to
	/// see the clause: first the whole of a short one, or the first line of a block, then each test and each assignment where the script has them,
	/// and nothing between, as the hidden variable is none of its business.
	/// </summary>
	[Test]
	public async Task A_change_has_a_point_for_itself_and_for_each_test_and_value() =>
		await Assert.That(Points("""
			n = 6
			change n when 6 to 7
			change n
				when > 8 to 2
				otherwise 9
			end
			say n
			""")).IsEqualTo("""
			Run: - | 1 n = 6 | 2 change n when 6 to 7 | 2 6 | 2 when 6 to 7 | - | 3 change n | 4 > 8 | 4 when > 8 to 2 | 5 otherwise 9 | - | 7 say n | -
			""");

	/// <summary>
	/// A <c>select</c> that tests a value is a stop, where the value is read, and so are its tests and clauses, as those of any <c>select</c>. One
	/// that is a value is part of its clause's stop: the runtime takes a stop only where nothing is on the evaluation stack, which within an
	/// expression it seldom is.
	/// </summary>
	[Test]
	public async Task A_select_of_a_value_has_points_and_one_that_is_a_value_is_in_its_clauses() =>
		await Assert.That(Points("""
			n = 6
			select n
				when 6 then nop
				otherwise say 1
			end
			say select n when 6 to 7; end
			""")).IsEqualTo("""
			Run: - | 1 n = 6 | 2 select n | 3 6 | 4 say 1 | - | 6 say select n when 6 to 7; end | -
			""");

	/// <summary>
	/// The points of <paramref name="source"/>'s methods, each the line and the text it covers. Code that is no clause's, which a debugger steps over, is a
	/// <c>-</c>, however many points in a row say so.
	/// </summary>
	static string Points(string source)
	{
		var lines = source.Split('\n');
		return Methods(source, (pdb, method) =>
		{
			var parts = new List<string>();
			foreach (var point in pdb.GetMethodDebugInformation(method).GetSequencePoints())
			{
				var part = point.IsHidden ? "-"
					: point.EndLine == point.StartLine ? $"{point.StartLine} {lines[point.StartLine - 1][(point.StartColumn - 1)..(point.EndColumn - 1)]}"
					: $"{point.StartLine} {lines[point.StartLine - 1][(point.StartColumn - 1)..]}..{point.EndLine}";
				if (part != "-" || parts is not [.., "-"])
					parts.Add(part);
			}

			return parts;
		});
	}

	/// <summary>
	/// A debugger can stop at each clause, and at a block's header without its body: marked whole, the block would be highlighted to its <c>end</c>. The
	/// ends of blocks, and what the binder and the compiler add, are nobody's clause: the disposing of a <c>do using</c>, say, would else be shown as its header, run again.
	/// </summary>
	/// <remarks>
	/// A loop has its header twice, with the same place: once for what runs before the first pass, and once for each pass, which is what makes a breakpoint on
	/// the line stop at every pass. The two <c>when</c>s of the <c>select</c> have a point each though they are of one clause, as only the first that holds runs its
	/// instruction. A lambda is the clause it stands in, and its body has points of its own, in its own method.
	/// </remarks>
	[Test]
	public async Task Each_clause_has_a_point_and_a_block_its_header()
	{
		await Assert.That(Points("""
			procedure twice(n as int) as int
				return n * 2
			end
			total = 0
			do i = 1 to 3
				if i = 2 then
					iterate
				else total += twice(i)
			end
			do while total > 5
				total -= 1
			end until total = 6
			do x over [1, 2]
				nop
			end
			select
				when total = 1 then say 1
				when total = 5 then say 5
				otherwise
					say 0
			end
			try
				raise InvalidOperationException("no")
			catch e when total > 1
				say e.Message
			finally
				say "done"
			end
			do using s = System.IO.StringReader("a")
				say s.ReadLine()
			end
			(a, b) = (1, 2)
			parse value "x y" with p q
			f = lam (z as int) to z + a
			g = lam (z as int) do
				say z
			end
			g(1)
			""")).IsEqualTo("""
			twice: - | 2 return n * 2 | -
			Run: - | 4 total = 0 | 5 do i = 1 to 3 | 5 do i = 1 to 3 | 6 if i = 2 | 7 iterate | 8 total += twice(i) | - | 10 do while total > 5 | 10 do while total > 5 | 11 total -= 1 | 12 total = 6 | - | 13 do x over [1, 2] | 13 do x over [1, 2] | - | 16 select | 17 total = 1 | 17 say 1 | 18 total = 5 | 18 say 5 | 20 say 0 | - | 23 raise InvalidOperationException("no") | - | 24 e | 24 total > 1 | - | 25 say e.Message | - | 27 say "done" | - | 29 using s = System.IO.StringReader("a") | 30 say s.ReadLine() | - | 32 (a, b) = (1, 2) | 33 parse value "x y" with p q | 34 f = lam (z as int) to z + a | 35 g = lam (z as int) do..37 | 38 g(1) | -
			<lambda>0: - | 34 z + a | -
			<lambda>1: - | 36 say z | -
			""");
	}

	/// <summary>
	/// An <c>async procedure</c>'s code after an <c>await</c> runs in a method of its own, and has its points there too, in the same order: what brings the variables back and
	/// jumps to where the procedure left off is hidden.
	/// </summary>
	[Test]
	public async Task The_steps_of_an_async_procedure_have_its_points()
	{
		await Assert.That(Points("""
			async procedure slow(n as int) as int
				try
					await System.Threading.Tasks.Task.Delay(1)
				finally
					say "f"
				end
				return n
			end
			say await slow(3)
			""")).IsEqualTo("""
			slow: - | 3 await System.Threading.Tasks.Task.Delay(1) | - | 5 say "f" | - | 7 return n | -
			Run: - | 9 say await slow(3) | -
			<async>0'step: - | 3 await System.Threading.Tasks.Task.Delay(1) | - | 5 say "f" | - | 7 return n | -
			""");
	}

	/// <summary>
	/// A local has its variable's name, one that a lambda shares too, and what the compiler keeps for itself has none, so it is not among the variables a debugger shows.
	/// </summary>
	/// <remarks>
	/// The walk over the array keeps the array and an index of its own. <c>seen</c> is a global a procedure uses, so it is a field of the script's object, not a local; parameters
	/// are named in the program itself.
	/// </remarks>
	[Test]
	public async Task Locals_have_the_names_of_their_variables()
	{
		await Assert.That(Methods("""
			procedure walk(n as int) expose seen
				kept = n
				f = lam (z as int) to z + kept
				do x over [1, 2]
					seen += f(x)
				end
			end
			seen = 0
			other = 1
			walk(other)
			""", (pdb, method) => pdb.GetLocalScopes(method)
				.SelectMany(scope => pdb.GetLocalScope(scope).GetLocalVariables())
				.Select(local => pdb.GetString(pdb.GetLocalVariable(local).Name)))).IsEqualTo("""
			walk: kept | f | x
			Run: other
			<lambda>0: 
			""");
	}

	/// <summary>
	/// The PDB names the script's file by its full path, so that a debugger opens it, with the hash of the file's bytes, by which it tells that the file has changed
	/// since. A text that is not the file's has its own hash, so that a debugger does not take the file for it.
	/// </summary>
	/// <remarks>
	/// The file starts with a BOM, which the text a host reads from it does not have: the hash of the text would be another one, and the debugger would refuse every breakpoint
	/// in a file that has not changed. The path given has a <c>.</c> in it, which the full one has not.
	/// </remarks>
	[Test]
	[Arguments("say 1", true)]
	[Arguments("say 2", false)]
	public async Task The_document_is_the_scripts_file(string source, bool same)
	{
		var folder = Directory.CreateTempSubdirectory("reqq-debug-").FullName;
		try
		{
			var file = Path.Combine(folder, "main.reqq");
			File.WriteAllText(file, "say 1", new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

			var (name, hash) = Read(source, Path.Combine(folder, ".", "main.reqq"), (_, pdb) =>
			{
				var document = pdb.GetDocument(pdb.Documents.Single());
				return (pdb.GetString(document.Name), Convert.ToHexString(pdb.GetBlobBytes(document.Hash)));
			});

			await Assert.That(name).IsEqualTo(file);
			await Assert.That(hash).IsEqualTo(Convert.ToHexString(SHA256.HashData(same ? File.ReadAllBytes(file) : Encoding.UTF8.GetBytes(source))));
		}
		finally
		{
			Directory.Delete(folder, recursive: true);
		}
	}

	/// <summary>
	/// Only a program built for a debugger tells .NET not to optimize its code (256, with 1 for tracking): another one runs at full speed. Both have the 2 that
	/// tells the JIT not to look for the PDB.
	/// </summary>
	[Test]
	[Arguments(false, 2)]
	[Arguments(true, 256 + 2 + 1)]
	public async Task Only_a_debug_build_is_not_optimized(bool debug, int modes)
	{
		var found = Read("say 1", "main.reqq", (metadata, _) => metadata.GetAssemblyDefinition().GetCustomAttributes()
			.Select(handle => metadata.GetCustomAttribute(handle))
			.Where(attribute => metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)metadata.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent).Name) == "DebuggableAttribute")
			.Select(attribute => metadata.GetBlobReader(attribute.Value))
			.Select(value => { value.ReadUInt16(); return value.ReadInt32(); }).Single(), debug);

		await Assert.That(found).IsEqualTo(modes);
	}

	/// <summary>
	/// With <see cref="ReqqEngine.Debug"/>, a script that is run gets what a program built for a debugger has: its code is not optimized, and .NET knows its lines,
	/// those of a module too, though nothing is written to disk. An engine that has run the script without it compiles it again, and the other way around.
	/// </summary>
	/// <remarks>
	/// The script fails, and the exception's own frames say which method, file and line each call was at, and which assembly the code is in. Both tiers' names are
	/// given as <see cref="ReqqEngine.Tier"/>, as the property counts whatever that says. The module's path is made up: no file is needed for its lines.
	/// </remarks>
	[Test]
	[Arguments(ExecutionTier.Interpreter)]
	[Arguments(ExecutionTier.Compiled)]
	public async Task A_script_run_for_a_debugger_has_its_lines(ExecutionTier tier)
	{
		var engine = new ReqqEngine { Tier = tier, Modules = (name, _) => name == "main.reqq" ? null : new ScriptModule("numbers.reqq", "procedure number(text as string) as int\n\tsay text\n\treturn int.Parse(text)\nend"), Output = TextWriter.Null };

		await Assert.That(Frames()).IsEqualTo("");
		engine.Debug = true;
		await Assert.That(Frames()).IsEqualTo("number numbers.reqq:3, Run main.reqq:2");
		engine.Debug = false;
		await Assert.That(Frames()).IsEqualTo("");

		string Frames()
		{
			try
			{
				return "no error: " + string.Join(", ", engine.Run("requires \"numbers.reqq\"\nx = number(\"no\")", "main.reqq").Diagnostics);
			}
			catch (FormatException error)
			{
				return string.Join(", ", new System.Diagnostics.StackTrace(error, fNeedFileInfo: true).GetFrames()
					.Where(frame => frame.GetMethod()!.Module.Assembly.GetCustomAttributes(typeof(System.Diagnostics.DebuggableAttribute), false)
						.Any(attribute => ((System.Diagnostics.DebuggableAttribute)attribute).IsJITOptimizerDisabled) && frame.GetMethod()!.DeclaringType!.Name == "ReqqScript")
					.Select(frame => $"{frame.GetMethod()!.Name} {Path.GetFileName(frame.GetFileName())}:{frame.GetFileLineNumber()}"));
			}
		}
	}

	/// <summary>
	/// .NET finds the PDB beside the program and believes it is the program's: the stack trace of an exception names the script's lines, an <c>if</c>'s that called and
	/// the procedure's that failed, which is in a module, with its file.
	/// </summary>
	/// <remarks>It runs as a process of its own, since only there .NET looks for the file itself. The error is in the last line of a procedure that has two, so the first line is no accident.</remarks>
	[Test]
	public async Task A_stack_trace_of_the_program_names_the_scripts_lines()
	{
		var folder = Directory.CreateTempSubdirectory("reqq-debug-").FullName;
		try
		{
			File.WriteAllText(Path.Combine(folder, "numbers.reqq"), """
				procedure number(text as string) as int
					trimmed = text.Trim()
					return int.Parse(trimmed)
				end
				""");
			var engine = new ReqqEngine { Modules = ModuleResolvers.Files(folder) };
			engine.AllowEverything();
			var result = engine.Build("""
				requires "numbers.reqq"
				try
					if number("no") > 1 then
						say 1
				catch e
					say e.StackTrace
				end
				""", "main.reqq", "main");
			using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("dotnet", [result.WriteTo(folder)]) { RedirectStandardOutput = true })!;
			var output = await process.StandardOutput.ReadToEndAsync();
			await process.WaitForExitAsync();

			await Assert.That(output).Contains("numbers.reqq:line 3");
			await Assert.That(output).Contains("main.reqq:line 3");
		}
		finally
		{
			await BuildTests.Delete(folder);
		}
	}
}
