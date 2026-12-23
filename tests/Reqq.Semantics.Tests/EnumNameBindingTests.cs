using static Reqq.Semantics.Tests.BinderTestHelpers;

namespace Reqq.Semantics.Tests;

/// <summary>
/// What the binder says about an enum member named without its enum (.NET interop §2, <i>Enums</i>)
/// when the name is wrong. The conformance cases check each diagnostic's ID, and most of these share
/// RQ0100, so only its text shows which mistake was recognized.
/// </summary>
public class EnumNameBindingTests
{
	/// <summary>
	/// RQ0100 says more than "not declared" where it knows more: it names the enum that was expected
	/// and has no such member, and shows the parentheses a comparison with several members needs.
	/// Where no enum is expected it says nothing of one, since there is none to name.
	/// </summary>
	/// <remarks>
	/// A misspelt member is tried at a conversion, beside an enum, and as an argument, whose enum is
	/// read from the overloads. <c>style = A or B</c> parses as <c>(style = A) or B</c>, so <c>B</c>
	/// is the name reported. The last input is a new variable, which gives no enum.
	/// </remarks>
	[Test]
	[Arguments("day as DayOfWeek = Munday", "RQ0100: 'Munday' has not been declared or assigned before this. DayOfWeek has no member of that name either.")]
	[Arguments("day as DayOfWeek\nok = day = Munday", "RQ0100: 'Munday' has not been declared or assigned before this. DayOfWeek has no member of that name either.")]
	[Arguments("ok = \"a\".Equals(\"b\", Ordinl)", "RQ0100: 'Ordinl' has not been declared or assigned before this. StringComparison has no member of that name either.")]
	[Arguments("day as DayOfWeek\nok = day = Monday or Friday", "RQ0100: 'Friday' has not been declared or assigned before this. A comparison binds tighter than 'or': to compare with several members of DayOfWeek, put them in parentheses, as in 'x = (A or B)'. To ask for any one of them, use 'is': 'x is A or B'.")]
	[Arguments("day = Monday", "RQ0100: 'Monday' has not been declared or assigned before this.")]
	public async Task An_unknown_name_says_which_enum_was_expected(string source, string message) =>
		await Assert.That(Messages(source)).IsEqualTo(message);
}
