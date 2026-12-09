using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using Reqq.Runtime;

namespace Reqq.Emit;

/// <summary>The methods, constructors and fields the emitted IL calls, looked up once.</summary>
static class Members
{
	const BindingFlags AnyInstance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
	const BindingFlags PublicStatic = BindingFlags.Public | BindingFlags.Static;

	// ── The script's base class ─────────────────────────────────────────────────────

	public static readonly Type[] ScriptConstructorParameters = [typeof(TextWriter), typeof(CultureInfo), typeof(string), typeof(int[])];
	public static readonly ConstructorInfo ScriptConstructor = typeof(CompiledScript).GetConstructor(AnyInstance, ScriptConstructorParameters)!;
	public static readonly MethodInfo Run = typeof(CompiledScript).GetMethod(nameof(CompiledScript.Run))!;
	public static readonly MethodInfo Locate = typeof(CompiledScript).GetMethod("Locate", AnyInstance)!;
	public static readonly FieldInfo Output = typeof(CompiledScript).GetField("Output", AnyInstance)!;
	public static readonly FieldInfo Culture = typeof(CompiledScript).GetField("Culture", AnyInstance)!;

	// ── Runtime ─────────────────────────────────────────────────────────────────────

	public static readonly MethodInfo FromReference = typeof(ReqqValue).GetMethod(nameof(ReqqValue.FromReference))!;
	public static readonly MethodInfo FromObject = typeof(ReqqValue).GetMethod(nameof(ReqqValue.FromObject))!;
	public static readonly MethodInfo Of = typeof(ReqqValue).GetMethod(nameof(ReqqValue.Of))!;
	public static readonly MethodInfo FromNullable = typeof(ReqqValue).GetMethod(nameof(ReqqValue.FromNullable))!;
	public static readonly MethodInfo To = typeof(ReqqValue).GetMethod(nameof(ReqqValue.To))!;
	public static readonly MethodInfo IsOfType = typeof(ReqqValue).GetMethod(nameof(ReqqValue.IsOfType))!;
	public static readonly MethodInfo IsNull = typeof(ReqqValue).GetProperty(nameof(ReqqValue.IsNull))!.GetMethod!;

	public static readonly MethodInfo DynamicBinary = typeof(DynamicOperations).GetMethod(nameof(DynamicOperations.Binary))!;
	public static readonly MethodInfo DynamicUnary = typeof(DynamicOperations).GetMethod(nameof(DynamicOperations.Unary))!;
	public static readonly MethodInfo ConvertTo = typeof(DynamicOperations).GetMethod(nameof(DynamicOperations.ConvertTo))!;
	public static readonly MethodInfo IsTrue = typeof(DynamicOperations).GetMethod(nameof(DynamicOperations.IsTrue))!;
	public static readonly MethodInfo Settles = typeof(DynamicOperations).GetMethod(nameof(DynamicOperations.Settles))!;
	public static readonly MethodInfo Elements = typeof(DynamicOperations).GetMethod(nameof(DynamicOperations.Elements))!;

	public static readonly MethodInfo IntegerPower = typeof(Arithmetic).GetMethod(nameof(Arithmetic.IntegerPower))!;
	public static readonly MethodInfo DecimalPower = typeof(Arithmetic).GetMethod(nameof(Arithmetic.DecimalPower))!;

	public static readonly MethodInfo Format = typeof(ReqqText).GetMethod(nameof(ReqqText.Format))!;
	public static readonly MethodInfo AppendFormatted = typeof(ReqqText).GetMethod(nameof(ReqqText.AppendFormatted))!;

	public static readonly MethodInfo NoMatchingWhen = typeof(ReqqException).GetMethod(nameof(ReqqException.NoMatchingWhen))!;
	public static readonly ConstructorInfo ScriptExit = typeof(ScriptExit).GetConstructor([typeof(ReqqValue)])!;
	public static readonly MethodInfo ExitValue = typeof(ScriptExit).GetProperty(nameof(Runtime.ScriptExit.Value))!.GetMethod!;

	// ── .NET ────────────────────────────────────────────────────────────────────────

