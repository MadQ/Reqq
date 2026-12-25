using Acme.Gears;

namespace Acme.Widgets
{
	/// <summary>An ordinary class, for a script to make and to use.</summary>
	public class Widget(string name, int size = 1)
	{
		public string Name => name;

		public int Size { get; set; } = size;

		/// <summary>A value of a type in another library, which this one needs beside it.</summary>
		public Gear Gear => new(Size * 8);

		public static Widget Largest(params Widget[] widgets) => widgets.MaxBy(w => w.Size)!;

		public string Each(Func<int, string> describe) => string.Join(", ", Enumerable.Range(1, Size).Select(describe));

		public override string ToString() => $"{Name} ({Size})";
	}

	/// <summary>A type whose base is in another library, which listing this one's types therefore loads.</summary>
	public class Cog() : Gear(1);
	/// <summary>A generic type, for one made of a type of Reqq's.</summary>
	public class Box<T>(T content)
	{
		public T Content => content;
	}

	/// <summary>A type called what one of .NET's is (<see cref="System.Threading.Timer"/>), which must not be taken for it.</summary>
	public class Timer
	{
		public string Ring() => "ding";
	}

	/// <summary>An extension method, for a type of .NET's.</summary>
	public static class Texts
	{
		public static string Boxed(this string text) => $"[{text}]";
	}
}

namespace System.IO
{
	/// <summary>A type in a namespace .NET has too, which must not bring .NET's own types with it.</summary>
	public class Crate
	{
		public string Contents => "apples";
	}
}
