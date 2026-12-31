using Reqq.Syntax.Text;

namespace Reqq.Syntax.Diagnostics;

/// <summary>How serious a diagnostic is.</summary>
public enum DiagnosticSeverity : byte
{
	/// <summary>The code cannot run.</summary>
	Error,

	/// <summary>The code runs, but probably not as intended.</summary>
	Warning,

	/// <summary>A hint.</summary>
	Info,
}

/// <summary>
/// What a diagnostic is about. The number is the diagnostic's ID: <c>RQ0001</c> is 1. Numbers are
/// never reused, and each has a page in <c>docs/diagnostics/</c>.
/// </summary>
public enum DiagnosticCode : ushort
{
	/// <summary>RQ0001: a character that cannot start a token.</summary>
	UnexpectedCharacter = 1,

	/// <summary>RQ0002: a string without its closing quote.</summary>
	UnterminatedString = 2,

	/// <summary>RQ0003: a character literal without its closing quote.</summary>
	UnterminatedCharLiteral = 3,

	/// <summary>RQ0004: <c>''</c>.</summary>
	EmptyCharLiteral = 4,

	/// <summary>RQ0005: more than one character between single quotes.</summary>
	TooManyCharactersInCharLiteral = 5,

	/// <summary>RQ0006: a backslash escape C# does not know.</summary>
	InvalidEscapeSequence = 6,

	/// <summary>RQ0007: a <c>/*</c> comment without its <c>*/</c>.</summary>
	UnterminatedComment = 7,

	/// <summary>RQ0008: a malformed number, or letters glued to one.</summary>
	InvalidNumericLiteral = 8,

	/// <summary>RQ0009: letters glued to a closing quote that are not a known suffix.</summary>
	InvalidStringSuffix = 9,

	/// <summary>RQ0010: a <c>"…"x</c> string that is not hexadecimal digits in groups.</summary>
	InvalidHexString = 10,

	/// <summary>RQ0011: a <c>"…"b</c> string that is not binary digits in groups.</summary>
	InvalidBinaryString = 11,

	/// <summary>RQ0012: a single <c>}</c> in the text of an interpolated string.</summary>
	UnescapedCloseBrace = 12,

	/// <summary>RQ0013: a run of braces in a raw interpolated string that its <c>$</c> count cannot tell apart.</summary>
	TooManyBracesInRawString = 13,

	/// <summary>RQ0014: more closing quotes than opened the raw string.</summary>
	TooManyQuotesInRawString = 14,

	/// <summary>RQ0015: a multi-line raw string with text on its opening line.</summary>
	RawStringMustStartOnNewLine = 15,

	/// <summary>RQ0016: a multi-line raw string whose closing quotes are not alone on their line.</summary>
	RawStringClosingNotOnOwnLine = 16,

	/// <summary>RQ0017: interpolated strings nested deeper than the lexer tracks.</summary>
	InterpolationNestedTooDeeply = 17,

	/// <summary>RQ0018: <c>$$"</c> or more dollars on a string that is not raw.</summary>
	InvalidInterpolatedStringPrefix = 18,

	/// <summary>RQ0019: something the grammar needs is missing; the argument says what.</summary>
	Expected = 19,

	/// <summary>RQ0020: a token after a complete clause; the argument is the token.</summary>
	UnexpectedToken = 20,

	/// <summary>RQ0021: a keyword written in another case, such as <c>SAY</c>; the argument is the keyword.</summary>
	KeywordCase = 21,

	/// <summary>RQ0022: an expression on its own as a clause, when it is not a call.</summary>
	NotAnInstruction = 22,

	/// <summary>RQ0023: the left side of an assignment is not a variable, a member or an indexer.</summary>
	InvalidAssignmentTarget = 23,

	/// <summary>RQ0024: <c>==</c>, which is not a Reqq operator.</summary>
	DoubleEquals = 24,

	/// <summary>RQ0025: a clause keyword with no block to belong to, such as <c>else</c> without <c>if</c>; the argument is the keyword.</summary>
	MisplacedKeyword = 25,

	/// <summary>RQ0026: a block without its <c>end</c>; the argument is the keyword that opened it.</summary>
	UnclosedBlock = 26,

	/// <summary>RQ0027: <c>end name</c> with a name the block it closes does not have; the argument is the name.</summary>
	EndNameMismatch = 27,

	/// <summary>RQ0028: <c>catch</c> or <c>finally</c> outside a <c>try</c>: on a <c>do</c>, a loop or <c>do using</c>.</summary>
	CatchOutsideTry = 28,

	/// <summary>RQ0029: a blank before or after <c>.</c>.</summary>
	BlankAroundDot = 29,

	/// <summary>RQ0030: an instruction that is planned but not designed yet; the argument is its keyword.</summary>
	NotSupportedYet = 30,

	/// <summary>RQ0031: a directive (<c>#abutment</c>, <c>#checked</c>, <c>#culture</c>, <c>#dijkstra</c>) after the first clause. <c>#warn</c> may be there.</summary>
	DirectiveTooLate = 31,

	/// <summary>RQ0032: <c>#abutment</c> or <c>#checked</c> with something other than <c>on</c> or <c>off</c>.</summary>
	InvalidSwitchDirective = 32,

	/// <summary>RQ0033: <c>do until</c>; Reqq writes the condition at the bottom, <c>end until</c>.</summary>
	TopTestedUntil = 33,

	/// <summary>RQ0034: code nested deeper than <see cref="Parsing.Parser.MaxNesting"/> levels, or than the stack has room for.</summary>
	NestedTooDeeply = 34,

	/// <summary>RQ0035: a <c>try</c> with neither <c>catch</c> nor <c>finally</c>.</summary>
	TryWithoutHandler = 35,

	/// <summary>RQ0036: Rexx's <c>arg</c> or <c>pull</c> alone, which Reqq drops for <c>parse arg</c>; the argument is the keyword.</summary>
	ShortParseForm = 36,

	/// <summary>RQ0037: a member, an element or a call as a target in a parse template.</summary>
	ParseTargetNotVariable = 37,

	/// <summary>RQ0038: a comma between templates of a <c>parse</c> other than <c>parse arg</c>.</summary>
	TemplateCommaOutsideArg = 38,

	/// <summary>RQ0039: Rexx's <c>address env</c> with no command, which Reqq drops for <c>do address env</c>; the argument is the environment.</summary>
	AddressWithoutCommand = 39,

	/// <summary>RQ0040: a <c>use</c> after the script's first instruction, or inside a block or a procedure.</summary>
	UseTooLate = 40,

	/// <summary>RQ0041: a directive Reqq does not have: its directives are <c>#abutment</c>, <c>#checked</c>, <c>#culture</c>, <c>#dijkstra</c> and <c>#warn</c>.</summary>
	UnknownDirective = 41,

	/// <summary>RQ0042: <c>constant Name as Type</c> or <c>readonly Name as Type</c> with no value; the argument is the keyword and the name.</summary>
	ConstantWithoutValue = 42,

	/// <summary>RQ0043: <c>end while</c> or <c>end until</c> after <c>do using</c> or <c>do address</c>, which are no loops; the argument is the keyword after <c>do</c>.</summary>
	EndConditionNotLoop = 43,

	/// <summary>RQ0044: <c>end while</c> or <c>end until</c> with no condition, such as a loop named <c>while</c> or <c>until</c>; the argument is the word.</summary>
	EndConditionMissing = 44,

	/// <summary>RQ0045: a <c>requires</c> after the first instruction of its file.</summary>
	RequiresTooLate = 45,

	/// <summary>RQ0046: a <c>requires</c> where the host loads no modules: a script's, a REPL entry's or an <c>interpret</c>'s code's alike.</summary>
	NoModuleResolver = 46,

	/// <summary>RQ0047: a <c>requires</c> whose module the host's resolver does not find; the argument is the name.</summary>
	ModuleNotFound = 47,

	/// <summary>RQ0048: a <c>#culture</c> in a module, where the run's culture is not the module's to set.</summary>
	ModuleCulture = 48,

	/// <summary>RQ0049: two strings with nothing between them, <c>"a""b"</c>, are joined, where another language has a quote. A warning.</summary>
	StringsTouch = 49,

