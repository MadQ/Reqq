namespace Reqq.Hosting.Tests;

/// <summary>
/// <see cref="ReqqEngine.Build"/> as a host uses it, where that is more than <c>reqq --build</c> (docs/design/compiler.md): the
/// types it grants. What a program computes, and what it does as a process, the conformance suite and the command's tests say.
/// </summary>
public class BuildTests
{
	/// <summary>
	/// Deletes the folder of a program that ran: again for two seconds, as Windows may hold a file of it a moment longer than its process
	/// lives, and an error here would hide the test's own.
	/// </summary>
	internal static async Task Delete(string folder)
	{
		for (var tries = 20; ; tries--)
			try
			{
				Directory.Delete(folder, recursive: true);
				return;
			}
			catch (Exception e) when (tries > 0 && e is IOException or UnauthorizedAccessException)
			{
				await Task.Delay(100);
			}
	}

	/// <summary>
	/// A type the host grants, from a library of its own that no <c>requires library</c> names, is in the program's folder: that library,
	/// and those beside it that it needs. Without them the program would be written with no error, and fail as it starts.
	/// </summary>
	/// <remarks>
	/// <see cref="ReqqEngine"/> stands for a host's type: <c>Reqq.Hosting</c> is a library that no program has by itself, and it needs
	/// <c>Reqq.Semantics</c>, which the script's code does not refer to. The script that uses nothing of it has neither, so the first is no accident.
	/// </remarks>
	[Test]
	public async Task A_library_of_a_granted_type_is_copied_with_what_it_needs()
	{
		var engine = new ReqqEngine();
		engine.Allow(typeof(ReqqEngine));
		var folder = Directory.CreateTempSubdirectory("reqq-build-").FullName;
		try
		{
			string[] Files(string name, string source)
			{
				var result = engine.Build(source, "", name);
				return [.. Directory.GetFiles(Path.GetDirectoryName(result.WriteTo(Path.Combine(folder, name)))!).Select(file => Path.GetFileName(file))];
			}

			var with = Files("with", "use Reqq.Hosting.ReqqEngine\nsay ReqqEngine().AsyncCallLimit");
			await Assert.That(with).Contains("Reqq.Hosting.dll");
			await Assert.That(with).Contains("Reqq.Semantics.dll");
			await Assert.That(Files("without", "say 1")).IsEquivalentTo(["Reqq.Program.dll", "Reqq.Runtime.dll", "without.dll", "without.pdb", "without.runtimeconfig.json"]);
		}
		finally
		{
			await Delete(folder);
		}
	}

