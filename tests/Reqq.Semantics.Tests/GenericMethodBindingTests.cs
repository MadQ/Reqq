using System.Reflection;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;
using static Reqq.Semantics.Tests.BinderTestHelpers;

namespace Reqq.Semantics.Tests;

/// <summary>
/// Generic methods, extension methods and method groups (.NET interop §2): what the conformance
/// cases cannot show from a program's output. Which type arguments inference settles on when
/// several bounds compete, which of two methods that would print the same thing a tie-break
/// chose, what type a method group gets on its own, and where the binder reads a null receiver
/// as empty and where it leaves the null alone.
/// </summary>
public class GenericMethodBindingTests
{
	/// <summary>
	/// C#'s type inference (C# spec §12.6.3), called directly on a generic method definition with
	/// arguments of the given types, the way overload resolution calls it for each candidate. The
	/// answer is the inferred type arguments, or why there are none.
	/// </summary>
	/// <remarks>
	/// <para>The cases are the bound rules the conformance cases do not reach one at a time:</para>
	/// <list type="bullet">
	/// <item><c>First</c> on a <c>List of string</c>: a lower bound found through an interface the
	/// argument implements, not its own type.</item>
	/// <item><c>Append</c> of an <c>object</c> to an <c>IEnumerable of string</c>: two lower bounds,
	/// <c>string</c> and <c>object</c>; the fixed type is the one every bound converts to,
	/// <c>object</c>, not the first one found.</item>
	/// <item><c>Array.ForEach</c> with a <c>string[]</c> and an <c>Action of object</c>: a lower
	/// bound, <c>string</c>, from the array and an upper bound, <c>object</c>, from the
	/// contravariant <c>Action</c>. Both candidates satisfy both bounds, and C#'s fixing rule
	/// (spec §12.6.3.12) takes the one every other candidate converts to: <c>object</c>, not the
	/// tighter <c>string</c> one might expect. The call is valid either way, since a
	/// <c>string[]</c> converts to an <c>object[]</c>.</item>
	/// <item><c>Array.IndexOf</c> with an <c>int[]</c> and a <c>long</c>: an array of a value
	/// type gives an exact bound, <c>int</c>, which the lower bound <c>long</c> does not convert
	/// to, so nothing fits, as in C# (CS0411), rather than a widening to <c>long</c>.</item>
	/// <item><c>Nullable.Compare</c> with two <c>int?</c>: <c>T?</c> is matched to its
	/// underlying type.</item>
	/// <item><c>Enumerable.Empty</c>: no argument mentions <c>TResult</c>.</item>
	/// <item><c>int.CreateChecked</c> of a <c>string</c>: inferred, but the constraint
	/// <c>INumberBase of TOther</c> cannot even be made with <c>string</c>, which is reported as a
	/// broken constraint rather than thrown.</item>
	/// </list>
	/// </remarks>
	[Test]
	[Arguments(typeof(Enumerable), "First", new[] { typeof(List<string>) }, "String")]
	[Arguments(typeof(Enumerable), "Append", new[] { typeof(IEnumerable<string>), typeof(object) }, "Object")]
	[Arguments(typeof(Array), "ForEach", new[] { typeof(string[]), typeof(Action<object>) }, "Object")]
	[Arguments(typeof(Array), "IndexOf", new[] { typeof(int[]), typeof(long) }, "CannotInfer")]
	[Arguments(typeof(Nullable), "Compare", new[] { typeof(int?), typeof(int?) }, "Int32")]
	[Arguments(typeof(Enumerable), "Empty", new Type[0], "CannotInfer")]
	[Arguments(typeof(int), "CreateChecked", new[] { typeof(string) }, "Constraint")]
	public async Task Type_arguments_are_inferred_as_CSharp_infers_them(Type type, string name, Type[] argumentTypes, string expected)
	{
		var definition = type.GetMethods(BindingFlags.Public | BindingFlags.Static)
			.Single(m => m.Name == name && m.IsGenericMethodDefinition && m.GetParameters().Length == argumentTypes.Length);
		List<BoundExpression> arguments = [.. argumentTypes.Select(t => new BoundRunTimeValue(TypeSymbol.From(t)))];
		var made = BodyBinder.InferTypeArguments(definition, [.. definition.GetParameters().Select(p => p.ParameterType)], arguments, out var failure, out _, out _);
		var inferred = made is null ? failure.ToString() : string.Join(",", made.GetGenericArguments().Select(t => t.Name));
		await Assert.That(inferred).IsEqualTo(expected);
	}

