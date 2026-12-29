namespace Reqq.Runtime;

/// <summary>
/// Reqq's own run-time errors, made for the tiers and the binder that throw them.
/// </summary>
/// <remarks>
/// Not on <see cref="ReqqException"/>, which a script sees (it is in the safe core, so a <c>catch</c>
/// can name it): there, these would let a script raise one of Reqq's own errors with words it wrote.
/// This class is not in the safe core.
/// </remarks>
public static class ReqqErrors
{
	/// <summary>RQ1000: a <c>select</c> with no matching <c>when</c> and no <c>default</c>.</summary>
	public static ReqqException NoMatchingWhen() =>
		new(1000, "No 'when' matched and the 'select' has no 'default'. Add a 'default' for every other case: an empty one does nothing, where the 'select' gives no value.");

	/// <summary>RQ1001: a power the numeric type cannot give.</summary>
	public static ReqqException PowerNotDefined(string why) => new(1001, why);

	/// <summary>RQ1002: no operator for the run-time types of <c>dynamic</c> operands.</summary>
	public static ReqqException OperatorNotDefined(string op, string types) =>
		new(1002, $"Operator '{op}' is not defined for {types}.");

	/// <summary>RQ1003: a procedure call deeper than <see cref="ReqqException.MaxCallDepth"/>.</summary>
	public static ReqqException CallTooDeep() =>
		new(1003, $"More than {ReqqException.MaxCallDepth:N0} procedure calls deep: is a recursion missing its end?");

	/// <summary>RQ1004: a member of a null value used: <c>'customer' is null; cannot read .Name</c>.</summary>
	public static ReqqException NullReceiver(string receiver, string action) =>
		new(1004, $"'{receiver}' is null; cannot {action}.");

	/// <summary>RQ1005: a member of a <c>dynamic</c> value that its run-time type does not have, or that a script cannot use: <paramref name="why"/> says which.</summary>
	public static ReqqException NoUsableMember(string why) => new(1005, why);

	/// <summary>RQ1006: a call resolved when it runs, which no overload takes or two take equally well: <paramref name="why"/> says which.</summary>
	public static ReqqException NoSingleOverload(string why) => new(1006, why);

	/// <summary>RQ1007: <c>raise</c> of a null value, which has no exception to throw.</summary>
	public static ReqqException RaisedNull() =>
		new(1007, "'raise' was given null: it needs an exception to throw, such as 'raise InvalidOperationException(\"…\")'.");

	// RQ1010, a run its host cancelled, is ReqqCanceledException: an OperationCanceledException, as a host expects.

	/// <summary>RQ1008: <c>exit</c> in a lambda whose script has ended, which a host kept and called later.</summary>
	public static ReqqException ExitAfterItsRun() =>
		new(1008, "'exit' in a lambda whose script has ended: there is no script left to end. Return a value from the lambda instead.");

	/// <summary>
	/// RQ1009: the code given to <c>interpret</c> does not compile; <paramref name="errors"/> lists its
	/// errors, each with its place in the code, and <paramref name="missingGrants"/> the types it needs
	/// that the host did not grant (<see cref="ReqqException.MissingGrants"/>).
	/// </summary>
	public static ReqqException InterpretedCodeErrors(string errors, IReadOnlyList<Type> missingGrants, IReadOnlyList<string> missingNamespaces, bool typed = false) =>
		new(1009, $"{(typed ? "The line typed at the pause" : "The code given to 'interpret'")} does not compile: {errors}") { MissingGrants = missingGrants, MissingNamespaces = missingNamespaces };

	/// <summary>RQ1011: a <c>dynamic</c> value that cannot be deconstructed into as many targets as it is given: <paramref name="why"/> says why.</summary>
	public static ReqqException NotDeconstructable(string why) => new(1011, why);

	/// <summary>RQ1012: a typed <c>parse</c> target, <c>count as int</c>, that no word is left for.</summary>
	public static ReqqException NoWordFor(string name, string type) =>
		new(1012, $"No word is left for '{name} as {type}'; '{name} as {type}?' takes null when none is.");

