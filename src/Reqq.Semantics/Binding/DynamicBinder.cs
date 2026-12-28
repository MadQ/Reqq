using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Text.RegularExpressions;
using Reqq.Runtime;
using Reqq.Semantics.Symbols;

namespace Reqq.Semantics.Binding;

/// <summary>What a <see cref="DynamicBinder"/> does.</summary>
enum DynamicKind : byte
{
	/// <summary><c>d.Name</c>: a field or property read.</summary>
	GetMember,

	/// <summary><c>d.Name = value</c>: a field or property written; the value is the last argument.</summary>
	SetMember,

	/// <summary><c>d.Name(arguments)</c>, or a method called with a <c>dynamic</c> argument.</summary>
	Call,

	/// <summary><c>d[indexes]</c>, or an indexer read with a <c>dynamic</c> index.</summary>
	GetIndex,

	/// <summary><c>d[indexes] = value</c>, or an indexer written with a <c>dynamic</c> index; the value is the last argument.</summary>
	SetIndex,

	/// <summary><c>Type(arguments)</c> with a <c>dynamic</c> argument: a constructor.</summary>
	Create,

	/// <summary><c>d.Name += handler</c>, the handler of a delegate type: an event's add accessor, or a delegate field or property combined with it.</summary>
	AddHandler,

	/// <summary><c>d.Name -= handler</c>, the handler of a delegate type: an event's remove accessor, or a delegate field or property with it removed.</summary>
	RemoveHandler,

	/// <summary>
	/// <c>(a, b) = d</c>: a tuple's elements, or what its <c>Deconstruct</c> method gives, as an
	/// <c>object?[]</c> of <see cref="DynamicBinder.Elements"/> elements (language design §4).
	/// </summary>
	Deconstruct,
}

/// <summary>
/// The run-time binder (.NET interop §2, <i>Members of <c>dynamic</c> values</i>): a
/// <see cref="DynamicSite"/> that finds its member, or its overload, with the run-time types of the
/// values it is given, by the binder's own member lookup (<see cref="BodyBinder.FindMembers"/>),
/// overload resolution (<see cref="BodyBinder.Resolve"/>) and conversions
/// (<see cref="Conversions"/>), so a call means the same whether its types are known when the
/// script is compiled or only when it runs.
/// </summary>
/// <remarks>
/// <para>
/// What it found is kept per set of run-time types, as a <see cref="Plan"/>: the member and a
/// converter per argument. The cache is an array replaced whole, most recent first, so a thread
/// reading it never sees one half-written; two threads that resolve the same types at once both
/// add an entry, and the later one wins, which costs one resolution and nothing else.
/// </para>
/// <para>
/// The sandbox applies to the run-time type: one that is not granted is used as its nearest
/// granted base class, and a member that class lacks is looked for in the granted interfaces the
/// type implements.
/// </para>
/// </remarks>
sealed class DynamicBinder : DynamicSite
{
	/// <summary>How many sets of run-time types a site remembers; past that, the oldest is forgotten.</summary>
	const int CacheSize = 16;

	/// <summary>A member, or an overload, found for one set of run-time types: what to do with the receiver and the arguments.</summary>
	delegate ReqqValue Plan(object? target, ReqqValue[] arguments);

	/// <summary>A <see cref="Plan"/> and the run-time types it was found for: the receiver's (null when the site does not look at it) and each <c>dynamic</c> argument's (null for a null value, and for an argument whose type is static).</summary>
	sealed record Entry(Type? Receiver, Type?[] Arguments, Plan Plan);

	readonly TypeScope scope;
	readonly DynamicKind kind;
	readonly string name;
	readonly MethodBase[]? candidates;
	readonly ImmutableArray<BoundExpression?> arguments;
	readonly string? receiverText;
	readonly string action;
	readonly bool extension;
	readonly ImmutableArray<string?> names;
	Entry[] cache = [];

	/// <param name="scope">The types the script may use, for the run-time type's members.</param>
	/// <param name="kind">What the site does.</param>
	/// <param name="name">The member's name, or the type's for a constructor.</param>
	/// <param name="candidates">The methods, indexer accessors or constructors the binder found, when the receiver's type is static; <see langword="null"/> to look on the receiver's run-time type.</param>
	/// <param name="arguments">Each argument as the binder bound it; <see langword="null"/> for one that is <c>dynamic</c>, whose run-time type counts.</param>
	/// <param name="receiver">The receiver as the script writes it, for RQ1004; <see langword="null"/> when there is none.</param>
	/// <param name="action">What RQ1004 says could not be done: <c>read .Name</c>.</param>
	/// <param name="emptyOf">For a read of a collection whose type is static, the element type, whose default a null receiver reads as; <see langword="null"/> when it is RQ1004.</param>
	/// <param name="extension">Whether the candidates are extension methods, the first argument their receiver.</param>
	/// <param name="names">The name of each argument, null for a positional one; default when none is named. The value an indexer's write adds is not among them.</param>
	public DynamicBinder(TypeScope scope, DynamicKind kind, string name, MethodBase[]? candidates, ImmutableArray<BoundExpression?> arguments, string? receiver, string action, Type? emptyOf = null, bool extension = false, ImmutableArray<string?> names = default)
		: base(receiver, action, emptyOf)
	{
		this.extension = extension;
		this.names = names;
		this.scope = scope;
		this.kind = kind;
		this.name = name;
		this.candidates = candidates;
		this.arguments = arguments;
		receiverText = receiver;
		this.action = action;
	}

	/// <summary>Writes the site down for a built program (<see cref="ProgramSites"/>).</summary>
	internal void Write(SiteWriter writer)
	{
		writer.Scope(scope);
		writer.Number((int)kind);
		writer.Text(name);
		writer.List(candidates, writer.Method);
		writer.List(arguments, a => writer.Value(a));
		writer.Text(receiverText);
		writer.Text(action);
		writer.List<Type>(EmptyOf is { } type ? [type] : null, writer.Clr);
		writer.Flag(extension);
		writer.Texts(names);
		writer.Number(Elements);
		writer.Flag(handlerWritten);
	}

