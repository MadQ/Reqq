using static Reqq.Semantics.Tests.BinderTestHelpers;

namespace Reqq.Semantics.Tests;

/// <summary>
/// Types, conversions, operators and constant folding: what an expression means. Reqq promises
/// C#'s numeric semantics (numeric model §1), so most expectations here are what C# gives for the
/// same expression, and a test says so where the reason is C#'s rule rather than Reqq's.
/// </summary>
public class ExpressionBindingTests
{
	/// <summary>
	/// Literals take C#'s types: an integer is the first of <c>int</c>, <c>uint</c>, <c>long</c>,
	/// <c>ulong</c> that holds it, a suffix narrows the choice, a real number is a <c>double</c>
	/// unless its suffix says otherwise. The values sit at each boundary, where a wrong rule shows.
	/// </summary>
	[Test]
	[Arguments("2147483647", "int")]
	[Arguments("2147483648", "uint")]
	[Arguments("4294967296", "long")]
	[Arguments("9223372036854775808", "ulong")]
	[Arguments("1u", "uint")]
	[Arguments("1l", "long")]
	[Arguments("1ul", "ulong")]
	[Arguments("0xFFFFFFFF", "uint")]
	[Arguments("0b1010", "int")]
	[Arguments("1.5", "double")]
	[Arguments("1e3", "double")]
	[Arguments("1.5f", "float")]
	[Arguments("1.5m", "decimal")]
	[Arguments("2d", "double")]
	[Arguments("'a'", "char")]
	[Arguments("\"a\"", "string")]
	[Arguments("true", "bool")]
	public async Task Literals_have_CSharp_types(string literal, string type) =>
		await Assert.That(TypeOf("x = " + literal)).IsEqualTo(type);

	/// <summary>
	/// A number too large for any type of its kind is an error, not a silent wrap: an integer above
	/// <c>ulong.MaxValue</c>, and a <c>double</c> that would be infinite (C#'s CS1021 and CS0594).
	/// </summary>
	[Test]
	[Arguments("18446744073709551616")]
	[Arguments("1e400")]
	public async Task Literals_too_large_are_errors(string literal) =>
		await Assert.That(DiagnosticIds("x = " + literal)).IsEqualTo("RQ0108");

	/// <summary>
	/// <c>-2147483648</c> is an <c>int</c> and <c>-9223372036854775808</c> a <c>long</c>, though the
	/// literals alone are a <c>uint</c> and a <c>ulong</c>: C#'s special case for the minimum values,
	/// which the numeric model keeps (§2).
	/// </summary>
	[Test]
	public async Task Minimum_values_are_special_cased()
	{
		await Assert.That(Value("x = -2147483648")).IsEqualTo("int:-2147483648");
		await Assert.That(Value("x = -9223372036854775808")).IsEqualTo("long:-9223372036854775808");
	}

	/// <summary>
	/// String forms decode as C# decodes them: escapes in a regular string, doubled quotes in a
	/// verbatim one, and a multi-line raw string without its first and last line and with the
	/// closing line's indentation removed from every line.
	/// </summary>
	[Test]
	public async Task String_forms_decode_like_CSharp()
	{
		await Assert.That(Value("x = \"a\\tb\\u0041\\x42\"")).IsEqualTo("string:\"a\\tbAB\"");
		await Assert.That(Value("x = @\"c:\\dir \"\"q\"\"\"")).IsEqualTo("string:\"c:\\\\dir \\\"q\\\"\"");
		await Assert.That(Value("x = \"\"\"\n\t\tone\n\t\t  two\n\t\t\"\"\"")).IsEqualTo("string:\"one\\n  two\"");
		await Assert.That(Value("x = \"\"\"a \"quoted\" b\"\"\"")).IsEqualTo("string:\"a \\\"quoted\\\" b\"");
	}

	/// <summary>
	/// Hex, binary and UTF-8 strings are <c>byte[]</c>, which Reqq writes <c>array of byte</c>
	/// (language design §3, §4), and Rexx's grouping rule pads the first group on the left:
	/// <c>"abc"x</c> is <c>0A BC</c>, <c>"1 0000 0001"b</c> is <c>01 01</c>.
	/// </summary>
	[Test]
	public async Task Byte_strings_are_byte_arrays()
	{
		await Assert.That(Value("x = \"abc\"x")).IsEqualTo("bytes:0ABC");
		await Assert.That(Value("x = \"1 0000 0001\"b")).IsEqualTo("bytes:0101");
		await Assert.That(Value("x = \"é\"u8")).IsEqualTo("bytes:C3A9");
		await Assert.That(TypeOf("x = \"ff\"x")).IsEqualTo("array of byte");
	}

