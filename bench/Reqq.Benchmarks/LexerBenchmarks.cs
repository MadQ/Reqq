using System.Text;
using BenchmarkDotNet.Attributes;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Text;

namespace Reqq.Benchmarks;

/// <summary>
/// Lexer throughput over about 1 MB of Reqq-like source: a mix of clauses, comments, numbers and
/// every string form, repeated. Results are per call, so divide the size by the mean for MB/s.
/// </summary>
[MemoryDiagnoser]
public class LexerBenchmarks
{
	const string chunk = """"
		/// Sums the squares of a list.
		sumSquares: procedure expose total -- a line comment
			arg values
			total = 0
			do v over values
				total += v ** 2 /* block /* nested */ comment */
			end
			say $"Total: {total:N2} of {values.Count} values" "done"
			mask = 0xFF_FF + 0b1010 + 1_000_000 + 3.14e-2m
			path = @"C:\temp\data.txt" || "48 65 6C 6C 6F"x || 'c'
			json = $$"""{"total": {{total}}, "ok": true}"""
			if total >= 100 and total <> 42 then return f(total, [1, 2, 3])
			return total

		"""";

	SourceText source = null!;

	[GlobalSetup]
	public void Setup()
	{
		var builder = new StringBuilder();
		while (builder.Length < 1_000_000)
			builder.Append(chunk);
		source = SourceText.From(builder.ToString());

		// Errors take slower paths; a typo in the sample would measure those instead.
		var diagnostics = Lexer.Lex(source).Diagnostics;
		if (diagnostics.Count > 0)
			throw new InvalidOperationException($"The benchmark sample does not lex cleanly: {diagnostics[0]}");
	}

	[Benchmark]
	public int Lex() => Lexer.Lex(source).Count;
}
