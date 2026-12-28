using Reqq.Syntax.Parsing;
using static Reqq.Syntax.Tests.Parsing.ParserTestHelpers;

namespace Reqq.Syntax.Tests.Parsing;

/// <summary>
/// What the parser does with broken input, and the properties every tree has whatever the input.
/// The REPL depends on both: it parses every line as the user types it, and must tell "not done
/// yet" from "wrong".
/// </summary>
public class RecoveryAndInvariantTests
{
	const string program = """
		#!/usr/bin/env reqq
		/// Greets people.
		total = 0
		names as List of string = List of string()
		say greet("Ada")
		call log "done"

		procedure greet(name as string, punctuation = "!") as string expose total
			total += 1
			return "Hello," name || punctuation
		end greet

		procedure log(message as string)
			say "log:" message
		end log

		rows: do r over table.Rows
			do c over r.Cells
				if c.IsEmpty then iterate rows
				if c.Value = "stop" then leave rows
			end
		end rows

		try
			text = File.ReadAllText(path)
		catch e as FileNotFoundException
			say $"missing: {path,-10:G}"
		finally
			say "done"
		end

		select
			when total > 10 then say "many"
			otherwise say "few"
		end

		squares = xs.Select(lam x to x * x)
		xs.ForEach(lam x do
			say x
		end)
		count = Dictionary of (string, int) default 0
		x = a is not null and b <> 2 ** -1
		""";

	/// <summary>
	/// The structural invariants (see <see cref="ParserTestHelpers.CheckInvariants"/>) hold for a
	/// program that uses most of the grammar, and it parses without diagnostics.
	/// </summary>
	[Test]
	public async Task A_full_program_parses_cleanly_and_keeps_the_invariants()
	{
		var result = Parse(program);
		await Assert.That(string.Join(" ", result.Diagnostics)).IsEqualTo("");
		await Assert.That(CheckInvariants(result)).IsEqualTo("");
		await Assert.That(result.IsIncomplete).IsFalse();
	}

	/// <summary>
	/// Every prefix of the program, cut at every byte, parses without an exception and keeps the
	/// invariants. A prefix is what the REPL sees while a block is being typed, and it cuts strings,
	/// brackets and blocks in every possible place, which is where recovery code breaks.
	/// </summary>
	[Test]
	public async Task Every_prefix_parses_and_keeps_the_invariants()
	{
		for (var length = 0; length <= program.Length; length++)
		{
			var prefix = program[..length];
			await Assert.That(CheckInvariants(Parse(prefix))).IsEqualTo("").Because(prefix);
		}
	}

	/// <summary>
	/// Text with an open block ends "incomplete", so the REPL shows a continuation prompt; the same
	/// text with its <c>end</c> is complete. A <c>then</c> with nothing after it is incomplete too, and so is an operator,
	/// whose clause goes on with the next line, but not one before a <c>;</c> or an assignment's <c>=</c>, which does not.
	/// </summary>
	[Test]
	public async Task Open_blocks_make_the_text_incomplete()
	{
		await Assert.That(Parse("do i = 1 to 3\n\tsay i").IsIncomplete).IsTrue();
		await Assert.That(Parse("do i = 1 to 3\n\tsay i\nend").IsIncomplete).IsFalse();
		await Assert.That(Parse("if a then").IsIncomplete).IsTrue();
		await Assert.That(Parse("select\n\twhen a then say 1").IsIncomplete).IsTrue();
		await Assert.That(Parse("select a").IsIncomplete).IsTrue();
		await Assert.That(Parse("x = select a").IsIncomplete).IsTrue();
		await Assert.That(Parse("x = select\n\twhen a to 1").IsIncomplete).IsTrue();
		await Assert.That(Parse("x = select a when 1 to 2; end").IsIncomplete).IsFalse();
		await Assert.That(Parse("x = if a").IsIncomplete).IsTrue();
		await Assert.That(Parse("x = if a to 1\n").IsIncomplete).IsTrue();
		await Assert.That(Parse("x = if a to 1 else").IsIncomplete).IsTrue();
		await Assert.That(Parse("x = if a to 1;").IsIncomplete).IsFalse();
		await Assert.That(Parse("x = if a to 1 else 2").IsIncomplete).IsFalse();
		await Assert.That(Parse("change a").IsIncomplete).IsTrue();
		await Assert.That(Parse("change a\n\twhen 1 to 2").IsIncomplete).IsTrue();
		await Assert.That(Parse("change a when 1 to\n").IsIncomplete).IsTrue();
		await Assert.That(Parse("change a when 1 to 2").IsIncomplete).IsFalse();
		await Assert.That(Parse("procedure p()").IsIncomplete).IsTrue();
		await Assert.That(Parse("x = 1 +").IsIncomplete).IsTrue();
		await Assert.That(Parse("x = a and not\n").IsIncomplete).IsTrue();
		await Assert.That(Parse("x = 1 +;").IsIncomplete).IsFalse();
		await Assert.That(Parse("x =").IsIncomplete).IsFalse();
	}

