using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Emit;
using Reqq.Runtime;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;

namespace Reqq.Emit;

// .NET members (.NET interop §2) as C# compiles them: call, callvirt and newobj on the member the
// binder chose. A receiver of a reference type is checked for null first (RQ1004, as in the
// interpreter, before the arguments). A receiver of a value type is passed by address: a variable's
// own, so a member that changes the struct changes the variable, or a temporary copy of any other
// value, as C# does.
sealed partial class MethodCompiler
{
	/// <summary>
	/// Pushes the receiver of <paramref name="use"/> as a member of it needs it: a reference, null-checked,
	/// or a value type's address. Returns the temporary that holds a value-type copy, for the caller to
	/// <see cref="Free"/> after the member is used; <see langword="null"/> when there is none. A null
	/// reference is RQ1004, or with <paramref name="whenNull"/> popped and branched there (a read
	/// that reads null as empty, <see cref="EmptyRead"/>).
	/// </summary>
	LocalBuilder? EmitReceiver(IBoundMemberUse use, Label? whenNull = null)
	{
		if (use.Receiver is not { } receiver)
			return null;

		var type = ClrTypeOf(receiver.Type);
		if (type.IsValueType)
		{
			if (receiver is BoundVariable variable)
			{
				EmitAddress(variable.Variable);
				return null;
			}

			var copy = Spill(receiver);
			il.Emit(OpCodes.Ldloca, copy);
			return copy;
		}

		Emit(receiver);
		var ok = il.DefineLabel();
		il.Emit(OpCodes.Dup);
		il.Emit(OpCodes.Brtrue, ok);
		if (whenNull is { } empty)
		{
			il.Emit(OpCodes.Pop);
			il.Emit(OpCodes.Br, empty);
			il.MarkLabel(ok);
			return null;
		}

		il.Emit(OpCodes.Ldstr, use.ReceiverText);
		il.Emit(OpCodes.Ldstr, use.Action);
		il.Emit(OpCodes.Call, Members.NullReceiver);
		il.Emit(OpCodes.Throw);
		il.MarkLabel(ok);
		return null;
	}

	/// <summary>The address of a variable: of the parameter, the script's field, or the local.</summary>
	void EmitAddress(VariableSymbol variable)
	{
		if (variable.IsCaptured)
		{
			EmitBox(variable);
			il.Emit(OpCodes.Ldflda, ValueOf(variable));
		}
		else if (variable is ParameterSymbol parameter && ParametersAreArguments)
		{
			il.Emit(OpCodes.Ldarga, ArgumentOf(parameter));
		}
		else if (script.FieldOf(variable) is { } field)
		{
			il.Emit(OpCodes.Ldarg_0);
			il.Emit(OpCodes.Ldflda, field);
		}
		else
		{
			il.Emit(OpCodes.Ldloca, LocalOf(variable));
		}
	}

	/// <summary>
	/// Calls <paramref name="method"/> on the receiver on the stack (none for a static method): a
	/// value type's own method directly, one it inherits or implements through <c>constrained.</c>,
	/// a reference's through <c>callvirt</c>.
	/// </summary>
	void EmitCall(MethodInfo method, BoundExpression? receiver)
	{
		if (receiver is null)
		{
			il.Emit(OpCodes.Call, method);
			return;
		}

		var type = ClrTypeOf(receiver.Type);
		if (!type.IsValueType)
		{
			il.Emit(OpCodes.Callvirt, method);
		}
		else if (method.DeclaringType == type)
		{
			il.Emit(OpCodes.Call, method);
		}
		else
		{
			il.Emit(OpCodes.Constrained, type);
			il.Emit(OpCodes.Callvirt, method);
		}
	}

	/// <summary>A method, a property's getter or setter, or an indexer's: the receiver, the arguments, then <paramref name="trailing"/> (a setter's value), then the call.</summary>
	void EmitMemberCall(IBoundMemberUse use, MethodInfo method, ImmutableArray<BoundExpression> arguments, ImmutableArray<BoundExpression> trailing, Label? whenNull = null)
	{
		var copy = EmitReceiver(use, whenNull);
		var references = EmitArguments(method, arguments);
		foreach (var argument in trailing)
			Emit(argument);
		EmitCall(method, use.Receiver);
		WriteBack(references);
		if (copy is not null)
			Free(copy);
	}

	/// <summary>A <see cref="BoundSequence"/>'s stores to its temporaries, not marked as statements: an error stays at the call's place.</summary>
	void EmitSequenceStores(BoundSequence sequence)
	{
		foreach (var assignment in sequence.Assignments)
			EmitStore(assignment.Variable, () => Emit(assignment.Value));
	}