	/// <summary>Makes the site that <see cref="Write"/> wrote down.</summary>
	internal static DynamicBinder Read(SiteReader reader) =>
		new(reader.Scope(), (DynamicKind)reader.Number(), reader.Text()!, reader.List(reader.Method), [.. reader.List(reader.Value)!], reader.Text(), reader.Text()!,
			reader.List(reader.Clr)?[0], reader.Flag(), reader.Texts())
		{
			Elements = reader.Number(),
			handlerWritten = reader.Flag(),
		};

	/// <summary>What the site does.</summary>
	internal DynamicKind Kind => kind;

	/// <summary>Whether the binder found the site's candidates on a receiver whose type is static, rather than leaving them to the run-time type.</summary>
	internal bool HasStaticCandidates => candidates is not null;

	/// <summary>For a <see cref="DynamicKind.Deconstruct"/> site: how many targets the value is deconstructed into.</summary>
	internal int Elements { get; init; }

	/// <summary>The site that deconstructs a <c>dynamic</c> value into <paramref name="elements"/> targets; <paramref name="receiver"/> is the value as written, for RQ1004.</summary>
	internal static DynamicBinder ForDeconstruct(TypeScope scope, int elements, string? receiver) =>
		new(scope, DynamicKind.Deconstruct, "Deconstruct", null, [], receiver, "deconstruct it") { Elements = elements };

	/// <summary>
	/// The site that writes what this one reads (a member or an indexer), with
	/// <paramref name="value"/> as the binder bound it, or <see langword="null"/> when it is
	/// <c>dynamic</c>: the value written is its last argument.
	/// </summary>
	internal DynamicBinder ForWrite(BoundExpression? value) => kind switch
	{
		DynamicKind.GetMember => new(scope, DynamicKind.SetMember, name, candidates, arguments.Add(value is null ? null : BodyBinder.AtRunTime(value)), receiverText, $"write .{name}"),
		DynamicKind.GetIndex => new(scope, DynamicKind.SetIndex, name, candidates, arguments.Add(value is null ? null : BodyBinder.AtRunTime(value)), receiverText, action, names: names),
		_ => throw new InvalidOperationException($"A {kind} site writes nothing."),
	};

	/// <summary>
	/// The site for <c>d.Name += handler</c> (<paramref name="add"/>) or <c>-=</c>, where this one
	/// reads <c>d.Name</c> and <paramref name="handler"/> has a delegate type known when the script is
	/// compiled: whether the member is an event is known only when it runs.
	/// </summary>
	/// <param name="written">Whether the handler is written there, a lambda or a method group, which takes the member's delegate type when it runs (<see cref="Retype"/>).</param>
	internal DynamicBinder ForHandler(bool add, BoundExpression handler, bool written) =>
		new(scope, add ? DynamicKind.AddHandler : DynamicKind.RemoveHandler, name, null, [handler], receiverText, add ? $"add to .{name}" : $"remove from .{name}") { handlerWritten = written };

	/// <summary>For an <see cref="DynamicKind.AddHandler"/> or <see cref="DynamicKind.RemoveHandler"/> site: whether the handler is a lambda or a method group written at the <c>+=</c> or <c>-=</c>.</summary>
	bool handlerWritten;

	/// <inheritdoc/>
	public override ReqqValue Invoke(ReqqValue receiver, ReqqValue[] values)
	{
		object? target = null;
		Type? receiverType = null;
		if (HasReceiver)
		{
			if (receiver.IsNull && NullReadsAsEmpty)
				return Empty;
			// A struct is used as its box, in place: a member that changes it changes the dynamic value (§2).
			target = Receive(receiver).ToObject()!;
			if (candidates is null)
				receiverType = target.GetType();
		}

		foreach (var entry in Volatile.Read(ref cache))
			if (entry.Receiver == receiverType && Matches(entry.Arguments, values))
				return entry.Plan(target, values);

		var types = new Type?[values.Length];
		for (var i = 0; i < types.Length; i++)
			if (arguments[i] is null)
				types[i] = values[i].IsNull ? null : values[i].RuntimeType;
		var plan = Resolve(receiverType, types);

		var old = Volatile.Read(ref cache);
		var updated = new Entry[Math.Min(old.Length + 1, CacheSize)];
		updated[0] = new Entry(receiverType, types, plan);
		Array.Copy(old, 0, updated, 1, updated.Length - 1);
		Volatile.Write(ref cache, updated);
		return plan(target, values);
	}

	/// <summary>Whether the <c>dynamic</c> arguments have the run-time <paramref name="types"/> a cache entry was found for.</summary>
	bool Matches(Type?[] types, ReqqValue[] values)
	{
		for (var i = 0; i < types.Length; i++)
		{
			if (arguments[i] is not null)
				continue;
			var value = values[i];
			if (value.IsNull ? types[i] is not null : types[i] != value.RuntimeType)
				return false;
		}

		return true;
	}

	/// <summary>What the site does for these run-time types: RQ1005 or RQ1006 when it cannot be done, thrown, not kept.</summary>
	Plan Resolve(Type? receiverType, Type?[] types)
	{
		// The arguments as overload resolution sees them: a dynamic one as its run-time type, the others as bound.
		var view = new List<BoundExpression>(types.Length);
		for (var i = 0; i < types.Length; i++)
			view.Add(arguments[i] ?? new BoundRunTimeValue(types[i] is { } type ? TypeSymbol.From(type) : TypeSymbol.Null));

		switch (kind)
		{
			case DynamicKind.GetMember:
				return GetMember(receiverType!);
			case DynamicKind.SetMember:
				return SetMember(receiverType!, view[0]);
			case DynamicKind.AddHandler or DynamicKind.RemoveHandler:
				return Handler(receiverType!, view[0]);
			case DynamicKind.Deconstruct:
				return Deconstruct(receiverType!);
			case DynamicKind.Call:
			{
				if (candidates is null && IsDelegateMember(receiverType!))
					return DelegateMemberCall(receiverType!, view);
				var methods = candidates ?? Methods(receiverType!);
				return CallPlan(Choose(methods, view), view, extension, scope);
			}
			case DynamicKind.Create:
				return CallPlan(Choose(candidates!, view), view, scope: scope);
			case DynamicKind.GetIndex or DynamicKind.SetIndex:
			{
				var isSet = kind == DynamicKind.SetIndex;
				var indexes = isSet ? view.GetRange(0, view.Count - 1) : view;
				if (receiverType is { IsArray: true })
				{
					// As the bound RQ0166 (and C#'s CS1742): an array's indexes have no names.
					if (!names.IsDefault && names.FirstOrDefault(n => n is not null and not BodyBinder.LastParameter) is { } named)
						throw ReqqErrors.NoSingleOverload($"'{named}:' names an index of {TypeSymbol.From(receiverType).Name}, whose indexes have no names.");
					return ArrayPlan(receiverType, indexes, isSet ? view[^1] : null);
				}
				var getters = candidates ?? Indexers(receiverType!);
				if (TupleKey(getters, indexes) is not { } key)
					return IndexPlan(getters, view, isSet);

				// grid[x, y] on a tuple key: the indexes made into a tuple value, which the chosen indexer's
				// key is converted from element by element, as the binder does.
				var count = indexes.Count;
				var keyed = IndexPlan(key.Getters, [key.Value, .. view.GetRange(count, view.Count - count)], isSet);
				return (target, values) =>
				{
					var packed = new ReqqValue[values.Length - count + 1];
					packed[0] = ReqqValue.FromObject(key.Make(values));
					Array.Copy(values, count, packed, 1, values.Length - count);
					return keyed(target, packed);
				};
			}
			default:
				throw new InvalidOperationException($"Not a dynamic operation: {kind}.");
		}
	}