	/// <summary>RQ0050: a line of a multi-line raw string that does not start with the blanks before its closing quotes (C#'s CS8999).</summary>
	RawStringLineIndent = 50,

	/// <summary>RQ0051: a <c>requires</c> whose module the host's resolver refuses to load; the arguments are the name and why.</summary>
	ModuleRefused = 51,

	/// <summary>RQ0052: something named <c>true</c>, <c>false</c>, <c>null</c>, <c>not</c> or <c>lam</c>, which could never be read; the arguments are the name and what an expression reads it as.</summary>
	NameNeverRead = 52,

	/// <summary>RQ0053: a <c>requires library</c> where the host loads no libraries.</summary>
	NoLibraryResolver = 53,

	/// <summary>RQ0054: a <c>requires library</c> whose library the host's resolver does not find; the argument is the name.</summary>
	LibraryNotFound = 54,

	/// <summary>RQ0055: a library that is not loaded, as the host's resolver refuses it or something it needs is missing; the arguments are the name and why.</summary>
	LibraryRefused = 55,

	/// <summary>RQ0056: a <c>requires package</c> where the host loads no packages.</summary>
	NoPackageResolver = 56,

	/// <summary>RQ0057: a <c>requires package</c> whose package can't be had: there is none, say, or its version is not an exact one; the arguments are its name and why.</summary>
	PackageNotFound = 57,

	/// <summary>RQ0058: a package the host refuses to load; the arguments are its name and why.</summary>
	PackageRefused = 58,

	/// <summary>RQ0059: a script and its modules require one package in two versions; the arguments are its name, and the versions and the other's place.</summary>
	PackageInTwoVersions = 59,

	/// <summary>RQ0060: a <c>#warn</c> without its <c>on</c> or <c>off</c> first, or with no ID after it.</summary>
	InvalidWarnDirective = 60,

	/// <summary>RQ0061: a <c>#warn</c> for something that is not the ID of a warning or a hint, an error's among them; the argument is what it says.</summary>
	NotAWarning = 61,

	// ── The binder: RQ0100 and up ───────────────────────────────────────────────────

	/// <summary>RQ0100: a variable read before anything declares or assigns it.</summary>
	UndefinedName = 100,

	/// <summary>RQ0101: a type name the binder does not know.</summary>
	UnknownType = 101,

	/// <summary>RQ0102: a value whose type has no implicit conversion to the type needed.</summary>
	CannotConvert = 102,

	/// <summary>RQ0103: a parameter with neither a type nor a default value.</summary>
	ParameterNeedsType = 103,

	/// <summary>RQ0104: a name declared twice in one scope.</summary>
	AlreadyDeclared = 104,

	/// <summary>RQ0105: an operator applied to operand types it is not defined for.</summary>
	OperatorNotDefined = 105,

	/// <summary>RQ0106: <c>+</c> between strings.</summary>
	PlusDoesNotConcatenate = 106,

	/// <summary>RQ0107: <c>= null</c> or <c>&lt;&gt; null</c>.</summary>
	EqualsNull = 107,

	/// <summary>RQ0108: a constant that does not fit its type.</summary>
	ConstantOverflow = 108,

	/// <summary>RQ0109: an integer division by a constant zero.</summary>
	DivisionByConstantZero = 109,

	/// <summary>RQ0110: a call to a procedure that does not exist.</summary>
	UnknownProcedure = 110,

	/// <summary>RQ0111: a call with too many or too few arguments.</summary>
	ArgumentCount = 111,

	/// <summary>RQ0112: two procedures with one name.</summary>
	ProcedureAlreadyDeclared = 112,

	/// <summary>RQ0113: a bare <c>return</c> in a procedure that returns a value.</summary>
	ReturnNeedsValue = 113,

	/// <summary>RQ0114: a return type needed before the first <c>return</c> infers it.</summary>
	ReturnTypeCycle = 114,

	/// <summary>RQ0115: <c>leave</c> or <c>iterate</c> outside a loop.</summary>
	NotInLoop = 115,

	/// <summary>RQ0116: <c>leave name</c> or <c>iterate name</c> with no enclosing loop of that name.</summary>
	UnknownLoop = 116,

	/// <summary>
	/// RQ0117: <c>expose</c> of a name the top level never declares or assigns; with <see cref="Diagnostic.Argument2"/> set,
	/// of a name the host exposes (language design §12), which every procedure sees without it.
	/// </summary>
	ExposeUnknown = 117,

	/// <summary>RQ0118: the result of a call that returns nothing, used as a value.</summary>
	NoValue = 118,

	/// <summary>RQ0119: a variable whose type would be inferred from <c>null</c>.</summary>
	CannotInferFromNull = 119,

	/// <summary>RQ0120: <c>jump</c> to a label that is not in the block or a block around it.</summary>
	UnknownLabel = 120,

	/// <summary>RQ0121: <c>jump</c> to a label that names a block: a restart is a loop's to say.</summary>
	JumpToBlockLabel = 121,

	/// <summary>RQ0122: two labels with one name in a procedure.</summary>
	LabelAlreadyDeclared = 122,

	/// <summary>RQ0123: <c>is null</c> on a value that can never be null.</summary>
	NeverNull = 123,

	/// <summary>RQ0124: a procedure that returns a value and can reach its <c>end</c>.</summary>
	NotAllPathsReturn = 124,

	/// <summary>RQ0125: a parameter default that is not a constant.</summary>
	DefaultNotConstant = 125,

	/// <summary>RQ0126: a parameter without a default after one with a default.</summary>
	OptionalBeforeRequired = 126,

	/// <summary>RQ0127: an operator with several equally good meanings for its operand types.</summary>
	AmbiguousOperator = 127,

	/// <summary>RQ0128: a value that must be known before the program runs, and is not a constant.</summary>
	ConstantRequired = 128,

	// ── .NET interop ──

	/// <summary>RQ0129: a member a .NET type does not have; the arguments are the type and the member.</summary>
	UnknownMember = 129,

	/// <summary>RQ0130: no overload of a method or constructor takes the arguments given; the arguments are its name and the argument types.</summary>
	NoMatchingOverload = 130,

	/// <summary>RQ0131: two or more overloads fit the arguments equally well; the arguments are two of them.</summary>
	AmbiguousCall = 131,

	/// <summary>RQ0132: a simple type name that several granted types have; the arguments are the name and the types.</summary>
	AmbiguousType = 132,

	/// <summary>RQ0133: a .NET type the host has not granted; the argument is its full name.</summary>
	TypeNotGranted = 133,

	/// <summary>RQ0134: a method named without the parentheses that call it.</summary>
	MethodNotCalled = 134,

	/// <summary>RQ0135: a static member used through a value; the arguments are the member and its type.</summary>
	StaticThroughValue = 135,

	/// <summary>RQ0136: an instance member used through its type; the arguments are the member and the type.</summary>
	InstanceThroughType = 136,

	/// <summary>RQ0137: an assignment to a member that cannot be written.</summary>
	ReadOnlyMember = 137,

	/// <summary>RQ0138: an assignment to a member of a value-type value that is not a variable; the arguments are the member and the type.</summary>
	CopyNotAssignable = 138,

	/// <summary>RQ0139: a type called to make an object that cannot be made; the arguments are the type and why.</summary>
	CannotCreate = 139,

	/// <summary>RQ0140: a type, a namespace or a procedure where a value is needed; the arguments are the name and what it is.</summary>
	NotAValue = 140,

	/// <summary>RQ0141: a generic type with the wrong number of type arguments, or a non-generic one with some; the arguments are the name and the count it takes.</summary>
	TypeArgumentCount = 141,

	/// <summary>RQ0142: type arguments that break a generic type's constraints; the arguments are the type and the reason.</summary>
	TypeArgumentConstraint = 142,

	/// <summary>RQ0143: brackets on a value whose type has no indexer; the argument is the type.</summary>
	NotIndexable = 143,

	/// <summary>RQ0144: parentheses after a field or a property, which cannot be called; the argument is its name.</summary>
	NotAMethod = 144,

	/// <summary>RQ0145: a functional cast of text to a type that a cast does not read, as it is not <c>ISpanParsable</c>, but that has a <c>Parse</c>; the argument is the type.</summary>
	CastIsNotParse = 145,

	/// <summary>RQ0146: <c>do over</c> a value that is not a collection; the arguments are its type and why.</summary>
	NotACollection = 146,