	/// <summary>
	/// Pushes the arguments of a call to <paramref name="method"/>. One that goes to a reference
	/// parameter is a temporary's address, as the interpreter's invoker passes one (.NET interop §2,
	/// <i><c>ref</c> and <c>out</c> arguments</i>: copied in and copied back, so the tiers agree): a
	/// <c>ref</c> variable's value copied in, an <c>out</c> one's the type's default, the value given
	/// to an <c>in</c> parameter. Returns the temporaries, for <see cref="WriteBack"/> after the call.
	/// </summary>
	List<(LocalBuilder Temporary, VariableSymbol? Variable)>? EmitArguments(MethodBase method, ImmutableArray<BoundExpression> arguments)
	{
		List<(LocalBuilder, VariableSymbol?)>? references = null;
		var parameters = method.GetParameters();
		for (var i = 0; i < arguments.Length; i++)
		{
			var argument = arguments[i];
			// Named arguments written before a 'ref' one run before it copies its variable in, as the interpreter's sequence does.
			if (argument is BoundSequence { Value: BoundByReference } sequence)
			{
				EmitSequenceStores(sequence);
				argument = sequence.Value;
			}

			if (!parameters[i].ParameterType.IsByRef)
			{
				Emit(argument);
				continue;
			}

			var type = parameters[i].ParameterType.GetElementType()!;
			var reference = argument as BoundByReference;
			if (reference is { IsOut: true })
				EmitDefault(type);
			else if (reference is not null)
			{
				EmitLoad(reference.Variable!);
				// A 'dynamic' variable is an object to the method.
				if (reference.Variable!.Type!.Kind == TypeKind.Dynamic)
				{
					var value = Spill(typeof(ReqqValue));
					il.Emit(OpCodes.Ldloca, value);
					il.Emit(OpCodes.Call, Members.ToObject);
					Free(value);
				}
			}
			else
				Emit(argument);
			var temporary = Spill(type);
			il.Emit(OpCodes.Ldloca, temporary);
			(references ??= []).Add((temporary, reference?.Variable));
		}

		return references;
	}

	/// <summary>After a call: each <c>ref</c> and <c>out</c> variable takes its temporary's value, which leaves what the call returned on the stack; the temporaries are given back.</summary>
	void WriteBack(List<(LocalBuilder Temporary, VariableSymbol? Variable)>? references)
	{
		if (references is null)
			return;
		foreach (var (temporary, variable) in references)
		{
			if (variable is not null)
			{
				EmitStore(variable, () =>
				{
					il.Emit(OpCodes.Ldloc, temporary);
					if (variable.Type!.Kind == TypeKind.Dynamic)
						il.Emit(OpCodes.Call, Members.FromObject);
				});
			}
			Free(temporary);
		}
	}

	/// <summary>The condition, then the value when it is true, else null: a try-call, a nullable tuple converted to another.</summary>
	void EmitOrNull(BoundOrNull node)
	{
		var failed = il.DefineLabel();
		var done = il.DefineLabel();
		Emit(node.Condition);
		il.Emit(OpCodes.Brfalse, failed);
		Emit(node.Value);
		il.Emit(OpCodes.Br, done);
		il.MarkLabel(failed);
		EmitDefault(ClrTypeOf(node.Type));
		il.MarkLabel(done);
	}

	/// <summary>
	/// A delegate of a .NET method (.NET interop §2, <i>Method groups</i>), as C# makes one: the
	/// receiver (null-checked, RQ1004; a value type's boxed, a copy), or null for a static method,
	/// then <c>ldftn</c>, or <c>ldvirtftn</c> for a virtual method so the receiver's override is
	/// bound, then the delegate's constructor. A static method's is made once, kept in a static field
	/// of the script (<see cref="ScriptBuilder.DelegateCacheOf"/>).
	/// </summary>
	void EmitDelegateCreation(BoundDelegateCreation creation)
	{
		var method = creation.Method;
		var constructor = creation.Type.ClrType.GetConstructor([typeof(object), typeof(IntPtr)])!;
		if (creation.Receiver is not { } receiver)
		{
			// A static method's delegate is made once and kept in a static field, as C# 11 does; the interpreter keeps it as well.
			var cache = script.DelegateCacheOf(method, creation.Type.ClrType);
			var made = il.DefineLabel();
			il.Emit(OpCodes.Ldsfld, cache);
			il.Emit(OpCodes.Dup);
			il.Emit(OpCodes.Brtrue, made);
			il.Emit(OpCodes.Pop);
			il.Emit(OpCodes.Ldnull);
			il.Emit(OpCodes.Ldftn, method);
			il.Emit(OpCodes.Newobj, constructor);
			il.Emit(OpCodes.Dup);
			il.Emit(OpCodes.Stsfld, cache);
			il.MarkLabel(made);
			return;
		}
		else
		{
			var type = ClrTypeOf(receiver.Type);
			if (type.IsValueType)
			{
				Emit(receiver);
				il.Emit(OpCodes.Box, type);
			}
			else
			{
				EmitReceiver(creation);
			}

			if (method.IsVirtual && !method.IsFinal && !(type.IsValueType && method.DeclaringType == type))
			{
				il.Emit(OpCodes.Dup);
				il.Emit(OpCodes.Ldvirtftn, method);
			}
			else
			{
				il.Emit(OpCodes.Ldftn, method);
			}
		}

		il.Emit(OpCodes.Newobj, constructor);
	}