	// ── Members ─────────────────────────────────────────────────────────────────────

	/// <summary>The type whose members a value of <paramref name="runtime"/> shows: itself when granted, else its nearest granted base class (<see cref="object"/> at the last).</summary>
	Type Visible(Type runtime) => Visible(scope, runtime);

	/// <summary>The type a value of <paramref name="runtime"/> is seen as by a script that may use <paramref name="scope"/>: itself when granted, else its nearest granted base class.</summary>
	internal static Type Visible(TypeScope scope, Type runtime)
	{
		var type = runtime;
		while (!scope.IsGranted(type))
			type = type.BaseType ?? typeof(object);
		return type;
	}

	/// <summary>
	/// The public members called <see cref="name"/> of a value of <paramref name="runtime"/>, as the
	/// sandbox shows them: those of <see cref="Visible"/>, or when it has no instance member of the
	/// name and is not the run-time type itself, those of the granted interfaces the type implements.
	/// </summary>
	List<MemberInfo> Members(Type runtime)
	{
		var visible = Visible(runtime);
		var members = BodyBinder.FindMembers(visible, name);
		if (visible == runtime || BodyBinder.OfStaticness(members, isStatic: false).Count > 0)
			return members;

		foreach (var face in runtime.GetInterfaces())
			if (scope.IsGranted(face))
				foreach (var member in BodyBinder.FindMembers(face, name))
					if (member.DeclaringType != typeof(object) && !members.Contains(member))
						members.Add(member);
		return members;
	}

	/// <summary>How a run-time error names a value of <paramref name="runtime"/>: its type, and the granted type it is seen as when it is not granted.</summary>
	string Describe(Type runtime)
	{
		var visible = Visible(runtime);
		var described = $"A dynamic value of type {TypeSymbol.From(runtime).Name}";
		return visible == runtime ? described : $"{described} (not granted, so seen as {TypeSymbol.From(visible).Name})";
	}

	/// <summary>The field or property <see cref="name"/> of <paramref name="runtime"/>, or RQ1005 saying why there is none to use.</summary>
	MemberInfo FieldOrProperty(Type runtime)
	{
		var members = Members(runtime);
		var instance = BodyBinder.OfStaticness(members, isStatic: false);
		if (instance.Count == 0)
			throw NoMember(runtime, members);
		if (instance.Any(m => m is MethodInfo))
			throw ReqqErrors.NoUsableMember($"'{name}' is a method: call it with parentheses, '{name}()'.");
		if (BodyBinder.MostDerived(instance.Where(m => m is EventInfo or FieldInfo or PropertyInfo)) is EventInfo)
			throw ReqqErrors.NoUsableMember($"'{name}' is an event: add a handler with '+=' and remove one with '-=', a handler whose delegate type is known when the script is compiled.");

		var fields = instance.Where(m => m is FieldInfo or PropertyInfo).ToList();
		var member = BodyBinder.MostDerived(fields);
		// Two interfaces that both have it, neither deriving from the other: no way to choose.
		if (fields.FirstOrDefault(m => !m.DeclaringType!.IsAssignableFrom(member.DeclaringType)) is { } other)
			throw ReqqErrors.NoSingleOverload($"'{name}' is ambiguous between {TypeSymbol.From(member.DeclaringType!).Name}.{name} and {TypeSymbol.From(other.DeclaringType!).Name}.{name}.");
		if (BodyBinder.UnusableMember(member) is { } why)
			throw ReqqErrors.NoUsableMember($"'{name}': {why} are not supported yet.");
		return member;
	}

	/// <summary>RQ1005 for a member that is not there as asked: static where a value was given, not a method where one is called, or not there at all.</summary>
	ReqqException NoMember(Type runtime, List<MemberInfo> members)
	{
		if (members.Count > 0 && BodyBinder.OfStaticness(members, isStatic: true).Count == members.Count)
			return ReqqErrors.NoUsableMember($"'{name}' is static: use it through its type, '{TypeSymbol.From(members[0].DeclaringType!).Name}.{name}'.");
		if (members.Count > 0)
			return ReqqErrors.NoUsableMember($"'{name}' is not a method, so it cannot be called.");
		// C#'s run-time binder does not look for extension methods either: say so when the name is one.
		if (scope.FindExtensions(name).Length > 0)
			return ReqqErrors.NoUsableMember($"{Describe(runtime)} has no member '{name}'; the extension method '{name}' needs a value whose type is known when the script is compiled: declare it with 'as Type'.");
		return ReqqErrors.NoUsableMember($"{Describe(runtime)} has no member '{name}'.");
	}