	// ── Lambdas and delegates ──

	/// <summary>RQ0147: a lambda parameter with no type, and no delegate type for the lambda to take one from; the argument is its name.</summary>
	LambdaNeedsType = 147,

	/// <summary>RQ0148: a lambda where a value of a type that is not a delegate is needed; the argument is that type.</summary>
	LambdaNotDelegate = 148,

	/// <summary>RQ0149: a lambda with another number of parameters than its delegate type; the arguments are the delegate type and its count.</summary>
	LambdaParameterCount = 149,

	/// <summary>RQ0150: a lambda parameter declared with another type than its delegate type gives it; the arguments are the parameter and the delegate's type for it.</summary>
	LambdaParameterType = 150,

	/// <summary>RQ0151: <c>return value</c> in a lambda whose delegate type returns nothing; the argument is the delegate type.</summary>
	LambdaReturnsValue = 151,

	/// <summary>RQ0152: a lambda that returns nothing whose body is an expression but not a call; the argument is the delegate type.</summary>
	LambdaBodyNotCall = 152,

	/// <summary>RQ0153: a lambda passed to a call that is chosen when it runs.</summary>
	LambdaInDynamicCall = 153,

	/// <summary>RQ0154: parentheses after a value that is not a delegate; the argument is its type.</summary>
	NotCallable = 154,

	// ── Generic methods, extension methods, method groups ──

	/// <summary>RQ0155: a generic method whose type arguments the arguments do not say; the argument is the method's name.</summary>
	CannotInferTypeArguments = 155,

	/// <summary>RQ0156: a method group converted to a delegate type none of its methods matches; the arguments are the method's name and the delegate type.</summary>
	MethodGroupMismatch = 156,

	// ── ref and out arguments ──

	/// <summary>RQ0157: something other than a variable after <c>out</c> or <c>ref</c>; the argument is the word.</summary>
	ByReferenceNotVariable = 157,

	/// <summary>RQ0158: a variable passed with <c>out</c> or <c>ref</c> whose type is not the parameter's; the arguments are its name and the parameter's type.</summary>
	ByReferenceType = 158,

	/// <summary>RQ0159: an <c>out</c> or <c>ref</c> argument where it cannot go, or a parameter that needs one without it; the argument says which.</summary>
	ByReferenceMismatch = 159,

	// ── Events ──

	/// <summary>RQ0160: an event used other than on the left of <c>+=</c> or <c>-=</c>; the argument is its name.</summary>
	EventUse = 160,

	// ── Disposing ──

	/// <summary>RQ0161: a <c>do using</c> value whose type does not convert to <see cref="System.IDisposable"/>; the argument is the type.</summary>
	NotDisposable = 161,

	/// <summary>RQ0162: the variable of a <c>do using</c> header assigned in its block; the argument is its name.</summary>
	UsingReadOnly = 162,

	// ── Named arguments ──

	/// <summary>RQ0163: a named argument for a parameter the method does not have; the arguments are the method and the name.</summary>
	NoParameterNamed = 163,

	/// <summary>RQ0164: a parameter given two arguments, by name twice or by position and by name; the argument is its name.</summary>
	ArgumentGivenTwice = 164,

	/// <summary>RQ0165: a positional argument after a named one that is not in its own position; the argument is the named one's name.</summary>
	PositionalAfterNamed = 165,

	/// <summary>RQ0166: a named argument where none can be, such as an array index; the argument is the name.</summary>
	NamedArgumentNotAllowed = 166,

	/// <summary>RQ0167: named arguments leave out a procedure's parameter that has no default; the arguments are the parameter and the procedure.</summary>
	MissingArgument = 167,

	// ── Awaiting ──

	/// <summary>RQ0168: <c>await</c> on a value whose type does not have C#'s awaitable pattern; the arguments are the type and what it lacks.</summary>
	NotAwaitable = 168,

	// ── Errors: try, catch, raise ──

	/// <summary>RQ0169: <c>catch</c> of a type that is not an exception; the argument is the type.</summary>
	NotAnExceptionType = 169,

	/// <summary>RQ0170: a <c>catch</c> that an earlier one of its <c>try</c> already covers; the arguments are its type and the earlier one's.</summary>
	CatchCovered = 170,

	/// <summary>RQ0171: <c>raise</c> of a value that is not an exception; the argument is its type.</summary>
	RaiseNotException = 171,

	/// <summary>RQ0172: a bare <c>raise</c> that is not inside a <c>catch</c> (or is in a lambda or a <c>finally</c> there).</summary>
	RethrowOutsideCatch = 172,

	/// <summary>RQ0173: <c>leave</c>, <c>iterate</c>, <c>jump</c> or <c>return</c> out of a <c>finally</c>; the argument is the keyword.</summary>
	LeavesFinally = 173,

	/// <summary>RQ0174: a parse target whose type does not take a string; the arguments are its name and its type.</summary>
	ParseTargetNotString = 174,

	/// <summary>RQ0175: an <c>address</c> environment the host did not register; the argument is its name.</summary>
	UnknownEnvironment = 175,

	/// <summary>RQ0176: a command that is not a string literal or an interpolated string.</summary>
	CommandNotLiteral = 176,

	/// <summary>RQ0177: a type a <c>use</c> names that the host did not grant; the argument is the type as the <c>use</c> writes it.</summary>
	UseNotGranted = 177,

	/// <summary>RQ0178: an <c>interpret</c> in a script whose host does not allow them.</summary>
	InterpretNotAllowed = 178,

	/// <summary>RQ0179: code that an <c>interpret</c> runs assigns a variable its <c>using</c> list gives it, which it may only read.</summary>
	GivenReadOnly = 179,

	/// <summary>RQ0180: a name an <c>interpret</c>'s <c>expose</c> and <c>using</c> lists name twice.</summary>
	GivenTwice = 180,

	/// <summary>RQ0181: an <c>interpret</c>'s <c>expose</c> list names a variable that may not be assigned there, which the code could then assign.</summary>
	ExposedReadOnly = 181,

	/// <summary>RQ0182: <c>default</c> after something that is not a dictionary type, a nullable <c>Dictionary?</c> included.</summary>
	DefaultNotDictionary = 182,

	/// <summary>RQ0183: a declaration with <c>default</c> that also gives a value.</summary>
	DefaultWithValue = 183,

	/// <summary>RQ0184: a deconstruction with more or fewer targets than its tuple has elements.</summary>
	DeconstructionCount = 184,

	/// <summary>RQ0185: a deconstruction of a value that is not a tuple and has no <c>Deconstruct</c> method with as many <c>out</c> parameters as there are targets.</summary>
	NotDeconstructable = 185,

	/// <summary>RQ0186: a tuple element name used twice, <c>ItemN</c> at another position, a member every tuple has, or a name on something that is not an element of a tuple.</summary>
	TupleElementName = 186,

	/// <summary>RQ0187: <c>.</c> as an element anywhere but among the targets of a deconstruction.</summary>
	DiscardOutsideDeconstruction = 187,

	/// <summary>RQ0188: an array literal whose elements have no type that all of them convert to, and nothing declares its type.</summary>
	NoCommonElementType = 188,

	/// <summary>RQ0189: an array literal with no element that has a type, <c>[]</c> or <c>[null]</c>, and nothing declares its type.</summary>
	UntypedCollection = 189,

	/// <summary>RQ0190: <c>#culture</c> with a name that is not <c>invariant</c> or a culture .NET knows, or with none; <see cref="Diagnostic.Argument2"/> is set when .NET runs without cultures.</summary>
	UnknownCulture = 190,

	/// <summary>RQ0191: a <c>constant</c> whose value is not a constant expression; the argument is the constant's name, <see cref="Diagnostic.Argument2"/> the variable, procedure or unknown name it uses, when that is why.</summary>
	NotConstant = 191,

	/// <summary>RQ0192: an assignment to a constant, in any form (<c>=</c>, compound, a loop's variable, a <c>parse</c> target, <c>out</c>); the argument is its name.</summary>
	AssignConstant = 192,

	/// <summary>RQ0193: a constant named by <c>expose</c>, a procedure's (which sees it anyway) or an <c>interpret</c>'s (<see cref="Diagnostic.Argument2"/> set: <c>using</c> gives it).</summary>
	ConstantExposed = 193,

