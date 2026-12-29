namespace Reqq.Hosting.Tests;

/// <summary>
/// What <see cref="ReqqSession.Complete"/> offers for the word before the caret, for a REPL's completion list
/// (language design §13). The REPL's list on the console cannot be tested; what it lists is these items, so they are
/// pinned here.
/// </summary>
/// <remarks>
/// The caret is written into each entry as <c>|</c>, which <see cref="Complete"/> takes out, so a test reads as what
/// the user sees. No mocks: each test makes a real engine and session, and runs real entries to give the session its
/// variables. The safe core grants <c>Math</c>, <c>DayOfWeek</c>, <c>StringBuilder</c> and
/// <c>System.Collections.Generic</c>, and not <c>System.IO.File</c>, which is what the tests about grants lean on.
/// </remarks>
public class CompleteTests
{
	/// <summary>Completes <paramref name="entry"/>, whose caret is its <c>|</c>, in <paramref name="session"/>.</summary>
	static ScriptCompletions Complete(ReqqSession session, string entry)
	{
		var caret = entry.IndexOf('|');
		return session.Complete(entry.Remove(caret, 1), caret);
	}

	static ReqqSession NewSession(params string[] entries)
	{
		var session = new ReqqSession(new ReqqEngine { Output = TextWriter.Null });
		foreach (var entry in entries)
			session.Run(entry);
		return session;
	}

	static string[] Names(ScriptCompletions completions) => [.. completions.Items.Select(i => i.Text)];

	/// <summary>
	/// After a dot, what the entry around it says of the value counts: the item of a terse lambda and a lambda's parameter have the
	/// type the call gives them, a loop's variable in a procedure that of the collection's items, and a variable the entry declares its own type.
	/// </summary>
	/// <remarks>
	/// None of these is known to the session, so binding what is left of the dot alone finds nothing. The entries end at the caret, as they
	/// do while they are typed, with their brackets open. <c>n</c> is a number in the session and a string in the lambda: the lambda's
	/// counts. The session has a constant and a procedure, which are appended to an entry as it is bound, inside the open
	/// bracket: they must not get in the way.
	/// </remarks>
	[Test]
	[Arguments("xs.Where(.|")]
	[Arguments("xs.Where(.Tri|")]
	[Arguments("[\"a\"].Where(.|")]
	[Arguments("xs.Where(.Length > 1).OrderBy(.|")]
	[Arguments("xs.Where(lam x to x.|")]
	[Arguments("xs.Where(lam n to n.|")]
	[Arguments("procedure p\n\tdo y over [\"a\"]\n\t\tsay y.|")]
	[Arguments("s as string = \"a\"\nsay s.|")]
	[Arguments("procedure p(s as string)\n\tsay s.|")]
	public async Task After_a_dot_the_entry_around_it_says_what_the_value_is(string entry)
	{
		var session = NewSession("xs as array of string = [\"a\", \"bb\"]", "n as int = 1", "constant top = 3", "procedure twice(x as int)\n\treturn x * 2\nend");
		await Assert.That(Names(Complete(session, entry))).Contains("Trim").And.DoesNotContain("say");
	}
	/// <summary>
	/// <c>default</c> is offered only where it can stand, in the REPL as in an editor's script: after a value, whatever is around it; after a dictionary
	/// type; and as the next part of a <c>select</c> or a <c>change</c>, where a name can't be and only <c>when</c>, <c>default</c> and <c>end</c> can.
	/// </summary>
	/// <remarks>
	/// Each entry ends at the caret, after the <c>d</c> just typed. The expected text is every keyword offered, so that a case with <c>do</c> alone shows
	/// that the rest of the list is as it was. It isn't offered where a value or a clause starts, after a type that is no dictionary, or after a <c>then</c>,
	/// whose clause is still to come on the next line; nor a second time in a block. Names of a variable's own are in the next test.
	/// </remarks>
	[Test]
	[Arguments("say name d|", "default do dynamic")]
	[Arguments("say (name d|", "default do dynamic")]
	[Arguments("x = int.TryParse(\"1\") d|", "default do dynamic")]
	[Arguments("x = Dictionary of (string, int) d|", "default do dynamic")]
	[Arguments("x as Dictionary of (string, int) d|", "default")]
	[Arguments("select\n\twhen name = \"a\" then say 1\n\td|", "default")]
	[Arguments("select name\n\twhen \"a\" then do\n\t\tsay 1\n\tend\n\td|", "default")]
	[Arguments("x = select name\n\twhen \"a\" to 1\n\td|", "default")]
	[Arguments("change name\n\twhen \"a\" to \"b\"\n\td|", "default")]
	[Arguments("d|", "do dynamic")]
	[Arguments("say d|", "do dynamic")]
	[Arguments("say name\nd|", "do dynamic")]
	[Arguments("x = List of int d|", "do dynamic")]
	[Arguments("x as int d|", "")]
	[Arguments("select\n\twhen name = \"a\" then\n\td|", "do dynamic")]
	[Arguments("select\n\twhen name = \"a\" then say 1\n\tdefault say 2\n\td|", "do dynamic")]
	[Arguments("change name\n\twhen \"a\" to \"b\"\n\tdefault \"c\"\n\td|", "")]
	[Arguments("say \"d|", "")]
	public async Task Default_is_offered_only_where_it_can_stand(string entry, string keywords)
	{
		var session = NewSession("name as string? = null");
		var caret = entry.IndexOf('|');
		foreach (var completions in new[] { Complete(session, entry), new ReqqEngine().Complete(entry.Remove(caret, 1), caret) })
			await Assert.That(string.Join(" ", completions.Items.Where(i => i.Kind == ScriptCompletionKind.Keyword).Select(i => i.Text))).IsEqualTo(keywords);
	}

