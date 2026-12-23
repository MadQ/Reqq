using System.Globalization;
using System.Text;
using Reqq.Semantics.Binding;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Parsing;
using Reqq.Syntax.Text;

namespace Reqq.Semantics.Tests;

/// <summary>
/// Turns binder output into short strings, so a test states what a program means in one line.
/// </summary>
/// <remarks>
/// <para>
/// The format is an S-expression per statement of the top level, separated by <c> | </c>.
/// A constant is <c>type:value</c> (<c>int:3</c>, <c>string:"a b"</c>, <c>null:null</c>); a variable
/// is its name; every other node is <c>(head child …)</c>, where the head says what the node does
/// and, where the type matters, which type: <c>(+ int a b)</c> is an <c>int</c> addition,
/// <c>(conv long ImplicitNumeric x)</c> a conversion of <c>x</c> to <c>long</c>.
/// </para>
/// <para>
/// The format exists for these tests only; it is not an API, and changing it means changing the
/// expected strings.
/// </para>
/// </remarks>
static class BinderTestHelpers
{
	public static BoundProgram Bind(string source, TypeScope? types = null) => Binder.Bind(Parser.Parse(SourceText.From(source)), types);

	/// <summary>The IDs of every diagnostic for <paramref name="source"/> (lexer, parser and binder), in source order, separated by blanks; bound with the safe core, or with <paramref name="types"/>.</summary>
	public static string DiagnosticIds(string source, TypeScope? types = null) => string.Join(" ", Bind(source, types).Diagnostics.Select(d => d.Id));

	/// <summary>The messages of the diagnostics for <paramref name="source"/>, one per line.</summary>
	public static string Messages(string source) => string.Join("\n", Bind(source).Diagnostics.Select(d => $"{d.Id}: {d.Message}"));

	/// <summary>The top level of <paramref name="source"/>, as described on the class. A program with diagnostics fails the test, to keep error cascades out of the expected strings.</summary>
	public static string TopLevel(string source)
	{
		var program = Bind(source);
		if (program.Diagnostics.Count > 0)
			throw new InvalidOperationException("Unexpected diagnostics:\n" + string.Join("\n", program.Diagnostics));
		return string.Join(" | ", program.Main.Statements.Select(Describe));
	}

	/// <summary>The body of the procedure called <paramref name="name"/>, as for <see cref="TopLevel"/>.</summary>
	public static string Body(string source, string name)
	{
		var program = Bind(source);
		if (program.Diagnostics.Count > 0)
			throw new InvalidOperationException("Unexpected diagnostics:\n" + string.Join("\n", program.Diagnostics));
		return string.Join(" | ", program.Procedures.Single(p => p.Name == name).Body.Statements.Select(Describe));
	}

	/// <summary>The value of the last statement of the top level, an assignment or a <c>say</c>, as described on the class.</summary>
	public static string Value(string source)
	{
		var program = Bind(source);
		if (program.Diagnostics.Count > 0)
			throw new InvalidOperationException("Unexpected diagnostics:\n" + string.Join("\n", program.Diagnostics));
		return program.Main.Statements[^1] switch
		{
			BoundAssignment a => Describe(a.Value),
			BoundSay { Value: { } v } => Describe(v),
			var other => throw new InvalidOperationException($"Not an assignment or a say: {other}"),
		};
	}

	/// <summary>The type of the value of the last statement, as <see cref="Value"/> finds it.</summary>
	public static string TypeOf(string source)
	{
		var program = Bind(source);
		if (program.Diagnostics.Count > 0)
			throw new InvalidOperationException("Unexpected diagnostics:\n" + string.Join("\n", program.Diagnostics));
		return program.Main.Statements[^1] switch
		{
			BoundAssignment a => a.Value.Type.Name,
			BoundSay { Value: { } v } => v.Type.Name,
			var other => throw new InvalidOperationException($"Not an assignment or a say: {other}"),
		};
	}

