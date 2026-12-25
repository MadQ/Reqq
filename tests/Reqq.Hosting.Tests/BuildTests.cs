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
}
