namespace Reqq.Syntax.Lexing;

/// <summary>
/// The words Reqq treats as keywords where a keyword can stand. They are not reserved: any of them
/// is also a valid identifier. Each member's name, lowercased, is its spelling.
/// </summary>
public enum Keyword : byte
{
	/// <summary>Not a keyword.</summary>
	None,
#pragma warning disable CS1591 // Each member is its own documentation: the keyword it spells.
	Address, And, Anyway, Arg, As, Async, Await,
	By,
	Call, Caseless, Catch, Constant,
	Default, Do, Dynamic,
	Else, End, Exit, Expose,
	False, Finally, Forever,
	If, Interpret, Is, Iterate,
	Jump,
	Lam, Leave, Lower,
	Nop, Not, Null,
	Of, Or, Otherwise, Out, Over,
	Parse, Procedure, Pull,
	Raise, Readonly, Ref, Requires, Return,
	Say, Select, Shl, Shr,
	Then, To, Trace, True, Try,
	Until, Upper, Use, Using, Ushr,
	Value, Var,
	When, While, With,
	Xor,
	// After Xor, out of order: the parser's keyword sets are a ulong, and When is bit 63 (Parser.Bit).
	Same, Warn, Input, Change,
#pragma warning restore CS1591
}

/// <summary>Finds the keyword an identifier spells.</summary>
public static class Keywords
{
	/// <summary>The length of the longest keyword.</summary>
	public const int MaxLength = 9;