	/// <summary>
	/// The session's own name comes before <c>default</c>, as <c>say name day</c> joins two values, and <c>default</c> comes right after it, before every
	/// other keyword and type. At the next part of a <c>select</c> no name can stand, so <c>day</c> is not offered there, and with nothing typed the list has the block's three words.
	/// </summary>
	[Test]
	public async Task A_variable_comes_before_default()
	{
		var session = NewSession("name as string? = null", "day = 1");
		await Assert.That(string.Join(" ", Names(Complete(session, "say name d|")).Take(2))).IsEqualTo("day default");
		await Assert.That(string.Join(" ", Names(Complete(session, "select day\n\twhen 1 then nop\n\t|")))).IsEqualTo("when default end");
	}

	/// <summary>
	/// Completing in an entry that requires a library does not ask the host for it, and still offers members: the <c>reqq</c> command
	/// notes a library it refuses, and would tell the user to allow it at a later entry that has nothing to do with it.
	/// </summary>
	[Test]
	public async Task A_library_an_entry_requires_is_not_looked_for_while_it_is_typed()
	{
		var asked = 0;
		var session = new ReqqSession(new ReqqEngine { Libraries = (_, _) =>
		{
			asked++;
			return null;
		} });
		await Assert.That(Names(Complete(session, "requires library \"a.dll\"\n[\"a\"].Where(.|"))).Contains("Trim");
		await Assert.That(asked).IsEqualTo(0);
	}
	/// <summary>
	/// A line that starts with a dot goes on with the one before it, so completion after that dot offers the members of the
	/// last value there: a string's <c>Trim</c>, as after <c>"a".</c> on one line, and with a part of the name typed too.
	/// </summary>
	/// <remarks>The dot alone is the case that differs: nothing follows it yet, and it still must join the line before.</remarks>
	[Test]
	[Arguments("x = \"a\"\n\t.|")]
	[Arguments("x = \"a\"\n\t.Tri|")]
	public async Task A_line_that_starts_with_a_dot_offers_members(string entry)
	{
		var session = new ReqqSession(new ReqqEngine { Output = TextWriter.Null });
		await Assert.That(Names(Complete(session, entry))).Contains("Trim");
	}

	/// <summary>
	/// A nested type granted on its own is offered on the way to it, and nothing else of the types it is in (#31): after
	/// <c>System.</c>, <c>Environment</c>; after its dot, with the namespace or without, <c>SpecialFolder</c> alone, not
	/// <c>MachineName</c> or the enum <c>SpecialFolderOption</c>, which would be RQ0133; and then the enum's members.
	/// </summary>
	[Test]
	public async Task A_nested_type_granted_on_its_own_is_offered_on_the_way_to_it()
	{
		var engine = new ReqqEngine { Output = TextWriter.Null };
		engine.Allow(typeof(Environment.SpecialFolder));
		var session = new ReqqSession(engine);

		await Assert.That(Names(Complete(session, "say Envir|"))).Contains("Environment");
		await Assert.That(Names(Complete(session, "say System.Envir|"))).Contains("Environment");
		await Assert.That(Names(Complete(session, "say Environment.|"))).IsEquivalentTo(new[] { "SpecialFolder" });
		await Assert.That(Names(Complete(session, "say System.Environment.|"))).IsEquivalentTo(new[] { "SpecialFolder" });
		await Assert.That(Names(Complete(session, "say Environment.SpecialFolder.Desk|"))).Contains("Desktop");
	}