	/// <summary>
	/// A block without its <c>end</c> is reported at the keyword that opened it, which is where the
	/// fix goes, not at the end of the file.
	/// </summary>
	[Test]
	public async Task An_unclosed_block_is_reported_at_its_opener()
	{
		var result = Parse("say 1\ndo forever\n\tsay 2");
		await Assert.That(string.Join(" ", result.Diagnostics.Select(d => d.Id))).IsEqualTo("RQ0026");
		await Assert.That(result.Diagnostics[0].Span.Start).IsEqualTo(6);
	}

	/// <summary>
	/// <c>end</c> or <c>else</c> with no block to belong to is reported, skipped, and parsing goes on
	/// with the next clause.
	/// </summary>
	[Test]
	public async Task Misplaced_keywords_are_skipped()
	{
		await Assert.That(DiagnosticIds("end\nsay 1")).IsEqualTo("RQ0025");
		await Assert.That(Tree("else say 1\nsay 2")).IsEqualTo("Skipped:else | Skipped:say | Skipped:1 | (Say Literal:2)");
	}

	/// <summary>
	/// Only the first problem in a clause is reported: the rest of a broken clause is usually broken
	/// because of it. The next clause gets its own report.
	/// </summary>
	[Test]
	public async Task One_diagnostic_per_clause()
	{
		await Assert.That(DiagnosticIds("x = (a + ) * ( b")).IsEqualTo("RQ0019");
		await Assert.That(DiagnosticIds("x = )\ny = )")).IsEqualTo("RQ0019 RQ0019");
	}

	/// <summary>
	/// A clause with something after its end, such as <c>say 1 2)</c>, reports the stray token and
	/// keeps it as a skipped leaf, so the tree still covers every token.
	/// </summary>
	[Test]
	public async Task Tokens_after_a_complete_clause_are_skipped()
	{
		var result = Parse("say 1 )");
		await Assert.That(string.Join(" ", result.Diagnostics.Select(d => d.Id))).IsEqualTo("RQ0020");
		await Assert.That(Describe(result, withTokens: false)).IsEqualTo("(Say Literal:1) | Skipped:)");
	}

	/// <summary>
	/// A missing token becomes a missing node in the tree, so the binder sees the clause's shape:
	/// here an <c>if</c> without its <c>then</c>, whose clause on the next line is still parsed as the
	/// <c>then</c> clause.
	/// </summary>
	[Test]
	public async Task Missing_tokens_become_missing_nodes()
	{
		await Assert.That(FullTree("if a\nsay 1")).IsEqualTo("(If Name:a Token! (Say Literal:1))");
		await Assert.That(DiagnosticIds("if a\nsay 1")).IsEqualTo("RQ0019");
	}

	/// <summary>
	/// A lexer error is not reported a second time by the parser: a broken character literal is
	/// one error, not also "expected an expression".
	/// </summary>
	[Test]
	public async Task Lexer_errors_are_not_repeated() =>
		await Assert.That(DiagnosticIds("say 'hello'")).IsEqualTo("RQ0005");

	/// <summary>
	/// A <c>then</c> whose clause is missing, right before the <c>end</c> of the enclosing block, must
	/// leave that <c>end</c> to the block: taking it as a misplaced clause would leave the block
	/// unclosed and report a second, misleading error at its <c>do</c>.
	/// </summary>
	[Test]
	public async Task A_missing_then_clause_leaves_the_end_to_its_block()
	{
		await Assert.That(DiagnosticIds("do\n\tif a then\nend")).IsEqualTo("RQ0019");
		await Assert.That(Tree("do\n\tif a then\nend")).IsEqualTo("(Do (If Name:a Nop!) End:end)");
	}

