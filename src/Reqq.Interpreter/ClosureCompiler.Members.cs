using System.Buffers;
using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using Reqq.Runtime;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;

namespace Reqq.Interpreter;

// .NET members (.NET interop §2). Methods, constructors and property accessors are called through
// MethodInvoker and ConstructorInvoker: reflection without most of its cost, and without
// Reflection.Emit, so this tier still runs under Native AOT. Arguments are boxed on the way in;
// a typed fast path for common shapes can come later, with benchmarks.
//
// A value type that is not a primitive is held as a box in a ReqqValue. A member called on a
// variable uses the variable's own box, so a method that changes the struct changes the variable,
// as in C#. Every other read of such a variable copies the box (see Variable), so two variables
// never share one. A variable in the IL tier's cell gives a copy, which StoreBack puts back.
sealed partial class ClosureCompiler
{
	static readonly Func<object, object> CloneBox =
		typeof(object).GetMethod("MemberwiseClone", BindingFlags.NonPublic | BindingFlags.Instance)!.CreateDelegate<Func<object, object>>();

	/// <summary>A variable read as a value: a mutable struct is copied, so the reader gets its own box.</summary>
	Eval<ReqqValue> Variable(VariableSymbol variable)
	{
		var load = Load(variable);
		if (!NeedsCopy(variable.Type!))
			return load;
		return m =>
		{
			var value = load(m);
			return value.IsNull ? value : ReqqValue.FromObject(CloneBox(value.AsReference!));
		};
	}

	/// <summary>
	/// Whether a value of the type is a box something could change: a struct that is not a
	/// primitive (held inline), an enum or <c>decimal</c>, and is not <c>readonly</c>.
	/// </summary>
	static bool NeedsCopy(TypeSymbol type)
	{
		if (type.Kind != TypeKind.Clr)
			return false;
		var clr = Nullable.GetUnderlyingType(type.ClrType) ?? type.ClrType;
		return clr.IsValueType && !clr.IsPrimitive && !clr.IsEnum && clr != typeof(decimal)
			&& !clr.IsDefined(typeof(IsReadOnlyAttribute), inherit: false);
	}

	/// <summary>A receiver: a variable in place (its own box, for a struct), anything else as a value.</summary>
	Eval<ReqqValue> Receiver(BoundExpression receiver) =>
		receiver is BoundVariable variable ? Load(variable.Variable) : Expression(receiver);

	/// <summary>
	/// What a member used in place on <paramref name="receiver"/> does after it: a variable in the IL tier's cell (a top-level
	/// one a lambda captures or an <c>interpret</c> lists, or in a program that may move a procedure's that a lambda captures,
	/// <see cref="IsTyped"/>) of a struct something could change takes back the box the member changed. That cell
	/// (<see cref="VariableCell{T}"/>) holds the struct itself and gives a boxed copy, so a change to the copy would be lost,
	/// where the IL tier changes the struct in the cell; this tier's own cell gets its own box back. Null for any other receiver.
	/// </summary>
	Action<Machine, object?>? StoreBack(BoundExpression? receiver)
	{
		if (receiver is not BoundVariable { Variable: { IsCaptured: true } variable } || !NeedsCopy(variable.Type!))
			return null;
		if (variable.Owner is null)
		{
			var slot = variable.Slot;
			return (m, box) => Unsafe.As<VariableCell>(m.Globals[slot].AsReference!).Store(ReqqValue.FromObject(box));
		}

		if (!IsTyped(variable))
			return null;
		var cell = CellOf(variable);
		return (m, box) => cell(m).Store(ReqqValue.FromObject(box));
	}

	/// <summary>The receiver of <paramref name="use"/> as the object a member is used on, null-checked (RQ1004) for a reference type; <see langword="null"/> for a static member.</summary>
	Func<Machine, object?>? Target(IBoundMemberUse use)
	{
		if (use.Receiver is not { } receiver)
			return null;
		var value = Receiver(receiver);
		if (!IsReference(receiver.Type))
			return m => value(m).ToObject();

		var text = use.ReceiverText;
		var action = use.Action;
		return m =>
		{
			var target = value(m);
			if (target.IsNull)
				throw ReqqErrors.NullReceiver(text, action);
			return target.AsReference;
		};
	}