	void EmitFieldAccess(BoundFieldAccess access)
	{
		if (access.Receiver is null)
		{
			il.Emit(OpCodes.Ldsfld, access.Field);
			return;
		}

		var copy = EmitReceiver(access);
		il.Emit(OpCodes.Ldfld, access.Field);
		if (copy is not null)
			Free(copy);
	}

	/// <summary>An array element read, or with <paramref name="store"/>, written.</summary>
	void EmitArrayElement(BoundArrayElement element, BoundExpression? store)
	{
		var empty = store is null ? EmptyRead(element.NullReadsAsEmpty) : null;
		EmitReceiver(element, empty);
		foreach (var index in element.Indices)
			Emit(index);
		if (store is not null)
			Emit(store);

		var arrayType = element.Array.Type.ClrType;
		var elementType = arrayType.GetElementType()!;
		if (arrayType.IsSZArray && store is null)
			EmitLoadElement(elementType);
		else if (arrayType.IsSZArray)
			EmitStoreElement(elementType);
		else
			il.Emit(OpCodes.Call, arrayType.GetMethod(store is null ? "Get" : "Set")!);
		EndEmptyRead(empty, element.Type);
	}

	/// <summary>A property read, an indexer's included; a null receiver that reads as empty gives the default.</summary>
	void EmitPropertyAccess(BoundPropertyAccess access)
	{
		var empty = EmptyRead(access.NullReadsAsEmpty);
		EmitMemberCall(access, access.Property.GetMethod!, access.Arguments, [], empty);
		EndEmptyRead(empty, access.Type);
	}

	/// <summary>
	/// The label a read branches to when its receiver is null and reads as empty (language design
	/// §5), with the receiver popped; <see langword="null"/> when a null receiver is RQ1004.
	/// </summary>
	Label? EmptyRead(bool nullReadsAsEmpty) => nullReadsAsEmpty ? il.DefineLabel() : null;

	/// <summary>Ends a read begun with <see cref="EmptyRead"/>: the read's value, or at <paramref name="empty"/> the default of <paramref name="type"/>.</summary>
	void EndEmptyRead(Label? empty, TypeSymbol type)
	{
		if (empty is not { } label)
			return;
		var end = il.DefineLabel();
		il.Emit(OpCodes.Br, end);
		il.MarkLabel(label);
		EmitDefault(ClrTypeOf(type));
		il.MarkLabel(end);
	}

