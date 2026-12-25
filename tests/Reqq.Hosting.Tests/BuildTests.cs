namespace Reqq.Hosting.Tests;

/// <summary>
/// <see cref="ReqqEngine.Build"/> as a host uses it, where that is more than <c>reqq --build</c> (docs/design/compiler.md): the
/// types it grants. What a program computes, and what it does as a process, the conformance suite and the command's tests say.
/// </summary>
public class BuildTests
{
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
			await Assert.That(Files("without", "say 1")).IsEquivalentTo(["Reqq.Program.dll", "Reqq.Runtime.dll", "without.dll", "without.runtimeconfig.json"]);
		}
		finally
		{
			Directory.Delete(folder, recursive: true);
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
			Directory.Delete(folder, recursive: true);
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
			Directory.Delete(folder, recursive: true);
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
