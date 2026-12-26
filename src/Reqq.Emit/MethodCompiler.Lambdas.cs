using System.Reflection.Emit;
using Reqq.Runtime;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;

namespace Reqq.Emit;

// Lambdas (.NET interop §2, Lambdas and delegates), as C# compiles them: a variable a lambda
// captures lives in a box (VariableCell<T>, C#'s StrongBox<T> with a way in for interpreted code),
// which its owner's method makes when it starts, so every lambda made in that call shares it, by
// reference, and it outlives the call. A lambda's body is a method of the script
// (ScriptBuilder.LambdaOf), whose first argument is its closure: the boxes it was made with.
// Top-level variables need no box for a lambda: its use hoists them to fields. One an interpret
// lists (language design §9) is in a box, in its field, made when the top level starts, as the
// code of the interpret gets the box itself.
sealed partial class MethodCompiler
{
	/// <summary>The boxes of this method's own captured variables; in the entry of a loop of a lambda, those the lambda was made with too.</summary>
	readonly Dictionary<VariableSymbol, LocalBuilder> boxes = [];

	/// <summary>The box a captured variable lives in: <see cref="VariableCell{T}"/> of the type that holds its value.</summary>
	public static Type BoxOf(VariableSymbol variable) => variable.CellType;

	/// <summary>The argument a parameter is: from 1 in a procedure, from 2 in a lambda's body, after its closure.</summary>
	short ArgumentOf(ParameterSymbol parameter) =>
		(short)(procedure!.Parameters.IndexOf(parameter) + (procedure is LambdaSymbol ? 2 : 1));

	/// <summary>
	/// At the start of the method, a box for each of its variables a lambda captures or an <c>interpret</c>
	/// lists, a parameter's holding its argument; at the top level, one in the field of each top-level
	/// variable an <c>interpret</c> lists.
	/// </summary>
	void MakeBoxes()
	{
		if (procedure is null)
		{
			foreach (var variable in script.Program.Variables)
			{
				if (!variable.IsCaptured)
					continue;
				il.Emit(OpCodes.Ldarg_0);
				il.Emit(OpCodes.Newobj, BoxOf(variable).GetConstructor(Type.EmptyTypes)!);
				il.Emit(OpCodes.Stfld, script.FieldOf(variable)!);
			}

			return;
		}

		foreach (var variable in procedure.Variables)
		{
			if (!variable.IsCaptured)
				continue;
			var box = BoxOf(variable);
			if (variable is ParameterSymbol parameter)
			{
				if (machine is null)
				{
					il.Emit(OpCodes.Ldarg, ArgumentOf(parameter));
				}
				else
				{
					// In a state machine's step: the argument the start stored in the machine.
					il.Emit(OpCodes.Ldarg, machine.MachineArgument);
					il.Emit(OpCodes.Ldfld, machine.Parameters[procedure.Parameters.IndexOf(parameter)]);
				}

				il.Emit(OpCodes.Newobj, box.GetConstructor([ClrTypeOf(variable.Type!)])!);
			}
			else
			{
				il.Emit(OpCodes.Newobj, box.GetConstructor(Type.EmptyTypes)!);
			}

			var local = Declare(box);
			Name(local, variable);
			il.Emit(OpCodes.Stloc, local);
			boxes[variable] = local;
		}
	}

	/// <summary>Pushes the box of a captured variable: a top-level one's field, this method's own, or its closure's field for it.</summary>
	void EmitBox(VariableSymbol variable)
	{
		if (variable.Owner is null)
		{
			il.Emit(OpCodes.Ldarg_0);
			il.Emit(OpCodes.Ldfld, script.FieldOf(variable)!);
			return;
		}

		if (boxes.TryGetValue(variable, out var local))
		{
			il.Emit(OpCodes.Ldloc, local);
			return;
		}

		var lambda = (LambdaSymbol)procedure!;
		il.Emit(OpCodes.Ldarg_1);
		il.Emit(OpCodes.Ldfld, script.LambdaOf(lambda).Captures[lambda.Captures.IndexOf(variable)]);
	}

	/// <summary>The field of a box that holds the variable's value.</summary>
	static System.Reflection.FieldInfo ValueOf(VariableSymbol variable) => BoxOf(variable).GetField(nameof(VariableCell<int>.Value))!;

	/// <summary>A lambda: a new closure, with the script and the boxes of its captured variables as they are here, and a delegate of its <c>Invoke</c>.</summary>
	void EmitLambda(BoundLambda node)
	{
		var built = EmitClosure(node.Lambda);
		il.Emit(OpCodes.Ldftn, built.Invoke);
		il.Emit(OpCodes.Newobj, built.DelegateConstructor);
	}

	/// <summary>A new closure of <paramref name="lambda"/>, with the script and the boxes of its captured variables as they are here.</summary>
	LambdaBuilder EmitClosure(LambdaSymbol lambda)
	{
		var built = script.LambdaOf(lambda);
		il.Emit(OpCodes.Newobj, built.Constructor);
		il.Emit(OpCodes.Dup);
		il.Emit(OpCodes.Ldarg_0);
		il.Emit(OpCodes.Stfld, built.Script);
		for (var i = 0; i < built.Captures.Length; i++)
		{
			il.Emit(OpCodes.Dup);
			EmitBox(lambda.Captures[i]);
			il.Emit(OpCodes.Stfld, built.Captures[i]);
		}

		return built;
	}
}
