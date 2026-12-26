namespace Acme.Gears
{
	/// <summary>A type of a library that another library needs, and hands out.</summary>
	public sealed class Gear(int teeth)
	{
		public int Teeth => teeth;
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