	/// <summary>
	/// A name the host exposes is offered as a variable is, with its type and where it comes from, as a REPL entry can
	/// use it like one: after <c>gr</c>, <c>greeting</c>, a string the engine exposes, which no entry assigned. After its
	/// dot, the members of its type, <c>string</c>'s <c>Length</c> among them, as for a variable's.
	/// </summary>
	[Test]
	public async Task A_name_the_host_exposes_is_offered_with_its_members()
	{
		var engine = new ReqqEngine { Output = TextWriter.Null };
		engine.Expose("greeting", "ahoy");
		var session = new ReqqSession(engine);

		var word = Complete(session, "say gr|");
		await Assert.That(Item(word, "greeting").Kind).IsEqualTo(ScriptCompletionKind.Variable);
		await Assert.That(Item(word, "greeting").Detail).IsEqualTo("greeting as string, exposed by the host");
		await Assert.That(Names(Complete(session, "say greeting.Len|"))).Contains("Length");
	}

	/// <summary>
	/// After the dot of a value named like its own granted type, completion offers the type's static members as well as
	/// the value's, as the binder now reaches them by C#'s Color Color rule (#16): <c>Stamp</c>, exposed and of type
	/// <see cref="Stamp"/>, offers its instance <c>Value</c> and the static <c>Limit</c> and <c>Zero</c>. Before #16 only
	/// <c>Value</c> was offered, though <c>Stamp.Limit</c> compiles. A <c>dynamic</c> session variable of that name holding
	/// a <see cref="Stamp"/> offers only <c>Value</c>: the binder applies the rule to a value of a static type only, and
	/// on a <c>dynamic</c> one <c>Stamp.Limit</c> is a member the value lacks, so offering it would offer an error. A
	/// variable called <c>string</c> offers <c>Length</c> but not the static <c>IsNullOrEmpty</c>: keywords are not reserved, and
	/// the binder looks the name up among granted types, never as the keyword type, so it refuses <c>string.IsNullOrEmpty</c>.
	/// </summary>
	[Test]
	public async Task A_value_named_like_its_type_offers_the_types_static_members_too()
	{
		var engine = new ReqqEngine { Output = TextWriter.Null };
		engine.Allow(typeof(Stamp));
		engine.Expose("Stamp", new Stamp(7));
		var members = Names(Complete(new ReqqSession(engine), "say Stamp.|"));
		await Assert.That(members).Contains("Value");
		await Assert.That(members).Contains("Limit");
		await Assert.That(members).Contains("Zero");

		var plain = new ReqqEngine { Output = TextWriter.Null };
		plain.Allow(typeof(Stamp));
		var session = new ReqqSession(plain);
		session.Run("Stamp as dynamic = Stamp.Zero");
		var dynamicMembers = Names(Complete(session, "say Stamp.|"));
		await Assert.That(dynamicMembers).Contains("Value");
		await Assert.That(dynamicMembers).DoesNotContain("Limit");

		// Keywords are not reserved, so a variable may be called string; the binder never takes that name for the keyword
		// type, so string.IsNullOrEmpty is refused through it, and completion must not offer it either.
		var named = NewSession("string as string = \"x\"");
		var stringMembers = Names(Complete(named, "say string.|"));
		await Assert.That(stringMembers).Contains("Length");
		await Assert.That(stringMembers).DoesNotContain("IsNullOrEmpty");
	}

	static ScriptCompletion Item(ScriptCompletions completions, string text) => completions.Items.Single(i => i.Text == text);

	/// <summary>
	/// At the start of a word, the session's own names come first, then the keywords, each only when it starts with
	/// what is typed, ignoring case: after <c>to</c>, the variable <c>total</c> an earlier entry assigned and the
	/// keyword <c>to</c>, and not <c>say</c>. The word to replace is the two letters typed, so the span is checked too.
	/// </summary>
	[Test]
	public async Task A_word_offers_session_names_then_keywords_that_start_with_it()
	{
		var completions = Complete(NewSession("total = 1"), "say to|");

		await Assert.That(completions.Start).IsEqualTo(4);
		await Assert.That(completions.Length).IsEqualTo(2);
		await Assert.That(Names(completions)).IsEquivalentTo(["total", "to"]);
		await Assert.That(completions.Items[0].Kind).IsEqualTo(ScriptCompletionKind.Variable);
		await Assert.That(completions.Items[0].Detail).IsEqualTo("total as int");
		await Assert.That(Item(completions, "to").Kind).IsEqualTo(ScriptCompletionKind.Keyword);
	}

	/// <summary>
	/// A word also offers the types and namespaces a script may use: <c>StringBuilder</c>, which the safe core grants,
	/// with its full name in the detail, and the keyword type <c>string</c>; and <c>System</c>, the first part of every
	/// granted namespace. A generic type is offered by the name a script writes, <c>List</c>, not <c>List`1</c>.
	/// </summary>
	[Test]
	public async Task A_word_offers_granted_types_and_namespaces()
	{
		var session = NewSession();

		var str = Complete(session, "x as Str|");
		await Assert.That(Item(str, "StringBuilder").Detail).IsEqualTo("class System.Text.StringBuilder");
		await Assert.That(Item(str, "string").Kind).IsEqualTo(ScriptCompletionKind.Type);
		await Assert.That(Item(Complete(session, "Sys|"), "System").Kind).IsEqualTo(ScriptCompletionKind.Namespace);
		await Assert.That(Item(Complete(session, "Lis|"), "List").Detail).IsEqualTo("class System.Collections.Generic.List of T");
	}

