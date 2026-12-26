using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace Reqq.Runtime;

/// <summary>
/// The public types of a loaded assembly, nested ones aside, found by their names in its metadata. Only a type that is asked for
/// is loaded, where <see cref="Assembly.GetExportedTypes"/> loads all of them, and gives none when one can't be.
/// </summary>
/// <remarks>
/// For a search through every loaded assembly. Loading all their types to word an error ended a process with a stack overflow once,
/// below <see cref="Assembly.GetExportedTypes"/>; why was never found (#39). With 208 assemblies loaded, the first such search took 62 ms, and
/// takes 5 ms this way (2026-12-26). It is in this project for the <c>unsafe</c> that reading the metadata needs.
/// A type that is forwarded to another assembly is that one's, as it is with <see cref="Assembly.GetExportedTypes"/>.
/// </remarks>
public static class AssemblyTypes
{
	/// <summary>
	/// The types with <paramref name="name"/>, a metadata name (<c>List`1</c>), in namespace <paramref name="ns"/>, exactly; null for any. One
	/// that can't be loaded, as its base type is in a missing assembly, say, is passed over.
	/// </summary>
	public static IEnumerable<Type> Find(Assembly assembly, string? name = null, string? ns = null)
	{
		if (Read(assembly) is not { } metadata)
			yield break;
		foreach (var handle in metadata.TypeDefinitions)
		{
			var type = metadata.GetTypeDefinition(handle);
			if (IsPublic(type) && (name is null || metadata.StringComparer.Equals(type.Name, name)) && (ns is null || metadata.StringComparer.Equals(type.Namespace, ns))
				&& Load(assembly, handle) is { } found)
				yield return found;
		}

		// The metadata is the assembly's memory, which a collectible one gives back.
		GC.KeepAlive(assembly);
	}

	/// <summary>The namespaces the types are in, each once, and an empty one for a type in none. Loads nothing.</summary>
	public static IEnumerable<string> Namespaces(Assembly assembly)
	{
		if (Read(assembly) is not { } metadata)
			yield break;
		var seen = new HashSet<StringHandle>();
		foreach (var handle in metadata.TypeDefinitions)
		{
			var type = metadata.GetTypeDefinition(handle);
			if (IsPublic(type) && seen.Add(type.Namespace))
				yield return metadata.GetString(type.Namespace);
		}

		GC.KeepAlive(assembly);
	}

	static bool IsPublic(TypeDefinition type) => (type.Attributes & TypeAttributes.VisibilityMask) == TypeAttributes.Public;

	/// <summary>Null for an assembly without metadata to read: a dynamic one.</summary>
	static unsafe MetadataReader? Read(Assembly assembly) => assembly.TryGetRawMetadata(out var start, out var length) ? new(start, length) : null;

	static Type? Load(Assembly assembly, TypeDefinitionHandle handle)
	{
		try
		{
			// By its token, as a name may have characters that Assembly.GetType reads as its own.
			return assembly.ManifestModule.ResolveType(MetadataTokens.GetToken(handle));
		}
		catch (Exception e) when (e is TypeLoadException or IOException or BadImageFormatException or NotSupportedException)
		{
			return null;
		}
	}
}
