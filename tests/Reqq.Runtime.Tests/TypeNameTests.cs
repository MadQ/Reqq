namespace Reqq.Runtime.Tests;

/// <summary>
/// How run-time messages name types (<see cref="ReqqText.TypeName"/>). The binder names types in
/// compile-time messages through its own <c>TypeSymbol</c>, which the runtime cannot reference, so
/// the two are kept in step by hand; these pin the runtime's side of the rules language design §4
/// decided. A conformance case cannot check them: it compares a run-time error by its ID or type,
/// not its message.
/// </summary>
public class TypeNameTests
{
	/// <summary>
	/// A one-dimensional array is named <c>array of T</c>, as a script declares it, nesting for an
	/// array of arrays. A multi-dimensional array, which Reqq cannot write yet (§16), keeps .NET's
	/// <c>int[,]</c> with one comma per extra dimension: the rank is the information a message
	/// needs, and <c>array of</c> would hide it.
	/// </summary>
	[Test]
	public async Task Arrays_are_named_as_Reqq_writes_them()
	{
		await Assert.That(ReqqText.TypeName(typeof(byte[]))).IsEqualTo("array of byte");
		await Assert.That(ReqqText.TypeName(typeof(int[][]))).IsEqualTo("array of array of int");
		await Assert.That(ReqqText.TypeName(typeof(int[,]))).IsEqualTo("int[,]");
		await Assert.That(ReqqText.TypeName(typeof(int[][,]))).IsEqualTo("array of int[,]");
	}

	/// <summary>
	/// A tuple type is named as its elements in parentheses, as a script declares it, a nullable one
	/// with <c>?</c> after them. Past seven elements .NET nests the rest in an eighth type argument;
	/// the name flattens it, so eight elements (a rest of one, a <c>ValueTuple</c> of one element)
	/// and nine both read as one list, as C# shows them. A <c>ValueTuple</c> of one element on its
	/// own is not a tuple Reqq writes, so it keeps the generic name.
	/// </summary>
	[Test]
	public async Task Tuples_are_named_as_Reqq_writes_them()
	{
		await Assert.That(ReqqText.TypeName(typeof((int, string)))).IsEqualTo("(int, string)");
		await Assert.That(ReqqText.TypeName(typeof((int, bool)?))).IsEqualTo("(int, bool)?");
		await Assert.That(ReqqText.TypeName(typeof(List<(int, int)>))).IsEqualTo("List of (int, int)");
		await Assert.That(ReqqText.TypeName(typeof((int, int, int, int, int, int, int, string))))
			.IsEqualTo("(int, int, int, int, int, int, int, string)");
		await Assert.That(ReqqText.TypeName(typeof((int, int, int, int, int, int, int, int, long))))
			.IsEqualTo("(int, int, int, int, int, int, int, int, long)");
		await Assert.That(ReqqText.TypeName(typeof(ValueTuple<int>))).IsEqualTo("ValueTuple of int");
	}
}