	/// <summary>
	/// The parser keeps sets of keywords as bits of a <see cref="ulong"/>: the words that end a list of
	/// clauses (<c>end</c>, <c>catch</c>, <c>finally</c>) and a <c>select</c>'s (<c>when</c>,
	/// <c>otherwise</c>). Those must be below 64. Since <c>requires</c> there are more than 64 keywords,
	/// and a keyword past them is in no set rather than taking another's bit; the second line shows
	/// <c>xor</c>, the 64th, used as a name inside a block, which a set that mistook it for <c>end</c>
	/// would end early. A keyword that must be in a set and is not below 64 needs a wider set.
	/// </summary>
	[Test]
	public async Task Every_keyword_in_a_set_fits_in_64_bits()
	{
		using var _ = Assert.Multiple();
		await Assert.That(new[] { Reqq.Syntax.Lexing.Keyword.End, Reqq.Syntax.Lexing.Keyword.Catch, Reqq.Syntax.Lexing.Keyword.Finally, Reqq.Syntax.Lexing.Keyword.When, Reqq.Syntax.Lexing.Keyword.Otherwise }.Max(k => (int)k)).IsLessThan(64);
		await Assert.That(DiagnosticIds("do\n\txor = 1\n\tsay xor\nend\nselect\n\twhen xor = 1 then say xor\n\totherwise nop\nend")).IsEqualTo("");
	}

	/// <summary>
	/// Nesting deep enough to exhaust the stack (100,000 levels of parentheses, unary minus,
	/// tuple types and <c>do</c> blocks) gives RQ0034 instead of a stack overflow, which no host
	/// could catch. The tree must still keep its invariants, and the error is reported once, not
	/// once per open level.
	/// </summary>
	[Test]
	[Arguments("x = ", "(", "1", ")")]
	[Arguments("x = ", "- ", "1", "")]
	[Arguments("x as ", "(", "int", ")")]
	[Arguments("", "do\n", "nop\n", "end\n")]
	public async Task Deep_nesting_is_reported_not_a_crash(string prefix, string open, string middle, string close)
	{
		const int depth = 100_000;
		var source = prefix + string.Concat(Enumerable.Repeat(open, depth)) + middle + string.Concat(Enumerable.Repeat(close, depth));
		var result = await Task.Run(() => Parse(source));
		await Assert.That(string.Join(" ", result.Diagnostics.Select(d => d.Id))).IsEqualTo("RQ0034");
		await Assert.That(CheckInvariants(result)).IsEqualTo("");
	}

	/// <summary>
	/// A condition without its <c>then</c> is parsed a second time, up to the instruction in it, so that the missing word is the one
	/// error. Conditions in lambdas in conditions must not each do so: the work would double with every level, and a
	/// script of 60 short lines, from someone a host does not trust, would keep its parser busy for ever.
	/// </summary>
	/// <remarks>
	/// 60 levels would be some 10^18 parses if each doubled the work, and are under 2,000 when each remembers where it ends; the time limit is far
	/// above what those need and far below what the doubling would take. Each level reports its own missing <c>then</c>.
	/// </remarks>
	[Test, Timeout(20_000)]
	public async Task Nested_conditions_without_then_are_not_parsed_over_and_over(CancellationToken cancellationToken)
	{
		const int depth = 60;
		var source = string.Concat(Enumerable.Repeat("if lam x do\n", depth)) + "nop\n" + string.Concat(Enumerable.Repeat("end\n", depth));
		var result = await Task.Run(() => Parse(source), cancellationToken).WaitAsync(cancellationToken);
		await Assert.That(result.Diagnostics.Count(d => d.Id == "RQ0019")).IsGreaterThanOrEqualTo(depth);
		await Assert.That(CheckInvariants(result)).IsEqualTo("");
	}

	/// <summary>
	/// A missing <c>then</c> is the one error in a lambda in a condition too, and in the condition around it, so neither forgets where
	/// it ends because of the other. Each <c>if</c> is without it, and in each the instruction would otherwise be joined to the value before it.
	/// </summary>
	/// <remarks>The inner <c>do</c> has an <c>end</c> of its own: were it not read as a block, that would end the lambda, and errors would follow.</remarks>
	[Test]
	public async Task A_missing_then_is_one_error_in_a_lambda_in_a_condition_too() =>
		await Assert.That(DiagnosticIds("if xs.Any(lam x do\n\tif x > 1 do\n\t\tsay x\n\tend\n\treturn true\nend) say 1\nsay 2")).IsEqualTo("RQ0019 RQ0019");

	/// <summary>
	/// The node layout stays at 12 bytes, like a token: a million nodes fit in 12 MB.
	/// </summary>
	[Test]
	public async Task Node_is_twelve_bytes() =>
		await Assert.That(System.Runtime.CompilerServices.Unsafe.SizeOf<Node>()).IsEqualTo(12);
}
