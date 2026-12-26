using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Reqq.Semantics.Symbols;

namespace Reqq.Semantics.Binding;

/// <summary>
/// The <see cref="DynamicSite"/>s of a script built into a program (docs/design/compiler.md, <i>dynamic</i>): written down as
/// it is built, and made again from that as the program starts, so that the program decides an operation on a <c>dynamic</c> value
/// by the same code, with what the binder knew of it.
/// </summary>
/// <remarks>
/// What a site knows is kept as data, and the .NET types and methods in it apart, which the program's code refers to as any code
/// does. The data is read by the copy of this library that is written beside the program, so it needs no version.
/// </remarks>
public static class ProgramSites
{
	/// <summary>What <see cref="Read"/> makes the sites from: the data, and the types and methods it has by number.</summary>
	public readonly record struct Written(byte[] Data, IReadOnlyList<Type> Types, IReadOnlyList<MethodBase> Methods);

	/// <summary>Writes <paramref name="sites"/> down, in their order.</summary>
	public static Written Write(IReadOnlyList<DynamicSite> sites)
	{
		var writer = new SiteWriter();
		writer.Number(sites.Count);
		foreach (var site in sites)
		{
			switch (site)
			{
				case DynamicBinder binder:
					writer.Number(0);
					binder.Write(writer);
					break;
				case DynamicOperatorBinder binder:
					writer.Number(1);
					binder.Write(writer);
					break;
				case AwaitSite await:
					writer.Number(2);
					await.Write(writer);
					break;
				default:
					throw new InvalidOperationException($"A {site.GetType().Name} cannot be written into a program.");
			}
		}

		return new(writer.Data, writer.Types, writer.Methods);
	}

	/// <summary>Makes the sites that <see cref="Write"/> wrote down. Called by the code of a built program, with a type of its own, <paramref name="program"/>, by which its libraries are found.</summary>
	public static DynamicSite[] Read(byte[] data, Type[] types, MethodBase[] methods, Type program)
	{
		var reader = new SiteReader(data, types, methods, program);
		var sites = new DynamicSite[reader.Number()];
		for (var i = 0; i < sites.Length; i++)
			sites[i] = reader.Number() switch
			{
				0 => DynamicBinder.Read(reader),
				1 => DynamicOperatorBinder.Read(reader),
				_ => AwaitSite.Read(reader),
			};
		return sites;
	}
}

/// <summary>What the start of a written <see cref="TypeSymbol"/> or argument says it is.</summary>
enum WrittenType : byte { Null, Dynamic, Void, Clr, Tuple, Constructed }

/// <summary>What a written argument is, as far as overload resolution and the conversions tell arguments apart.</summary>
enum WrittenValue : byte
{
	/// <summary>None: the argument is <c>dynamic</c>.</summary>
	None,

	/// <summary>A value of a type.</summary>
	Value,

	/// <summary>An integer constant, which C# converts to types that a variable of its type does not convert to.</summary>
	Constant,

	/// <summary>A tuple value, by its elements.</summary>
	Tuple,

	/// <summary>An array or dictionary literal that has a type, by its elements.</summary>
	Collection,

	/// <summary><c>..xs</c> in a literal.</summary>
	Spread,

	/// <summary><c>key: value</c> in a literal.</summary>
	Entry,

	/// <summary>A literal in another that has no type of its own: the first of <c>[[], [1]]</c>.</summary>
	Untyped,
}

/// <summary>Writes what the sites know. Each method has its counterpart of the same name in <see cref="SiteReader"/>.</summary>
sealed class SiteWriter
{
	readonly MemoryStream stream = new();
	readonly BinaryWriter data;
	readonly Dictionary<Type, int> typeNumbers = [];
	readonly Dictionary<MethodBase, int> methodNumbers = [];
	readonly List<TypeScope> scopes = [];

	public SiteWriter() => data = new(stream);

	public byte[] Data => stream.ToArray();

	public List<Type> Types { get; } = [];

	public List<MethodBase> Methods { get; } = [];

	public void Number(int number) => data.Write7BitEncodedInt(number);

	public void Flag(bool flag) => data.Write(flag);