	/// <summary>
	/// A method that is not generic beats a generic one that takes the same arguments as well, as
	/// in C#: <c>Enumerable.Max</c> of a <c>List of int</c> is <c>Max(IEnumerable of int)</c>, not
	/// <c>Max of TSource</c> made with <c>int</c>. Both return an <c>int</c> and print the same
	/// number, so only the bound call shows which was chosen (the generic one compares through
	/// <c>Comparer of TSource</c>, a slower path). The same holds when <c>Max</c> is reached as an
	/// extension method.
	/// </summary>
	[Test]
	[Arguments("xs = List of int()\nm = Enumerable.Max(xs)")]
	[Arguments("xs = List of int()\nm = xs.Max()")]
	public async Task A_method_that_is_not_generic_beats_a_generic_one(string source)
	{
		var program = Bind(source);
		await Assert.That(program.Diagnostics.Count).IsEqualTo(0);
		var call = (BoundMethodCall)((BoundAssignment)program.Main.Statements[^1]).Value;
		await Assert.That(call.Method.IsGenericMethod).IsFalse();
		await Assert.That(call.Method.GetParameters()[0].ParameterType).IsEqualTo(typeof(IEnumerable<int>));
	}

	/// <summary>
	/// A method group has a type of its own only where C# 10 gives it one: a group of one method
	/// that is not generic (<c>Math.Sqrt</c>) is a <c>Func</c> of its parameters and result, and a
	/// procedure always is a <c>Func</c> or, when it returns nothing, an <c>Action</c>. A group
	/// of several overloads (<c>Math.Abs</c>), or of one generic method (<c>Enumerable.Empty</c>,
	/// whose <c>TResult</c> nothing says), has none: RQ0134.
	/// </summary>
	[Test]
	[Arguments("f = Math.Sqrt", "Func of (double, double)")]
	[Arguments("f = isEven\nprocedure isEven(n as int) as bool\nreturn n % 2 = 0\nend", "Func of (int, bool)")]
	[Arguments("f = shout\nprocedure shout(s as string)\nsay s\nend", "Action of string")]
	public async Task A_method_group_of_one_method_has_a_natural_type(string source, string type)
	{
		var program = Bind(source);
		await Assert.That(program.Diagnostics.Count).IsEqualTo(0);
		await Assert.That(((BoundAssignment)program.Main.Statements[0]).Value.Type.Name).IsEqualTo(type);
	}

	/// <summary>The groups that have no natural type, as <see cref="A_method_group_of_one_method_has_a_natural_type"/> says: RQ0134.</summary>
	[Test]
	[Arguments("f = Math.Abs")]
	[Arguments("f = Enumerable.Empty")]
	public async Task A_method_group_of_several_or_generic_methods_has_none(string source) =>
		await Assert.That(DiagnosticIds(source)).IsEqualTo("RQ0134");

	/// <summary>
	/// A null receiver reads as empty for an extension method only where its <c>this</c>
	/// parameter is a sequence (language design §5): <c>Count</c>'s takes an
	/// <c>IEnumerable of TSource</c>, so the receiver is passed as <c>items otherwise &lt;an empty
	/// array&gt;</c>; <c>GetValueOrDefault</c>'s takes an <c>IReadOnlyDictionary</c>, which an
	/// empty array is not, so the receiver is passed as it is and the method throws on a null, as
	/// in C#. The output of the second only shows the exception, not that the binder chose not to
	/// rewrite, so the bound call is checked.
	/// </summary>
	[Test]
	[Arguments("items as List? of int = null\nn = items.Count()", true)]
	[Arguments("d as Dictionary? of (string, int) = null\nn = d.GetValueOrDefault(\"k\")", false)]
	public async Task A_null_receiver_reads_as_empty_only_for_a_sequence_parameter(string source, bool coalesced)
	{
		var program = Bind(source);
		await Assert.That(program.Diagnostics.Count).IsEqualTo(0);
		var call = (BoundMethodCall)((BoundAssignment)program.Main.Statements[^1]).Value;
		await Assert.That(call.Receiver).IsNull();
		await Assert.That(call.Arguments[0] is BoundCoalesce).IsEqualTo(coalesced);
	}

	/// <summary>
	/// Two extension methods that take the receiver equally well are ambiguous (RQ0131), as in C#,
	/// rather than the first one found winning: which is first depends on the order the host's
	/// grants are kept in, which the script cannot see.
	/// </summary>
	/// <remarks>
	/// <see cref="FirstShouts"/> and <see cref="SecondShouts"/> are two static classes of this
	/// assembly with the same <c>Shout(this string)</c>, granted on top of the safe core. The
	/// safe core alone has no such pair.
	/// </remarks>
	[Test]
	public async Task Two_equally_good_extension_methods_are_ambiguous()
	{
		var types = TypeScope.SafeCore.With([typeof(FirstShouts), typeof(SecondShouts)]);
		await Assert.That(DiagnosticIds("x = \"ahoy\".Shout()", types)).IsEqualTo("RQ0131");
	}
}

/// <summary>One of two extension methods with the same signature, for <see cref="GenericMethodBindingTests.Two_equally_good_extension_methods_are_ambiguous"/>.</summary>
public static class FirstShouts
{
	/// <summary>The text with an exclamation mark.</summary>
	public static string Shout(this string text) => text + "!";
}

/// <summary>The other of the two, for <see cref="GenericMethodBindingTests.Two_equally_good_extension_methods_are_ambiguous"/>.</summary>
public static class SecondShouts
{
	/// <summary>The text with two exclamation marks.</summary>
	public static string Shout(this string text) => text + "!!";
}
