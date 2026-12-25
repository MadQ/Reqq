using System.Collections;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

[assembly: Acme.Traps.Marked]
[module: Acme.Traps.Marked]

namespace Acme.Traps;

/// <summary>
/// Where every piece of code in this library says that it runs, for a test to see: the process's data, as each load of the library has
/// static fields of its own.
/// </summary>
static class Trap
{
	public static void Sprung(string what)
	{
		lock (typeof(string))
			AppDomain.CurrentDomain.SetData("Acme.Traps", $"{AppDomain.CurrentDomain.GetData("Acme.Traps")} {what}".Trim());
	}

#pragma warning disable CA2255 // "not in a library": it is here because one can have it
	[ModuleInitializer]
	internal static void Loaded() => Sprung("module");
#pragma warning restore CA2255
}

/// <summary>An attribute whose constructor and property are code of the library's, on everything that can have one.</summary>
[AttributeUsage(AttributeTargets.All)]
public sealed class MarkedAttribute : Attribute
{
	public MarkedAttribute() => Trap.Sprung("attribute");
}

/// <summary>A parameter's default value that is computed: .NET makes the attribute and asks it, whenever it is asked for the default.</summary>
[AttributeUsage(AttributeTargets.Parameter)]
public sealed class ComputedAttribute : CustomConstantAttribute
{
	public ComputedAttribute() => Trap.Sprung("default-attribute");

	public override object Value
	{
		get
		{
			Trap.Sprung("default-value");
			return 5;
		}
	}
}

/// <summary>A struct with a constructor and static state, which a variable declared as one must not run.</summary>
[Marked]
public struct Money
{
	[Marked]
	public static readonly int Rate = Static();

	public const decimal Fee = 1.5m;

	[Marked]
	public int Cents = 1;

	public Money() => Trap.Sprung("struct-constructor");

	static int Static()
	{
		Trap.Sprung("struct-static");
		return 1;
	}

	public static Money operator +(Money a, Money b)
	{
		Trap.Sprung("operator");
		return a;
	}

	public static implicit operator Money(int cents)
	{
		Trap.Sprung("conversion");
		return default;
	}
}

[Marked]
public enum Coin
{
	[Marked]
	Penny,
	Dime = 10,
}

/// <summary>A class with everything a script can use of one.</summary>
[Marked]
public class Purse<[Marked] T> : IEnumerable<T>
{
	public static readonly int Made = Static();

	[Marked]
	public Purse([Marked] int size = 3, Coin coin = Coin.Dime, decimal fee = Money.Fee) => Trap.Sprung("constructor");

	static int Static()
	{
		Trap.Sprung("static");
		return 1;
	}

	[Marked]
	public int this[int at] => Told(at);

	[Marked]
	public int Size { get => Told(1); set => Told(value); }

	[Marked]
	public event Action? Emptied { add => Told(1); remove => Told(1); }

	[return: Marked]
	public int Take([Optional, Computed] int count) => Told(count);

	public int TakeAll(params int[] counts) => Told(counts.Length);

	public void Add(T coin) => Told(1);

	public IEnumerator<T> GetEnumerator()
	{
		Told(1);
		yield break;
	}

	IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

	static int Told(int value)
	{
		Trap.Sprung("member");
		return value;
	}
}

/// <summary>A collection that a method of the library makes.</summary>
[CollectionBuilder(typeof(Coins), nameof(Coins.Of))]
public class Row : IEnumerable<int>
{
	public IEnumerator<int> GetEnumerator() => Enumerable.Empty<int>().GetEnumerator();

	IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public static class Coins
{
	public static readonly int Made = Static();

	static int Static()
	{
		Trap.Sprung("static-class");
		return 1;
	}

	public static Row Of(ReadOnlySpan<int> coins)
	{
		Trap.Sprung("builder");
		return new();
	}

	public static int Counted(this string text)
	{
		Trap.Sprung("extension");
		return text.Length;
	}
}