	/// <summary>The arguments of a call, evaluated in order into one array.</summary>
	Func<Machine, object?[]> Arguments(IReadOnlyList<BoundExpression> arguments)
	{
		var values = new Eval<ReqqValue>[arguments.Count];
		for (var i = 0; i < values.Length; i++)
			values[i] = Expression(arguments[i]);
		return m =>
		{
			var result = new object?[values.Length];
			for (var i = 0; i < result.Length; i++)
				result[i] = values[i](m).ToObject();
			return result;
		};
	}

	/// <summary>What a member gave back, as a value of its static type.</summary>
	static Func<object?, ReqqValue> Wrap(TypeSymbol type) =>
		IsReference(type) ? ReqqValue.FromReference : ReqqValue.FromObject;

	static Eval<ReqqValue> Default(BoundDefault node) => DefaultOf(node.Type);

	/// <summary>
	/// The slots of <paramref name="variables"/> that start at their type's default rather than null:
	/// every variable of a value type but a parameter (language design §4: every declared variable is
	/// initialized, to <c>default(T)</c>), as the IL tier's locals and fields do. A cleared slot is
	/// null, which reads as empty, not as <c>0</c> or <c>false</c>, and a struct's members need a box.
	/// </summary>
	static (int Slot, Eval<ReqqValue> Value)[] SlotDefaults(IEnumerable<VariableSymbol> variables)
	{
		List<(int, Eval<ReqqValue>)>? defaults = null;
		foreach (var variable in variables)
			if (variable is not ParameterSymbol && variable.Type is { Kind: TypeKind.Clr } type && type.ClrType.IsValueType && !type.IsNullableValue)
				(defaults ??= []).Add((variable.Slot, DefaultOf(type)));
		return defaults is null ? [] : [.. defaults];
	}

	/// <summary>The default value of <paramref name="symbol"/>: null for a reference or nullable type, a fresh box each time for a struct something could change.</summary>
	static Eval<ReqqValue> DefaultOf(TypeSymbol symbol)
	{
		var type = symbol.ClrType;
		if (!type.IsValueType || Nullable.GetUnderlyingType(type) is not null)
			return m => ReqqValue.Null;
		if (!NeedsCopy(symbol))
		{
			var value = ReqqValue.FromObject(RuntimeHelpers.GetUninitializedObject(type));
			return m => value;
		}

		// A fresh box each time: a struct's default is never shared.
		return m => ReqqValue.FromObject(RuntimeHelpers.GetUninitializedObject(type));
	}

	Eval<ReqqValue> FieldAccess(BoundFieldAccess access)
	{
		var field = access.Field;
		var target = Target(access);
		var wrap = Wrap(access.Type);
		if (target is null)
			return m => wrap(field.GetValue(null));
		return m => wrap(field.GetValue(target(m)));
	}

	Eval<ReqqValue> PropertyAccess(BoundPropertyAccess access)
	{
		var getter = MethodInvoker.Create(access.Property.GetMethod!);
		var wrap = Wrap(access.Type);
		if (access.NullReadsAsEmpty)
		{
			var receiver = Receiver(access.Receiver!);
			var empty = DefaultOf(access.Type);
			var values = access.Arguments.IsEmpty ? null : Arguments(access.Arguments);
			return m =>
			{
				var obj = receiver(m);
				if (obj.IsNull)
					return empty(m);
				return wrap(Invoke(getter, obj.AsReference, values?.Invoke(m)));
			};
		}

		var target = Target(access);
		// A getter may change the struct it is called on, as it does on the IL tier.
		if (StoreBack(access.Receiver) is { } store)
		{
			var given = access.Arguments.IsEmpty ? null : Arguments(access.Arguments);
			return m =>
			{
				// The struct after the indexes, which may change it through a lambda: the IL tier calls on it in its cell.
				var indexes = given?.Invoke(m);
				var obj = target!(m);
				try
				{
					return wrap(Invoke(getter, obj, indexes));
				}
				finally
				{
					store(m, obj);
				}
			};
		}

		if (access.Arguments.IsEmpty)
			return m => wrap(Invoke(getter, target?.Invoke(m)));

		var arguments = Arguments(access.Arguments);
		return m =>
		{
			var obj = target?.Invoke(m);
			return wrap(Invoke(getter, obj, arguments(m)));
		};
	}

