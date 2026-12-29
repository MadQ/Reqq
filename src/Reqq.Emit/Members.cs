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

	public static readonly Type[] ScriptConstructorParameters = [typeof(TextWriter), typeof(CultureInfo), typeof(string[]), typeof(Delegate[]), typeof(string[]), typeof(int[]), typeof(DynamicSite[]), typeof(InterpretCode)];
	public static readonly ConstructorInfo ScriptConstructor = typeof(CompiledScript).GetConstructor(AnyInstance, ScriptConstructorParameters)!;
	public static readonly MethodInfo Run = typeof(CompiledScript).GetMethod(nameof(CompiledScript.Run))!;
	public static readonly MethodInfo Locate = typeof(CompiledScript).GetMethod("Locate", AnyInstance, [typeof(object), typeof(int)])!;
	public static readonly MethodInfo Caught = typeof(CompiledScript).GetMethod("Caught", AnyInstance, [typeof(object)])!;
	public static readonly MethodInfo Enter = typeof(CompiledScript).GetMethod("Enter", AnyInstance, Type.EmptyTypes)!;
	public static readonly MethodInfo Reenter = typeof(CompiledScript).GetMethod("Reenter", AnyInstance, [typeof(int)])!;
	public static readonly MethodInfo EnterFrames = typeof(CompiledScript).GetMethod("Enter", AnyInstance, [typeof(int)])!;
	public static readonly MethodInfo ExitFrames = typeof(CompiledScript).GetMethod("Exit", AnyInstance, [typeof(int)])!;
	public static readonly MethodInfo Observe = typeof(ScriptRun).GetMethod(nameof(ScriptRun.Observe))!;
	public static readonly MethodInfo Exit = typeof(CompiledScript).GetMethod("Exit", AnyInstance, Type.EmptyTypes)!;
	public static readonly MethodInfo Check = typeof(CompiledScript).GetMethod("Check", AnyInstance, Type.EmptyTypes)!;
	public static readonly MethodInfo Exiting = typeof(CompiledScript).GetMethod("Exiting", AnyInstance, [typeof(ReqqValue)])!;
	public static readonly MethodInfo Ends = typeof(CompiledScript).GetMethod("Ends", AnyInstance, [typeof(object)])!;
	public static readonly MethodInfo Exits = typeof(CompiledScript).GetMethod("Exits", AnyInstance, Type.EmptyTypes)!;
	public static readonly MethodInfo Interpret = typeof(CompiledScript).GetMethod("Interpret", AnyInstance, [typeof(string), typeof(bool), typeof(bool), typeof(int), typeof(VariableCell[])])!;
	public static readonly MethodInfo AdoptGlobals = typeof(CompiledScript).GetMethod("AdoptGlobals", AnyInstance)!;
	public static readonly MethodInfo CallProcedure = typeof(CompiledScript).GetMethod(nameof(CompiledScript.Call))!;
	public static readonly MethodInfo Lambda = typeof(CompiledScript).GetMethod(nameof(CompiledScript.Lambda))!;
	public static readonly MethodInfo Resume = typeof(CompiledScript).GetMethod(nameof(CompiledScript.Resume))!;
	public static readonly MethodInfo Argument = typeof(CompiledScript).GetMethod("Argument", BindingFlags.NonPublic | BindingFlags.Static)!;
	public static readonly MethodInfo Result = typeof(CompiledScript).GetMethod("Result", BindingFlags.NonPublic | BindingFlags.Static)!;
	public static readonly MethodInfo AsReference = typeof(ReqqValue).GetProperty(nameof(ReqqValue.AsReference))!.GetMethod!;
	public static readonly FieldInfo Output = typeof(CompiledScript).GetField("Output", AnyInstance)!;
	public static readonly FieldInfo Arguments = typeof(CompiledScript).GetField("Arguments", AnyInstance)!;
	public static readonly MethodInfo Pull = typeof(CompiledScript).GetMethod("Pull", AnyInstance, Type.EmptyTypes)!;
	public static readonly MethodInfo Warn = typeof(CompiledScript).GetMethod("Warn", AnyInstance, [typeof(string)])!;
	public static readonly MethodInfo ThisRun = typeof(CompiledScript).GetMethod("ThisRun", AnyInstance, Type.EmptyTypes)!;
	public static readonly FieldInfo Environments = typeof(CompiledScript).GetField("Environments", AnyInstance)!;
	public static readonly FieldInfo Culture = typeof(CompiledScript).GetField("Culture", AnyInstance)!;
	public static readonly FieldInfo Sites = typeof(CompiledScript).GetField("Sites", AnyInstance)!;
	public static readonly MethodInfo SiteReceive = typeof(DynamicSite).GetMethod(nameof(DynamicSite.Receive), [typeof(ReqqValue)])!;
	public static readonly MethodInfo SiteEmpty = typeof(DynamicSite).GetProperty(nameof(DynamicSite.Empty))!.GetMethod!;
	public static readonly MethodInfo SiteInvoke = typeof(DynamicSite).GetMethod(nameof(DynamicSite.Invoke), [typeof(ReqqValue), typeof(ReqqValue[])])!;
	public static readonly MethodInfo SiteBinary = typeof(DynamicSite).GetMethod(nameof(DynamicSite.Binary), [typeof(ReqqValue), typeof(ReqqValue)])!;
	public static readonly MethodInfo SiteUnary = typeof(DynamicSite).GetMethod(nameof(DynamicSite.Unary), [typeof(ReqqValue)])!;
	public static readonly MethodInfo SiteConvert = typeof(DynamicSite).GetMethod(nameof(DynamicSite.Convert), [typeof(ReqqValue)])!;
	public static readonly MethodInfo SiteCast = typeof(DynamicSite).GetMethod(nameof(DynamicSite.Cast))!;

	// ── Tracing (language design §7) ──

	public static readonly FieldInfo Tracer = typeof(CompiledScript).GetField("Tracer", AnyInstance)!;
	public static readonly MethodInfo TraceSettingGet = typeof(ScriptTracer).GetProperty(nameof(ScriptTracer.Setting))!.GetMethod!;
	public static readonly MethodInfo TraceSettingSet = typeof(ScriptTracer).GetProperty(nameof(ScriptTracer.Setting))!.SetMethod!;
	public static readonly MethodInfo TraceClause = typeof(ScriptTracer).GetMethod(nameof(ScriptTracer.Clause), [typeof(string)])!;
	public static readonly MethodInfo TraceResult = typeof(ScriptTracer).GetMethod(nameof(ScriptTracer.Result), [typeof(ReqqValue)])!;
	public static readonly MethodInfo TraceSet = typeof(ScriptTracer).GetMethod(nameof(ScriptTracer.Set), [typeof(string)])!;
	public static readonly MethodInfo TraceRestore = typeof(ScriptTracer).GetMethod(nameof(ScriptTracer.Set), [typeof(int)])!;
	public static readonly MethodInfo TraceKeep = typeof(ScriptTracer).GetMethod(nameof(ScriptTracer.Keep))!;
	public static readonly FieldInfo TracePauseDue = typeof(ScriptTracer).GetField(nameof(ScriptTracer.PauseDue))!;
	public static readonly MethodInfo SetTrace = typeof(CompiledScript).GetMethod("SetTrace", AnyInstance, [typeof(int), typeof(int)])!;
	public static readonly MethodInfo Pause = typeof(CompiledScript).GetMethod("Pause", AnyInstance, [typeof(bool), typeof(bool), typeof(int), typeof(VariableCell[])])!;

	// ── Runtime ─────────────────────────────────────────────────────────────────────
	// Every lookup names its parameter types, so a new overload of a runtime helper cannot make it ambiguous.

	static readonly Type T0 = Type.MakeGenericMethodParameter(0);

	public static readonly MethodInfo Raise = typeof(Raising).GetMethod(nameof(Raising.Raise), [typeof(Exception)])!;
	public static readonly MethodInfo Rethrow = typeof(Raising).GetMethod(nameof(Raising.Rethrow), [typeof(Exception)])!;
	public static readonly MethodInfo FromReference = typeof(ReqqValue).GetMethod(nameof(ReqqValue.FromReference), [typeof(object)])!;
	public static readonly MethodInfo FromObject = typeof(ReqqValue).GetMethod(nameof(ReqqValue.FromObject), [typeof(object)])!;
	public static readonly MethodInfo ToObject = typeof(ReqqValue).GetMethod(nameof(ReqqValue.ToObject), Type.EmptyTypes)!;
	public static readonly MethodInfo Of = typeof(ReqqValue).GetMethod(nameof(ReqqValue.Of), 1, PublicStatic, [T0])!;
	public static readonly MethodInfo FromNullable = typeof(ReqqValue).GetMethod(nameof(ReqqValue.FromNullable), 1, PublicStatic, [typeof(Nullable<>).MakeGenericType(T0)])!;
	public static readonly MethodInfo To = typeof(ReqqValue).GetMethod(nameof(ReqqValue.To), 1, PublicStatic, [typeof(ReqqValue)])!;
	public static readonly MethodInfo IsOfType = typeof(ReqqValue).GetMethod(nameof(ReqqValue.IsOfType), [typeof(ReqqValue), typeof(Type)])!;
	public static readonly MethodInfo IsNull = typeof(ReqqValue).GetProperty(nameof(ReqqValue.IsNull))!.GetMethod!;

	public static readonly MethodInfo Settles = typeof(DynamicOperations).GetMethod(nameof(DynamicOperations.Settles), [typeof(ReqqValue), typeof(bool)])!;
	public static readonly MethodInfo Elements = typeof(DynamicOperations).GetMethod(nameof(DynamicOperations.Elements), [typeof(ReqqValue)])!;

	public static readonly MethodInfo IntegerPower = typeof(Arithmetic).GetMethod(nameof(Arithmetic.IntegerPower), 1, PublicStatic, [T0, T0, typeof(bool)])!;
	public static readonly MethodInfo DecimalPower = typeof(Arithmetic).GetMethod(nameof(Arithmetic.DecimalPower), [typeof(decimal), typeof(decimal)])!;

	public static readonly MethodInfo Format = typeof(ReqqText).GetMethod(nameof(ReqqText.Format), [typeof(ReqqValue), typeof(IFormatProvider)])!;
	public static readonly MethodInfo AppendFormatted = typeof(ReqqText).GetMethod(nameof(ReqqText.AppendFormatted), [typeof(DefaultInterpolatedStringHandler).MakeByRefType(), typeof(ReqqValue), typeof(int), typeof(string)])!;

	public static readonly MethodInfo NoMatchingWhen = typeof(ReqqErrors).GetMethod(nameof(ReqqErrors.NoMatchingWhen), Type.EmptyTypes)!;
	public static readonly MethodInfo NullReceiver = typeof(ReqqErrors).GetMethod(nameof(ReqqErrors.NullReceiver))!;
	public static readonly MethodInfo ExitValue = typeof(ScriptExit).GetProperty(nameof(Runtime.ScriptExit.Value))!.GetMethod!;

	// ── .NET ────────────────────────────────────────────────────────────────────────

	public static readonly MethodInfo Say = typeof(ScriptOutput).GetMethod(nameof(ScriptOutput.Say))!;
	public static readonly MethodInfo Concat3 = typeof(string).GetMethod(nameof(string.Concat), [typeof(string), typeof(string), typeof(string)])!;
	public static readonly MethodInfo CompareOrdinal = typeof(string).GetMethod(nameof(string.CompareOrdinal), [typeof(string), typeof(string)])!;
	public static readonly MethodInfo StringLength = typeof(string).GetProperty(nameof(string.Length))!.GetMethod!;
	public static readonly MethodInfo StringChars = typeof(string).GetMethod("get_Chars", [typeof(int)])!;
	public static readonly MethodInfo FromHexString = typeof(Convert).GetMethod(nameof(Convert.FromHexString), [typeof(string)])!;
	public static readonly MethodInfo GetTypeFromHandle = typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle), [typeof(RuntimeTypeHandle)])!;
	public static readonly MethodInfo SinglePow = typeof(float).GetMethod(nameof(float.Pow), PublicStatic, [typeof(float), typeof(float)])!;
	public static readonly MethodInfo DoublePow = typeof(double).GetMethod(nameof(double.Pow), PublicStatic, [typeof(double), typeof(double)])!;

	public static readonly ConstructorInfo HandlerConstructor = typeof(DefaultInterpolatedStringHandler).GetConstructor([typeof(int), typeof(int), typeof(IFormatProvider)])!;
	public static readonly MethodInfo AppendLiteral = typeof(DefaultInterpolatedStringHandler).GetMethod(nameof(DefaultInterpolatedStringHandler.AppendLiteral), [typeof(string)])!;
	public static readonly MethodInfo ToStringAndClear = typeof(DefaultInterpolatedStringHandler).GetMethod(nameof(DefaultInterpolatedStringHandler.ToStringAndClear), Type.EmptyTypes)!;

	public static readonly MethodInfo GetEnumerator = typeof(IEnumerable<ReqqValue>).GetMethod(nameof(IEnumerable<ReqqValue>.GetEnumerator))!;
	public static readonly MethodInfo MoveNext = typeof(IEnumerator).GetMethod(nameof(IEnumerator.MoveNext))!;
	public static readonly MethodInfo Current = typeof(IEnumerator<ReqqValue>).GetProperty(nameof(IEnumerator<ReqqValue>.Current))!.GetMethod!;
	public static readonly MethodInfo Dispose = typeof(IDisposable).GetMethod(nameof(IDisposable.Dispose))!;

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
