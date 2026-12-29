namespace Reqq.Hosting;

/// <summary>What the call around a place in a script takes, and which argument the place is in (<see cref="ReqqEngine.DescribeCall"/>).</summary>
public sealed class ScriptCall
{
	internal ScriptCall(IReadOnlyList<ScriptSignature> signatures, int current)
	{
		Signatures = signatures;
		Current = current;
	}

	/// <summary>What may be called: a procedure, or each overload of a method or a constructor, those with fewer parameters first and extension methods last. Never empty.</summary>
	public IReadOnlyList<ScriptSignature> Signatures { get; }

	/// <summary>The index in <see cref="Signatures"/> of the one the call is of; while the arguments fit none, the first that has room for as many.</summary>
	public int Current { get; }
}

/// <summary>A procedure, a method or a constructor that a call may be of (<see cref="ScriptCall"/>).</summary>
public sealed class ScriptSignature
{
	internal ScriptSignature(string text, IReadOnlyList<ScriptParameter> parameters, int? current)
	{
		Text = text;
		Parameters = parameters;
		Current = current;
	}

	/// <summary>It in one line, as Reqq would write it: <c>Substring(startIndex as int, length as int) as string</c>.</summary>
	public string Text { get; }

	/// <summary>Its parameters, in order, without the one an extension method gets from the left of the dot.</summary>
	public IReadOnlyList<ScriptParameter> Parameters { get; }

	/// <summary>The index in <see cref="Parameters"/> of the one that the argument at the place is for; <see langword="null"/> when it has none for it.</summary>
	public int? Current { get; }
}

/// <summary>A parameter of a <see cref="ScriptSignature"/>, and where it is in its text.</summary>
public sealed class ScriptParameter
{
	internal ScriptParameter(string name, int start, int length)
	{
		Name = name;
		Start = start;
		Length = length;
	}

	/// <summary>Its name, which a named argument uses.</summary>
	public string Name { get; }

	/// <summary>Where it starts in <see cref="ScriptSignature.Text"/>, in UTF-16 characters.</summary>
	public int Start { get; }

	/// <summary>How long it is there, with its type and its default value.</summary>
	public int Length { get; }
}