	public static readonly MethodInfo WriteLine = typeof(TextWriter).GetMethod(nameof(TextWriter.WriteLine), [typeof(string)])!;
	public static readonly MethodInfo Concat3 = typeof(string).GetMethod(nameof(string.Concat), [typeof(string), typeof(string), typeof(string)])!;
	public static readonly MethodInfo CompareOrdinal = typeof(string).GetMethod(nameof(string.CompareOrdinal), [typeof(string), typeof(string)])!;
	public static readonly MethodInfo StringLength = typeof(string).GetProperty(nameof(string.Length))!.GetMethod!;
	public static readonly MethodInfo StringChars = typeof(string).GetMethod("get_Chars", [typeof(int)])!;
	public static readonly MethodInfo FromHexString = typeof(Convert).GetMethod(nameof(Convert.FromHexString), [typeof(string)])!;
	public static readonly MethodInfo GetTypeFromHandle = typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle))!;
	public static readonly MethodInfo EnsureSufficientExecutionStack = typeof(RuntimeHelpers).GetMethod(nameof(RuntimeHelpers.EnsureSufficientExecutionStack))!;
	public static readonly MethodInfo SinglePow = typeof(float).GetMethod(nameof(float.Pow), PublicStatic, [typeof(float), typeof(float)])!;
	public static readonly MethodInfo DoublePow = typeof(double).GetMethod(nameof(double.Pow), PublicStatic, [typeof(double), typeof(double)])!;

	public static readonly ConstructorInfo HandlerConstructor = typeof(DefaultInterpolatedStringHandler).GetConstructor([typeof(int), typeof(int), typeof(IFormatProvider)])!;
	public static readonly MethodInfo AppendLiteral = typeof(DefaultInterpolatedStringHandler).GetMethod(nameof(DefaultInterpolatedStringHandler.AppendLiteral))!;
	public static readonly MethodInfo ToStringAndClear = typeof(DefaultInterpolatedStringHandler).GetMethod(nameof(DefaultInterpolatedStringHandler.ToStringAndClear))!;

	public static readonly MethodInfo GetEnumerator = typeof(IEnumerable<ReqqValue>).GetMethod(nameof(IEnumerable<ReqqValue>.GetEnumerator))!;
	public static readonly MethodInfo MoveNext = typeof(IEnumerator).GetMethod(nameof(IEnumerator.MoveNext))!;
	public static readonly MethodInfo Current = typeof(IEnumerator<ReqqValue>).GetProperty(nameof(IEnumerator<ReqqValue>.Current))!.GetMethod!;

	public static readonly ConstructorInfo DecimalConstructor = typeof(decimal).GetConstructor([typeof(int), typeof(int), typeof(int), typeof(bool), typeof(byte)])!;

	/// <summary><c>decimal</c>'s operator method <paramref name="name"/> (<c>op_Addition</c>), or its conversion between it and <paramref name="other"/>.</summary>
	public static MethodInfo DecimalOperator(string name, Type? other = null, bool toDecimal = true)
	{
		foreach (var method in typeof(decimal).GetMethods(PublicStatic))
		{
			if (method.Name != name)
				continue;
			var parameters = method.GetParameters();
			if (other is null)
			{
				if (parameters.Length > 0 && parameters[0].ParameterType == typeof(decimal))
					return method;
			}
			else if (toDecimal ? parameters[0].ParameterType == other && method.ReturnType == typeof(decimal)
				: parameters[0].ParameterType == typeof(decimal) && method.ReturnType == other)
			{
				return method;
			}
		}

		throw new InvalidOperationException($"decimal has no {name} for {other?.Name}.");
	}

	/// <summary><c>Nullable&lt;T&gt;</c>'s member <paramref name="name"/> (<c>get_HasValue</c>, <c>GetValueOrDefault</c>, <c>get_Value</c>).</summary>
	public static MethodInfo Nullable(Type nullable, string name) => nullable.GetMethod(name, Type.EmptyTypes)!;

	/// <summary><c>new Nullable&lt;T&gt;(T)</c>.</summary>
	public static ConstructorInfo NullableConstructor(Type nullable) => nullable.GetConstructor([System.Nullable.GetUnderlyingType(nullable)!])!;
}