	/// <summary>RQ1012: a typed <c>parse</c> target whose word its type cannot read.</summary>
	public static ReqqException WordNotRead(string word, string name, string type) =>
		new(1012, $"'{word}' cannot be read as {type}, for '{name} as {type}'.");

	/// <summary>RQ1012: a cast of text its type cannot read, <c>int("ahoy")</c>, or that is null or blank.</summary>
	public static ReqqException TextNotRead(string? text, string type) =>
		new(1012, string.IsNullOrWhiteSpace(text) ? $"There is no text to read as {type}: it is empty." : $"'{text}' cannot be read as {type}.");

	/// <summary>RQ1013: <c>trace value</c> given a string that names no setting.</summary>
	public static ReqqException UnknownTraceSetting(string text) =>
		new(1013, $"'{text}' is not a trace setting: 'trace value' takes off, labels, all or results.");

	/// <summary>RQ1014: <c>parse pull</c> in a run whose host gives no input (<see cref="ScriptRun.Input"/>).</summary>
	public static ReqqException NoInput() =>
		new(1014, "'parse pull' has no input to read: the host gives the script none.");

	/// <summary>RQ1016: an <c>async</c> call started while <paramref name="limit"/> calls of the run are unfinished (<see cref="ScriptThreadSource.CallLimit"/>).</summary>
	public static ReqqException TooManySuspendedCalls(int limit) =>
		new(1016, $"More than {limit:N0} async calls unfinished at once: is a loop starting calls that nothing awaits?");

	/// <summary>
	/// RQ1016 too: no thread could be started for an <c>async</c> call, short of <paramref name="limit"/>, as a system's own
	/// limit on threads is lower; <paramref name="unfinished"/> calls of the run were unfinished then.
	/// </summary>
	public static ReqqException NoThreadForCall(int unfinished, int limit) =>
		new(1016, $"No thread could be started for an async call, with {unfinished:N0} unfinished: the system limits threads below the run's limit of {limit:N0}. Is a loop starting calls that nothing awaits?");

	/// <summary>
	/// RQ1017: an <c>await</c> of a task that is not done, in a run without script threads (a browser, WASI): nothing else runs
	/// to complete it, so the wait could never end (.NET interop §3, slice 5c, <i>Without script threads</i>).
	/// </summary>
	public static ReqqException CannotWaitWithoutThreads() =>
		new(1017, "'await' cannot wait for a task that is not done here: a run without script threads (a browser, WASI, or a host that turns them off) has no other thread to complete it.");

	/// <summary>
	/// RQ1018: <c>is same as</c> given a value type or a string as it runs, through a type that can hold either (<c>dynamic</c>,
	/// <c>object</c>, an interface): neither has an identity to compare (numeric model §5, <i>Same object</i>), as RQ0204 says
	/// where the type is known when the script compiles.
	/// </summary>
	public static ReqqException NoIdentity(Type type) =>
		new(1018, $"'is same as' was given a value of type '{ReqqText.TypeName(type)}', which has no identity: only objects do, and a value type or a string is not one. Use '=' to compare values.");

	/// <summary>RQ1019: a command's input, <c>dynamic</c> or an <c>object</c>, that is neither a string nor a sequence of values as it runs (<see cref="CommandInput.Of"/>).</summary>
	public static ReqqException NotCommandInput(Type type) =>
		new(1019, $"A command's input is a string, or a sequence of values, a line for each (not of bytes), and this is a value of type '{ReqqText.TypeName(type)}'.");

	/// <summary>RQ1020: a loop's step that is 0 as the loop starts; a constant one is RQ0218 when the script compiles.</summary>
	public static ReqqException StepIsZero() =>
		new(1020, "The loop's step ('by') is 0, so the loop would never move on.");

	/// <summary>RQ1015: interactive tracing turned on in a run whose host gives no input (<see cref="ScriptRun.Input"/>), which its pauses would read.</summary>
	public static ReqqException NoPauseInput() =>
		new(1015, "'trace ?' pauses to read lines, and the host gives the script no input to read them from.");
}