	Eval<ReqqValue> ArrayElement(BoundArrayElement element)
	{
		// A null array that reads as empty gives the element default; its indices are not evaluated.
		var target = element.NullReadsAsEmpty ? null : Target(element)!;
		var receiver = element.NullReadsAsEmpty ? Receiver(element.Array) : null;
		var empty = DefaultOf(element.Type);
		var wrap = Wrap(element.Type);
		if (element.Indices.Length == 1)
		{
			var index = Expression(element.Indices[0]);
			return m =>
			{
				if (ArrayOf(m) is not { } array)
					return empty(m);
				return wrap(array.GetValue(index(m).AsInt32));
			};
		}

		var indices = Indices(element);
		return m =>
		{
			if (ArrayOf(m) is not { } array)
				return empty(m);
			return wrap(array.GetValue(indices(m)));
		};

		Array? ArrayOf(Machine m) => target is not null ? (Array)target(m)! : (Array?)receiver!(m).AsReference;
	}

	Func<Machine, int[]> Indices(BoundArrayElement element)
	{
		var indices = new Eval<ReqqValue>[element.Indices.Length];
		for (var i = 0; i < indices.Length; i++)
			indices[i] = Expression(element.Indices[i]);
		return m =>
		{
			var result = new int[indices.Length];
			for (var i = 0; i < result.Length; i++)
				result[i] = indices[i](m).AsInt32;
			return result;
		};
	}

	/// <summary>
	/// The delegate of each static method as each delegate type, made by the first site that needs it
	/// and shared by every site after, as C# 11 caches a static method group's delegate. The IL tier
	/// keeps it in a static field (<c>ScriptBuilder.DelegateCacheOf</c>), so <c>=</c> on two of them
	/// is <see langword="true"/> in both tiers. A delegate of a static method holds nothing of a run.
	/// </summary>
	readonly Dictionary<(MethodInfo Method, Type Type), StrongBox<Delegate?>> staticDelegates = [];

	/// <summary>
	/// A delegate of a .NET method (.NET interop §2, <i>Method groups</i>), made by reflection as the
	/// IL tier's <c>ldftn</c> and <c>newobj</c> make it: on the receiver, evaluated now and checked for
	/// null (RQ1004), a value type's as a boxed copy. A virtual method is bound to the receiver's
	/// override, as <c>ldvirtftn</c> binds it. A static method's is made once (<see cref="staticDelegates"/>).
	/// </summary>
	Eval<ReqqValue> DelegateCreation(BoundDelegateCreation creation)
	{
		var type = creation.Type.ClrType;
		var method = creation.Method;
		if (creation.Receiver is not { } receiver)
		{
			if (!staticDelegates.TryGetValue((method, type), out var cache))
				staticDelegates[(method, type)] = cache = new();
			return m => ReqqValue.FromReference(cache.Value ??= method.CreateDelegate(type));
		}

		// Expression, not Receiver: a struct variable is copied, as C# boxes a copy for the delegate.
		var value = Expression(receiver);
		var text = ((IBoundMemberUse)creation).ReceiverText;
		var action = creation.Action;
		return m =>
		{
			var target = value(m);
			if (target.IsNull)
				throw ReqqErrors.NullReceiver(text, action);
			return ReqqValue.FromReference(method.CreateDelegate(type, target.ToObject()));
		};
	}

	/// <summary>Room for the arguments of a delegate call on the stack: most calls have up to four.</summary>
	[InlineArray(4)]
	struct FewArguments
	{
		ReqqValue first;
	}