	/// <summary>
	/// After a dot, a typed variable's members: <c>s</c> is declared a string, so <c>s.Tri</c> offers string's
	/// <c>Trim</c>, <c>TrimEnd</c> and <c>TrimStart</c>, each once with its overloads counted, and its signature as
	/// Reqq would declare it. The members of a call's result are found too: <c>s.Trim().Len</c> offers
	/// <c>Length</c>, read-only, which is how binding the left side, rather than looking up a name, shows. So are a
	/// string literal's: the dot right after its closing quote is a member access, not inside the string.
	/// </summary>
	[Test]
	public async Task After_a_dot_a_typed_value_offers_its_type_s_members()
	{
		var session = NewSession("s as string = \"hi\"");

		var trim = Complete(session, "say s.Tri|");
		await Assert.That(trim.Start).IsEqualTo(6);
		await Assert.That(Names(trim)).IsEquivalentTo(["Trim", "TrimEnd", "TrimStart"]);
		await Assert.That(Item(trim, "Trim").Kind).IsEqualTo(ScriptCompletionKind.Method);
		await Assert.That(Item(trim, "Trim").Detail).StartsWith("Trim() as string (+");

		await Assert.That(Names(Complete(session, "say \"abc\".Len|"))).Contains("Length");

		var length = Item(Complete(session, "say s.Trim().Len|"), "Length");
		await Assert.That(length.Kind).IsEqualTo(ScriptCompletionKind.Property);
		await Assert.That(length.Detail).IsEqualTo("Length as int (read-only)");
	}

	/// <summary>
	/// A session variable declared <c>dynamic</c> has the members of the value it holds now, as in Python's REPL: <c>d</c>
	/// holding a string offers <c>Length</c>; after an entry gives it an int, it offers int's <c>CompareTo</c> and no
	/// longer <c>Length</c>. Its static type, <c>dynamic</c>, has no members to offer, so this is the only way to
	/// offer any.
	/// </summary>
	[Test]
	public async Task After_a_dot_a_dynamic_variable_offers_the_members_of_its_value()
	{
		var session = NewSession("d as dynamic = \"hi\"");
		await Assert.That(Names(Complete(session, "d.|"))).Contains("Length");

		session.Run("d = 5");
		var members = Names(Complete(session, "d.|"));
		await Assert.That(members).Contains("CompareTo");
		await Assert.That(members).DoesNotContain("Length");
	}

	/// <summary>
	/// A session variable that no entry declared has the type of its value (language design §13), so its dot offers what an editor's
	/// does: extension methods (<c>Where</c>), and an item's members after a terse lambda's dot (<c>Trim</c>), neither of which a
	/// <c>dynamic</c> one can have. After an entry gives it an int, it offers int's members and no longer an array's.
	/// </summary>
	[Test]
	public async Task After_a_dot_an_undeclared_variable_offers_the_members_of_its_type()
	{
		var session = NewSession("xs = [\"a\"]");
		await Assert.That(Names(Complete(session, "xs.Whe|"))).Contains("Where");
		await Assert.That(Names(Complete(session, "xs.Where(.|"))).Contains("Trim");

		session.Run("xs = 5");
		await Assert.That(Names(Complete(session, "xs.|"))).Contains("CompareTo").And.DoesNotContain("Where");
	}
	/// <summary>
	/// After a type's name, its static members: <c>Math.Ab</c> offers <c>Abs</c>, <c>int.Max</c> the field
	/// <c>MaxValue</c> (a keyword type is a type too), and <c>DayOfWeek.</c> the enum's values. A type offers no
	/// instance members: <c>int.</c> has no <c>CompareTo</c>.
	/// </summary>
	[Test]
	public async Task After_a_type_s_name_its_static_members()
	{
		var session = NewSession();

		await Assert.That(Names(Complete(session, "say Math.Ab|"))).IsEquivalentTo(["Abs"]);
		await Assert.That(Item(Complete(session, "say int.Max|"), "MaxValue").Detail).IsEqualTo("MaxValue as int (read-only)");
		await Assert.That(Names(Complete(session, "say int.|"))).DoesNotContain("CompareTo");
		await Assert.That(Item(Complete(session, "say DayOfWeek.Mon|"), "Monday").Kind).IsEqualTo(ScriptCompletionKind.Field);
	}

