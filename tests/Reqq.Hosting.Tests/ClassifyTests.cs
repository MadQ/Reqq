namespace Reqq.Hosting.Tests;

/// <summary>
/// What <see cref="ReqqSession.Classify"/> says each piece of an entry is, for a REPL to color it as it is typed
/// (language design §13). The REPL's console drawing cannot be tested; what it draws is these spans, so they are
/// pinned here.
/// </summary>
/// <remarks>
/// Each test writes the spans it expects as text, one <c>Kind:text</c> per piece in order, with the piece's text
/// taken from the entry by the span's start and length: a wrong offset shows as the wrong text, so the notation
/// checks the offsets as well as the kinds. Blanks and punctuation have no span and so do not appear.
/// </remarks>
public class ClassifyTests
{
	/// <summary>The pieces of <paramref name="text"/> as <c>Kind:text</c>, joined with a blank.</summary>
	static string Pieces(string text) =>
		string.Join(" ", new ReqqSession(new ReqqEngine()).Classify(text).Select(s => $"{s.Kind}:{text.Substring(s.Start, s.Length)}"));

	/// <summary>
	/// A plain clause: <c>say</c> is a keyword, <c>total</c> a name, <c>+</c> an operator, <c>1</c> a number and the
	/// string a string, its quotes included. The comment after it is one piece from <c>--</c> to the end of the line,
	/// though it is not a token. This is the shape of most entries.
	/// </summary>
	[Test]
	public async Task A_clause_gives_keyword_name_operator_number_string_and_comment()
	{
		await Assert.That(Pieces("say total + 1 \"x\" -- why")).IsEqualTo("Keyword:say Name:total Operator:+ Number:1 String:\"x\" Comment:-- why");
	}

	/// <summary>
	/// Reqq's keywords are not reserved, so a word is a keyword only where the parser reads it as one: <c>value</c>
	/// assigned to is a name, while in <c>parse value … with</c> both <c>value</c> and <c>with</c> are keywords, and
	/// <c>upper</c>, a name in the first line, is a keyword after <c>parse</c>. A classifier that colored every word
	/// matching a keyword would get the first line wrong.
	/// </summary>
	[Test]
	public async Task A_keyword_word_used_as_a_name_is_a_name()
	{
		await Assert.That(Pieces("value = upper")).IsEqualTo("Name:value Operator:= Name:upper");
		await Assert.That(Pieces("parse upper value s with a b")).IsEqualTo("Keyword:parse Keyword:upper Keyword:value Name:s Keyword:with Name:a Name:b");
	}

	/// <summary>
	/// A name is a type in a type's place: after <c>as</c> in a declaration and in a typed parse target, both parts of
	/// <c>List of int</c> (with <c>of</c> a keyword), the type in <c>int?</c>, and after <c>is</c>; but <c>null</c>
	/// after <c>is</c> is a keyword, and <c>x</c> before it a name. These are the places the parser gives a type.
	/// </summary>
	[Test]
	public async Task A_name_in_a_type_s_place_is_a_type()
	{
		await Assert.That(Pieces("n as List of int?")).IsEqualTo("Name:n Keyword:as Type:List Keyword:of Type:int Operator:?");
		await Assert.That(Pieces("say (x is string) (x is null)")).IsEqualTo("Keyword:say Name:x Keyword:is Type:string Name:x Keyword:is Keyword:null");
		await Assert.That(Pieces("parse value t with d as DayOfWeek")).IsEqualTo("Keyword:parse Keyword:value Name:t Keyword:with Name:d Keyword:as Type:DayOfWeek");
	}

	/// <summary>
	/// What <c>is same as</c> compares with is a value, so <c>b</c> is a name, though <c>as</c> has a type after it everywhere
	/// else: a rule that looked at the <c>as</c> alone colored it as a type.
	/// </summary>
	[Test]
	public async Task What_is_same_as_compares_with_is_a_name()
	{
		await Assert.That(Pieces("say a is not same as b")).IsEqualTo("Keyword:say Name:a Keyword:is Keyword:not Keyword:same Keyword:as Name:b");
	}

	/// <summary>
	/// A terse lambda's <c>.name</c> is colored as a member after any other dot is: the node for its item owns no token,
	/// so it must neither take the dot nor shift the pieces after it. After <c>is</c>, a type is still one.
	/// </summary>
	[Test]
	public async Task A_name_that_starts_with_a_dot_is_a_name()
	{
		await Assert.That(Pieces("say xs.Count(.Length > 3)")).IsEqualTo("Keyword:say Name:xs Name:Count Name:Length Operator:> Number:3");
		await Assert.That(Pieces("say xs.Count(.a is int)")).IsEqualTo("Keyword:say Name:xs Name:Count Name:a Keyword:is Type:int");
	}