	public static string Describe(BoundNode? node) => node switch
	{
		null => "_",
		BoundLiteral l => $"{l.Type.Name}:{Format(l.Value)}",
		BoundBytes b => $"bytes:{Convert.ToHexString([.. b.Value])}",
		BoundVariable v => v.Variable.Name,
		BoundError => "error",
		BoundUnary u => $"({u.Operator} {u.Type.Name} {Describe(u.Operand)})",
		BoundBinary b => $"({Operators.Spelling(b.Operator)}{(b.Operator is BinaryOperator.LogicalAnd or BinaryOperator.LogicalOr ? "?" : "")} {b.OperandType.Name} {Describe(b.Left)} {Describe(b.Right)})",
		BoundConcatenation c => $"({(c.Separator.Length == 0 ? "||" : "blank")} {Describe(c.Left)} {Describe(c.Right)})",
		BoundConversion c => $"(conv {c.Type.Name} {c.Kind} {Describe(c.Operand)})",
		BoundCoalesce c => $"(otherwise {c.Type.Name} {Describe(c.Left)} {Describe(c.Right)})",
		BoundIsNull i => $"(is{(i.Negated ? "-not" : "")}-null {Describe(i.Operand)})",
		BoundIsType i => $"(is{(i.Negated ? "-not" : "")} {i.TestType.Name} {Describe(i.Operand)})",
		BoundCall c => $"(call {c.Procedure.Name}{string.Concat(c.Arguments.Select(a => " " + Describe(a)))})",
		BoundInterpolatedString s => $"(interpolated{string.Concat(s.Parts.Select(p => " " + (p.Value is null ? Format(p.Text) : $"{{{Describe(p.Value)}{(p.Alignment is { } a ? "," + a : "")}{(p.Format is { } f ? ":" + f : "")}}}")))})",
		BoundBlock b => $"(block{string.Concat(b.Statements.Select(s => " " + Describe(s)))})",
		BoundAssignment a => $"(= {a.Variable.Name} {Describe(a.Value)})",
		BoundExpressionStatement e => Describe(e.Expression),
		BoundSay s => s.Value is null ? "(say)" : $"(say {Describe(s.Value)})",
		BoundRaise => "(raise)",
		BoundIf i => $"(if {Describe(i.Condition)} {Describe(i.Then)}{(i.Else is null ? "" : " " + Describe(i.Else))})",
		BoundLoop l => $"(loop {l.Loop.Name} init:{Describe(l.Initializer)} while:{Describe(l.Condition)} {Describe(l.Body)} next:{Describe(l.Increment)} end-while:{Describe(l.BottomCondition)})",
		BoundForEach f => $"(over {f.Loop.Name} {f.Element.Name} {Describe(f.Collection)} {Describe(f.Body)}{(f.BottomCondition is null ? "" : " end-while:" + Describe(f.BottomCondition))})",
		BoundSelect s => $"(select{string.Concat(s.Cases.Select(c => $" (when {Describe(c.Condition)} {Describe(c.Body)})"))}{(s.Otherwise is null ? "" : " (otherwise " + Describe(s.Otherwise) + ")")})",
		BoundLeave l => $"(leave {l.Loop.Name})",
		BoundIterate i => $"(iterate {i.Loop.Name})",
		BoundLabelStatement l => $"{l.Label.Name}:",
		BoundJump j => $"(jump {j.Label.Name})",
		BoundReturn r => r.Value is null ? "(return)" : $"(return {Describe(r.Value)})",
		BoundExit e => e.Value is null ? "(exit)" : $"(exit {Describe(e.Value)})",
		_ => node.GetType().Name,
	};

	static string Format(object? value) => value switch
	{
		null => "null",
		string s => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "\\r").Replace("\t", "\\t") + "\"",
		char c => $"'{c}'",
		bool b => b ? "true" : "false",
		IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
		_ => value.ToString() ?? "",
	};
}