	/// <summary>
	/// A type is named in messages as a script writes it (language design §4), so that the name
	/// can be copied into a declaration: an array as <c>array of T</c>, a tuple as its elements in
	/// parentheses, nested ones as they nest. The inputs make each kind with .NET's own spelling
	/// (<c>ValueTuple of …</c>, <c>Split</c>'s <c>string[]</c>), so the name comes from the type,
	/// not from how the script wrote it. The nine-element tuple checks that the eighth type
	/// argument, .NET's nested rest, is flattened into one list as C# shows it.
	/// </summary>
	[Test]
	public async Task Types_are_named_as_Reqq_writes_them()
	{
		await Assert.That(TypeOf("x = \"a b\".Split(' ')")).IsEqualTo("array of string");
		await Assert.That(TypeOf("x = ValueTuple of (int, string)(1, \"a\")")).IsEqualTo("(int, string)");
		await Assert.That(TypeOf("x = List of array of (int, bool)()")).IsEqualTo("List of array of (int, bool)");
		await Assert.That(TypeOf("x as (int, int, int, int, int, int, int, int, string)")).IsEqualTo("(int, int, int, int, int, int, int, int, string)");
	}

	/// <summary>
	/// A generic type's name in .NET ends in a backtick and its number of type parameters by convention only: obfuscators, and
	/// tools that write IL, leave it out. Such a type, which a host's library may hand a script, has a name in messages all the same, the plain
	/// one, on both sides that write one (the binder's and the run-time errors'), where taking the part before the backtick would throw.
	/// </summary>
	/// <remarks>The type is made with <c>AssemblyBuilder</c>, as C# always writes the backtick.</remarks>
	[Test]
	public async Task A_generic_type_without_a_backtick_in_its_name_has_a_name()
	{
		var module = System.Reflection.Emit.AssemblyBuilder.DefineDynamicAssembly(new("Bare"), System.Reflection.Emit.AssemblyBuilderAccess.Run).DefineDynamicModule("Bare");
		var bare = module.DefineType("Bare", System.Reflection.TypeAttributes.Public);
		bare.DefineGenericParameters("T");
		var made = bare.CreateType().MakeGenericType(typeof(int));
		await Assert.That(Symbols.TypeSymbol.From(made).Name).IsEqualTo("Bare");
		await Assert.That(Reqq.Runtime.ReqqText.TypeName(made)).IsEqualTo("Bare");
	}

	/// <summary>
	/// RQ0119's advice fits where the null is. For a variable it is <c>as Type</c>, written on the
	/// variable; a tuple element has nowhere to write that, so its message says what does work there,
	/// a variable that has a type, and names the element in words rather than quoting it as if it
	/// were a name. Both are checked so that the tuple wording cannot replace the variable's.
	/// </summary>
	[Test]
	public async Task A_null_tuple_element_says_how_to_give_it_a_type()
	{
		await Assert.That(Messages("pair = (null, \"a\")"))
			.IsEqualTo("RQ0119: Cannot infer a type for a tuple element from null; pass a variable that has a type instead, such as 'none as int? = null'.");
		await Assert.That(Messages("name = null")).IsEqualTo("RQ0119: Cannot infer a type for 'name' from null; give it one with 'as Type'.");
	}

	/// <summary>
	/// Binary numeric promotion picks C#'s operator: both operands convert to the best type that
	/// takes them both. <c>int + uint</c> is a <c>long</c> addition, <c>byte + byte</c> an
	/// <c>int</c> one, <c>int + double</c> a <c>double</c> one.
	/// </summary>
	[Test]
	[Arguments("a as int", "b as uint", "long")]
	[Arguments("a as byte", "b as byte", "int")]
	[Arguments("a as int", "b as double", "double")]
	[Arguments("a as long", "b as float", "float")]
	[Arguments("a as char", "b as char", "int")]
	[Arguments("a as decimal", "b as int", "decimal")]
	public async Task Numeric_promotion_follows_CSharp(string a, string b, string type) =>
		await Assert.That(TypeOf($"{a}\n{b}\nx = a + b")).IsEqualTo(type);

	/// <summary>
	/// The operands are converted explicitly in the bound tree, so a tier needs no promotion rules
	/// of its own: <c>a + b</c> with an <c>int</c> and a <c>long</c> converts the <c>int</c>.
	/// </summary>
	[Test]
	public async Task Operands_are_converted_to_the_operator_type() =>
		await Assert.That(Value("a as int\nb as long\nx = a + b")).IsEqualTo("(+ long (conv long ImplicitNumeric a) b)");

	/// <summary>
	/// Where C# has no single best operator it reports an error, and so does Reqq:
	/// <c>ulong + int</c> fits <c>float</c>, <c>double</c> and <c>decimal</c> equally (CS0034),
	/// and <c>float + decimal</c> fits nothing.
	/// </summary>
	[Test]
	public async Task Ambiguous_and_undefined_operators_are_errors()
	{
		await Assert.That(DiagnosticIds("a as ulong\nb as int\nx = a + b")).IsEqualTo("RQ0127");
		await Assert.That(DiagnosticIds("a as float\nb as decimal\nx = a + b")).IsEqualTo("RQ0105");
	}