	/// <summary>
	/// A directive line is one piece, and so is a block comment over two lines, its line break included. A word
	/// operator, <c>and</c>, is a keyword; <c>true</c> is a keyword too, as a literal written as a word.
	/// </summary>
	[Test]
	public async Task Directives_block_comments_and_word_operators()
	{
		await Assert.That(Pieces("#checked off\n/* a\nb */ say true and x")).IsEqualTo("Directive:#checked off Comment:/* a\nb */ Keyword:say Keyword:true Keyword:and Name:x");
	}

	/// <summary>
	/// An interpolated string's text is a string around its hole, and the hole's expression is classified as any
	/// other: <c>n</c> is a name. The braces are punctuation and have no piece.
	/// </summary>
	[Test]
	public async Task An_interpolated_string_s_hole_is_classified_as_code()
	{
		await Assert.That(Pieces("say $\"n={n}!\"")).IsEqualTo("Keyword:say String:$\"n= Name:n String:!\"");
	}

	/// <summary>
	/// The lexer counts in UTF-8 bytes and a string in UTF-16 characters: in <c>say "é😀" x</c> the string is 8 bytes
	/// but 4 characters (é is one, 😀 two), so <c>x</c> starts at character 11, not byte 15. The notation takes the
	/// text by the span's offsets, so a byte offset would show as the wrong text or throw.
	/// </summary>
	[Test]
	public async Task Offsets_count_utf16_characters()
	{
		await Assert.That(Pieces("say \"é😀\" x")).IsEqualTo("Keyword:say String:\"é😀\" Name:x");
	}

	/// <summary>
	/// An entry still being typed, an open <c>do</c> with an unfinished line, is classified as far as it goes: the
	/// REPL colors every key, and most of them leave the entry incomplete.
	/// </summary>
	[Test]
	public async Task An_incomplete_entry_is_classified_as_far_as_it_goes()
	{
		await Assert.That(Pieces("do i = 1 to\n  say i *")).IsEqualTo("Keyword:do Name:i Operator:= Number:1 Keyword:to Keyword:say Name:i Operator:*");
	}

	/// <summary>
	/// The groups of a condition: each <c>and</c> that is a side of an <c>or</c>. Each row is an entry with the groups expected in
	/// it written as <c>[</c> and <c>]</c>, which the test takes out before it asks and puts back by the answer, so a wrong
	/// place shows as a bracket in the wrong place. In order: the owner's example, whose first group has the <c>a is</c>; two
	/// comparisons; a longer row of <c>or</c>s; characters of more than one byte in a group, as the parser counts
	/// bytes, with a string in it that the blank joins to the name before anything is compared; a group over two lines; and a group in a group, through a call's brackets.
	/// </summary>
	[Test]
	[Arguments("if [a is >= 2 and < 10] or [> 22 and < 30] then")]
	[Arguments("say [x > 1 and y > 2] or z")]
	[Arguments("say [a and b] or c or [d and not e and f]")]
	[Arguments("say [\"é😀\" größe > 1 and a] or b")]
	[Arguments("say (x or [y and\n\tz])")]
	[Arguments("say [a and f([b and c] or d)] or e")]
	[Arguments("ok = b is not (1 or [2 and 3])")]
	public async Task An_and_beside_an_or_is_a_group(string marked)
	{
		var text = marked.Replace("[", "").Replace("]", "");
		var groups = new ReqqSession(new ReqqEngine()).Groups(text);
		var found = text;
		foreach (var (at, bracket) in groups.SelectMany(g => new[] { (g.Start, "["), (g.Start + g.Length, "]") }).OrderByDescending(b => b.Item1))
			found = found.Insert(at, bracket);
		await Assert.That(found).IsEqualTo(marked);
		await Assert.That(string.Join(" ", groups.Select(g => g.Depth))).IsEqualTo(marked.Contains("f([") ? "0 1" : string.Join(" ", groups.Select(_ => 0)));
	}

	/// <summary>
	/// Nothing to tell apart, nothing marked: one word alone, brackets that show the group already, an <c>and</c> of <c>or</c>s,
	/// which can only be written with brackets, and an entry that is not finished, whose <c>or</c> has nothing after it
	/// but whose group is there already.
	/// </summary>
	[Test]
	public async Task Brackets_or_one_word_alone_make_no_group()
	{
		var session = new ReqqSession(new ReqqEngine());
		foreach (var text in new[] { "", "say a and b and c", "say a or b", "say (a and b) or c", "say (a or b) and c", "say \"a and b or c\"" })
			await Assert.That(session.Groups(text)).IsEmpty().Because(text);
		await Assert.That(session.Groups("say a and b or").Single().Length).IsEqualTo("a and b".Length);
	}
}