	/// <summary>
	/// A call of a delegate's <c>Invoke</c> (<c>f(3)</c>). The delegate made for one of this tier's own
	/// lambdas runs the lambda's code with the arguments as they are (#6): no boxing on the way
	/// in or out, and no <see cref="MethodInvoker"/>. Any other delegate (a method group, one .NET made,
	/// one .NET combined with <c>Delegate.Combine</c>) is called through its <c>Invoke</c> as before.
	/// </summary>
	/// <remarks>
	/// The values must come out as <c>Invoke</c> would give them, or the tiers disagree. The arguments
	/// already hold the delegate's parameter types; <see cref="Thunk.Direct"/> gives a <c>dynamic</c>
	/// parameter its own form. A result of a reference type is what <c>Invoke</c>'s return gives: an
	/// inline value from a lambda whose result is <c>dynamic</c> becomes the boxed <c>object</c>.
	/// </remarks>
	Eval<ReqqValue> DelegateCall(BoundMethodCall call)
	{
		var invoker = MethodInvoker.Create(call.Method);
		var target = Target(call)!;
		var values = new Eval<ReqqValue>[call.Arguments.Length];
		for (var i = 0; i < values.Length; i++)
			values[i] = Expression(call.Arguments[i]);
		var returns = call.Method.ReturnType;
		var isVoid = returns == typeof(void);
		var isReference = !isVoid && !returns.IsValueType;
		var wrap = Wrap(isVoid ? TypeSymbol.Object : call.Type);
		return m =>
		{
			var callee = (Delegate)target(m)!;
			var count = values.Length;
			var few = default(FewArguments);
			var rented = count > 4 ? ArrayPool<ReqqValue>.Shared.Rent(count) : null;
			var arguments = rented is null ? ((Span<ReqqValue>)few)[..count] : rented.AsSpan(0, count);
			for (var i = 0; i < count; i++)
				arguments[i] = values[i](m);

			ReqqValue result;
			// The thunk's own delegate only: another one over it may bind another method, and a combined
			// one (whose Target is its last) is never the thunk's own.
			if (callee.Target is Thunk thunk && ReferenceEquals(thunk.Own, callee))
			{
				var value = thunk.Direct(arguments);
				result = isVoid ? ReqqValue.Null : isReference ? ReqqValue.FromReference(value.ToObject()) : value;
			}
			else
				result = wrap(Invoke(invoker, callee, arguments));

			// An error leaves a rented array to the GC instead: the pool does without it.
			if (rented is not null)
			{
				arguments.Clear();
				ArrayPool<ReqqValue>.Shared.Return(rented);
			}
			return result;
		};
	}

	Eval<ReqqValue> MethodCall(BoundMethodCall call)
	{
		if (call.Receiver is not null && call.Method.DeclaringType?.BaseType == typeof(MulticastDelegate) && call.Method.Name == "Invoke"
			&& CopyBack(call.Arguments) is null)
			return DelegateCall(call);

		var invoker = MethodInvoker.Create(call.Method);
		var target = Target(call);
		var wrap = Wrap(call.Type.Kind == TypeKind.Void ? TypeSymbol.Object : call.Type);
		var arguments = Arguments(call.Arguments);
		if (StoreBack(call.Receiver) is { } store)
		{
			var copyBack = CopyBack(call.Arguments);
			return m =>
			{
				// The struct after the arguments, which may change it through a lambda: the IL tier calls on it in its cell.
				var values = arguments(m);
				var obj = target!(m);
				try
				{
					var result = wrap(Invoke(invoker, obj, values));
					copyBack?.Invoke(m, values);
					return result;
				}
				finally
				{
					store(m, obj);
				}
			};
		}

		if (CopyBack(call.Arguments) is { } back)
		{
			return m =>
			{
				var obj = target?.Invoke(m);
				var values = arguments(m);
				var result = wrap(Invoke(invoker, obj, values));
				back(m, values);
				return result;
			};
		}

		return m =>
		{
			var obj = target?.Invoke(m);
			return wrap(Invoke(invoker, obj, arguments(m)));
		};
	}