	/// <summary>RQ0194: <c>name as Type</c> in parentheses that are not a deconstruction's targets; the argument is the name.</summary>
	DeclarationOutsideDeconstruction = 194,

	/// <summary>RQ0195: a typed <c>parse</c> target whose type cannot read a word: not one a string converts to, nor one .NET parses from text; the argument is the type.</summary>
	ParseTargetNotParsable = 195,

	/// <summary>RQ0196: a <c>trace</c> setting that is none of Reqq's words (<c>trace r</c>, Rexx's letter); the argument is the word.</summary>
	UnknownTraceSetting = 196,

	/// <summary>RQ0197: a clause in a module that is not a procedure, a constant, a <c>use</c> or a <c>requires</c>.</summary>
	ModuleStatement = 197,

	/// <summary>RQ0198: a procedure or a constant declared in two files of the program; the argument is the name, the second the other file.</summary>
	DeclaredInTwoFiles = 198,

	/// <summary>RQ0199: a procedure of a module with <c>expose</c>; the argument is the procedure.</summary>
	ModuleExpose = 199,

	/// <summary>RQ0200: <c>trace ?</c> in the code of an <c>interpret</c> whose run cannot pause.</summary>
	PauseInInterpret = 200,

	/// <summary>
	/// RQ0201: an <c>async</c> lambda, or an async procedure's name, as a delegate whose result is not a <c>Task</c> (C#'s
	/// <c>async void</c> among them); the arguments are what is async, as the message names it, and the delegate type.
	/// </summary>
	AsyncNotTask = 201,

	/// <summary>
	/// RQ0202: a name the host exposed (language design §12) assigned with no setter; with <see cref="Diagnostic.Argument2"/>
	/// set, an exposed name used where only a variable can be: a property as a loop's variable or by <c>ref</c> or <c>out</c>,
	/// or any exposed name given to an <c>interpret</c> with <c>expose</c>.
	/// </summary>
	ExposedNotAssignable = 202,

	/// <summary>
	/// RQ0203: a read-only variable (language design §4) assigned anywhere but by its own declaration: <c>=</c>, a compound
	/// assignment, a loop's variable, a <c>parse</c> target, a deconstruction, <c>out</c> or <c>ref</c>, or a struct's member
	/// through it; the argument is its name.
	/// </summary>
	ReadOnlyAssigned = 203,

	/// <summary>
	/// RQ0204: <c>is same as</c> (numeric model §5, <i>Same object</i>) given a value type or a string, which has no identity
	/// to compare: a value type's is a box's, and a string's on interning (a literal is interned, a computed string not). The argument
	/// is the type.
	/// </summary>
	NoIdentity = 204,

	/// <summary>
	/// RQ0205, a warning: an array literal after a blank, right after a value that can be indexed (<c>xs [1]</c>). The blank
	/// makes it a literal, concatenated with the value, where <c>xs[1]</c> indexes (language design §6): an index written with
	/// a blank before it, which indexed before #17, now says so instead of changing meaning without a word.
	/// </summary>
	BlankBeforeIndex = 205,

	/// <summary>
	/// RQ0206: an element of a dictionary literal (<c>["a": 1, 2]</c>, language design §4) that is no entry: neither
	/// <c>key: value</c>, nor a <c>KeyValuePair</c>, nor a spread of those; the argument says what it is.
	/// </summary>
	NotAnEntry = 206,

	/// <summary>RQ0207: a number between <c>array</c> and <c>of</c> that is no rank (<c>array 2 of int</c>, <c>array 0d of int</c>); the argument is the number.</summary>
	NotARank = 207,

	/// <summary>
	/// RQ0208: a variable, constant, procedure or host's name where an enum is expected that has a member of the same name
	/// (.NET interop §2, Enums); the arguments are the name and the enum.
	/// </summary>
	NameIsAlsoMember = 208,

	/// <summary>RQ0209: a command <c>with input</c> for an environment whose handler takes none (language design §8); the argument is the environment.</summary>
	EnvironmentTakesNoInput = 209,

	/// <summary>RQ0210: a command's input that is neither a string nor a sequence of values, or a sequence of bytes; the argument is its type.</summary>
	CommandInputType = 210,

	/// <summary>RQ0211: a part of an <c>is</c> pattern that <c>and</c> or <c>or</c> could as well join to a condition beside it (language design §6); the argument is the part.</summary>
	PatternNeedsBrackets = 211,

	/// <summary>RQ0212: a comparison with its left side left out (<c>&lt; 10</c>) and no <c>is</c> before it to take it from; the argument is the comparison.</summary>
	ComparisonWithoutLeft = 212,

	/// <summary>RQ0213: a value in an <c>is</c> pattern that is no constant; the argument is the value's text.</summary>
	PatternNotConstant = 213,

	/// <summary>RQ0214: a part of an <c>is</c> pattern without which it says the same of every value; the arguments are the part, and what was perhaps meant, if known.</summary>
	PatternPartUseless = 214,

	/// <summary>RQ0215: an <c>is</c> pattern that gives every value the same answer; the argument is <c>true</c> or <c>false</c>.</summary>
	PatternAlwaysSame = 215,

	/// <summary>RQ0216: a name that starts with a dot, <c>.name</c>, where no terse lambda gives it an item (language design §10); the argument is the name.</summary>
	NoItem = 216,

	/// <summary>RQ0217: a terse lambda whose every <c>.name</c> is a lambda's inside it, so that it ignores its own item.</summary>
	ItemUnused = 217,

	/// <summary>RQ0218: a loop's constant step of 0 (language design §7), which never gets it anywhere.</summary>
	StepIsZero = 218,

	/// <summary>RQ0219: a <c>main</c> a script cannot start with (language design §7, <i>Script arguments</i>); the arguments are its name and why.</summary>
	EntryPointShape = 219,

	/// <summary>RQ0220: a <c>main</c> that is not run, as the script has instructions of its own; the arguments are its name and what a call passes. A warning.</summary>
	EntryPointIgnored = 220,

	/// <summary>RQ0221: a string compared with an <c>object</c>, by <c>=</c> or <c>&lt;&gt;</c>, which compares the two objects; the argument is the other side's type. A warning.</summary>
	ObjectComparedWithText = 221,

	/// <summary>RQ0222: <c>not x &gt; 3</c> with a number <c>x</c>, whose bits the <c>not</c> flips before the comparison; the arguments are the operator and the number's type. A warning.</summary>
	NotBeforeComparison = 222,

	/// <summary>RQ0223: a <c>default</c> after a concatenation or an interpolated string, which is never null. A warning.</summary>
	DefaultAfterText = 223,

	/// <summary>RQ0224: a comparison after a joined text that starts with a string, which compares all of it; the argument is the operator. An information.</summary>
	ComparisonAfterText = 224,

	/// <summary>RQ0225: a type of a library the script requires, which no <c>use</c> names; the arguments are the type, its library and its namespace.</summary>
	LibraryTypeNotUsed = 225,

	/// <summary>
	/// RQ0226: a type of a library that a required one needs, which the script does not require itself; the arguments are the type and its library, or
	/// for one of a package the package and its version as a <c>requires package</c> has them, in their quotes.
	/// </summary>
	LibraryNotRequired = 226,

	/// <summary>RQ0227: something of a script that a program built from it can't have (docs/design/compiler.md); the argument says what, and why, in a sentence without its period.</summary>
	CannotBeBuilt = 227,

	/// <summary>RQ0228: the script names a type that two of its libraries have, both by the same full name.</summary>
	TypeInTwoLibraries = 228,

	/// <summary>RQ0229: a <c>select</c> that is a value, whose values have no type that all of them convert to (language design §7); the argument is their types, or null when none has one.</summary>
	UntypedSelect = 229,

	/// <summary>RQ0230: a digit in single quotes that becomes a number, <c>n as int = '5'</c>: the character's code, and not the digit. A warning; the argument is the digit.</summary>
	DigitAsNumber = 230,

	/// <summary>RQ0666: a <c>jump</c> without <c>anyway</c>, where <c>#dijkstra on</c> asks for this warning.</summary>
	JumpConsideredHarmful = 666,
}