	/// <summary>
	/// A <c>dynamic</c> value taken apart into <see cref="Elements"/> targets, as the binder takes apart
	/// one whose type is static: a tuple of that many elements, or the value's own <c>Deconstruct</c>
	/// method with that many <c>out</c> parameters, as the sandbox shows its members. RQ1011 for
	/// anything else.
	/// </summary>
	Plan Deconstruct(Type runtime)
	{
		if (Tuples.IsTuple(runtime))
		{
			var length = Tuples.ElementTypes(runtime).Count;
			if (length != Elements)
				throw ReqqErrors.NotDeconstructable($"{Describe(runtime)} cannot be deconstructed into {Elements} targets: it has {length} elements.");
			return (target, _) =>
			{
				var tuple = (ITuple)target!;
				var items = new object?[tuple.Length];
				for (var i = 0; i < items.Length; i++)
					items[i] = tuple[i];
				return ReqqValue.FromObject(items);
			};
		}

		var methods = BodyBinder.DeconstructMethods(Members(runtime), Elements);
		if (methods.Count != 1)
			throw ReqqErrors.NotDeconstructable(methods.Count == 0
				? $"{Describe(runtime)} cannot be deconstructed into {Elements} targets: it is not a tuple, and has no 'Deconstruct' method with that many 'out' parameters."
				: $"{Describe(runtime)} cannot be deconstructed into {Elements} targets: it has {methods.Count} 'Deconstruct' methods with that many 'out' parameters, and nothing to choose between them.");
		var invoker = MethodInvoker.Create(methods[0]);
		return (target, _) =>
		{
			// The out arguments come back in the array the invoker is given.
			var items = new object?[Elements];
			Call(invoker, target, items);
			return ReqqValue.FromObject(items);
		};
	}

	Plan GetMember(Type runtime)
	{
		switch (FieldOrProperty(runtime))
		{
			case FieldInfo field:
				return (target, _) => ReqqValue.FromObject(field.GetValue(target));
			case PropertyInfo property:
				var getter = MethodInvoker.Create(property.GetMethod!);
				return (target, _) => ReqqValue.FromObject(Call(getter, target, []));
			default:
				throw new InvalidOperationException("Not a field or property.");
		}
	}

	Plan SetMember(Type runtime, BoundExpression value)
	{
		switch (FieldOrProperty(runtime))
		{
			case FieldInfo field:
			{
				if (field.IsInitOnly || field.IsLiteral)
					throw ReqqErrors.NoUsableMember($"'{name}' is read-only.");
				var convert = Converter(value, TypeSymbol.From(field.FieldType));
				return (target, values) =>
				{
					field.SetValue(target, convert(values[^1].ToObject()));
					return ReqqValue.Null;
				};
			}
			case PropertyInfo property:
			{
				if (property.SetMethod is not { IsPublic: true } setter || BodyBinder.IsInitOnly(setter))
					throw ReqqErrors.NoUsableMember($"'{name}' is read-only.");
				var invoker = MethodInvoker.Create(setter);
				var convert = Converter(value, TypeSymbol.From(property.PropertyType));
				return (target, values) =>
				{
					Call(invoker, target, [convert(values[^1].ToObject())]);
					return ReqqValue.Null;
				};
			}
			default:
				throw new InvalidOperationException("Not a field or property.");
		}
	}

	/// <summary>
	/// <c>d.Name += handler</c> or <c>-=</c> (.NET interop §2, <i>Events and delegate arithmetic</i>):
	/// on an event, a call of its add or remove accessor with the handler converted to its type, as
	/// the binder lowers it for a static receiver; on a field or property of a delegate type, the value
	/// read, combined with the handler or with it removed, and written back, the handler of exactly
	/// that type, as '+' and '-' on delegates take it. A field or property that can hold any delegate
	/// (<c>object</c>, <c>Delegate</c>) goes by the delegate in it; one of any other type, or one
	/// holding something other than a delegate, has no '+' or '-' with a delegate (RQ1002), as
	/// <c>d.Name = d.Name + handler</c> has none.
	/// </summary>
	Plan Handler(Type runtime, BoundExpression handler)
	{
		var add = kind == DynamicKind.AddHandler;
		var instance = BodyBinder.OfStaticness(Members(runtime), isStatic: false);
		// The most derived of an event and a field or property of the name, as the binder takes it.
		if (BodyBinder.MostDerived(instance.Where(m => m is EventInfo or FieldInfo or PropertyInfo)) is EventInfo @event)
		{
			var accessor = add ? @event.AddMethod : @event.RemoveMethod;
			if (accessor is not { IsPublic: true })
				throw ReqqErrors.NoUsableMember($"'{name}' has no public {(add ? "add" : "remove")} accessor.");
			if (BodyBinder.Unusable(accessor) is { } unusable)
				throw ReqqErrors.NoUsableMember($"'{name}': {unusable} are not supported yet.");
			var eventType = @event.EventHandlerType!;
			Func<object?, object?> convertHandler = Retypes(handler, eventType)
				? given => Retype((Delegate?)given, eventType)
				: HandlerConverter(handler, TypeSymbol.From(eventType));
			var invoker = MethodInvoker.Create(accessor);
			return (target, values) =>
			{
				Call(invoker, target, [convertHandler(values[^1].ToObject())]);
				return ReqqValue.Null;
			};
		}

		var member = FieldOrProperty(runtime);
		var type = member is FieldInfo f ? f.FieldType : ((PropertyInfo)member).PropertyType;
		var declared = TypeSymbol.From(type);
		var retype = Retypes(handler, type);
		// A member that holds any delegate (object, Delegate): the delegate in it decides when it runs,
		// as for 'd.Tag = d.Tag + handler' and in C#. Of a delegate type: Delegate.Combine takes
		// delegates of one type only, the binder's rule for '+', not a conversion.
		var loose = !declared.IsDelegate && type.IsAssignableFrom(handler.Type.ClrType);
		// Any other type (int, string): no operator, decided by the declared type, not a conversion. The
		// spelled-out 'd.Name = d.Name + handler' goes by the value: RQ1002 for a number, but RQ0106 for
		// text and a failed write for null.
		if (!declared.IsDelegate && !loose)
			throw ReqqErrors.OperatorNotDefined(add ? "+" : "-", $"{declared.Name} and {handler.Type.Name}");
		if (declared.IsDelegate && declared != handler.Type && !retype)
			throw new InvalidCastException($"Cannot implicitly convert type '{handler.Type.Name}' to '{declared.Name}'.");
		Func<object?, object?> read;
		Action<object?, object?> write;
		switch (member)
		{
			case FieldInfo field:
				if (field.IsInitOnly || field.IsLiteral)
					throw ReqqErrors.NoUsableMember($"'{name}' is read-only.");
				read = field.GetValue;
				write = field.SetValue;
				break;
			default:
				var property = (PropertyInfo)member;
				if (property.SetMethod is not { IsPublic: true } setter || BodyBinder.IsInitOnly(setter))
					throw ReqqErrors.NoUsableMember($"'{name}' is read-only.");
				if (property.GetMethod is not { IsPublic: true } readable)
					throw ReqqErrors.NoUsableMember($"'{name}' is write-only.");
				var getter = MethodInvoker.Create(readable);
				var set = MethodInvoker.Create(setter);
				read = target => Call(getter, target, []);
				write = (target, value) => Call(set, target, [value]);
				break;
		}

		return (target, values) =>
		{
			var given = (Delegate?)values[^1].ToObject();
			// Only a loose member can hold something else, which '+' and '-' are not defined for with a delegate.
			var held = read(target);
			if (held is not (null or Delegate))
				throw ReqqErrors.OperatorNotDefined(add ? "+" : "-", $"{ReqqText.TypeName(held.GetType())} and {handler.Type.Name}");
			var current = (Delegate?)held;
			if (retype)
				given = Retype(given, type);
			write(target, add ? DynamicOperations.CombineDelegates(current, given) : DynamicOperations.RemoveDelegate(current, given));
			return ReqqValue.Null;
		};
	}

