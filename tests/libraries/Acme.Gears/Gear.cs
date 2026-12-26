namespace Acme.Gears
{
	/// <summary>A type of a library that another library needs, and hands out.</summary>
	public sealed class Gear(int teeth)
	{
		public int Teeth => teeth;
	}
}

namespace Acme.Labels
{
	/// <summary>A type that Acme.Widgets has too, by the same full name, as some of Microsoft's libraries do.</summary>
	public sealed class Label
	{
	}

	/// <summary>A generic one that both have, with a type nested in it.</summary>
	public class Case<T>
	{
		public sealed class Lid
		{
		}
	}

	/// <summary>A type beside it that only this library has.</summary>
	public sealed class Tag
	{
		public string Text => "tag";
	}
}

namespace Acme
{
	/// <summary>A type in a namespace of one word, as many packages have.</summary>
	public sealed class Bolt(int length)
	{
		public int Length => length;
	}
}