	/// <summary>
	/// A constant converts to a smaller type when it fits (<c>b as byte = 1</c>), and the
	/// conversion happens at bind time, so the tree holds a <c>byte</c>. A constant that does not
	/// fit is an error, as is a variable of a larger type.
	/// </summary>
	[Test]
	public async Task Constants_convert_when_they_fit()
	{
		await Assert.That(Value("b as byte = 200")).IsEqualTo("byte:200");
		await Assert.That(DiagnosticIds("b as byte = 300")).IsEqualTo("RQ0102");
		await Assert.That(DiagnosticIds("i = 1\nb as byte = i")).IsEqualTo("RQ0102");
		await Assert.That(Value("u as ulong = 5")).IsEqualTo("ulong:5");
	}

	/// <summary>
	/// The same constant rule decides operators: <c>u + 1</c> on a <c>ulong</c> is a <c>ulong</c>
	/// addition because <c>1</c> converts to <c>ulong</c>, where a variable <c>int</c> would make
	/// it ambiguous.
	/// </summary>
	[Test]
	public async Task Constants_take_part_in_operator_resolution() =>
		await Assert.That(TypeOf("u as ulong\nx = u + 1")).IsEqualTo("ulong");

	/// <summary>
	/// Constant expressions fold, with C#'s results: integer division truncates, <c>%</c> is
	/// C#'s remainder, <c>**</c> is exact on integers, comparisons and logic fold to <c>bool</c>.
	/// </summary>
	[Test]
	[Arguments("7 / 2", "int:3")]
	[Arguments("-7 % 3", "int:-1")]
	[Arguments("2 ** 10", "int:1024")]
	[Arguments("2 ** 3 ** 2", "int:512")]
	[Arguments("1 + 2 * 3", "int:7")]
	[Arguments("1 shl 33", "int:2")]
	[Arguments("-1 ushr 28", "int:15")]
	[Arguments("6 and 3", "int:2")]
	[Arguments("not 0", "int:-1")]
	[Arguments("1 < 2", "bool:true")]
	[Arguments("true and not false", "bool:true")]
	[Arguments("1.5 * 2", "double:3")]
	[Arguments("\"a\" < \"b\"", "bool:true")]
	public async Task Constants_fold(string expression, string value) =>
		await Assert.That(Value("x = " + expression)).IsEqualTo(value);

	/// <summary>
	/// A constant that overflows is a compile-time error whether or not the file is checked
	/// (numeric model §6), and so is an integer division by a constant zero (C#'s CS0020). A
	/// floating-point division by zero is not an error: it is infinity, as in C#.
	/// </summary>
	[Test]
	public async Task Constant_overflow_and_division_by_zero_are_errors()
	{
		await Assert.That(DiagnosticIds("x = 2147483647 + 1")).IsEqualTo("RQ0108");
		await Assert.That(DiagnosticIds("x = 2 ** 40")).IsEqualTo("RQ0108");
		await Assert.That(DiagnosticIds("x = 1 / 0")).IsEqualTo("RQ0109");
		await Assert.That(Value("x = 1.0 / 0")).IsEqualTo("double:Infinity");
	}

	/// <summary>
	/// <c>+</c> never concatenates (numeric model §5); writing it between strings gets the targeted
	/// error, and <c>= null</c> gets the one pointing to <c>is null</c>.
	/// </summary>
	[Test]
	public async Task Targeted_operator_errors()
	{
		await Assert.That(DiagnosticIds("s = \"a\"\nx = s + \"b\"")).IsEqualTo("RQ0106");
		await Assert.That(DiagnosticIds("s = \"a\"\nx = s = null")).IsEqualTo("RQ0107");
		await Assert.That(DiagnosticIds("x = 1 + \"1\"")).IsEqualTo("RQ0106");
	}

	/// <summary>
	/// Comparing values of unrelated types is an error where the types are known (numeric model
	/// §5): there is no Rexx-style numeric string comparison.
	/// </summary>
	[Test]
	public async Task Unrelated_types_do_not_compare() =>
		await Assert.That(DiagnosticIds("x = 1 = \"1\"")).IsEqualTo("RQ0105");