	/// <summary>
	/// Whether the handler takes the member's delegate type <paramref name="to"/> rather than being
	/// converted to it: a lambda or a method group written at the <c>+=</c> or <c>-=</c>, as one takes
	/// an event's type when the receiver's type is static, whose natural type does not convert to
	/// <paramref name="to"/> but whose signature is the same (an <c>Action of (object, ElapsedEventArgs)</c>
	/// and an <c>ElapsedEventHandler</c>). A variable of another delegate type is converted, or
	/// refused, as it is with a static receiver (RQ0102).
	/// </summary>
	bool Retypes(BoundExpression handler, Type to)
	{
		if (!handlerWritten || Conversions.ClassifyImplicit(handler.Type, TypeSymbol.From(to), null) != ConversionKind.None)
			return false;
		var (from, into) = (handler.Type.ClrType.GetMethod("Invoke"), to.GetMethod("Invoke"));
		return from is not null && into is not null && from.ReturnType == into.ReturnType
			&& from.GetParameters().Select(p => p.ParameterType).SequenceEqual(into.GetParameters().Select(p => p.ParameterType));
	}

	/// <summary>
	/// <paramref name="handler"/> as a delegate of type <paramref name="to"/>, the same methods on the
	/// same targets. <c>-=</c> removes what <c>+=</c> added because delegates of one type, target and
	/// method are equal, not because of the cache: that keeps one per handler and type, for as long as
	/// the handler is alive, only to spare an allocation on each <c>+=</c> and <c>-=</c>.
	/// </summary>
	static Delegate? Retype(Delegate? handler, Type to)
	{
		if (handler is null || handler.GetType() == to)
			return handler;
		return Retyped.GetOrCreateValue(handler).GetOrAdd(to, type =>
			Delegate.Combine([.. handler.GetInvocationList().Select(one =>
				Delegate.CreateDelegate(type, one.Target, one.Method, throwOnBindFailure: false)
				?? throw DynamicOperations.NotImplicit(handler.GetType(), type))])!);
	}

	static readonly ConditionalWeakTable<Delegate, System.Collections.Concurrent.ConcurrentDictionary<Type, Delegate>> Retyped = [];

	/// <summary>The converter of a handler to an event's delegate type, or the <see cref="InvalidCastException"/> of a conversion from <c>dynamic</c> when there is none.</summary>
	static Func<object?, object?> HandlerConverter(BoundExpression handler, TypeSymbol to)
	{
		if (Conversions.ClassifyImplicit(handler.Type, to, null) == ConversionKind.None)
			throw new InvalidCastException($"Cannot implicitly convert type '{handler.Type.Name}' to '{to.Name}'.");
		return Converter(handler, to);
	}

	/// <summary>The instance methods called <see cref="name"/> of <paramref name="runtime"/>, or RQ1005 when it has none.</summary>
	MethodBase[] Methods(Type runtime)
	{
		var members = Members(runtime);
		var methods = BodyBinder.MethodsOf(members, isStatic: false);
		if (methods.Count == 0)
			throw NoMember(runtime, members);
		return [.. methods];
	}

	/// <summary>Whether <see cref="name"/> of <paramref name="runtime"/> is no method but a field or property of a delegate type, which <c>x.Handler(a)</c> calls, as the binder does for a typed value.</summary>
	bool IsDelegateMember(Type runtime)
	{
		var instance = BodyBinder.OfStaticness(Members(runtime), isStatic: false);
		return BodyBinder.MethodsOf(instance, isStatic: false).Count == 0 && BodyBinder.IsDelegateMember(instance);
	}

	/// <summary>
	/// <c>x.Handler(a)</c> where <c>Handler</c> is a field or property of a delegate type: the
	/// delegate read, then its <c>Invoke</c> called with the arguments, chosen and converted as for any
	/// method; RQ1004 when the delegate is null.
	/// </summary>
	Plan DelegateMemberCall(Type runtime, List<BoundExpression> view)
	{
		var read = GetMember(runtime);
		var member = FieldOrProperty(runtime);
		var delegateType = member is FieldInfo field ? field.FieldType : ((PropertyInfo)member).PropertyType;
		var call = CallPlan(Choose([delegateType.GetMethod("Invoke")!], view), view);
		return (target, values) =>
		{
			var handler = read(target, values);
			if (handler.IsNull)
				throw ReqqErrors.NullReceiver(name, "call it");
			return call(handler.ToObject(), values);
		};
	}

