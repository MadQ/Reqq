using System.Text;
using BenchmarkDotNet.Attributes;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Parsing;
using Reqq.Syntax.Text;

namespace Reqq.Benchmarks;

/// <summary>
/// Parser throughput over about 1 MB of Reqq source that uses most of the grammar, repeated:
/// the parser alone over tokens lexed once, and lexing plus parsing, which is what a host or the
/// REPL pays. Results are per call, so divide the size by the mean for MB/s.
/// </summary>
[MemoryDiagnoser]
public class ParserBenchmarks
{
	const string chunk = """"
		/// Sums the squares of a list.
		procedure sumSquares(values as List of int, scale = 1) as long expose total
			total = 0
			do v over values
				total += v ** 2 * scale /* block /* nested */ comment */
			end
			say $"Total: {total:N2} of {values.Count} values" "done"
			mask = 0xFF_FF + 0b1010 + 1_000_000 + 3.14e-2m
			path = @"C:\temp\data.txt" || "48 65 6C 6C 6F"x || 'c'
			if total >= 100 and total <> 42 then return f(total, items[1, 2])
			else if total is null then raise ArgumentException("no total")
			rows: do i as int = 1 to values.Count by 2
				select
					when values[i] < 0 then iterate rows
					when values[i] = 0 then leave rows
					otherwise call log "value", values[i]
				end
			end rows
			try
				squares = values.Select(lam x to x * x).Where(lam (x) to x > scale)
			catch e as InvalidOperationException when e.Message.Length > 0
				say "failed:" e.Message
			finally
				nop
			end
			return total
		end sumSquares

		"""";

	LexResult lexed = null!;

	[GlobalSetup]
	public void Setup()
	{
		var builder = new StringBuilder();
		while (builder.Length < 1_000_000)
			builder.Append(chunk);
		lexed = Lexer.Lex(SourceText.From(builder.ToString()));

		// Errors take slower paths; a typo in the sample would measure those instead.
		var diagnostics = Parser.Parse(lexed).Diagnostics;
		if (diagnostics.Count > 0)
			throw new InvalidOperationException($"The benchmark sample does not parse cleanly: {diagnostics[0]}");
	}

	[Benchmark]
	public int Parse() => Parser.Parse(lexed).Count;

	[Benchmark]
	public int LexAndParse() => Parser.Parse(lexed.Source).Count;
}