	/// <summary>
	/// A type in parentheses offers its static members, as <c>(Comparer of int).Default</c> is how one of a generic type is reached
	/// (#38): however the type is written, over several lines too, and with <c>int</c> in the details where the definition has
	/// <c>T</c>, which shows that the type was made and not only its name found. <c>Compare</c>, an instance member, is not there.
	/// </summary>
	[Test]
	[Arguments("x = (Comparer of int).|")]
	[Arguments("x = ((Comparer of int)).|")]
	[Arguments("x = Comparer of (int).|")]
	[Arguments("x = (Comparer of\n\tint).|")]
	public async Task A_generic_type_in_parentheses_offers_its_static_members(string entry)
	{
		var completions = Complete(NewSession(), entry);

		await Assert.That(Names(completions)).Contains("Create").And.DoesNotContain("Compare");
		await Assert.That(Item(completions, "Default").Detail).IsEqualTo("Default as Comparer of int (read-only)");
	}

	/// <summary>
	/// Parentheses around any other type or a value change nothing: <c>(Math).</c> is <c>Math.</c>, and <c>(d).</c>, with an
	/// untyped variable, offers the members of what it holds, as <c>d.</c> does. A variable called <c>Math</c> wins over the type,
	/// as it does in the binder. A namespace is no value and no type, so <c>(System).</c>, an error, offers nothing.
	/// </summary>
	[Test]
	public async Task Parentheses_around_a_type_or_a_value_change_nothing()
	{
		var session = NewSession("d = \"hi\"");
		await Assert.That(Names(Complete(session, "say (Math).|"))).IsEquivalentTo(Names(Complete(session, "say Math.|")));
		await Assert.That(Names(Complete(session, "say (Math).Ab|"))).IsEquivalentTo(["Abs"]);
		await Assert.That(Names(Complete(session, "say ((d)).Tri|"))).Contains("Trim");
		await Assert.That(Complete(session, "say (System).|").Items).IsEmpty();

		await Assert.That(Names(Complete(NewSession("Math = \"hi\""), "say (Math).|"))).Contains("Trim").And.DoesNotContain("Abs");
	}

	/// <summary>
	/// The parentheses open nothing: a generic type made of one that is not granted (<c>FileInfo</c>), or of a name that is no type,
	/// offers nothing, as using it would be an error. <c>List</c> itself is granted, so a check of the definition alone would miss it.
	/// </summary>
	[Test]
	[Arguments("say (List of FileInfo).|")]
	[Arguments("say (List of Nothing).|")]
	public async Task A_generic_type_with_an_argument_that_may_not_be_used_offers_nothing(string entry) =>
		await Assert.That(Complete(NewSession(), entry).Items).IsEmpty();

	/// <summary>
	/// A type nested in a generic one is named with the type arguments last, <c>Dictionary.KeyCollection of (string, int)</c> (#37),
	/// so it is offered after the bare name, which has nothing else, with the parameters it takes in the details, the outer
	/// type's included. After <c>(Dictionary of (string, int)).</c> it would be RQ0101, so it is not offered there.
	/// </summary>
	[Test]
	public async Task Types_nested_in_a_generic_type_are_offered_before_the_type_arguments()
	{
		var session = NewSession();
		var nested = Complete(session, "k as Dictionary.|");
		await Assert.That(Names(nested)).IsEquivalentTo(["AlternateLookup", "Enumerator", "KeyCollection", "ValueCollection"]);
		await Assert.That(Item(nested, "KeyCollection").Detail).IsEqualTo("class System.Collections.Generic.Dictionary.KeyCollection of (TKey, TValue)");
		await Assert.That(Names(Complete(session, "k = Dictionary.Key|"))).IsEquivalentTo(["KeyCollection"]);
		await Assert.That(Names(Complete(session, "k as System.Collections.Generic.Dictionary.KeyCollection.|"))).IsEquivalentTo(["Enumerator"]);
		await Assert.That(Names(Complete(session, "k = (Dictionary of (string, int)).|"))).DoesNotContain("KeyCollection");
	}

	/// <summary>
	/// Of the types nested in a generic one, one that the host denied is not offered: <c>Crate.</c> has <c>Size</c> and not
	/// <c>Label</c>, which would be RQ0133.
	/// </summary>
	[Test]
	public async Task A_denied_type_nested_in_a_generic_one_is_not_offered()
	{
		var engine = new ReqqEngine { Output = TextWriter.Null };
		engine.Allow(typeof(Crate<>));
		engine.Deny(typeof(Crate<>.Label));
		await Assert.That(Names(Complete(new ReqqSession(engine), "x as Crate.|"))).Contains("Size").And.DoesNotContain("Label");
	}

