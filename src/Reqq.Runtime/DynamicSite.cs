using System.Runtime.CompilerServices;

namespace Reqq.Runtime;

/// <summary>
/// A place in a script whose member or overload is found when it runs (.NET interop §2,
/// <i>Members of <c>dynamic</c> values</i>): a member of a <c>dynamic</c> value read, written or
/// called, or a call with a <c>dynamic</c> argument. It is resolved by the binder's own rules, with
/// the run-time types, and remembers what it found for each set of run-time types it has seen.
/// </summary>
/// <remarks>
/// One site per place in the program, shared by both tiers, by every run of the program and by
/// every thread that runs it: what it remembers depends only on the types it has seen. The binder
/// makes it; Reqq.Runtime only declares it, so that the compiled code, which refers to Reqq.Runtime
/// alone, can call it.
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
		value.IsNull ? throw ReqqException.NullReceiver(receiver ?? "", action) : value;

	/// <summary>
	/// Does what the site does with <paramref name="receiver"/> (ignored where there is none: a
	/// static method, a constructor) and <paramref name="arguments"/>, in the order the script
	/// evaluated them: a call's arguments, an indexer's indexes, and for a write the value
	/// written, last. Returns the result, <see cref="ReqqValue.Null"/> for a write or a method that
	/// returns nothing.
	/// </summary>
	/// <remarks>The receiver has been through <see cref="Receive"/> already, or read as <see cref="Empty"/>; the site checks it again, for a caller that did not.</remarks>
	/// <exception cref="ReqqException">RQ1004 for a null receiver, RQ1005 for a member the run-time type does not have, RQ1006 for an overload that cannot be chosen.</exception>
	public abstract ReqqValue Invoke(ReqqValue receiver, ReqqValue[] arguments);
}
