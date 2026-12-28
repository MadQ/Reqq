using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;
using Reqq.Semantics.Symbols;

namespace Reqq.Semantics.Tests;

/// <summary>
/// How the binder finds the type that an error calls not granted, when the assembly it is in has a type .NET can't load. A unit test, as
/// the conformance suite has no way to load such an assembly, which a host with plug-ins can.
/// </summary>
public class NotGrantedTests
{
	/// <summary>
	/// A library is written here with a class <c>System.Acme.Lantern</c>, in <c>System</c> as only such types are suggested, and one whose base
	/// class is in a library that is missing. Naming <c>Lantern</c> is RQ0133, a type that is not granted. Until #39 the broken class made
	/// the search skip the whole library, so the script was told that there is no such type (RQ0101), as it still is for a name nothing has.
	/// Granting the namespace from that assembly, by its name as a collectible one needs, must then work too, or the error would send
	/// its reader to a grant that throws: with it, the script has no error.
	/// </summary>
	[Test, NotInParallel(nameof(NotGrantedTests))]
	public async Task A_broken_type_does_not_hide_the_others_of_its_assembly()
	{
		var context = new AssemblyLoadContext("lanterns", isCollectible: true);
		try
		{
			var assembly = LoadLanterns(context);
			await Assert.That(BinderTestHelpers.DiagnosticIds("x as Lantern = null")).IsEqualTo("RQ0133");
			await Assert.That(BinderTestHelpers.DiagnosticIds("x as NoSuchLantern = null")).IsEqualTo("RQ0101");
			await Assert.That(BinderTestHelpers.DiagnosticIds("x as Lantern = null", TypeScope.SafeCore.WithNamespace("System.Acme", assembly))).IsEqualTo("");
		}
		finally
		{
			context.Unload();
		}
	}

	/// <summary>
	/// A script that names a type which a loaded assembly has but .NET can't load, by its full name, gets the error of a type there is not
	/// (RQ0101), in a <c>use</c> and elsewhere, as if the assembly were not there.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The class is <c>System.Acme.BrokenLantern</c>. A search by full name asks every loaded assembly for the type.
	/// <see cref="Assembly.GetType(string)"/> gives null for one whose base class is in a library that is missing, but throws a
	/// <see cref="FileLoadException"/> when the load context fails as it looks for that library, as <see cref="LanternContext"/> does once it is
	/// unloaded. Until #41 the binder let that through: to the host, or, in a script with a <c>requires library</c>, as RQ0055, which blames
	/// the script's library for what another assembly of the process lacks.
	/// </para>
	/// <para>
	/// #41 was seen with a copy of <c>Acme.Widgets</c>, which forwards a type to <c>Acme.Gears</c>: an unloaded context's assemblies are among the
	/// loaded ones until they are collected. So the test unloads the context first, and keeps the assembly until the end.
	/// </para>
	/// </remarks>
	[Test, NotInParallel(nameof(NotGrantedTests))]
	public async Task A_type_that_cannot_be_loaded_is_one_there_is_not()
	{
		var context = new LanternContext();
		var assembly = LoadLanterns(context);
		context.Unload();

		await Assert.That(BinderTestHelpers.DiagnosticIds("use System.Acme.BrokenLantern")).IsEqualTo("RQ0101");
		await Assert.That(BinderTestHelpers.DiagnosticIds("x as System.Acme.BrokenLantern = null")).IsEqualTo("RQ0101");
		GC.KeepAlive(assembly);
	}

	/// <summary>
	/// A load context that has the missing library <c>Acme.Gone</c>, as a program's has what its libraries need. Only an unloaded one is asked for
	/// it here, and .NET then refuses to load anything into it, before it reads the image: a single byte, as it takes no empty one.
	/// </summary>
	sealed class LanternContext() : AssemblyLoadContext("lanterns", isCollectible: true)
	{
		protected override Assembly? Load(AssemblyName name) => name.Name == "Acme.Gone" ? LoadFromStream(new MemoryStream([0])) : null;
	}

	/// <summary>
	/// Loads into <paramref name="context"/> an assembly written here, <c>Acme.Lanterns</c>, with the class <c>System.Acme.Lantern</c>, and
	/// <c>System.Acme.BrokenLantern</c>, whose base class is in <c>Acme.Gone</c>, which is written nowhere.
	/// </summary>
	static Assembly LoadLanterns(AssemblyLoadContext context)
	{
		var missing = new PersistedAssemblyBuilder(new AssemblyName("Acme.Gone"), typeof(object).Assembly).DefineDynamicModule("Acme.Gone")
			.DefineType("Acme.Gone.Base", TypeAttributes.Public);
		var library = new PersistedAssemblyBuilder(new AssemblyName("Acme.Lanterns"), typeof(object).Assembly);
		var module = library.DefineDynamicModule("Acme.Lanterns");
		missing.CreateType();
		module.DefineType("System.Acme.BrokenLantern", TypeAttributes.Public, missing).CreateType();
		module.DefineType("System.Acme.Lantern", TypeAttributes.Public).CreateType();
		using var image = new MemoryStream();
		library.Save(image);
		image.Position = 0;
		return context.LoadFromStream(image);
	}
}