	/// <summary>
	/// What a call's <c>ref</c> and <c>out</c> arguments do after it returns: each variable takes the
	/// value the method left in the argument array, which the invoker updates (.NET interop §2,
	/// <i><c>ref</c> and <c>out</c> arguments</i>: copied in and copied back, as the IL tier does).
	/// <see langword="null"/> for a call with none. A method that throws writes nothing back.
	/// </summary>
	Action<Machine, object?[]>? CopyBack(ImmutableArray<BoundExpression> arguments)
	{
		List<(int Index, Action<Machine, ReqqValue> Store, Func<object?, ReqqValue> Wrap)>? writes = null;
		for (var i = 0; i < arguments.Length; i++)
			// A 'ref' after named arguments written before it is wrapped in their sequence (BodyBinder.Arguments).
			if ((arguments[i] is BoundSequence { Value: var value } ? value : arguments[i]) is BoundByReference reference)
				(writes ??= []).Add((i, Store(reference.Variable!), Wrap(reference.Type)));
		if (writes is null)
			return null;

		var each = writes.ToArray();
		return (m, values) =>
		{
			foreach (var (index, store, wrap) in each)
				store(m, wrap(values[index]));
		};
	}

	/// <summary>A <c>ref</c> argument's value going in, the variable's own (a mutable struct copied, as any read copies it); nothing for an <c>out</c> one, which the invoker passes as the type's default.</summary>
	Eval<ReqqValue> ByReference(BoundByReference reference) =>
		reference.IsOut ? (m => ReqqValue.Null) : Variable(reference.Variable!);

	/// <summary>
	/// The assignments, then the value (named arguments evaluated in the order written). The
	/// assignments are not statements: they leave the place an error is reported at to the call's own.
	/// </summary>
	Eval<ReqqValue> Sequence(BoundSequence node)
	{
		var stores = new (Action<Machine, ReqqValue> Store, Eval<ReqqValue> Value)[node.Assignments.Length];
		for (var i = 0; i < stores.Length; i++)
			stores[i] = (Store(node.Assignments[i].Variable), Expression(node.Assignments[i].Value));
		var value = Expression(node.Value);
		return m =>
		{
			foreach (var (store, assigned) in stores)
				store(m, assigned(m));
			return value(m);
		};
	}

	/// <summary>A try-call: the hidden variable's value as a <c>T?</c> when the method returned <see langword="true"/>, else null.</summary>
	Eval<ReqqValue> TryCall(BoundTryCall node)
	{
		var succeeded = Condition(node.Call);
		var value = Expression(node.Value);
		return m => succeeded(m) ? value(m) : ReqqValue.Null;
	}

	/// <summary>The lifted form of a user-defined operator: a null operand gives <see cref="BoundLiftedOperator.WhenNull"/>, and the method sees only values.</summary>
	Eval<ReqqValue> LiftedOperator(BoundLiftedOperator node)
	{
		var invoker = MethodInvoker.Create(node.Method);
		var wrap = Wrap(TypeSymbol.From(node.Method.ReturnType));
		var arguments = Arguments(node.Operands);
		var whenNull = node.WhenNull;
		return m =>
		{
			var values = arguments(m);
			var nulls = 0;
			foreach (var value in values)
				if (value is null)
					nulls++;
			if (nulls == 0)
				return wrap(Invoke(invoker, null, values));
			return whenNull switch
			{
				LiftedNull.Null => ReqqValue.Null,
				LiftedNull.False => ReqqValue.From(false),
				LiftedNull.Equal => ReqqValue.From(nulls == values.Length),
				_ => ReqqValue.From(nulls != values.Length),
			};
		};
	}