	public void Text(string? text)
	{
		data.Write(text is not null);
		if (text is not null)
			data.Write(text);
	}

	/// <summary>Some values, each written by <paramref name="write"/>; <see langword="null"/>, or a default array, is none, which is not the same as an empty one.</summary>
	public void List<T>(IReadOnlyList<T>? items, Action<T> write)
	{
		Number(items is null ? 0 : items.Count + 1);
		foreach (var item in items ?? [])
			write(item);
	}

	public void Texts(ImmutableArray<string?> texts) => List<string?>(texts.IsDefault ? null : texts, Text);

	public void Clr(Type type)
	{
		if (!typeNumbers.TryGetValue(type, out var number))
		{
			typeNumbers[type] = number = Types.Count;
			Types.Add(type);
		}

		Number(number);
	}

	public void Method(MethodBase method)
	{
		if (!methodNumbers.TryGetValue(method, out var number))
		{
			methodNumbers[method] = number = Methods.Count;
			Methods.Add(method);
		}

		Number(number);
	}

	/// <summary>A type, with what it says that its .NET type does not: <c>dynamic</c>, and the names of a tuple's elements.</summary>
	public void Type(TypeSymbol type)
	{
		if (type.Kind != TypeKind.Clr)
		{
			data.Write((byte)(type.Kind switch
			{
				TypeKind.Null => WrittenType.Null,
				TypeKind.Dynamic => WrittenType.Dynamic,
				TypeKind.Void => WrittenType.Void,
				_ => throw new InvalidOperationException($"No argument of a program without errors is of type '{type.Name}'."),
			}));
		}
		else if (!type.HasDetails)
		{
			data.Write((byte)WrittenType.Clr);
			Clr(type.ClrType);
		}
		else if (type.IsTuple)
		{
			data.Write((byte)WrittenType.Tuple);
			List(type.TupleElements, Type);
			Texts(type.ElementNames);
		}
		else
		{
			data.Write((byte)WrittenType.Constructed);
			Clr(type.ClrType);
			List(type.Arguments, Type);
		}
	}

	/// <summary>
	/// The types a script may use, as far as a site asks: the first time in full, then by number. Grants and denials are written by name,
	/// not referred to, so that the program needs no library only because its script might have used it.
	/// </summary>
	/// <remarks>
	/// Where everything is allowed, a grant says something only of a type that is not public, or that has extension methods, which an
	/// error names.
	/// </remarks>
	public void Scope(TypeScope scope)
	{
		var number = scopes.IndexOf(scope);
		Number(number < 0 ? scopes.Count : number);
		if (number >= 0)
			return;
		scopes.Add(scope);
		Flag(scope.AllowsEverything);
		data.Write(scope.RegexTimeout.Ticks);
		var core = TypeScope.SafeCore.Granted.ToHashSet();
		List([.. scope.Granted.Where(t => !core.Contains(t) && (!scope.AllowsEverything || !t.IsVisible || t.IsDefined(typeof(ExtensionAttribute), false)))], Named);
		List([.. scope.Denied], Named);

		void Named(Type type) => data.Write(type.AssemblyQualifiedName!);
	}

	/// <summary>
	/// All that code the program interprets may use, as <see cref="Scope"/> does not have it: every grant, as each gives a simple name its
	/// meaning, the namespaces granted, and the libraries. By the names of the assemblies, each once, as a namespace can have hundreds of types.
	/// </summary>
	public void WholeScope(TypeScope scope)
	{
		Flag(scope.AllowsEverything);
		Flag(scope.AllowsInterpret);
		data.Write(scope.RegexTimeout.Ticks);
		var core = TypeScope.SafeCore.Granted.ToHashSet();
		Named(scope.Granted.Where(t => !core.Contains(t)));
		Named(scope.Denied);
		List<string>([.. scope.GrantedNamespaces], Text);
		List<Assembly>(scope.Libraries, library => Text(library.FullName));
		List<PackageRequest>(scope.Packages.Required, package =>
		{
			Text(package.Id);
			Text(package.Version);
		});

		void Named(IEnumerable<Type> types) => List<IGrouping<Assembly, Type>>([.. types.GroupBy(t => t.Assembly)], group =>
		{
			Text(group.Key.FullName);
			List<Type>([.. group], type => Text(type.FullName));
		});
	}

