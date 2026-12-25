namespace Acme.Gears;

/// <summary>A type of a library that another library needs, and hands out.</summary>
public sealed class Gear(int teeth)
{
	public int Teeth => teeth;
}