	Eval<ReqqValue> ObjectCreation(BoundObjectCreation creation)
	{
		var invoker = ConstructorInvoker.Create(creation.Constructor);
		var wrap = Wrap(creation.Type);
		var arguments = Arguments(creation.Arguments);
		var back = CopyBack(creation.Arguments);
		return m =>
		{
			var values = arguments(m);
			try
			{
				var made = wrap(invoker.Invoke(values.AsSpan()));
				back?.Invoke(m, values);
				return made;
			}
			catch (TargetInvocationException e) when (e.InnerException is { } inner)
			{
				ExceptionDispatchInfo.Throw(inner);
				throw;
			}
		};
	}

	/// <summary>
	/// A member of a dynamic value, or a call with a dynamic argument: the receiver first, checked
	/// for null before the arguments, then the arguments, then the site, which the IL tier calls too.
	/// A receiver that is a variable is its own value, so a struct in it is changed in place.
	/// </summary>
	Eval<ReqqValue> DynamicOperation(BoundDynamicOperation operation)
	{
		var site = operation.Site;
		var receiver = operation.Receiver is { } r ? Receiver(r) : null;
		var arguments = new Eval<ReqqValue>[operation.Arguments.Length];
		for (var i = 0; i < arguments.Length; i++)
			arguments[i] = Expression(operation.Arguments[i]);
		var empty = site.NullReadsAsEmpty;
		return m =>
		{
			var target = ReqqValue.Null;
			if (receiver is not null)
			{
				target = receiver(m);
				// A null collection whose type is static reads as empty, its indexes not evaluated (language design §5).
				if (empty && target.IsNull)
					return site.Empty;
				target = site.Receive(target);
			}

			var values = new ReqqValue[arguments.Length];
			for (var i = 0; i < values.Length; i++)
				values[i] = arguments[i](m);
			return site.Invoke(target, values);
		};
	}

	Eval<ReqqValue> ArrayCreation(BoundArrayCreation creation)
	{
		var arrayType = creation.Type.ClrType;
		var elements = Arguments(creation.Elements);
		return m =>
		{
			var values = elements(m);
			var array = Array.CreateInstanceFromArrayType(arrayType, values.Length);
			for (var i = 0; i < values.Length; i++)
				array.SetValue(values[i], i);
			return ReqqValue.FromReference(array);
		};
	}

	/// <summary>
	/// A collection made, then given each element by <c>Add</c>: each element is evaluated and added
	/// before the next is evaluated, as the IL tier does and C# does for a collection expression.
	/// </summary>
	Eval<ReqqValue> CollectionCreation(BoundCollectionCreation creation)
	{
		var constructor = ConstructorInvoker.Create(creation.Constructor);
		var add = MethodInvoker.Create(creation.Add);
		var elements = new Eval<ReqqValue>[creation.Elements.Length];
		for (var i = 0; i < elements.Length; i++)
			elements[i] = Expression(creation.Elements[i]);
		return m =>
		{
			object collection;
			try
			{
				collection = constructor.Invoke()!;
			}
			catch (TargetInvocationException e) when (e.InnerException is { } inner)
			{
				ExceptionDispatchInfo.Throw(inner);
				throw;
			}

			foreach (var element in elements)
			{
				// One argument, as a span: no array for each element.
				var value = element(m);
				Invoke(add, collection, new ReadOnlySpan<ReqqValue>(in value));
			}
			return ReqqValue.FromReference(collection);
		};
	}

	/// <summary>
	/// A call through <paramref name="invoker"/>. An exception the member throws reaches the script as
	/// itself, as it would from C#: an invoker that wraps it in <see cref="TargetInvocationException"/>
	/// is unwrapped, stack trace kept.
	/// </summary>
	static object? Invoke(MethodInvoker invoker, object? target, object?[]? arguments = null)
	{
		try
		{
			return arguments is null or { Length: 0 } ? invoker.Invoke(target) : invoker.Invoke(target, arguments.AsSpan());
		}
		catch (TargetInvocationException e) when (e.InnerException is { } inner)
		{
			ExceptionDispatchInfo.Throw(inner);
			throw;
		}
	}