	/// <summary>The getters of the indexers of <paramref name="runtime"/>, as the sandbox shows it, or RQ1005 when it has none.</summary>
	MethodBase[] Indexers(Type runtime)
	{
		var visible = Visible(runtime);
		var indexers = BodyBinder.Indexers(visible);
		if (indexers.Count == 0 && visible != runtime)
			foreach (var face in runtime.GetInterfaces())
				if (scope.IsGranted(face))
					indexers.AddRange(BodyBinder.Indexers(face));
		if (indexers.Count == 0)
			throw ReqqErrors.NoUsableMember($"{Describe(runtime)} cannot be indexed.");
		return [.. indexers.Select(p => p.GetMethod!).Distinct()];
	}

	/// <summary>An indexer read, or written when <paramref name="isSet"/> (the value last in <paramref name="view"/>): the getter that best takes the indexes, and for a write its property's setter.</summary>
	Plan IndexPlan(MethodBase[] getters, List<BoundExpression> view, bool isSet)
	{
		var indexes = isSet ? view.GetRange(0, view.Count - 1) : view;
		var chosen = Choose(getters, indexes);
		if (!isSet)
			return CallPlan(chosen, indexes);
		// The getter's own property: by metadata, since a getter found through a derived type is not == the one its declaring type gives.
		var getter = (MethodInfo)chosen.Method;
		var property = getter.DeclaringType!.GetProperties().First(p => p.GetMethod?.HasSameMetadataDefinitionAs(getter) == true);
		if (property.SetMethod is not { IsPublic: true } setter || BodyBinder.IsInitOnly(setter))
			throw ReqqErrors.NoUsableMember($"'this[]' of {TypeSymbol.From(getter.DeclaringType!).Name} is read-only.");
		if (BodyBinder.Resolve([setter], view, byReference: BodyBinder.References.ReadOnly, names: names.IsDefault ? default : names.Add(BodyBinder.LastParameter)).Best is not { } write)
			throw new InvalidCastException($"Cannot implicitly convert type '{view[^1].Type.Name}' to '{TypeSymbol.From(property.PropertyType).Name}'.");
		return CallPlan(write, view);
	}

	/// <summary>
	/// <c>grid[x, y]</c> on a tuple key (language design §4, <i>Stems</i>), by the binder's own
	/// <c>TupleKey</c> rule: when no indexer takes <paramref name="indexes"/> as written and some take a
	/// single tuple of as many elements, those getters, the indexes as one tuple value for overload
	/// resolution to choose among them by, and how to make that value of the first values when the
	/// site runs; otherwise <see langword="null"/>.
	/// </summary>
	(MethodBase[] Getters, BoundExpression Value, Func<ReqqValue[], object> Make)? TupleKey(MethodBase[] getters, List<BoundExpression> indexes)
	{
		if (indexes.Count < 2 || !names.IsDefault && names.Any(n => n is not null and not BodyBinder.LastParameter)
			|| !BodyBinder.CanBeTupleElements(indexes)
			|| getters.Any(g => g.GetParameters().Length == indexes.Count))
			return null;
		MethodBase[] keyed = [.. getters.Where(g => g.GetParameters() is [var key] && BodyBinder.TupleTargets(TypeSymbol.From(key.ParameterType), indexes.Count) is not null)];
		if (keyed.Length == 0)
			return null;

		// The value is only looked at, by overload resolution and Converter, which go by its elements: it is never run,
		// so its arguments are the elements as they are, whatever the constructor's parameters (a rest past seven).
		var type = Tuples.Make([.. indexes.Select(i => BodyBinder.NaturalElementType(i).ClrType)]);
		var value = new BoundObjectCreation(default, type.GetConstructors()[0], [.. indexes]) { TupleElements = [.. indexes] };
		var make = Tuples.Factory(type);
		var count = indexes.Count;
		return (keyed, value, values =>
		{
			var elements = new object?[count];
			for (var i = 0; i < count; i++)
				elements[i] = values[i].ToObject();
			return make(elements);
		});
	}
	/// <summary>The candidate that best takes <paramref name="view"/>, or RQ1005 (none can be called) or RQ1006 (none or two take them).</summary>
	BodyBinder.Candidate Choose(MethodBase[] methods, List<BoundExpression> view)
	{
		// It passes values, never a variable: an 'in' parameter takes one, as in a call bound before the run (§2, 'ref' and 'out' arguments).
		var resolution = BodyBinder.Resolve(methods, view, null, extension, byReference: BodyBinder.References.ReadOnly, names: names);
		if (resolution.Best is not { } best)
		{
			if (resolution.Unusable is BodyBinder.ReferenceParameters)
				throw ReqqErrors.NoUsableMember($"'{name}' has a 'ref' or 'out' parameter, which a call with a dynamic value cannot fill: convert the value to its type first, as in 'string(x)'.");
			if (resolution.Unusable is { } why)
				throw ReqqErrors.NoUsableMember($"'{name}': {why} are not supported yet.");
			throw ReqqErrors.NoSingleOverload($"No overload of '{name}' takes ({Shown(view)}).");
		}

		if (resolution.Tie is { } other)
			throw ReqqErrors.NoSingleOverload($"The call is ambiguous between {BodyBinder.Signature(best.Method)} and {BodyBinder.Signature(other.Method)} for ({Shown(view)}).");
		return best;

		// The arguments' types as a message shows them, a named one with its name: 'count: int'.
		string Shown(List<BoundExpression> view) => string.Join(", ", view.Select((a, i) =>
			!names.IsDefault && i < names.Length && names[i] is { } named ? $"{named}: {a.Type.Name}" : a.Type.Name));
	}

	// ── Calls ───────────────────────────────────────────────────────────────────────