	/// <summary>
	/// What the engine grants and denies goes into the program for the values whose type only the run knows: a type the host denied is seen as its
	/// nearest granted base class there too, though everything else is allowed.
	/// </summary>
	/// <remarks>
	/// A <see cref="TimeSpan"/> is at hand by a date's <c>TimeOfDay</c>, with no name for it in the script. Seen as <see cref="ValueType"/>, it has no <c>Days</c>. Without the
	/// denial the program writes <c>0</c>, so the error is the denial's and not the program's own lack of the type. It runs as a process, where nothing
	/// of this engine is.
	/// </remarks>
	[Test]
	[Arguments(false, "0\n")]
	[Arguments(true, "error RQ1005")]
	public async Task A_denied_type_is_denied_to_a_dynamic_value_in_the_program(bool denied, string expected)
	{
		var engine = new ReqqEngine();
		engine.AllowEverything();
		if (denied)
			engine.Deny(typeof(TimeSpan));
		var folder = Directory.CreateTempSubdirectory("reqq-build-").FullName;
		try
		{
			var result = engine.Build("use System.DateTime\nt as dynamic = DateTime.Today.TimeOfDay\nsay t.Days", "", "main");
			await Assert.That(string.Join(" ", result.Diagnostics)).IsEqualTo("");
			using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("dotnet", [result.WriteTo(folder)])
			{
				RedirectStandardOutput = true,
				RedirectStandardError = true,
			})!;
			var error = process.StandardError.ReadToEndAsync();
			var output = await process.StandardOutput.ReadToEndAsync();
			await process.WaitForExitAsync();
			await Assert.That((output + await error).Replace("\r", "")).Contains(expected);
		}
		finally
		{
			await Delete(folder);
		}
	}

	/// <summary>
	/// What a script has of its host's, and a program can't have, is RQ0227 at its place, each once, in source order: an <c>address</c> environment and an
	/// exposed name.
	/// </summary>
	/// <remarks>The code of a script that traces is compiled twice, traced and not, so a problem in it could be told twice.</remarks>
	[Test]
	public async Task What_is_the_hosts_own_is_an_error_at_its_place()
	{
		var engine = new ReqqEngine();
		engine.Address("db", (FormattableString command) => { });
		engine.Expose("limit", 5);

		var result = engine.Build("trace all\naddress db \"go\"\nsay limit", "", "main");

		await Assert.That(result.Built).IsFalse();
		await Assert.That(string.Join(" ", result.Diagnostics.Select(d => $"{d.Id}@{d.Line}"))).IsEqualTo("RQ0227@2 RQ0227@3");
	}

	/// <summary>
	/// Interpreted code has in the program what the host granted the script, and no more: a namespace the host granted can be named in a <c>use</c>, a denied type
	/// is not there, and a library can't be loaded, as the engine had no resolver. An engine that grants little must not make programs whose code may do all.
	/// </summary>
	/// <remarks>
	/// It runs as a process, where nothing of this engine is. Each piece of code is tried in turn, and one that doesn't compile writes the IDs of its errors:
	/// RQ0133 for <c>Environment</c>, never granted, and for <c>Guid</c>, denied; RQ0053 for the library.
	/// </remarks>
	[Test]
	public async Task Interpreted_code_has_the_engines_grants_in_the_program()
	{
		var engine = new ReqqEngine();
		engine.AllowNamespace("System.IO");
		engine.Deny(typeof(Guid));
		var folder = Directory.CreateTempSubdirectory("reqq-build-").FullName;
		try
		{
			var result = engine.Build(""""
				codes = ["use System.IO; say File.Exists(\"none\")", "say Environment.MachineName", "say Guid.Empty", "requires library \"a.dll\""]
				do code over codes
					try
						interpret code
					catch e as ReqqException
						say e.Message
					end
				end
				"""", "", "main");
			await Assert.That(string.Join(" ", result.Diagnostics)).IsEqualTo("");
			var program = result.WriteTo(folder);
			using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("dotnet", [program]) { RedirectStandardOutput = true })!;
			var lines = (await process.StandardOutput.ReadToEndAsync()).Split('\n', StringSplitOptions.RemoveEmptyEntries);
			await process.WaitForExitAsync();

			await Assert.That(lines.Length).IsEqualTo(4);
			await Assert.That(lines[0].Trim()).IsEqualTo("False");
			await Assert.That(lines[1]).Contains("RQ0133: 'System.Environment'");
			await Assert.That(lines[2]).Contains("RQ0133: 'System.Guid'");
			await Assert.That(lines[3]).Contains("RQ0053");
		}
		finally
		{
			await Delete(folder);
		}
	}

	/// <summary>
	/// A type the host denied stays denied when its library is not beside the program: interpreted code can't require that library's file, though everything else is
	/// allowed. The program can't tell which type of the file was denied, so it would otherwise give the code what the host took away.
	/// </summary>
	/// <remarks>
	/// The library is made here, with one empty type, and the script doesn't mention it, so building copies nothing of it. Without the denial the same code makes
	/// an object of the type, so the refusal is the denial's, not a file that was not found.
	/// </remarks>
	[Test]
	[Arguments(false, "made")]
	[Arguments(true, "RQ0055")]
	public async Task Code_cannot_bring_back_a_denied_type_with_its_library(bool denied, string expected)
	{
		var folder = Directory.CreateTempSubdirectory("reqq-build-").FullName;
		try
		{
			var file = Path.Combine(folder, "Apart.dll");
			var assembly = new System.Reflection.Emit.PersistedAssemblyBuilder(new System.Reflection.AssemblyName("Apart, Version=1.0.0.0"), typeof(object).Assembly);
			assembly.DefineDynamicModule("Apart").DefineType("Apart.Thing", System.Reflection.TypeAttributes.Public).CreateType();
			assembly.Save(file);

			var engine = new ReqqEngine { Libraries = LibraryResolvers.Files(folder) };
			engine.AllowEverything();
			if (denied)
				engine.Deny(System.Reflection.Assembly.Load(File.ReadAllBytes(file)).GetType("Apart.Thing")!);
			var result = engine.Build(""""
				try
					interpret "requires library \"../Apart.dll\"; use Apart.Thing; t = Thing(); say \"made\""
				catch e as ReqqException
					say e.Message
				end
				"""", "", "main");
			await Assert.That(string.Join(" ", result.Diagnostics)).IsEqualTo("");
			using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("dotnet", [result.WriteTo(Path.Combine(folder, "out"))]) { RedirectStandardOutput = true })!;
			var output = await process.StandardOutput.ReadToEndAsync();
			await process.WaitForExitAsync();

			await Assert.That(output).Contains(expected);
		}
		finally
		{
			await Delete(folder);
		}
	}

	/// <summary>
	/// Two required libraries in folders of their own that each have a third beside them are built when it is one version, and are RQ0227
	/// when it is two, as the program's folder has room for one: it would otherwise be written with either, and fail as it runs.
	/// Two releases with one version, as packages often have, differ in their file version: the newer is copied, whichever comes first.
	/// </summary>
	/// <remarks>
	/// The libraries are made here, empty but for a type and the reference to <c>Third</c>, as no two built ones differ in a version. The script
	/// names a type of each, by which it needs them. Each <c>Third</c> needs a <c>Fourth</c> of its release's version, so one left over from the older
	/// release would be a clash. 1.10 is newer than 1.3 as a version, and older as a text.
	/// </remarks>
	[Test]
	[Arguments("1.0.0.0", "1.3", "1.3", "")]
	[Arguments("1.0.0.0", "1.3", "1.10", "")]
	[Arguments("1.0.0.0", "1.10", "1.3", "")]
	[Arguments("1.0.0.0", "1.10.0-beta", "1.3.0", "")]
	[Arguments("2.0.0.0", "1.3", "1.3", "RQ0227")]
	public async Task Two_versions_of_a_library_cannot_be_in_one_program(string second, string firstRelease, string secondRelease, string expected)
	{
		var folder = Directory.CreateTempSubdirectory("reqq-build-").FullName;
		try
		{
			foreach (var (name, version, release) in new[] { ("First", "1.0.0.0", firstRelease), ("Second", second, secondRelease) })
			{
				var own = Directory.CreateDirectory(Path.Combine(folder, name)).FullName;
				var third = Save(own, "Third", version, release, Save(own, "Fourth", release.Split('-')[0], "1.0", typeof(object)));
				Save(own, name, "1.0.0.0", "1.0", third);
			}

			var engine = new ReqqEngine { Libraries = LibraryResolvers.Files(folder, load: path => System.Reflection.Assembly.Load(File.ReadAllBytes(path))) };
			var result = engine.Build("requires library \"First/First.dll\"\nrequires library \"Second/Second.dll\"\nuse First.FirstType, Second.SecondType\na = FirstType()\nb = SecondType()", "", "main");

			await Assert.That(string.Join(" ", result.Diagnostics)).Contains(expected);
			await Assert.That(result.Built).IsEqualTo(expected == "");
			if (!result.Built)
				return;
			var copied = System.Reflection.Assembly.Load(File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(result.WriteTo(Path.Combine(folder, "out")))!, "Third.dll")));
			await Assert.That(copied.GetCustomAttributesData()[0].ConstructorArguments[0].Value).IsEqualTo(firstRelease.StartsWith("1.10", StringComparison.Ordinal) ? firstRelease : secondRelease);
		}
		finally
		{
			await Delete(folder);
		}

		static Type Save(string folder, string name, string version, string release, Type parent)
		{
			var assembly = new System.Reflection.Emit.PersistedAssemblyBuilder(new System.Reflection.AssemblyName($"{name}, Version={version}"), typeof(object).Assembly);
			assembly.SetCustomAttribute(new(typeof(System.Reflection.AssemblyFileVersionAttribute).GetConstructor([typeof(string)])!, [release]));
			var type = assembly.DefineDynamicModule(name).DefineType($"{name}.{name}Type", System.Reflection.TypeAttributes.Public);
			type.DefineField("Other", parent, System.Reflection.FieldAttributes.Private);
			type.CreateType();
			assembly.Save(Path.Combine(folder, name + ".dll"));
			return type;
		}
	}
}