	/// <summary>
	/// Where only a type can stand, only types and namespaces are offered: after <c>as</c> and <c>of</c>, also inside a tuple type,
	/// <c>int.</c> has none and <c>Environment.</c> its nested types without <c>MachineName</c>. A value's place next to them keeps
	/// all: what is assigned to a typed variable, an argument of a generic type's constructor, the constant after <c>is</c>
	/// (<c>o is DayOfWeek.Monday</c>), and the value after <c>is same as</c>, whose <c>as</c> is no type's,
	/// with an operator before it too (<c>is same as -int.MaxValue</c>).
	/// </summary>
	[Test]
	public async Task Where_a_type_must_stand_only_types_are_offered()
	{
		var engine = new ReqqEngine { Output = TextWriter.Null };
		engine.Allow(typeof(Environment));
		var session = new ReqqSession(engine);
		foreach (var entry in new[] { "x as int.|", "x = Comparer of int.|", "x as (string, int.|" })
			await Assert.That(Complete(session, entry).Items).IsEmpty();
		foreach (var entry in new[] { "x as Environment.|", "x = List of Environment.|", "x as (int, Environment.|" })
			await Assert.That(Names(Complete(session, entry))).Contains("SpecialFolder").And.DoesNotContain("MachineName");
		await Assert.That(Names(Complete(session, "x as List of System.|"))).Contains("DayOfWeek").And.Contains("Collections");

		foreach (var entry in new[] { "x as int = Math.Ab|", "x = List of int(Math.Ab|" })
			await Assert.That(Names(Complete(session, entry))).IsEquivalentTo(["Abs"]);
		foreach (var entry in new[] { "say o is DayOfWeek.Mon|", "say o is same as DayOfWeek.Mon|" })
			await Assert.That(Names(Complete(session, entry))).IsEquivalentTo(["Monday"]);
		foreach (var entry in new[] { "say 1 is same as -int.MaxV|", "say 1 is same as not int.MaxV|", "say 1 is same as await int.MaxV|" })
			await Assert.That(Names(Complete(session, entry))).IsEquivalentTo(["MaxValue"]);
		// 'same' is a name here, and the 'as' a type's.
		await Assert.That(Complete(session, "same as int.|").Items).IsEmpty();
	}

	/// <summary>
	/// The same at a word, before any dot: after <c>as</c> and <c>of</c>, <c>string</c> and not the variable <c>stock</c> or the keyword
	/// <c>step</c>. A generic method's name, which an <c>of</c> follows, is no type's place: <c>Cast of int</c>. And a value has its extension methods.
	/// </summary>
	[Test]
	public async Task A_word_after_as_or_of_offers_types_and_a_value_its_extension_methods()
	{
		var session = NewSession("stock = 1", "xs as array of int = [1, 2]");
		foreach (var entry in new[] { "x as st|", "x = List of st|" })
			await Assert.That(Names(Complete(session, entry))).Contains("string").And.DoesNotContain("stock").And.DoesNotContain("step");
		await Assert.That(Names(Complete(session, "say st|"))).Contains("stock");
		await Assert.That(Names(Complete(session, "say xs.Cas|"))).IsEquivalentTo(["Cast"]);
	}

	/// <summary>
	/// A tuple's eighth element is offered as <c>Item8</c> where the type is known when the entry is compiled, and not of a <c>dynamic</c> variable:
	/// .NET has no such field, so reading it as the entry runs is an error.
	/// </summary>
	[Test]
	public async Task Elements_past_the_seventh_are_offered_of_a_typed_tuple_only()
	{
		var session = NewSession("t = (1, 2, 3, 4, 5, 6, 7, 8)", "d as dynamic = (1, 2, 3, 4, 5, 6, 7, 8)");
		await Assert.That(Names(Complete(session, "say (1, 2, 3, 4, 5, 6, 7, 8).|"))).Contains("Item8");
		await Assert.That(Names(Complete(session, "say d.|"))).Contains("Item7").And.DoesNotContain("Item8");
	}

	/// <summary>
	/// After a namespace, the namespaces and the granted types in it: <c>System.Collections.</c> offers
	/// <c>Generic</c>, and <c>System.Collections.Generic.</c> offers <c>List</c>.
	/// </summary>
	[Test]
	public async Task After_a_namespace_its_namespaces_and_types()
	{
		var session = NewSession();

		await Assert.That(Item(Complete(session, "x as System.Collections.|"), "Generic").Kind).IsEqualTo(ScriptCompletionKind.Namespace);
		await Assert.That(Names(Complete(session, "x as System.Collections.Generic.|"))).Contains("List");
	}