	/// <summary>
	/// <c>and</c>, <c>or</c> and <c>xor</c> are logical on <c>bool</c> (and short-circuit, marked
	/// <c>?</c> in the dump) and bitwise on integers, the static type deciding, like C#'s
	/// <c>&amp;</c> and <c>|</c>.
	/// </summary>
	[Test]
	public async Task Word_operators_depend_on_the_type()
	{
		await Assert.That(Value("a = true\nb = false\nx = a and b")).IsEqualTo("(and? bool a b)");
		await Assert.That(Value("a = 6\nb = 3\nx = a or b")).IsEqualTo("(or int a b)");
		await Assert.That(Value("a = true\nb = false\nx = a xor b")).IsEqualTo("(xor bool a b)");
	}

	/// <summary>
	/// Concatenation is blank, abuttal or <c>||</c>; it turns any value into text, and constant
	/// strings fold. Numbers stay unfolded: their text depends on the culture at run time. (The
	/// abuttal is name first: <c>"n="n</c> would be a string with the suffix <c>n</c>.)
	/// </summary>
	[Test]
	public async Task Concatenation()
	{
		await Assert.That(Value("x = \"a\" \"b\" || \"c\"")).IsEqualTo("string:\"a bc\"");
		await Assert.That(Value("n = 1\nx = n\"!\"")).IsEqualTo("(|| n string:\"!\")");
		await Assert.That(Value("x = \"total:\" 1.5")).IsEqualTo("(blank string:\"total:\" double:1.5)");
	}

	/// <summary>
	/// An interpolated string binds its holes, keeps alignment and format, and folds when it has
	/// no holes. A non-constant alignment is an error, as in C#.
	/// </summary>
	[Test]
	public async Task Interpolated_strings()
	{
		await Assert.That(Value("n = 1\nx = $\"a{n,5:N2}b\"")).IsEqualTo("(interpolated \"a\" {n,5:N2} \"b\")");
		await Assert.That(Value("x = $\"a{{b}}\"")).IsEqualTo("string:\"a{b}\"");
		await Assert.That(DiagnosticIds("n = 1\nx = $\"{n,n}\"")).IsEqualTo("RQ0128");
	}

	/// <summary>
	/// Nullable value types: <c>default</c> unwraps (<c>int? default int</c> is an <c>int</c>,
	/// C#'s <c>??</c>), operators lift (<c>int? + int</c> is an <c>int?</c>), and <c>is null</c>
	/// on a type that can never be null is an error rather than C#'s warning.
	/// </summary>
	[Test]
	public async Task Nullable_values()
	{
		await Assert.That(TypeOf("a as int?\nx = a default 0")).IsEqualTo("int");
		await Assert.That(TypeOf("a as int?\nx = a + 1")).IsEqualTo("int?");
		await Assert.That(Value("a as int?\nx = a is not null")).IsEqualTo("(is-not-null a)");
		await Assert.That(DiagnosticIds("a = 1\nx = a is null")).IsEqualTo("RQ0123");
		await Assert.That(DiagnosticIds("a = 1\nx = a default 2")).IsEqualTo("RQ0123");
	}

	/// <summary>
	/// <c>otherwise</c>, Rexx's word for <c>default</c> and Reqq's own at first, is one error, whose message says what to write (language design §5).
	/// </summary>
	/// <remarks>
	/// After a value it is a name, joined to what is around it, so the binder reports it as one nothing declares; with <c>#abutment off</c> nothing
	/// joins, and in a <c>select</c> no name can stand, so there the parser does. A script that has a variable of that name may go on using it: no error.
	/// </remarks>
	[Test]
	[Arguments("a as int?\nx = a otherwise 0", "RQ0100: 'otherwise' has not been declared or assigned before this. Reqq's word for 'otherwise' is 'default': 'name default \"none\"'.")]
	[Arguments("#abutment off\na as int?\nx = a otherwise 0", "RQ0019: Expected 'default', which is Reqq's word for 'otherwise'.")]
	[Arguments("select\n\twhen 1 = 2 then nop\n\totherwise nop\nend", "RQ0019: Expected 'default', which is Reqq's word for 'otherwise'.")]
	[Arguments("otherwise = 1\nx = 2 otherwise", "")]
	public async Task Otherwise_is_an_error_that_names_default(string source, string message) =>
		await Assert.That(Messages(source)).IsEqualTo(message);

	/// <summary>
	/// <c>dynamic</c> takes any value, and operations on it are resolved at run time: the operator
	/// works on <c>dynamic</c>, and a <c>dynamic</c> value converts to a static type with a run-time
	/// check, as in C#.
	/// </summary>
	[Test]
	public async Task Dynamic_values()
	{
		await Assert.That(Value("d as dynamic = 1\nx = d + 1")).IsEqualTo("(+ dynamic d (conv dynamic ToDynamic int:1))");
		await Assert.That(Value("d as dynamic\nn as int = d")).IsEqualTo("(conv int FromDynamic d)");
		await Assert.That(Value("d as dynamic = 1\nd = \"now a string\"")).IsEqualTo("(conv dynamic ToDynamic string:\"now a string\")");
	}
}
