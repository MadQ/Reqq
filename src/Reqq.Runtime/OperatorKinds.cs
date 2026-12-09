namespace Reqq.Runtime;

// The operators, as the binder resolves them and both tiers and the run time apply them. They live
// here rather than in the bound tree because the run time applies them itself: to typed values for
// the interpreter, and to dynamic ones for both tiers.

/// <summary>A unary operator.</summary>
public enum UnaryOperator : byte
{
	/// <summary><c>-x</c>.</summary>
	Negate,

	/// <summary><c>+x</c>.</summary>
	Plus,

	/// <summary><c>not x</c> on a <c>bool</c>.</summary>
	LogicalNot,

	/// <summary><c>not x</c> on an integer: the bitwise complement.</summary>
	Complement,
}

/// <summary>A binary operator.</summary>
public enum BinaryOperator : byte
{
	Add, Subtract, Multiply, Divide, Remainder, Power,
	ShiftLeft, ShiftRight, UnsignedShiftRight,
	Equal, NotEqual, Less, LessOrEqual, Greater, GreaterOrEqual,

	/// <summary><c>and</c> on integers: bitwise.</summary>
	BitwiseAnd,

	/// <summary><c>or</c> on integers: bitwise.</summary>
	BitwiseOr,

	/// <summary><c>xor</c> on integers (bitwise) or on <c>bool</c> (logical; there is no short circuit to take).</summary>
	Xor,

	/// <summary><c>and</c> on <c>bool</c>: short-circuit.</summary>
	LogicalAnd,

	/// <summary><c>or</c> on <c>bool</c>: short-circuit.</summary>
	LogicalOr,
}

/// <summary>Spellings of the operators, for messages.</summary>
public static class OperatorSpelling
{
	/// <summary>The Reqq spelling of a binary operator.</summary>
	public static string Of(BinaryOperator op) => op switch
	{
		BinaryOperator.Add => "+",
		BinaryOperator.Subtract => "-",
		BinaryOperator.Multiply => "*",
		BinaryOperator.Divide => "/",
		BinaryOperator.Remainder => "%",
		BinaryOperator.Power => "**",
		BinaryOperator.ShiftLeft => "shl",
		BinaryOperator.ShiftRight => "shr",
		BinaryOperator.UnsignedShiftRight => "ushr",
		BinaryOperator.Equal => "=",
		BinaryOperator.NotEqual => "<>",
		BinaryOperator.Less => "<",
		BinaryOperator.LessOrEqual => "<=",
		BinaryOperator.Greater => ">",
		BinaryOperator.GreaterOrEqual => ">=",
		BinaryOperator.BitwiseAnd or BinaryOperator.LogicalAnd => "and",
		BinaryOperator.BitwiseOr or BinaryOperator.LogicalOr => "or",
		BinaryOperator.Xor => "xor",
		_ => op.ToString(),
	};

	/// <summary>The Reqq spelling of a unary operator.</summary>
	public static string Of(UnaryOperator op) => op switch
	{
		UnaryOperator.Negate => "-",
		UnaryOperator.Plus => "+",
		_ => "not",
	};
}