	/// <summary>
	/// How to call <paramref name="chosen"/> with arguments like <paramref name="view"/>: each one
	/// converted to its parameter, a <c>params</c> array made in the expanded form, and the
	/// parameters left out given their defaults, as the binder's <c>Arguments</c> does.
	/// </summary>
	static Plan CallPlan(BodyBinder.Candidate chosen, List<BoundExpression> view, bool extension = false, TypeScope? scope = null)
	{
		var parameters = chosen.Parameters;
		var fixedCount = chosen.Expanded ? parameters.Length - 1 : parameters.Length;
		var steps = new Func<ReqqValue[], object?>[parameters.Length];
		// The argument each parameter takes, by name or position (the values come in the order the arguments are written, which is the order they ran in).
		var argumentOf = new int[parameters.Length];
		Array.Fill(argumentOf, -1);
		for (var i = 0; i < view.Count; i++)
			if (chosen.ParameterOf(i) < fixedCount)
				argumentOf[chosen.ParameterOf(i)] = i;

		for (var p = 0; p < fixedCount; p++)
		{
			if (argumentOf[p] is var index and >= 0)
			{
				var convert = Converter(view[index], chosen.Targets[index]);
				// An extension method's receiver reads as empty where the binder would read it so (BodyBinder.ReceiverReadsAsEmpty).
				if (p == 0 && extension && BodyBinder.EmptyElementOf(parameters[0].ParameterType, view[0].Type) is { } element)
				{
					var empty = Array.CreateInstance(element, 0);
					steps[p] = values => values[0].ToObject() is { } receiver ? convert(receiver) : empty;
				}
				else
					steps[p] = values => convert(values[index].ToObject());
			}
			else
			{
				var value = DefaultArgument(parameters[p]);
				steps[p] = _ => value;
			}
		}

		if (chosen.Expanded)
		{
			var arrayType = parameters[^1].ParameterType;
			var indexes = new List<int>();
			for (var i = 0; i < view.Count; i++)
				if (chosen.ParameterOf(i) == fixedCount)
					indexes.Add(i);
			var elements = indexes.ToArray();
			var converters = Array.ConvertAll(elements, i => Converter(view[i], chosen.Targets[i]));
			steps[^1] = values =>
			{
				var array = Array.CreateInstanceFromArrayType(arrayType, converters.Length);
				for (var i = 0; i < converters.Length; i++)
					array.SetValue(converters[i](values[elements[i]].ToObject()), i);
				return array;
			};
		}

		// A Regex made or called with no timeout gets the scope's, as the binder gives it (BodyBinder.RegexTimed).
		var called = chosen.Method;
		object?[]? added = null;
		if (scope is not null && BodyBinder.RegexTimedOverload(called, scope.RegexTimeout, out var addsOptions) is { } timed)
		{
			called = timed;
			added = addsOptions ? [RegexOptions.None, scope.RegexTimeout] : [scope.RegexTimeout];
		}
		// And one it names is held to the scope's.
		else if (scope?.RegexLimit is { } most && BodyBinder.RegexTimeoutParameter(called) is var at and >= 0)
		{
			var named = steps[at];
			steps[at] = values => named(values) is TimeSpan given ? RegexLimit.AtMost(given, most.Ticks) : null;
		}

		switch (called)
		{
			case ConstructorInfo constructor:
			{
				var invoker = ConstructorInvoker.Create(constructor);
				return (_, values) =>
				{
					var args = Evaluate(steps, values);
					if (added is not null)
						args = [.. args, .. added];
					try
					{
						return ReqqValue.FromObject(invoker.Invoke(args.AsSpan()));
					}
					catch (TargetInvocationException e) when (e.InnerException is { } inner)
					{
						ExceptionDispatchInfo.Throw(inner);
						throw;
					}
				};
			}
			case MethodInfo method:
			{
				var invoker = MethodInvoker.Create(method);
				var returnsNothing = method.ReturnType == typeof(void);
				var isStatic = method.IsStatic;
				return (target, values) =>
				{
					var result = added is null
						? Call(invoker, isStatic ? null : target, steps, values)
						: Call(invoker, null, [.. Evaluate(steps, values), .. added]);
					return returnsNothing ? ReqqValue.Null : ReqqValue.FromObject(result);
				};
			}
			default:
				throw new InvalidOperationException("Not a method or constructor.");
		}
	}

	static object?[] Evaluate(Func<ReqqValue[], object?>[] steps, ReqqValue[] values)
	{
		var args = new object?[steps.Length];
		for (var i = 0; i < args.Length; i++)
			args[i] = steps[i](values);
		return args;
	}

	/// <summary>An array element read or written: each index converted to <c>int</c>, the value to the element type.</summary>
	Plan ArrayPlan(Type arrayType, List<BoundExpression> indexes, BoundExpression? value)
	{
		var rank = arrayType.GetArrayRank();
		if (indexes.Count != rank)
			throw ReqqErrors.NoSingleOverload($"A value of type {TypeSymbol.From(arrayType).Name} takes {(rank == 1 ? "1 index" : $"{rank} indexes")}, not {indexes.Count}.");
		var toInt = new Func<object?, object?>[rank];
		for (var i = 0; i < rank; i++)
		{
			if (Conversions.ClassifyImplicit(indexes[i].Type, TypeSymbol.Int, indexes[i] as BoundLiteral) == ConversionKind.None)
				throw ReqqErrors.NoSingleOverload($"An array index is an int, not {indexes[i].Type.Name}.");
			toInt[i] = Converter(indexes[i], TypeSymbol.Int);
		}

		var convert = value is null ? null : Converter(value, TypeSymbol.From(arrayType.GetElementType()!));
		return (target, values) =>
		{
			var array = (Array)target!;
			var at = new int[rank];
			for (var i = 0; i < rank; i++)
				at[i] = (int)toInt[i](values[i].ToObject())!;
			if (convert is null)
				return ReqqValue.FromObject(array.GetValue(at));
			array.SetValue(convert(values[^1].ToObject()), at);
			return ReqqValue.Null;
		};
	}

	/// <summary>The value an optional parameter takes when its argument is left out, as the binder's <c>DefaultArgument</c> gives it.</summary>
	static object? DefaultArgument(ParameterInfo parameter)
	{
		var type = parameter.ParameterType;
		// Raw, as a call that is bound before the script runs has it.
		var value = parameter.RawDefaultValue;
		if (value is null or DBNull or Missing)
			return type.IsValueType && Nullable.GetUnderlyingType(type) is null ? RuntimeHelpers.GetUninitializedObject(type) : null;
		var enumType = Nullable.GetUnderlyingType(type) ?? type;
		if (enumType.IsEnum)
			return value is Enum ? value : Enum.ToObject(enumType, value);
		return DynamicOperations.ConvertTo(ReqqValue.FromObject(value), type).ToObject();
	}