	/// <summary>
	/// Only what the script may use (language design §13): <c>File</c> is not granted, so <c>File.</c> offers nothing,
	/// as using it would be RQ0133, and <c>System.IO</c> is no namespace of the script's. Once the host grants it,
	/// <c>File.ReadAllT</c> offers <c>ReadAllText</c>, and <c>System.IO.</c> offers <c>File</c>.
	/// </summary>
	[Test]
	public async Task Only_granted_types_are_offered()
	{
		var engine = new ReqqEngine { Output = TextWriter.Null };
		var session = new ReqqSession(engine);
		await Assert.That(Complete(session, "say File.|").Items).IsEmpty();
		await Assert.That(Complete(session, "say System.IO.|").Items).IsEmpty();

		engine.Allow([typeof(File)]);
		await Assert.That(Names(Complete(session, "say File.ReadAllT|"))).Contains("ReadAllText");
		await Assert.That(Names(Complete(session, "say System.IO.|"))).Contains("File");
	}

	/// <summary>
	/// A method or a procedure that is picked brings the brackets of its call, with the caret between them when there is something to pass and after them when
	/// there is not (language design §13, <i>Completion</i>). <paramref name="after"/> is the entry once <paramref name="word"/> is picked, with <c>|</c> for the caret.
	/// </summary>
	/// <remarks>
	/// The rest are the places where brackets would be wrong: they are there already, the method is given as a value (an argument, a variable or an event that takes a
	/// function), a <c>call</c> calls it, or its type arguments come first. <c>Regex.Replace</c> takes a string or a function in third place, so a method there is called.
	/// </remarks>
	[Test]
	[Arguments("say int.TryPa|", "TryParse", "say int.TryParse(|)")]
	[Arguments("say xs.ToArr|", "ToArray", "say xs.ToArray()|")]
	[Arguments("say s.Tri|", "Trim", "say s.Trim(|)")]
	[Arguments("say s.Leng|", "Length", "say s.Length|")]
	[Arguments("say xs.Firs|", "First", "say xs.First(|)")]
	[Arguments("say twi|", "twice", "say twice(|)")]
	[Arguments("gre|", "greet", "greet()|")]
	[Arguments("say int.TryPa|(\"5\")", "TryParse", "say int.TryParse|(\"5\")")]
	[Arguments("say int.Pa|se", "Parse", "say int.Parse|se")]
	[Arguments("say xs.OfT|", "OfType", "say xs.OfType|")]
	[Arguments("say xs.Sel| of (int, int)(twice)", "Select", "say xs.Select| of (int, int)(twice)")]
	[Arguments("say xs.Select(twi|", "twice", "say xs.Select(twice|")]
	[Arguments("say xs.Select(twi|)", "twice", "say xs.Select(twice|)")]
	[Arguments("say words.Select(int.Pa|", "Parse", "say words.Select(int.Parse|")]
	[Arguments("say Math.Max(twi|", "twice", "say Math.Max(twice(|)")]
	[Arguments("say Regex.Replace(s, s, s.ToUp|", "ToUpper", "say Regex.Replace(s, s, s.ToUpper(|)")]
	[Arguments("f as Func of (int, int) = twi|", "twice", "f as Func of (int, int) = twice|")]
	[Arguments("say apply(twi|", "twice", "say apply(twice|")]
	[Arguments("say apply(twice, twi|", "twice", "say apply(twice, twice(|)")]
	[Arguments("say apply(\n\ttwi|", "twice", "say apply(\n\ttwice|")]
	[Arguments("say (1 + apply(twi|", "twice", "say (1 + apply(twice|")]
	[Arguments("do 3\n\tsay apply(twi|", "twice", "do 3\n\tsay apply(twice|")]
	[Arguments("xs.ForEach(lam x do\n\tsay apply(twi|", "twice", "xs.ForEach(lam x do\n\tsay apply(twice|")]
	[Arguments("AppDomain.CurrentDomain.ProcessExit += ended|", "ended", "AppDomain.CurrentDomain.ProcessExit += ended|")]
	[Arguments("call gre|", "greet", "call greet|")]
	[Arguments("call Console.WriteL|", "WriteLine", "call Console.WriteLine|")]
	[Arguments("call show twi|", "twice", "call show twice(|)")]
	public async Task A_call_brings_its_brackets(string entry, string word, string after)
	{
		var engine = new ReqqEngine { Output = TextWriter.Null };
		foreach (var type in (Type[])[typeof(AppDomain), typeof(EventArgs), typeof(Console), typeof(System.Text.RegularExpressions.Regex)])
			engine.Allow(type);
		var session = new ReqqSession(engine);
		foreach (var defined in (string[])["s = \"hi\"", "xs = List of int()", "words = List of string()",
			"procedure twice(n as int) as int\n\treturn n * 2\nend", "procedure greet\n\tsay \"hello\"\nend", "procedure show(n as int)\n\tsay n\nend",
			"procedure apply(f as Func of (int, int), n as int = 1) as int\n\treturn f(n)\nend", "procedure ended(sender as object, e as EventArgs)\n\tsay \"ended\"\nend"])
			await Assert.That(session.Run(defined).Diagnostics).IsEmpty();
		var caret = entry.IndexOf('|');
		var text = entry.Remove(caret, 1);
		var completions = session.Complete(text, caret);

		var (inserted, at) = Item(completions, word).TextAt(text, caret);
		await Assert.That(text[..completions.Start] + inserted.Insert(at, "|") + text[caret..]).IsEqualTo(after);
	}
	/// <summary>
	/// Whether a procedure's name gets brackets takes a bind, which asks the host for the session's modules. A resolver that fails then costs nothing: the names were found
	/// without it, and the brackets come as for any call. After a dot there would be nothing to offer, and the caller gets the exception, as it did.
	/// </summary>
	/// <remarks>No mocks: the resolver has the module for the entry that requires it, and throws from then on, as a file that was deleted would.</remarks>
	[Test]
	public async Task A_word_is_offered_though_the_modules_cannot_be_read()
	{
		var gone = false;
		var engine = new ReqqEngine { Output = TextWriter.Null, Modules = (name, _) => gone ? throw new IOException("gone") : new(name, "procedure twice(n as int) as int\n\treturn n * 2\nend") };
		var session = new ReqqSession(engine);
		await Assert.That(session.Run("requires \"m.reqq\"").Diagnostics).IsEmpty();
		gone = true;

		await Assert.That(Item(Complete(session, "say twi|"), "twice").TextAt("say twi", 7)).IsEqualTo(("twice()", 6));
		await Assert.That(() => Complete(session, "say 5.|")).Throws<IOException>();
	}
	/// <summary>
	/// <see cref="ReqqSession.WordStart"/> is the start of the word <see cref="ReqqSession.Complete"/> replaces, which
	/// the REPL's editor asks for at every key without binding: the start of the letters, digits and <c>_</c> before
	/// the caret (<c>s.Tri</c> gives the <c>T</c>, a word after a dot is just the part after it), the caret itself with
	/// none (after a blank, or at 0); and Complete reports the same 6 for <c>s.Tri</c>, so the two agree on what to replace.
	/// </summary>
	[Test]
	public async Task WordStart_is_where_the_word_Complete_replaces_starts()
	{
		await Assert.That(ReqqSession.WordStart("say s.Tri", 9)).IsEqualTo(6);
		await Assert.That(ReqqSession.WordStart("say a_1", 7)).IsEqualTo(4);
		await Assert.That(ReqqSession.WordStart("say ", 4)).IsEqualTo(4);
		await Assert.That(ReqqSession.WordStart("", 0)).IsEqualTo(0);
		await Assert.That(Complete(NewSession("s as string = \"hi\""), "say s.Tri|").Start).IsEqualTo(6);
	}