	/// <summary>
	/// An argument, as the binder's rules look at one; <see langword="null"/> for a <c>dynamic</c> one. In a literal, one that has no type
	/// of its own, a lambda or an enum member's name, is a value of the type the literal gave it, <paramref name="given"/>: that is
	/// what the program has there.
	/// </summary>
	public void Value(BoundExpression? value, TypeSymbol? given = null)
	{
		switch (value)
		{
			case null:
				Is(WrittenValue.None);
				break;
			case BoundLiteral { Value: sbyte or byte or short or ushort or int or uint or long or ulong } literal:
				Is(WrittenValue.Constant);
				Type(literal.Type);
				data.Write((byte)System.Type.GetTypeCode(literal.Value.GetType()));
				data.Write(literal.Value is ulong large ? unchecked((long)large) : Convert.ToInt64(literal.Value, System.Globalization.CultureInfo.InvariantCulture));
				break;
			case BoundObjectCreation { TupleElements: { IsDefault: false } elements }:
				Is(WrittenValue.Tuple);
				Type(value.Type);
				List(elements, e => Value(e));
				break;
			case BoundSpread spread:
				Is(WrittenValue.Spread);
				Type(spread.Item);
				break;
			case BoundEntry entry:
				var pair = given is null ? null : BodyBinder.PairOf(given);
				Is(WrittenValue.Entry);
				Value(entry.Key, pair?.Key);
				Value(entry.Value, pair?.Value);
				break;
			case BoundUnboundCollection untyped:
				var element = given is null ? null : BodyBinder.CollectionElementType(given);
				Is(WrittenValue.Untyped);
				List(untyped.Elements, e => Value(e, element));
				break;
			case BoundUnboundFunction:
				Is(WrittenValue.Value);
				Type(given ?? TypeSymbol.Object);
				break;
			case var _ when BodyBinder.CollectionElements(value) is { IsDefault: false } elements:
				var type = BodyBinder.CollectionElementType(value.Type);
				Is(WrittenValue.Collection);
				Type(value.Type);
				List(elements, e => Value(e, type));
				break;
			default:
				Is(WrittenValue.Value);
				Type(value.Type);
				break;
		}

		void Is(WrittenValue what) => data.Write((byte)what);
	}
}

/// <summary>Reads what a <see cref="SiteWriter"/> wrote.</summary>
sealed class SiteReader(byte[] bytes, Type[] types, MethodBase[] methods, Type program)
{
	readonly BinaryReader data = new(new MemoryStream(bytes));
	readonly List<TypeScope> scopes = [];

	public int Number() => data.Read7BitEncodedInt();

	public bool Flag() => data.ReadBoolean();

	public string? Text() => data.ReadBoolean() ? data.ReadString() : null;

	public T[]? List<T>(Func<T> read)
	{
		var count = Number() - 1;
		if (count < 0)
			return null;
		var items = new T[count];
		for (var i = 0; i < count; i++)
			items[i] = read();
		return items;
	}

	public ImmutableArray<string?> Texts() => List(Text) is { } texts ? [.. texts] : default;

	public Type Clr() => types[Number()];

	public MethodBase Method() => methods[Number()];

	public TypeSymbol Type()
	{
		switch ((WrittenType)data.ReadByte())
		{
			case WrittenType.Null:
				return TypeSymbol.Null;
			case WrittenType.Dynamic:
				return TypeSymbol.Dynamic;
			case WrittenType.Void:
				return TypeSymbol.Void;
			case WrittenType.Clr:
				return TypeSymbol.From(Clr());
			case WrittenType.Tuple:
				var elements = List(Type)!;
				return TypeSymbol.Tuple(elements, Texts() is { IsDefault: false } names ? names : null);
			default:
				return TypeSymbol.Constructed(Clr(), List(Type)!);
		}
	}

	public TypeScope Scope()
	{
		var number = Number();
		if (number < scopes.Count)
			return scopes[number];
		var everything = Flag();
		var timeout = TimeSpan.FromTicks(data.ReadInt64());
		// One that is not beside the program is of no value the program can have.
		var scope = TypeScope.SafeCore.With(Named().OfType<Type>()).WithDenied(Named().OfType<Type>()).WithRegexTimeout(timeout);
		scopes.Add(scope = everything ? scope.WithEverything() : scope);
		return scope;

		Type?[] Named() => List(() => Find(data.ReadString()))!;
	}