	/// <summary>
	/// A call through <paramref name="invoker"/>. An exception the member throws reaches the script as
	/// itself, as it does from the interpreter's own calls: a <see cref="TargetInvocationException"/>
	/// is unwrapped, stack trace kept.
	/// </summary>
	internal static object? Call(MethodInvoker invoker, object? target, object?[] arguments)
	{
		try
		{
			return invoker.Invoke(target, arguments.AsSpan());
		}
		catch (TargetInvocationException e) when (e.InnerException is { } inner)
		{
			ExceptionDispatchInfo.Throw(inner);
			throw;
		}
	}

	/// <summary>
	/// A call with the arguments <paramref name="steps"/> make of <paramref name="values"/>, in order.
	/// Up to four are passed one by one, through <see cref="MethodInvoker"/>'s own overloads, which
	/// spares an array on every call of a cached site.
	/// </summary>
	static object? Call(MethodInvoker invoker, object? target, Func<ReqqValue[], object?>[] steps, ReqqValue[] values)
	{
		try
		{
			return steps.Length switch
			{
				0 => invoker.Invoke(target),
				1 => invoker.Invoke(target, steps[0](values)),
				2 => invoker.Invoke(target, steps[0](values), steps[1](values)),
				3 => invoker.Invoke(target, steps[0](values), steps[1](values), steps[2](values)),
				4 => invoker.Invoke(target, steps[0](values), steps[1](values), steps[2](values), steps[3](values)),
				_ => invoker.Invoke(target, Evaluate(steps, values).AsSpan()),
			};
		}
		catch (TargetInvocationException e) when (e.InnerException is { } inner)
		{
			ExceptionDispatchInfo.Throw(inner);
			throw;
		}
	}

	// ── Conversions ─────────────────────────────────────────────────────────────────

	/// <summary>
	/// How a value of <paramref name="argument"/>'s type becomes a <paramref name="to"/> when it runs,
	/// by the implicit conversion overload resolution found for it, as the binder's <c>Convert</c>
	/// would bind it: a reference as it is, a number converted, a constant as the constant it
	/// becomes, a type's own <c>implicit</c> operator called. A value whose type converts no way is
	/// the <see cref="InvalidCastException"/> a conversion from <c>dynamic</c> throws.
	/// </summary>
	internal static Func<object?, object?> Converter(BoundExpression argument, TypeSymbol to)
	{
		// A tuple value converts element by element, as the binder's ConvertTuple does (language design §4),
		// which overload resolution counted on when it chose: each element of the tuple made, then the target's made of them.
		var target = to.IsNullableValue ? to.WithoutNullable : to;
		if (argument is BoundObjectCreation { TupleElements: { IsDefault: false } elements } && argument.Type != target
			&& BodyBinder.TupleTargets(target, elements.Length) is { } targets)
		{
			var converters = elements.Select((e, i) => Converter(e, targets[i])).ToArray();
			var make = Tuples.Factory(target.ClrType);
			return value =>
			{
				var tuple = (ITuple)value!;
				var converted = new object?[converters.Length];
				for (var i = 0; i < converted.Length; i++)
					converted[i] = converters[i](tuple[i]);
				return make(converted);
			};
		}

		return Converter(argument.Type, to, argument as BoundLiteral);
	}

	internal static Func<object?, object?> Converter(TypeSymbol from, TypeSymbol to, BoundLiteral? constant)
	{
		if (ReferenceEquals(from, to))
			return Same;
		switch (Conversions.ClassifyImplicit(from, to, constant))
		{
			case ConversionKind.None:
				return _ => throw new InvalidCastException($"Cannot implicitly convert type '{from.Name}' to '{to.Name}'.");
			case ConversionKind.Identity or ConversionKind.NullLiteral or ConversionKind.ToObject or ConversionKind.ToDynamic
				or ConversionKind.ImplicitReference or ConversionKind.Boxing:
				return Same;
			case ConversionKind.ImplicitConstant when Conversions.IsEnum(to):
			{
				var zero = Enum.ToObject(to.WithoutNullable.ClrType, 0);
				return _ => zero;
			}
			case ConversionKind.ImplicitTuple:
			{
				// Element by element, as the binder's ConvertTupleExpression does; a nullable target takes the boxed tuple as it is.
				var target = to.IsNullableValue ? to.WithoutNullable : to;
				var sources = from.WithoutNullable.TupleElements;
				var targets = target.TupleElements;
				var converters = new Func<object?, object?>[sources.Length];
				for (var i = 0; i < converters.Length; i++)
					converters[i] = Converter(sources[i], targets[i], null);
				var make = Tuples.Factory(target.ClrType);
				return value =>
				{
					// The null of a nullable source, which a lifted conversion gives as null.
					if (value is null)
						return null;
					var tuple = (ITuple)value;
					var converted = new object?[converters.Length];
					for (var i = 0; i < converted.Length; i++)
						converted[i] = converters[i](tuple[i]);
					return make(converted);
				};
			}
			case ConversionKind.ImplicitConstant or ConversionKind.ImplicitNumeric when constant?.Value is { } value
				&& Operators.ConvertConstant(value, to, out _) is { } converted:
				return _ => converted;
			case ConversionKind.UserDefined:
			{
				var user = Conversions.FindUserDefined(from, to, constant, isExplicit: false, isChecked: false)!.Value;
				var before = Converter(from, user.Source, constant);
				var invoker = MethodInvoker.Create(user.Method);
				var after = Converter(user.Lifted ? user.Target : TypeSymbol.From(user.Method.ReturnType), to, null);
				return value =>
				{
					var source = before(value);
					return after(source is null && user.Lifted ? null : Call(invoker, null, [source]));
				};
			}
			default:
			{
				// A numeric conversion that loses nothing, or a nullable one around it or around nothing.
				var target = to.ClrType;
				return value => value is null ? null : DynamicOperations.ConvertTo(ReqqValue.FromObject(value), target).ToObject();
			}
		}
	}

	static readonly Func<object?, object?> Same = static value => value;
}

/// <summary>
/// An argument as the run-time binder sees one whose value is <c>dynamic</c>: only its run-time
/// type, for overload resolution (<see cref="BodyBinder.Resolve"/>). Never in a bound tree.
/// </summary>
sealed class BoundRunTimeValue(TypeSymbol type) : BoundExpression(default, type);