	/// <summary>The keyword spelled exactly by <paramref name="text"/>, or <see cref="Keyword.None"/>.</summary>
	/// <remarks>
	/// A switch on the first byte, then at most five comparisons of a few bytes. Kept by hand for
	/// now; a test checks it against the <see cref="Keyword"/> members, and a source generator can
	/// take over if a benchmark shows it is worth it.
	/// </remarks>
	public static Keyword Find(ReadOnlySpan<byte> text)
	{
		if (text.Length is < 2 or > MaxLength)
			return Keyword.None;

		return text[0] switch
		{
			(byte)'a' => text.SequenceEqual("address"u8) ? Keyword.Address
				: text.SequenceEqual("and"u8) ? Keyword.And
				: text.SequenceEqual("anyway"u8) ? Keyword.Anyway
				: text.SequenceEqual("arg"u8) ? Keyword.Arg
				: text.SequenceEqual("as"u8) ? Keyword.As
				: text.SequenceEqual("async"u8) ? Keyword.Async
				: text.SequenceEqual("await"u8) ? Keyword.Await
				: Keyword.None,
			(byte)'b' => text.SequenceEqual("by"u8) ? Keyword.By : Keyword.None,
			(byte)'c' => text.SequenceEqual("call"u8) ? Keyword.Call
				: text.SequenceEqual("caseless"u8) ? Keyword.Caseless
				: text.SequenceEqual("catch"u8) ? Keyword.Catch
				: text.SequenceEqual("change"u8) ? Keyword.Change
				: text.SequenceEqual("constant"u8) ? Keyword.Constant
				: Keyword.None,
			(byte)'d' => text.SequenceEqual("default"u8) ? Keyword.Default
				: text.SequenceEqual("do"u8) ? Keyword.Do
				: text.SequenceEqual("dynamic"u8) ? Keyword.Dynamic
				: Keyword.None,
			(byte)'e' => text.SequenceEqual("else"u8) ? Keyword.Else
				: text.SequenceEqual("end"u8) ? Keyword.End
				: text.SequenceEqual("exit"u8) ? Keyword.Exit
				: text.SequenceEqual("expose"u8) ? Keyword.Expose
				: Keyword.None,
			(byte)'f' => text.SequenceEqual("false"u8) ? Keyword.False
				: text.SequenceEqual("finally"u8) ? Keyword.Finally
				: text.SequenceEqual("forever"u8) ? Keyword.Forever
				: Keyword.None,
			(byte)'i' => text.SequenceEqual("if"u8) ? Keyword.If
				: text.SequenceEqual("input"u8) ? Keyword.Input
				: text.SequenceEqual("interpret"u8) ? Keyword.Interpret
				: text.SequenceEqual("is"u8) ? Keyword.Is
				: text.SequenceEqual("iterate"u8) ? Keyword.Iterate
				: Keyword.None,
			(byte)'j' => text.SequenceEqual("jump"u8) ? Keyword.Jump : Keyword.None,
			(byte)'l' => text.SequenceEqual("lam"u8) ? Keyword.Lam
				: text.SequenceEqual("leave"u8) ? Keyword.Leave
				: text.SequenceEqual("lower"u8) ? Keyword.Lower
				: Keyword.None,
			(byte)'n' => text.SequenceEqual("nop"u8) ? Keyword.Nop
				: text.SequenceEqual("not"u8) ? Keyword.Not
				: text.SequenceEqual("null"u8) ? Keyword.Null
				: Keyword.None,
			(byte)'o' => text.SequenceEqual("of"u8) ? Keyword.Of
				: text.SequenceEqual("or"u8) ? Keyword.Or
				: text.SequenceEqual("otherwise"u8) ? Keyword.Otherwise
				: text.SequenceEqual("out"u8) ? Keyword.Out
				: text.SequenceEqual("over"u8) ? Keyword.Over
				: Keyword.None,
			(byte)'p' => text.SequenceEqual("parse"u8) ? Keyword.Parse
				: text.SequenceEqual("procedure"u8) ? Keyword.Procedure
				: text.SequenceEqual("pull"u8) ? Keyword.Pull
				: Keyword.None,
			(byte)'r' => text.SequenceEqual("raise"u8) ? Keyword.Raise
				: text.SequenceEqual("readonly"u8) ? Keyword.Readonly
				: text.SequenceEqual("ref"u8) ? Keyword.Ref
				: text.SequenceEqual("requires"u8) ? Keyword.Requires
				: text.SequenceEqual("return"u8) ? Keyword.Return
				: Keyword.None,
			(byte)'s' => text.SequenceEqual("same"u8) ? Keyword.Same
				: text.SequenceEqual("say"u8) ? Keyword.Say
				: text.SequenceEqual("select"u8) ? Keyword.Select
				: text.SequenceEqual("shl"u8) ? Keyword.Shl
				: text.SequenceEqual("shr"u8) ? Keyword.Shr
				: Keyword.None,
			(byte)'t' => text.SequenceEqual("then"u8) ? Keyword.Then
				: text.SequenceEqual("to"u8) ? Keyword.To
				: text.SequenceEqual("trace"u8) ? Keyword.Trace
				: text.SequenceEqual("true"u8) ? Keyword.True
				: text.SequenceEqual("try"u8) ? Keyword.Try
				: Keyword.None,
			(byte)'u' => text.SequenceEqual("until"u8) ? Keyword.Until
				: text.SequenceEqual("upper"u8) ? Keyword.Upper
				: text.SequenceEqual("use"u8) ? Keyword.Use
				: text.SequenceEqual("using"u8) ? Keyword.Using
				: text.SequenceEqual("ushr"u8) ? Keyword.Ushr
				: Keyword.None,
			(byte)'v' => text.SequenceEqual("value"u8) ? Keyword.Value
				: text.SequenceEqual("var"u8) ? Keyword.Var
				: Keyword.None,
			(byte)'w' => text.SequenceEqual("warn"u8) ? Keyword.Warn
				: text.SequenceEqual("when"u8) ? Keyword.When
				: text.SequenceEqual("while"u8) ? Keyword.While
				: text.SequenceEqual("with"u8) ? Keyword.With
				: Keyword.None,
			(byte)'x' => text.SequenceEqual("xor"u8) ? Keyword.Xor : Keyword.None,
			_ => Keyword.None,
		};
	}

	/// <summary>
	/// The keyword <paramref name="text"/> spells in another case (<c>SAY</c>, <c>Say</c>), or
	/// <see cref="Keyword.None"/>, also when it spells one exactly.
	/// </summary>
	/// <remarks>Keywords are lowercase only; this exists so a diagnostic can say "did you mean 'say'?".</remarks>
	public static Keyword FindIgnoringCase(ReadOnlySpan<byte> text)
	{
		if (text.Length is < 2 or > MaxLength)
			return Keyword.None;

		Span<byte> lower = stackalloc byte[MaxLength];
		var hadUppercase = false;
		for (var i = 0; i < text.Length; i++)
		{
			var b = text[i];
			if ((uint)(b - 'A') <= 'Z' - 'A')
			{
				b |= 0x20;
				hadUppercase = true;
			}

			lower[i] = b;
		}

		return hadUppercase ? Find(lower[..text.Length]) : Keyword.None;
	}

	/// <summary>How the keyword is spelled.</summary>
	public static string GetText(Keyword keyword) =>
		keyword == Keyword.None ? "" : keyword.ToString().ToLowerInvariant();
}