	/// <summary>What <see cref="SiteWriter.WholeScope"/> wrote. <paramref name="missesDenied"/>: a denied type was not found, so the scope can't deny it.</summary>
	public TypeScope WholeScope(out bool missesDenied)
	{
		var everything = Flag();
		var interprets = Flag();
		var timeout = TimeSpan.FromTicks(data.ReadInt64());
		var granted = Named();
		var denied = Named();
		missesDenied = denied.Contains(null);
		var scope = TypeScope.SafeCore.With(granted.OfType<Type>()).WithDenied(denied.OfType<Type>()).WithNamespacesGranted(List(Text)!).WithRegexTimeout(timeout).WithInterpret(interprets);
		foreach (var library in List(() => FindAssembly(Text()!))!)
			if (library is not null)
				scope = scope.WithLibrary(library);
		// Their libraries are among those: which package each is of only an error would say, that the script would have had.
		if (List(() => new PackageRequest(Text()!, Text()!, "")) is { Length: > 0 } packages)
			scope = scope.WithPackages([.. packages], [], scope.Packages.Owners);
		return everything ? scope.WithEverything() : scope;

		// Read at once, as what follows is behind it in the data.
		Type?[] Named() => [.. List(() =>
		{
			var assembly = FindAssembly(Text()!);
			return List(() =>
			{
				// Read, whether the assembly is there or not.
				var type = Text()!;
				return assembly?.GetType(type);
			})!;
		})!.SelectMany(types => types)];
	}

	/// <summary>The program's copy of the assembly <paramref name="name"/>, or .NET's own; null when it is not there.</summary>
	public Assembly? FindAssembly(string name)
	{
		try
		{
			return (AssemblyLoadContext.GetLoadContext(program.Assembly) ?? AssemblyLoadContext.Default).LoadFromAssemblyName(new AssemblyName(name));
		}
		catch (Exception e) when (e is IOException or BadImageFormatException)
		{
			return null;
		}
	}

	/// <summary>The type of an assembly-qualified <paramref name="name"/>, where the program's own references are looked for; null when its library is not there.</summary>
	Type? Find(string name)
	{
		try
		{
			var context = AssemblyLoadContext.GetLoadContext(program.Assembly) ?? AssemblyLoadContext.Default;
			return System.Type.GetType(name, context.LoadFromAssemblyName, typeResolver: null, throwOnError: false);
		}
		catch (Exception e) when (e is IOException or BadImageFormatException or TypeLoadException)
		{
			return null;
		}
	}

	public BoundExpression? Value()
	{
		// Without a place in the source: nothing is reported of an argument here, only thrown, with the place of the statement.
		switch ((WrittenValue)data.ReadByte())
		{
			case WrittenValue.None:
				return null;
			case WrittenValue.Constant:
				var type = Type();
				var code = (TypeCode)data.ReadByte();
				var number = data.ReadInt64();
				return new BoundLiteral(default, code == TypeCode.UInt64 ? unchecked((ulong)number) : Convert.ChangeType(number, code, System.Globalization.CultureInfo.InvariantCulture), type);
			case WrittenValue.Tuple:
				var tuple = Type();
				return new BoundObjectCreation(default, tuple.ClrType.GetConstructors()[0], [], tuple) { TupleElements = Values() };
			case WrittenValue.Collection:
				return new BoundArrayCreation(default, Type(), []) { CollectionElements = Values() };
			case WrittenValue.Spread:
				var item = Type();
				return new BoundSpread(default, new BoundRunTimeValue(item), item, item, null);
			case WrittenValue.Entry:
				return new BoundEntry(default, null!, Value()!, Value()!);
			case WrittenValue.Untyped:
				return new BoundUnboundCollection(default, null!, Values(), UntypedReason.None);
			default:
				return new BoundRunTimeValue(Type());
		}

		ImmutableArray<BoundExpression> Values() => [.. List(Value)!];
	}
}
