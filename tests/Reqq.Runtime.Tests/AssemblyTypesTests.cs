using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;

namespace Reqq.Runtime.Tests;

/// <summary>
/// The search for public types by the names in an assembly's metadata (<see cref="AssemblyTypes"/>), which stands in for
/// <see cref="Assembly.GetExportedTypes"/> wherever every loaded assembly is searched (#39). It decides what a grant of a namespace
/// finds, so it must find what .NET itself would; and it must go on where .NET gives up.
/// </summary>
public class AssemblyTypesTests
{
	/// <summary>
	/// Every loaded assembly gives the same types, in the same order, as .NET's own list without the nested ones, and the same
	/// namespaces. .NET's list is the independent answer here: it comes from the type loader, not from the metadata's table. The
	/// order counts, as an error names the first type found. The core library, LINQ and the test platform are loaded in any run, which
	/// makes thousands of types with nested, generic, internal and forwarded ones among them; that there are over a thousand is checked, so that
	/// the test can't pass on nothing. An assembly whose types .NET can't list has no answer to compare with, and is left out.
	/// </summary>
	[Test]
	public async Task The_types_found_are_the_ones_dotnet_lists()
	{
		var compared = 0;
		foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
		{
			if (assembly.IsDynamic)
				continue;
			Type[] expected;
			try
			{
				expected = [.. assembly.GetExportedTypes().Where(t => !t.IsNested)];
			}
			catch (Exception e) when (e is TypeLoadException or IOException or ReflectionTypeLoadException)
			{
				continue;
			}

			await Assert.That(AssemblyTypes.Find(assembly).SequenceEqual(expected)).IsTrue().Because(assembly.FullName!);
			await Assert.That(AssemblyTypes.Namespaces(assembly).ToHashSet().SetEquals(expected.Select(t => t.Namespace ?? ""))).IsTrue().Because(assembly.FullName!);
			compared += expected.Length;
		}

		await Assert.That(compared).IsGreaterThan(1000);
	}

	/// <summary>
	/// A name is matched whole, with a generic type's arity, and a namespace exactly, with none below it: <c>List`1</c> is one type
	/// where <c>List</c> is none, and <c>System.Collections</c> doesn't give what is in <c>System.Collections.Generic</c>.
	/// </summary>
	[Test]
	public async Task A_name_and_a_namespace_are_matched_exactly()
	{
		var core = typeof(object).Assembly;
		await Assert.That(AssemblyTypes.Find(core, "List`1").Single()).IsEqualTo(typeof(List<>));
		await Assert.That(AssemblyTypes.Find(core, "List")).IsEmpty();
		await Assert.That(AssemblyTypes.Find(core, "List`1", "System.Collections")).IsEmpty();
		await Assert.That(AssemblyTypes.Find(core, ns: "System.Collections").All(t => t.Namespace == "System.Collections")).IsTrue();
	}

	/// <summary>
	/// A type that can't be loaded costs only itself. The library is written here with two classes, <c>Broken</c>, whose base class is in a
	/// second library that is never written, and <c>Fine</c>: .NET refuses to list its types at all, which is checked first, as the test says
	/// nothing otherwise. The search finds <c>Fine</c>, passes over <c>Broken</c>, and still names the namespace that only <c>Broken</c> is in.
	/// </summary>
	[Test]
	public async Task A_type_that_cannot_be_loaded_is_passed_over()
	{
		var missing = new PersistedAssemblyBuilder(new AssemblyName("Acme.Missing"), typeof(object).Assembly).DefineDynamicModule("Acme.Missing")
			.DefineType("Acme.Missing.Base", TypeAttributes.Public);
		var library = new PersistedAssemblyBuilder(new AssemblyName("Acme.HalfBroken"), typeof(object).Assembly);
		var module = library.DefineDynamicModule("Acme.HalfBroken");
		missing.CreateType();
		module.DefineType("Acme.Half.Broken", TypeAttributes.Public, missing).CreateType();
		module.DefineType("Acme.Whole.Fine", TypeAttributes.Public).CreateType();
		using var image = new MemoryStream();
		library.Save(image);
		image.Position = 0;
		var context = new AssemblyLoadContext("half broken", isCollectible: true);
		try
		{
			var assembly = context.LoadFromStream(image);
			await Assert.That(() => assembly.GetExportedTypes()).Throws<FileNotFoundException>();

			await Assert.That(AssemblyTypes.Find(assembly).Single().FullName).IsEqualTo("Acme.Whole.Fine");
			await Assert.That(AssemblyTypes.Find(assembly, "Broken")).IsEmpty();
			await Assert.That(string.Join(" ", AssemblyTypes.Namespaces(assembly).Where(ns => ns.Length > 0).Order())).IsEqualTo("Acme.Half Acme.Whole");
		}
		finally
		{
			context.Unload();
		}
	}
}
