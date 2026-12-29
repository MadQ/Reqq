namespace Reqq.Hosting.Tests;

/// <summary>
/// What <see cref="ReqqSession.DescribeCall"/> says of the call at the caret of an entry (language design §13). What it shares with <see cref="ReqqEngine.DescribeCall"/>, which
/// <see cref="DescribeCallTests"/> has, is not repeated: here is what a session adds.
/// </summary>
/// <remarks>The caret is <c>|</c>, and the marked parameter is written between <c>«</c> and <c>»</c>. No mocks: a real session, whose earlier entries ran.</remarks>
public class SessionDescribeCallTests
{
	const string Twice = "twice(«n as int», times as int = 2) as int";

	static ReqqSession Session()
	{
		var session = new ReqqSession(new ReqqEngine { Output = TextWriter.Null });
		session.Run("word = \"abc\"");
		session.Run("xs = [1, 2].ToList()");
		session.Run("procedure twice(n as int, times as int = 2) as int\n\treturn n * times\nend");
		return session;
	}

	static string Describe(string entry, ReqqSession? session = null)
	{
		var at = entry.IndexOf('|');
		if ((session ?? Session()).DescribeCall(entry.Remove(at, 1), at) is not { } call)
			return "nothing";
		var signature = call.Signatures[call.Current];
		if (signature.Current is not { } current)
			return signature.Text;
		var parameter = signature.Parameters[current];
		return signature.Text.Insert(parameter.Start + parameter.Length, "»").Insert(parameter.Start, "«");
	}

	/// <summary>
	/// A procedure of an earlier entry is bound below the entry, where an open bracket or an open block would take it in; so each case leaves something else open: a bracket, two, a
	/// block, a block with lines after the caret, and a block lambda in brackets, with and without the closing bracket that the editor puts in.
	/// </summary>
	[Test]
	[Arguments("twice(|", Twice)]
	[Arguments("twice(|)", Twice)]
	[Arguments("say Math.Abs(twice(|", Twice)]
	[Arguments("do i = 1 to 3\n\ttwice(|", Twice)]
	[Arguments("do i = 1 to 3\n\ttwice(|\n\tsay i", Twice)]
	[Arguments("xs.ForEach(lam x do\n\ttwice(|", Twice)]
	[Arguments("xs.ForEach(lam x do\n\ttwice(|)\n)", Twice)]
	[Arguments("call twice 1, |", "twice(n as int, «times as int = 2») as int")]
	public async Task A_procedure_of_an_earlier_entry(string entry, string expected) =>
		await Assert.That(Describe(entry)).IsEqualTo(expected);

	/// <summary>The type of a session's variable says which methods there are, and that of one the entry itself assigns, which has not run. Outside a call there is nothing.</summary>
	[Test]
	[Arguments("word.PadLeft(|", "PadLeft(«totalWidth as int») as string")]
	[Arguments("word.PadLeft(5, |", "PadLeft(totalWidth as int, «paddingChar as char») as string")]
	[Arguments("other = \"b\"; other.PadLeft(|", "PadLeft(«totalWidth as int») as string")]
	[Arguments("word|", "nothing")]
	[Arguments("int(|", "nothing")]
	public async Task A_method_of_a_variable(string entry, string expected) =>
		await Assert.That(Describe(entry)).IsEqualTo(expected);

	/// <summary>Asking runs nothing and defines nothing, though the entry is bound: a REPL asks at every key. A procedure defined anew is described as it is now.</summary>
	[Test]
	public async Task Asking_changes_nothing()
	{
		var session = Session();
		Describe("word = 5; added = 1; twice(|", session);
		await Assert.That(session.Run("added").Ran).IsFalse();
		await Assert.That(Describe("word.PadLeft(|", session)).IsEqualTo("PadLeft(«totalWidth as int») as string");

		session.Run("procedure twice(text as string) as string\n\treturn text.Trim()\nend");
		await Assert.That(Describe("twice(|", session)).IsEqualTo("twice(«text as string») as string");
	}

	/// <summary>A caret outside the text is a mistake of the host.</summary>
	[Test]
	public async Task A_wrong_place_throws() =>
		await Assert.That(() => Session().DescribeCall("f()", 4)).Throws<ArgumentOutOfRangeException>();
}