	/// <summary>
	/// A call through <paramref name="invoker"/> with <paramref name="arguments"/> as values: up to four
	/// are passed one by one, which <see cref="MethodInvoker"/> takes without an array. An exception is
	/// unwrapped as in the other overload.
	/// </summary>
	static object? Invoke(MethodInvoker invoker, object? target, scoped ReadOnlySpan<ReqqValue> arguments)
	{
		try
		{
			switch (arguments.Length)
			{
				case 0:
					return invoker.Invoke(target);
				case 1:
					return invoker.Invoke(target, arguments[0].ToObject());
				case 2:
					return invoker.Invoke(target, arguments[0].ToObject(), arguments[1].ToObject());
				case 3:
					return invoker.Invoke(target, arguments[0].ToObject(), arguments[1].ToObject(), arguments[2].ToObject());
				case 4:
					return invoker.Invoke(target, arguments[0].ToObject(), arguments[1].ToObject(), arguments[2].ToObject(), arguments[3].ToObject());
			}

			var boxed = new object?[arguments.Length];
			for (var i = 0; i < boxed.Length; i++)
				boxed[i] = arguments[i].ToObject();
			return invoker.Invoke(target, boxed.AsSpan());
		}
		catch (TargetInvocationException e) when (e.InnerException is { } inner)
		{
			ExceptionDispatchInfo.Throw(inner);
			throw;
		}
	}

	// ── Assignment ──────────────────────────────────────────────────────────────────

	/// <summary><c>target = value</c> for a member or an element: the receiver and indexes first, then the value, then the store.</summary>
	Code MemberAssignment(BoundMemberAssignment assignment)
	{
		var value = Expression(assignment.Value);
		switch (assignment.Target)
		{
			case BoundFieldAccess access:
			{
				var field = access.Field;
				var target = Target(access);
				if (StoreBack(access.Receiver) is { } store)
				{
					// A struct in a cell is read after the value, which may change it through a lambda: the IL tier stores into
					// the struct in its cell. Reading a variable has no other effect, and a struct is never null.
					return m =>
					{
						m.Current = assignment;
						var item = value(m).ToObject();
						var obj = target!(m);
						field.SetValue(obj, item);
						store(m, obj);
						return Flow.Normal;
					};
				}

				return m =>
				{
					m.Current = assignment;
					var obj = target?.Invoke(m);
					field.SetValue(obj, value(m).ToObject());
					return Flow.Normal;
				};
			}
			case BoundPropertyAccess access:
			{
				var setter = MethodInvoker.Create(access.Property.SetMethod!);
				var target = Target(access);
				var arguments = new List<BoundExpression>(access.Arguments) { assignment.Value };
				var values = Arguments(arguments);
				if (StoreBack(access.Receiver) is { } store)
				{
					// The struct after the indexes and the value, as for a field above.
					return m =>
					{
						m.Current = assignment;
						var given = values(m);
						var obj = target!(m);
						try
						{
							Invoke(setter, obj, given);
						}
						finally
						{
							store(m, obj);
						}
						return Flow.Normal;
					};
				}

				return m =>
				{
					m.Current = assignment;
					var obj = target?.Invoke(m);
					Invoke(setter, obj, values(m));
					return Flow.Normal;
				};
			}
			case BoundArrayElement element:
			{
				var target = Target(element)!;
				var indices = Indices(element);
				return m =>
				{
					m.Current = assignment;
					var array = (Array)target(m)!;
					var at = indices(m);
					var item = value(m).ToObject();
					// A covariant array (a string[] seen as object[]) refuses an item of another type with the
					// exception stelem.ref throws in the IL tier, where SetValue throws InvalidCastException.
					// SetValue checks the index first, as stelem.ref does, so only its type failure is renamed.
					try
					{
						if (at.Length == 1)
							array.SetValue(item, at[0]);
						else
							array.SetValue(item, at);
					}
					catch (InvalidCastException)
					{
						throw new ArrayTypeMismatchException();
					}
					return Flow.Normal;
				};
			}
			default:
				throw new InvalidOperationException($"Not an assignment target the interpreter knows: {assignment.Target.GetType().Name}.");
		}
	}
}