	/// <summary>
	/// The lifted form of a user-defined operator, as C# compiles it: every operand into a temporary,
	/// the method called on their values when all have one, <see cref="BoundLiftedOperator.WhenNull"/>
	/// otherwise.
	/// </summary>
	void EmitLiftedOperator(BoundLiftedOperator node)
	{
		var operands = node.Operands;
		var locals = new LocalBuilder[operands.Length];
		for (var i = 0; i < operands.Length; i++)
		{
			Emit(operands[i]);
			locals[i] = Rent(ClrTypeOf(operands[i].Type));
			il.Emit(OpCodes.Stloc, locals[i]);
		}

		var someNull = il.DefineLabel();
		var done = il.DefineLabel();
		foreach (var local in locals)
		{
			il.Emit(OpCodes.Ldloca, local);
			il.Emit(OpCodes.Call, HasValue(local));
			il.Emit(OpCodes.Brfalse, someNull);
		}

		var parameters = node.Method.GetParameters();
		List<LocalBuilder>? temporaries = null;
		for (var i = 0; i < locals.Length; i++)
		{
			il.Emit(OpCodes.Ldloca, locals[i]);
			il.Emit(OpCodes.Call, locals[i].LocalType.GetMethod(nameof(Nullable<int>.GetValueOrDefault), Type.EmptyTypes)!);
			// An 'in' parameter takes the value's address, as EmitArguments passes one, and gives the temporary back after the call.
			if (parameters[i].ParameterType.IsByRef)
			{
				var temporary = Spill(parameters[i].ParameterType.GetElementType()!);
				il.Emit(OpCodes.Ldloca, temporary);
				(temporaries ??= []).Add(temporary);
			}
		}

		il.Emit(OpCodes.Call, node.Method);
		if (temporaries is not null)
			foreach (var temporary in temporaries)
				Free(temporary);
		var resultType = ClrTypeOf(node.Type);
		if (node.WhenNull == LiftedNull.Null)
			il.Emit(OpCodes.Newobj, resultType.GetConstructor([node.Method.ReturnType])!);
		il.Emit(OpCodes.Br, done);

		il.MarkLabel(someNull);
		switch (node.WhenNull)
		{
			case LiftedNull.Null:
				EmitDefault(resultType);
				break;
			case LiftedNull.False:
				il.Emit(OpCodes.Ldc_I4_0);
				break;
			default:
				// At least one operand is null here: '=' is true when none has a value, '<>' when one has.
				for (var i = 0; i < locals.Length; i++)
				{
					il.Emit(OpCodes.Ldloca, locals[i]);
					il.Emit(OpCodes.Call, HasValue(locals[i]));
					if (i > 0)
						il.Emit(OpCodes.Or);
				}

				if (node.WhenNull == LiftedNull.Equal)
				{
					il.Emit(OpCodes.Ldc_I4_0);
					il.Emit(OpCodes.Ceq);
				}

				break;
		}

		il.MarkLabel(done);
		foreach (var local in locals)
			Free(local);

		static MethodInfo HasValue(LocalBuilder local) => local.LocalType.GetProperty(nameof(Nullable<int>.HasValue))!.GetMethod!;
	}

	void EmitArrayCreation(BoundArrayCreation creation)
	{
		var elementType = creation.Type.ClrType.GetElementType()!;
		il.Emit(OpCodes.Ldc_I4, creation.Elements.Length);
		il.Emit(OpCodes.Newarr, elementType);
		for (var i = 0; i < creation.Elements.Length; i++)
		{
			il.Emit(OpCodes.Dup);
			il.Emit(OpCodes.Ldc_I4, i);
			Emit(creation.Elements[i]);
			EmitStoreElement(elementType);
		}
	}

	/// <summary>A collection made, then given each element by <c>Add</c>, one at a time; what <c>Add</c> returns is dropped.</summary>
	void EmitCollectionCreation(BoundCollectionCreation creation)
	{
		il.Emit(OpCodes.Newobj, creation.Constructor);
		foreach (var element in creation.Elements)
		{
			il.Emit(OpCodes.Dup);
			Emit(element);
			il.Emit(OpCodes.Callvirt, creation.Add);
			if (creation.Add.ReturnType != typeof(void))
				il.Emit(OpCodes.Pop);
		}
	}

	// The typed element opcodes, as Roslyn emits them. ILVerify rejects 'stelem char' with an int32 on
	// the stack, which is what every value narrower than int32 is there; 'stelem.i2' takes it.
	void EmitLoadElement(Type elementType)
	{
		if (ElementOpCode(elementType, load: true) is { } op)
			il.Emit(op);
		else
			il.Emit(OpCodes.Ldelem, elementType);
	}

	void EmitStoreElement(Type elementType)
	{
		if (ElementOpCode(elementType, load: false) is { } op)
			il.Emit(op);
		else
			il.Emit(OpCodes.Stelem, elementType);
	}

	/// <summary>The opcode for an element of a primitive or reference type; <see langword="null"/> for a struct, which takes the token form.</summary>
	static OpCode? ElementOpCode(Type type, bool load)
	{
		if (!type.IsValueType)
			return load ? OpCodes.Ldelem_Ref : OpCodes.Stelem_Ref;
		if (type.IsEnum)
			type = Enum.GetUnderlyingType(type);
		if (type == typeof(nint) || type == typeof(nuint))
			return load ? OpCodes.Ldelem_I : OpCodes.Stelem_I;
		return Type.GetTypeCode(type) switch
		{
			TypeCode.Boolean or TypeCode.Byte => load ? OpCodes.Ldelem_U1 : OpCodes.Stelem_I1,
			TypeCode.SByte => load ? OpCodes.Ldelem_I1 : OpCodes.Stelem_I1,
			TypeCode.Char or TypeCode.UInt16 => load ? OpCodes.Ldelem_U2 : OpCodes.Stelem_I2,
			TypeCode.Int16 => load ? OpCodes.Ldelem_I2 : OpCodes.Stelem_I2,
			TypeCode.Int32 => load ? OpCodes.Ldelem_I4 : OpCodes.Stelem_I4,
			TypeCode.UInt32 => load ? OpCodes.Ldelem_U4 : OpCodes.Stelem_I4,
			TypeCode.Int64 or TypeCode.UInt64 => load ? OpCodes.Ldelem_I8 : OpCodes.Stelem_I8,
			TypeCode.Single => load ? OpCodes.Ldelem_R4 : OpCodes.Stelem_R4,
			TypeCode.Double => load ? OpCodes.Ldelem_R8 : OpCodes.Stelem_R8,
			_ => null,
		};
	}

