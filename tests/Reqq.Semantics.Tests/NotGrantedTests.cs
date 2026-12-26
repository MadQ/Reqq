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
	[Test]
	public async Task A_broken_type_does_not_hide_the_others_of_its_assembly()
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
		var context = new AssemblyLoadContext("lanterns", isCollectible: true);
		try
		{
			var assembly = context.LoadFromStream(image);
			await Assert.That(BinderTestHelpers.DiagnosticIds("x as Lantern = null")).IsEqualTo("RQ0133");
			await Assert.That(BinderTestHelpers.DiagnosticIds("x as NoSuchLantern = null")).IsEqualTo("RQ0101");
			await Assert.That(BinderTestHelpers.DiagnosticIds("x as Lantern = null", TypeScope.SafeCore.WithNamespace("System.Acme", assembly))).IsEqualTo("");
		}
		finally
		{
			context.Unload();
		}
	}
}