	/// <summary>
	/// Nothing is offered where no name is being typed: in a string, an unclosed one included, after a dot in it; in a
	/// comment, after its last word too, as a <c>--</c> comment runs to the end of its line, though not on the next
	/// line, and also when a <c>/* */</c> comment comes before it in the same gap, which makes one span of the two;
	/// but a <c>--</c> inside a closed <c>/* */</c> comment, nested ones included, does not run on, while a <c>*/</c> in
	/// a <c>--</c> comment is only its text; a <c>//</c> comment runs on as a <c>--</c> one does, and so does a second
	/// line comment on the next line inside brackets, where the line break is no clause end; and in a number, where <c>1.5</c>'s dot is
	/// a decimal point. A list there would get in the way of typing.
	/// </summary>
	[Test]
	public async Task Nothing_in_a_string_a_comment_or_a_number()
	{
		var session = NewSession("s as string = \"hi\"");

		await Assert.That(Complete(session, "say \"s.|").Items).IsEmpty();
		await Assert.That(Complete(session, "say \"a b|\"").Items).IsEmpty();
		await Assert.That(Complete(session, "say 1 -- s.Tr|").Items).IsEmpty();
		await Assert.That(Complete(session, "say 1 -- a note |").Items).IsEmpty();
		await Assert.That(Complete(session, "say 1 -- a note\nsa|").Items).IsNotEmpty();
		await Assert.That(Complete(session, "say 1 /* a */ -- b |").Items).IsEmpty();
		await Assert.That(Complete(session, "say 1 /* -- */ sa|").Items).IsNotEmpty();
		await Assert.That(Complete(session, "say 1 -- see /* x */ |").Items).IsEmpty();
		await Assert.That(Complete(session, "say 1 -- a */ b |").Items).IsEmpty();
		await Assert.That(Complete(session, "say 1 /* a /* b */ -- c */ sa|").Items).IsNotEmpty();
		await Assert.That(Complete(session, "say 1 // note |").Items).IsEmpty();
		await Assert.That(Complete(session, "say f(1, -- a\n  -- b |").Items).IsEmpty();
		await Assert.That(Complete(session, "say 1.5|").Items).IsEmpty();
	}
}