	/// <summary>
	/// Loads <paramref name="site"/>, of the operation at <paramref name="node"/>: the program's sites are an array on the script, and each
	/// place has its index. No node for a second load for an operation that has loaded it, or will.
	/// </summary>
	void EmitSite(DynamicSite site, Syntax.Parsing.SyntaxNode? node)
	{
		if (node is { } at)
			script.CannotBuild(at, "what this does with a 'dynamic' or an 'object' is decided as it runs, which a program can't do yet");
		il.Emit(OpCodes.Ldarg_0);
		il.Emit(OpCodes.Ldfld, Members.Sites);
		il.Emit(OpCodes.Ldc_I4, script.SiteOf(site));
		il.Emit(OpCodes.Ldelem_Ref);
	}

	/// <summary>
	/// A member of a dynamic value, or a call with a dynamic argument: the program's site for it,
	/// called as the interpreter calls it. The receiver is evaluated first and passed through
	/// <see cref="DynamicSite.Receive"/> (RQ1004 before the arguments), then the arguments into an
	/// array. A receiver that is a variable is its value as it is, so a struct in it is changed in place.
	/// </summary>
	void EmitDynamicOperation(BoundDynamicOperation operation)
	{
		EmitSite(operation.Site, operation.Syntax);
		Label? end = null;
		if (operation.Receiver is { } receiver)
		{
			il.Emit(OpCodes.Dup);
			Emit(receiver);
			if (operation.Site.NullReadsAsEmpty)
			{
				// A null collection whose type is static reads as the site's Empty, its indexes not evaluated (language design §5).
				var value = Spill(typeof(ReqqValue));
				var present = il.DefineLabel();
				end = il.DefineLabel();
				il.Emit(OpCodes.Ldloca, value);
				il.Emit(OpCodes.Call, Members.IsNull);
				il.Emit(OpCodes.Brfalse, present);
				il.Emit(OpCodes.Pop);
				il.Emit(OpCodes.Callvirt, Members.SiteEmpty);
				il.Emit(OpCodes.Br, end.Value);
				il.MarkLabel(present);
				il.Emit(OpCodes.Ldloc, value);
				Free(value);
			}

			il.Emit(OpCodes.Call, Members.SiteReceive);
		}
		else
		{
			EmitDefault(typeof(ReqqValue));
		}

		il.Emit(OpCodes.Ldc_I4, operation.Arguments.Length);
		il.Emit(OpCodes.Newarr, typeof(ReqqValue));
		for (var i = 0; i < operation.Arguments.Length; i++)
		{
			il.Emit(OpCodes.Dup);
			il.Emit(OpCodes.Ldc_I4, i);
			Emit(operation.Arguments[i]);
			il.Emit(OpCodes.Stelem, typeof(ReqqValue));
		}

		il.Emit(OpCodes.Callvirt, Members.SiteInvoke);
		if (end is { } label)
			il.MarkLabel(label);
	}

	/// <summary><c>target = value</c> for a field, a property or indexer, or an array element: the receiver and indexes, the value, the store.</summary>
	void EmitMemberAssignment(BoundMemberAssignment assignment)
	{
		switch (assignment.Target)
		{
			case BoundFieldAccess access when access.Receiver is null:
				Emit(assignment.Value);
				il.Emit(OpCodes.Stsfld, access.Field);
				return;
			case BoundFieldAccess access:
			{
				// The binder allows only a variable as a value-type receiver here, so there is no copy to free.
				EmitReceiver(access);
				Emit(assignment.Value);
				il.Emit(OpCodes.Stfld, access.Field);
				return;
			}
			case BoundPropertyAccess access:
				EmitMemberCall(access, access.Property.SetMethod!, access.Arguments, [assignment.Value]);
				return;
			case BoundArrayElement element:
				EmitArrayElement(element, assignment.Value);
				return;
			default:
				throw new InvalidOperationException($"Not an assignment target the IL tier knows: {assignment.Target.GetType().Name}.");
		}
	}
}
