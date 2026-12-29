using System.Runtime.CompilerServices;

namespace Reqq.Runtime;

/// <summary>
/// A place in a script whose member, overload or operator is found when it runs (.NET interop §2,
/// <i>Members of <c>dynamic</c> values</i> and <i>Operators and conversions on <c>dynamic</c>
/// values</i>): a member of a <c>dynamic</c> value read, written or called, a call with a
/// <c>dynamic</c> argument, an operator with a <c>dynamic</c> operand, or a conversion from
/// <c>dynamic</c>. It is resolved by the binder's own rules, with the run-time types, and remembers
/// what it found for each set of run-time types it has seen.
/// </summary>
/// <remarks>
/// <para>
/// A site does one of these, and the tiers call the method for it: <see cref="Invoke"/> for a
/// member or a call, <see cref="Binary"/>, <see cref="Unary"/> or <see cref="Convert"/> for an
/// operator or a conversion. The others throw. They are virtual on one class, not split into
/// classes, so the IL tier keeps one array of sites and calls them without a cast.
/// </para>
/// <para>
/// One site per place in the program, shared by both tiers, by every run of the program and by
/// every thread that runs it: what it remembers depends only on the types it has seen. The binder
/// makes it; Reqq.Runtime only declares it, so that the compiled code, which refers to Reqq.Runtime
/// alone, can call it.
/// </para>
/// </remarks>
public abstract class DynamicSite
{
	readonly string? receiver;
	readonly string action;
	readonly Type? emptyOf;

	/// <param name="receiver">The receiver as the script writes it, for RQ1004; <see langword="null"/> for a site without one (a static method, a constructor).</param>
	/// <param name="action">What RQ1004 says could not be done: <c>read .Name</c>, <c>call .Append</c>, <c>index it</c>.</param>
	/// <param name="emptyOf">For a read of a collection whose type is static, which reads as empty when null (language design §5), the element type, whose default a null receiver reads as; <see langword="null"/> when a null receiver is RQ1004.</param>
	protected DynamicSite(string? receiver, string action, Type? emptyOf = null)
	{
		this.receiver = receiver;
		this.action = action;
		this.emptyOf = emptyOf;
	}

	/// <summary>A site without a receiver: an operator or a conversion.</summary>
	protected DynamicSite()
		: this(null, "")
	{
	}

	/// <summary>The receiver as the script writes it; <see langword="null"/> for a site without one.</summary>
	protected string? ReceiverText => receiver;

	/// <summary>The type whose default a null receiver reads as; <see langword="null"/> when a null receiver is RQ1004.</summary>
	protected Type? EmptyOf => emptyOf;

	/// <summary>Whether the site has a receiver, which the tiers evaluate first and pass to <see cref="Receive"/>.</summary>
	public bool HasReceiver => receiver is not null;

	/// <summary>
	/// Whether a null receiver reads as <see cref="Empty"/>: the tiers then give that, without
	/// evaluating the arguments, as a static read of a null collection does (language design §5).
	/// Only a read of a collection whose type is static: a null <c>dynamic</c> value has no type to
	/// say it is one.
	/// </summary>
	public bool NullReadsAsEmpty => emptyOf is not null;

	/// <summary>
	/// What a null receiver reads as when <see cref="NullReadsAsEmpty"/>: the element type's default,
	/// a new one on every read. A struct's default is never shared: the read is a <c>dynamic</c>,
	/// which is its box, changed in place, and the site is shared by every run and thread.
	/// </summary>
	public ReqqValue Empty =>
		emptyOf is { IsValueType: true } type && Nullable.GetUnderlyingType(type) is null
			? ReqqValue.FromObject(RuntimeHelpers.GetUninitializedObject(type))
			: ReqqValue.Null;

	/// <summary>
	/// <paramref name="value"/>, the receiver, checked before the arguments are evaluated, as a
	/// receiver of a static type is: a null one is RQ1004, and a call among the arguments does not
	/// run (.NET interop §2, <i>Null receivers</i>).
	/// </summary>
	/// <exception cref="ReqqException">RQ1004: the receiver is null.</exception>
	public ReqqValue Receive(ReqqValue value) =>
		value.IsNull ? throw ReqqErrors.NullReceiver(receiver ?? "", action) : value;

	/// <summary>
	/// Does what the site does with <paramref name="receiver"/> (ignored where there is none: a
	/// static method, a constructor) and <paramref name="arguments"/>, in the order the script
	/// evaluated them: a call's arguments, an indexer's indexes, and for a write the value
	/// written, last. Returns the result, <see cref="ReqqValue.Null"/> for a write or a method that
	/// returns nothing.
	/// </summary>
	/// <remarks>The receiver has been through <see cref="Receive"/> already, or read as <see cref="Empty"/>; the site checks it again, for a caller that did not.</remarks>
	/// <exception cref="ReqqException">RQ1004 for a null receiver, RQ1005 for a member the run-time type does not have, RQ1006 for an overload that cannot be chosen.</exception>
	public virtual ReqqValue Invoke(ReqqValue receiver, ReqqValue[] arguments) => throw NotThisSite(nameof(Invoke));

	/// <summary>The site's binary operator on <paramref name="left"/> and <paramref name="right"/>, one of them or both <c>dynamic</c>.</summary>
	/// <exception cref="ReqqException">RQ1002 when no operator takes the run-time types, RQ1006 when two take them equally well.</exception>
	public virtual ReqqValue Binary(ReqqValue left, ReqqValue right) => throw NotThisSite(nameof(Binary));

	/// <summary>The site's unary operator on a <c>dynamic</c> <paramref name="operand"/>.</summary>
	/// <exception cref="ReqqException">RQ1002 when no operator takes the run-time type, RQ1006 when two take it equally well.</exception>
	public virtual ReqqValue Unary(ReqqValue operand) => throw NotThisSite(nameof(Unary));

	/// <summary>A <c>dynamic</c> <paramref name="value"/> converted implicitly to the site's type, by the conversion of its run-time type.</summary>
	/// <exception cref="InvalidCastException">The run-time type does not convert implicitly to the site's type.</exception>
	public virtual ReqqValue Convert(ReqqValue value) => throw NotThisSite(nameof(Convert));

	/// <summary>A <c>dynamic</c> <paramref name="value"/> cast to the site's type, <c>int(d)</c>: read from it in <paramref name="culture"/> when it is text (<see cref="TextReading"/>), else as <see cref="Convert"/> does.</summary>
	/// <exception cref="ReqqException">RQ1012: the type cannot read the text.</exception>
	public virtual ReqqValue Cast(ReqqValue value, System.Globalization.CultureInfo culture) => throw NotThisSite(nameof(Cast));

	InvalidOperationException NotThisSite(string method) =>
		new($"{GetType().Name} is not a site that is called with {method}.");
}