/// <summary>A problem found in source text.</summary>
/// <param name="Code">What the problem is.</param>
/// <param name="Span">Where it is.</param>
/// <param name="Argument">What the message names, for the codes whose message names something (what was expected, which keyword).</param>
/// <param name="Argument2">A second thing the message names, such as the target type of a conversion.</param>
public readonly record struct Diagnostic(DiagnosticCode Code, TextSpan Span, string? Argument = null, string? Argument2 = null)
{
	/// <summary>The diagnostic's ID, such as <c>RQ0002</c>.</summary>
	public string Id => $"RQ{(int)Code:D4}";

	/// <summary>How serious it is: an error, but for the warnings and the hints, which leave the code to run.</summary>
	public DiagnosticSeverity Severity => Code switch
	{
		DiagnosticCode.BlankBeforeIndex => DiagnosticSeverity.Warning,
		DiagnosticCode.PatternPartUseless or DiagnosticCode.PatternAlwaysSame => DiagnosticSeverity.Warning,
		DiagnosticCode.EntryPointIgnored or DiagnosticCode.StringsTouch => DiagnosticSeverity.Warning,
		DiagnosticCode.ObjectComparedWithText or DiagnosticCode.NotBeforeComparison or DiagnosticCode.DefaultAfterText => DiagnosticSeverity.Warning,
		DiagnosticCode.DigitAsNumber or DiagnosticCode.JumpConsideredHarmful => DiagnosticSeverity.Warning,
		// It can be meant: 'if "Dr. " name = title'.
		DiagnosticCode.ComparisonAfterText => DiagnosticSeverity.Info,
		_ => DiagnosticSeverity.Error,
	};

	/// <summary>A type's name with its article: <c>an Action</c>, <c>a string</c>.</summary>
	static string A(string? name) => name is [var first, ..] && "aeiouAEIO".Contains(first) && !name.StartsWith("u", StringComparison.Ordinal) ? $"an {name}" : $"a {name}";

	/// <summary>The message shown to the user.</summary>
	public string Message => Code switch
	{
		DiagnosticCode.UnexpectedCharacter => "Unexpected character.",
		DiagnosticCode.UnterminatedString => "The string has no closing quote.",
		DiagnosticCode.UnterminatedCharLiteral => "The character literal has no closing quote.",
		DiagnosticCode.EmptyCharLiteral => "A character literal needs a character: '' is empty. For an empty string, use \"\".",
		DiagnosticCode.TooManyCharactersInCharLiteral => "A character literal holds one character. For a string, use double quotes.",
		DiagnosticCode.InvalidEscapeSequence => "Unknown escape sequence. Use \\\\ for a backslash, or a verbatim string: @\"…\".",
		DiagnosticCode.UnterminatedComment => "The comment has no closing */.",
		DiagnosticCode.InvalidNumericLiteral => "Invalid number.",
		DiagnosticCode.InvalidStringSuffix => "This string takes no such suffix. The suffixes are u8 (UTF-8 bytes) on any string, and x (hex) and b (binary) on one that starts with a single plain quote; a blank before a name concatenates it.",
		DiagnosticCode.InvalidHexString => "A hex string holds hexadecimal digits, in groups of whole bytes separated by blanks.",
		DiagnosticCode.InvalidBinaryString => "A binary string holds 0 and 1, in groups of four separated by blanks.",
		DiagnosticCode.UnescapedCloseBrace => "A '}' in an interpolated string must be doubled: '}}'.",
		DiagnosticCode.TooManyBracesInRawString => "Too many braces in a row for this raw string; start it with more '$'.",
		DiagnosticCode.TooManyQuotesInRawString => "More closing quotes than the raw string opened with.",
		DiagnosticCode.RawStringMustStartOnNewLine => "A multi-line raw string starts on the line after its opening quotes.",
		DiagnosticCode.RawStringClosingNotOnOwnLine => "The closing quotes of a multi-line raw string go on a line of their own.",
		DiagnosticCode.InterpolationNestedTooDeeply => "Interpolated strings are nested too deeply.",
		DiagnosticCode.InvalidInterpolatedStringPrefix => "Only a raw string (\"\"\"…\"\"\") can start with more than one '$'.",
		DiagnosticCode.Expected => $"Expected {Argument}.",
		DiagnosticCode.UnexpectedToken => $"Unexpected {Argument}: the clause is complete before it. Separate clauses with a new line or ';'.{(Argument2 is null ? "" : $" For a variable of that name, write '({Argument2})'.")}",
		DiagnosticCode.KeywordCase => $"Keywords are lowercase: did you mean '{Argument}'?",
		DiagnosticCode.NotAnInstruction when Argument is not null => $"Only an instruction, an assignment or a call can be a clause. To call '{Argument}', write 'call {Argument} …' or '{Argument}(…)'. A command for the host goes to 'address' (or inside 'do address').",
		DiagnosticCode.NameNeverRead => $"'{Argument}' cannot be a name: an expression always reads it as {Argument2}, so what it names could never be used. Choose another name.",
		DiagnosticCode.ComparisonAfterText => $"The text before '{Argument}' is joined first, so all of it is compared. To join the result of a comparison, put parentheses around that: '\"…\" (x {Argument} …)'.",
		DiagnosticCode.NotAnInstruction => "Only an instruction, an assignment or a call can be a clause. A command for the host goes to 'address' (or inside 'do address').",
		DiagnosticCode.InvalidAssignmentTarget => "Only a variable, a member or an indexer can be assigned to.",
		DiagnosticCode.DoubleEquals => "'==' is not an operator: Reqq compares with '='.",
		DiagnosticCode.MisplacedKeyword => $"'{Argument}' has no block to belong to here.",
		DiagnosticCode.UnclosedBlock => $"This '{Argument}' has no 'end'.",
		DiagnosticCode.EndNameMismatch => $"'end {Argument}' does not name the block it closes.",
		DiagnosticCode.CatchOutsideTry => "'catch' and 'finally' belong to a 'try' block: put 'try' around the code to protect, or inside the loop to protect one pass.",
		DiagnosticCode.TryWithoutHandler => "A 'try' needs a 'catch' or a 'finally' before its 'end'.",
		DiagnosticCode.ShortParseForm => $"'{Argument}' alone is not Reqq: write 'parse {Argument}', or 'parse upper {Argument}' for what Rexx's '{Argument}' did.",
		DiagnosticCode.ParseTargetNotVariable => "A parse template assigns to variables only: a member, an element or a call cannot be a target. Parse into a variable, then assign it.",
		DiagnosticCode.TemplateCommaOutsideArg => "Commas separate templates only in 'parse arg', where each template takes one argument.",
		DiagnosticCode.UseTooLate => "A 'use' goes at the top of the script, with only comments, directives, and other 'use' and 'requires' clauses before it: it states what the whole script needs.",
		DiagnosticCode.AddressWithoutCommand => $"'address {Argument}' needs a command: for several, write them inside 'do address {Argument}' … 'end'.",
		DiagnosticCode.BlankAroundDot => "No blank is allowed before or after '.'.",
		DiagnosticCode.NotSupportedYet => $"Not supported yet: {Argument}.",
		DiagnosticCode.DirectiveTooLate => $"'#{Argument}' must come before the first clause: it applies to the whole file.",
		DiagnosticCode.InvalidSwitchDirective => $"'#{Argument}' takes 'on' or 'off', and nothing after it but a comment.",
		DiagnosticCode.UnknownDirective => $"'#{Argument}' is not a directive: Reqq's are '#abutment', '#checked', '#culture', '#dijkstra' and '#warn'.",
		DiagnosticCode.InvalidWarnDirective => "'#warn' takes 'on' or 'off', and then the IDs of the warnings, with blanks between them: '#warn off RQ0205'.",
		DiagnosticCode.NotAWarning => $"'{Argument}' is not the ID of a warning. '#warn' turns warnings and hints on and off; an error is always one.",
		DiagnosticCode.ConstantWithoutValue => $"'{Argument}' needs a value: {Argument} = value.",
		DiagnosticCode.UnknownCulture => Argument is ""
			? "'#culture' takes a culture's name, as in '#culture nl-BE', or 'invariant'."
			: Argument2 is not null
				? $"'{Argument}' is not available: this process runs .NET without cultures (invariant globalization), so only '#culture invariant' is."
				: $"'{Argument}' is not a culture this machine knows: name one as in '#culture nl-BE', or use 'invariant'.",
		DiagnosticCode.NotConstant when Argument2 is "||" => $"The value of constant '{Argument}' joins text and a value whose text depends on the culture the script runs with, so it is not known until then: write that value as text, or use a variable.",
		DiagnosticCode.NotConstant => Argument2 is null
			? $"The value of constant '{Argument}' is not known until the script runs: a constant takes literals, enum members, other constants, and operators and casts on them. Use a variable."
			: $"The value of constant '{Argument}' uses '{Argument2}', which is not a constant: a constant takes literals, enum members, other constants, and operators and casts on them.",
		DiagnosticCode.AssignConstant => $"'{Argument}' is a constant, so it cannot be assigned.",
		DiagnosticCode.ConstantExposed => Argument2 is null
			? $"'{Argument}' is a constant, which every procedure sees without 'expose'."
			: $"'{Argument}' is a constant, so 'expose' cannot give it to the code, which could assign it; 'using' gives it to the code to read.",
		DiagnosticCode.ParseTargetNotParsable => $"'parse' cannot read a word as {Argument}: a typed target takes string, object, dynamic, an enum, or a type .NET parses from text, such as int, decimal, bool, DateTime or Guid, with '?' to take null when no word is left.",
		DiagnosticCode.UnknownTraceSetting => $"'{Argument}' is not a trace setting: 'trace' takes off, labels, all or results, or 'value' and an expression that gives one.",
		DiagnosticCode.DeclarationOutsideDeconstruction => $"'{Argument} as Type' declares a variable, which in parentheses only a deconstruction's target does, as in '({Argument} as long, rest) = pair'.",
		DiagnosticCode.NestedTooDeeply => $"The code is nested too deeply: more than {Parsing.Parser.MaxNesting:N0} levels of brackets, operators or blocks, or more than the stack has room for. Split it, with variables or procedures in between.",
		DiagnosticCode.EndConditionMissing => $"'end {Argument}' needs a condition: after 'end', '{Argument}' always starts one, so a loop or a label called '{Argument}' cannot be named there; end it with a plain 'end'.",
		DiagnosticCode.RequiresTooLate => "A 'requires' goes at the top of its file, with only comments, directives, and other 'use' and 'requires' clauses before it: the modules it loads are part of the whole program.",
		DiagnosticCode.NoModuleResolver => "No module can be loaded here: the host loads no modules (it sets no module resolver).",
		DiagnosticCode.ModuleNotFound => $"The host finds no module '{Argument}'.",
		DiagnosticCode.ModuleCulture => "A module cannot set the culture: '#culture' sets the run's, which only the script sets.",
		DiagnosticCode.ModuleStatement => "A module holds only procedures and constants, with its 'use' and 'requires': it is loaded, not run, so it has no code of its own to run.",
		DiagnosticCode.DeclaredInTwoFiles => $"'{Argument}' is declared both here and in {Argument2}: a module's names join the script's, so each file needs names of its own.",
		DiagnosticCode.PauseInInterpret => "'trace ?' cannot pause here: this is the code of an 'interpret', and the script that runs it has no 'trace ?' of its own, so its run has nowhere to pause.",
		DiagnosticCode.ModuleExpose => $"'{Argument}' is in a module, so it cannot expose variables: it does not know which script will load it.",
		DiagnosticCode.EndConditionNotLoop => $"'do {Argument}' is not a loop, so its 'end' takes no 'while' or 'until'.",
		DiagnosticCode.TopTestedUntil => "Reqq tests 'until' where it is written: leave it out here and end the loop with 'end until …'.",
		DiagnosticCode.UndefinedName => $"'{Argument}' has not been declared or assigned before this.{(Argument2 is null ? "" : " " + Argument2)}",
		DiagnosticCode.UnknownType => $"Unknown type '{Argument}'.{(Argument2 is null ? "" : " " + Argument2)}",
		DiagnosticCode.CannotConvert => $"Cannot convert {Argument} to {Argument2}.",
		DiagnosticCode.ParameterNeedsType => $"Parameter '{Argument}' needs a type or a default value: '{Argument} as Type', or '{Argument} as dynamic' to take any value.",
		DiagnosticCode.AlreadyDeclared => Argument2 is null
			? $"'{Argument}' is already declared here; a procedure is one scope."
			: $"'{Argument}' is {Argument2}, so a script cannot declare it: give yours another name.",
		DiagnosticCode.OperatorNotDefined => $"Operator '{Argument}' is not defined for {Argument2}.",
		DiagnosticCode.PlusDoesNotConcatenate => "'+' does not concatenate; use '||' or a blank.",
		DiagnosticCode.EqualsNull => $"'{Argument}' may call an overloaded operator; test for null with 'is null' or 'is not null'.",
		DiagnosticCode.ConstantOverflow => $"The constant does not fit in {Argument}.",
		DiagnosticCode.DivisionByConstantZero => "Division by a constant zero.",
		DiagnosticCode.UnknownProcedure => $"There is no procedure '{Argument}'.{(Argument2 is null ? "" : " " + Argument2)}",
		DiagnosticCode.ArgumentCount => $"'{Argument}' takes {Argument2}.",
		DiagnosticCode.ProcedureAlreadyDeclared => $"A procedure '{Argument}' is already declared.",
		DiagnosticCode.ReturnNeedsValue => $"'{Argument}' returns {Argument2}, so 'return' needs a value.",
		DiagnosticCode.ReturnTypeCycle => $"The return type of '{Argument}' is needed before a 'return' gives it one; write it after the parameters: 'as Type'.",
		DiagnosticCode.NotInLoop => $"'{Argument}' must be inside a loop.",
		DiagnosticCode.UnknownLoop => $"No loop around this is called '{Argument}'.",
		DiagnosticCode.ExposeUnknown => Argument2 switch
		{
			null => $"'{Argument}' is exposed, but the top level never declares or assigns it.",
			"host" => $"'{Argument}' is a name the host exposes, which every procedure sees without 'expose'.",
			// A nested procedure's: the second argument is the procedure around it, quoted, so never "host".
			_ => $"'{Argument}' is exposed, but {Argument2}, the procedure around it, never declares or assigns it.",
		},
		DiagnosticCode.NoValue => $"'{Argument}' returns nothing, so it has no value to use.",
		// A second argument is the advice, for a place that 'as Type' cannot be written: a tuple element.
		DiagnosticCode.CannotInferFromNull => Argument2 is null
			? $"Cannot infer a type for '{Argument}' from null; give it one with 'as Type'."
			: $"Cannot infer a type for {Argument} from null; {Argument2}.",
		DiagnosticCode.UnknownLabel => $"There is no label '{Argument}' in this block or a block around it; 'jump' can leave blocks, never enter one.",
		DiagnosticCode.JumpToBlockLabel => $"'{Argument}' names a block, and 'jump' cannot go to one; to start a loop's next pass, use 'iterate'.",
		DiagnosticCode.LabelAlreadyDeclared => $"A label '{Argument}' is already declared here.",
		DiagnosticCode.NeverNull => $"A value of type {Argument} is never null.",
		DiagnosticCode.NotAllPathsReturn => $"'{Argument}' returns a value, but can reach its 'end' without 'return'.",
		DiagnosticCode.DefaultNotConstant => "A parameter's default value must be a constant.",
		DiagnosticCode.OptionalBeforeRequired => $"Parameter '{Argument}' needs a default value: a parameter before it has one.",
		DiagnosticCode.AmbiguousOperator => $"Operator '{Argument}' is ambiguous for {Argument2}.",
		DiagnosticCode.ConstantRequired => $"{Argument} must be a constant.",
		DiagnosticCode.UnknownMember => $"{Argument} has no member '{Argument2}'.",
		DiagnosticCode.NoMatchingOverload => $"No overload of '{Argument}' takes ({Argument2}).",
		DiagnosticCode.AmbiguousCall => $"The call is ambiguous between {Argument} and {Argument2}.",
		DiagnosticCode.AmbiguousType => $"'{Argument}' could be {Argument2}; write the qualified name.",
		DiagnosticCode.TypeNotGranted => $"'{Argument}' is not granted to this script; the host decides which .NET types a script may use.",
		DiagnosticCode.MethodNotCalled when Argument2 == "before a blank" => $"'{Argument}' is a method: call it as '{Argument}(…)', with no blank before the '('.",
		DiagnosticCode.MethodNotCalled => $"'{Argument}' is a method: call it with parentheses, '{Argument}()', or make a delegate of it by giving it a delegate type, as 'f as Func of (…) = {Argument}' does.",
		DiagnosticCode.StaticThroughValue => $"'{Argument}' is static: use it through its type, '{Argument2}.{Argument}'.",
		DiagnosticCode.InstanceThroughType => $"'{Argument}' belongs to a value of type {Argument2}, not to the type itself.",
		DiagnosticCode.ReadOnlyMember => $"'{Argument}' is read-only.",
		DiagnosticCode.CopyNotAssignable => $"This {Argument2} is a copy, so changing its '{Argument}' would change nothing. Assign it to a variable, change that, and assign it back.",
		DiagnosticCode.CannotCreate => $"Cannot make an object of {Argument}: {Argument2}.",
		DiagnosticCode.NotAValue => $"'{Argument}' is {(Argument2 == "a type before a blank" ? "a type" : Argument2)}, not a value.{(Argument2 == "a procedure" ? $" Call it as '{Argument}(…)', with no blank before the '('." : Argument2 == "a type before a blank" ? $" For a cast or a new object, write '{Argument}(…)', with no blank before the '('." : "")}",
		DiagnosticCode.TypeArgumentCount => $"'{Argument}' takes {Argument2}.",
		DiagnosticCode.TypeArgumentConstraint => $"The type arguments do not fit {Argument}: {Argument2}",
		DiagnosticCode.NotIndexable => $"A value of type {Argument} cannot be indexed.",
		DiagnosticCode.NotAMethod => $"'{Argument}' is not a method, so it cannot be called.",
		DiagnosticCode.NotACollection => $"Cannot loop over {A(Argument)}: {Argument2}.",
		DiagnosticCode.LambdaNeedsType => $"The lambda's parameter '{Argument}' needs a type: nothing here gives the lambda a delegate type to take it from. Write '({Argument} as Type)', or pass the lambda where a delegate is expected.",
		DiagnosticCode.LambdaNotDelegate => $"A lambda converts to a delegate type, not to {Argument}.",
		DiagnosticCode.LambdaParameterCount => $"{Argument} takes {Argument2}; the lambda must take as many.",
		DiagnosticCode.LambdaParameterType => $"The lambda's parameter '{Argument}' must have the type its delegate gives it, {Argument2}.",
		DiagnosticCode.LambdaReturnsValue => $"The lambda is {A(Argument)}, which returns nothing, so 'return' cannot give a value.",
		DiagnosticCode.LambdaBodyNotCall => $"The lambda is {A(Argument)}, which returns nothing, so its body must be a call, not a value. A block lambda ('do … end') can do more.",
		DiagnosticCode.LambdaInDynamicCall => "A lambda or a method group cannot be passed to a call that is chosen when it runs (it has a dynamic argument or receiver): assign it to a variable of a delegate type first.",
		DiagnosticCode.NotCallable => $"A value of type {Argument} cannot be called: only a delegate can.",
		DiagnosticCode.CannotInferTypeArguments => $"The arguments do not say what the type arguments of '{Argument}' are; give them with 'of': '{Argument} of Type(…)'.",
		DiagnosticCode.MethodGroupMismatch => $"No overload of '{Argument}' matches the delegate type {Argument2}: one must take its parameter types, unconverted but for a reference conversion, and return its result type.",
		DiagnosticCode.ByReferenceNotVariable => $"Only a variable can follow '{Argument}': the method writes to it. Put the value in a variable first.",
		DiagnosticCode.ByReferenceType => $"'{Argument}' must have the parameter's type, {Argument2}, to be passed with 'out' or 'ref': a reference to a variable cannot be converted.",
		DiagnosticCode.ByReferenceMismatch => $"{Argument}.",
		DiagnosticCode.NotDisposable => $"'{Argument}' is not disposable: 'do using' takes a value whose type implements IDisposable.",
		DiagnosticCode.NoParameterNamed => $"{Argument} has no parameter called '{Argument2}'.",
		DiagnosticCode.ArgumentGivenTwice => $"The parameter '{Argument}' is given two arguments.",
		DiagnosticCode.PositionalAfterNamed => $"An argument without a name cannot follow '{Argument}:', which is not in its own position. Name it too, or move '{Argument}:' to its place.",
		DiagnosticCode.NamedArgumentNotAllowed => $"'{Argument}:' names an argument where none can be named: only the arguments of a method, a constructor, an indexer, a delegate or a procedure can be.",
		DiagnosticCode.MissingArgument => $"No argument is given for '{Argument}', a parameter of '{Argument2}' with no default.",
		DiagnosticCode.UsingReadOnly => $"'{Argument}' holds what 'do using' disposes, so the block cannot assign it. Use another variable.",
		DiagnosticCode.EventUse => $"'{Argument}' is an event: add a handler with '+=' and remove one with '-='. Only the type that declares it can read or raise it.",
		DiagnosticCode.NotAwaitable => $"'{Argument}' cannot be awaited: {Argument2}.",
		DiagnosticCode.NotAnExceptionType => $"'catch' takes an exception type, and {Argument} is not one.",
		DiagnosticCode.CatchCovered => $"This 'catch' of {Argument} is never reached: an earlier 'catch' of {Argument2} takes everything it would. Put it first, or give the earlier one a 'when'.",
		DiagnosticCode.RaiseNotException => $"'raise' takes an exception, and {Argument} is not one: make one, such as 'raise InvalidOperationException(\"…\")'.",
		DiagnosticCode.RethrowOutsideCatch => "'raise' without a value throws again what a 'catch' caught, so it must be inside a 'catch' (not in a lambda or a 'finally' there).",
		DiagnosticCode.ParseTargetNotString => $"'{Argument}' is {Argument2}, and a parse template assigns text, which is never converted on its own: parse into a string variable, then convert it.",
		DiagnosticCode.UnknownEnvironment => $"There is no address environment '{Argument}': a script can send commands only to the environments its host registered.",
		DiagnosticCode.UseNotGranted => $"The script needs '{Argument}', which its host did not grant; the host decides which .NET types a script may use.",
		DiagnosticCode.InterpretNotAllowed => "This script's host does not allow 'interpret': the script can run only the code it is made of.",
		DiagnosticCode.GivenReadOnly => $"'{Argument}' is given to this code with 'using', so the code can read it but not assign it; 'expose' gives a variable the code may assign.",
		DiagnosticCode.GivenTwice => $"'{Argument}' is listed twice: an 'interpret' gives each variable once, with 'expose' or with 'using'.",
		DiagnosticCode.ExposedReadOnly => $"'{Argument}' may not be assigned here, so 'expose' cannot give it to the code, which could assign it; 'using' gives it to the code to read.",
		DiagnosticCode.DefaultNotDictionary => "'default' makes a dictionary whose missing keys read as a value, so it follows a dictionary type, with no '?': 'Dictionary of (K, V) default v'.",
		DiagnosticCode.DefaultWithValue => $"'{Argument}' starts as an empty dictionary with the default 'default' gives it, so it takes no '= value'.",
		DiagnosticCode.DeconstructionCount => $"Cannot deconstruct {A(Argument)} into {Argument2}: give one target for each element, '.' for one to throw away.",
		DiagnosticCode.NotDeconstructable => $"Cannot deconstruct {A(Argument)} into {Argument2}: it is not a tuple, and has no single 'Deconstruct' method with that many 'out' parameters.",
		DiagnosticCode.TupleElementName => $"'{Argument}' cannot name this tuple element: {Argument2}.",
		DiagnosticCode.NoCommonElementType when Argument2 is not null => $"The {Argument2} of this dictionary literal have no type that all of them convert to: they are {Argument}. Declare the dictionary's type, as in 'items as Dictionary of (string, object) = [\"a\": 1, \"b\": \"c\"]'.",
		DiagnosticCode.NoCommonElementType => $"The elements of this array literal have no type that all of them convert to: they are {Argument}. Declare one, as in 'items as array of object = [1, \"a\"]'.",
		DiagnosticCode.UntypedCollection when Argument is not null => $"The {Argument} of this dictionary literal have no type of their own; declare the dictionary's type, as in 'names as Dictionary of (string, string) = [\"a\": null]'.",
		DiagnosticCode.UntypedCollection => "This array literal has no element with a type of its own to give it one; declare its type, as in 'parts as array of string = []'.",
		DiagnosticCode.DiscardOutsideDeconstruction => "'.' throws an element away only among the targets of a deconstruction, as in '(first, .) = pair'.",
		DiagnosticCode.CommandNotLiteral => "A command is a string literal or an interpolated string, so the values in it reach the host as parameters: write $\"…{value}…\" rather than building the text.",
		DiagnosticCode.EnvironmentTakesNoInput => $"The address environment '{Argument}' takes no input: its host decides which do.",
		DiagnosticCode.CommandInputType => $"A command's input is a string, or a sequence of values, a line for each (not of bytes), and this is {Argument}. For a value's text, write $\"{{value}}\".",
		DiagnosticCode.LeavesFinally => $"'{Argument}' cannot leave a 'finally', which runs while its block is already being left: move it after the 'try'.",
		DiagnosticCode.CastIsNotParse => $"A cast cannot read this type from text: no conversion from string to {Argument}. Did you mean '{Argument}.Parse(…)'?",
		DiagnosticCode.DigitAsNumber => $"'{Argument}' in single quotes is a character, and as a number it is its code, {(int)Argument![0]}. For the number {Argument}, leave the quotes out.",
		DiagnosticCode.AsyncNotTask => $"{Argument} is async, so it gives a Task, which '{Argument2}' does not return: nothing could await it, and an error in it would surface only when the run ends.",
		DiagnosticCode.ExposedNotAssignable => Argument2 is null
			? $"'{Argument}' is exposed by the host to be read: it gave no setter, so a script cannot assign it."
			: $"'{Argument}' is a name the host exposes, not a variable, so it cannot be {Argument2}; a property the host gave a setter is assigned with '=', a compound assignment, a deconstruction or a 'parse' template.",
		DiagnosticCode.ReadOnlyAssigned => $"'{Argument}' is read-only: only its 'readonly' declaration sets it. Use another variable.",
		DiagnosticCode.PatternNeedsBrackets => $"It is not clear whether '{Argument}' goes with the 'is' before it or with the condition beside it. Put what belongs together in brackets: 'x is (1 or 2) and y = 3'.",
		DiagnosticCode.ComparisonWithoutLeft => $"'{Argument}' has nothing on its left to compare. Write the comparison out, 'x > 1 and x < 9', or start it with 'is': 'x is > 1 and < 9'.",
		DiagnosticCode.PatternNotConstant => $"'{Argument}' is not a constant, which a value after 'is' has to be. Compare with it on its own: 'x is int and x > y'.",
		DiagnosticCode.PatternPartUseless => $"'{Argument}' changes nothing here: the test gives the same answers without it.{(Argument2 is null ? "" : $" Did you mean '{Argument2}'?")}",
		DiagnosticCode.PatternAlwaysSame => $"This test is {Argument} for every value.",
		DiagnosticCode.NoItem => $"'.{Argument}' has nothing before its dot. A name starts with one only in an argument that can be a lambda with one parameter, as in 'words.Where(.Length > 3)'; elsewhere, write what it is a member of.",
		DiagnosticCode.ItemUnused => "Every name here that starts with a dot belongs to a lambda inside this one, which would ignore its own item. Say which is meant with 'lam x to …'.",
		DiagnosticCode.StepIsZero => "The loop's step ('by') is 0, so the loop would never move on. For a loop that runs until something leaves it, write 'do forever'.",
		DiagnosticCode.EntryPointShape => $"The script cannot start with '{Argument}': {Argument2}. A 'main' has no parameters, or one 'array of string', and returns nothing or an 'int', the exit code.",
		DiagnosticCode.ModuleRefused => $"The host does not load the module '{Argument}': {Argument2}.",
		DiagnosticCode.NoLibraryResolver => "No library can be loaded here: the host loads no libraries (it sets no library resolver).",
		DiagnosticCode.LibraryNotFound => $"There is no library '{Argument}': its path counts from the folder of the file that requires it.",
		DiagnosticCode.LibraryRefused => $"The library '{Argument}' is not loaded: {Argument2}.",
		DiagnosticCode.LibraryTypeNotUsed => $"The type '{Argument!.Split('`')[0]}' is in the library '{Argument2}', and no 'use' at the top of the script names it or its namespace.",
		DiagnosticCode.NoPackageResolver => "No package can be loaded here: the host loads no packages (it sets no package resolver).",
		DiagnosticCode.PackageNotFound => $"The package '{Argument}' can't be loaded: {Argument2}.",
		DiagnosticCode.PackageRefused => $"The package '{Argument}' is not loaded: {Argument2}.",
		DiagnosticCode.PackageInTwoVersions => $"A script has one version of a package, and '{Argument}' is required in two: {Argument2}.",
		DiagnosticCode.LibraryNotRequired when Argument2 is ['"', ..] => $"'{Argument!.Split('`')[0]}' is in a package that one of the script's packages needs. To use it here, the script needs a 'requires package {Argument2}' too.",
		DiagnosticCode.LibraryNotRequired => $"'{Argument!.Split('`')[0]}' is in the library '{Argument2}', which a library of the script's needs. To use it here, the script needs a 'requires library' for it too.",
		DiagnosticCode.CannotBeBuilt => $"The script runs, but it can't be built into a program: {Argument}.",
		DiagnosticCode.TypeInTwoLibraries => $"The type '{Argument}' is in the libraries {Argument2}, and no name tells which one is meant.",
		DiagnosticCode.UntypedSelect when Argument is not null => $"The values of this '{Argument2}' have no type that all of them convert to: they are {Argument}. Declare one, as in 'x as object = {Argument2} …'.",
		DiagnosticCode.UntypedSelect => $"No value of this '{Argument2}' has a type of its own to give it one; declare one, as in 'x as string? = {Argument2} …'.",
		DiagnosticCode.RawStringLineIndent => "This line of a raw string does not start with the same blanks as the line of its closing quotes.",
		DiagnosticCode.ObjectComparedWithText => $"This compares a string with a value of type '{Argument}' as objects, not as text, so it can be False for equal text. For text, compare with 'string(…)' of it, or test it with 'is'.",
		DiagnosticCode.NotBeforeComparison => $"'not' comes before '{Argument}', so it flips the bits of the {Argument2} first. For the opposite of the comparison, put parentheses around it: 'not (… {Argument} …)'.",
		DiagnosticCode.DefaultAfterText => "The text before 'default' is never null, so what follows is never used. Put parentheses around the value that may be null: '\"…\" (x default \"none\")'.",
		DiagnosticCode.JumpConsideredHarmful => "jump considered harmful (Dijkstra, 1968). To do it regardless, write 'jump anyway'.",
		DiagnosticCode.EntryPointIgnored => $"'{Argument}' is not run: the script has instructions outside its procedures, and it starts with those. Call it from them, as in 'call {Argument}({Argument2})', or move them into it.",
		DiagnosticCode.StringsTouch => "Two strings touch here and are joined, without a quote between them. For a quote in a string, write '\\\"'; to join two strings, put '||' between them.",
		DiagnosticCode.NoIdentity => $"'is same as' cannot compare a value of type '{Argument}', which has no identity: only objects do, and a value type or a string is not one. Use '=' to compare values.",
		DiagnosticCode.BlankBeforeIndex => "The blank before '[' makes an array literal of it, concatenated with the value before it. To index that value, write the '[' right after it, with no blank.",
		DiagnosticCode.NotAnEntry => $"A dictionary literal is made of 'key: value' entries and of '..' before a dictionary to take in: {Argument}.",
		DiagnosticCode.NotARank => $"'{Argument}' is not a number of dimensions: write 'array 2d of int' for two, up to 32d. A length goes in the call that makes the array: 'array of int(5)'.",
		DiagnosticCode.NameIsAlsoMember => $"'{Argument}' is both a name of this script and a member of {Argument2}, which is expected here. Write '{Argument2}.{Argument}' for the member, or give the script's own another name.",
		_ => Code.ToString(),
	};

	/// <inheritdoc/>
	public override string ToString() => $"{Id} {Span}: {Message}";
}
