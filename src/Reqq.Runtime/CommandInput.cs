using System.Collections;
using System.Globalization;
using System.Text;

namespace Reqq.Runtime;

/// <summary>
/// The text a command <c>with input</c> gives its handler (language design §8), which both tiers make here. It is never
/// null, which tells a handler that the command has no input: absence reads as empty (§5).
/// </summary>
public static class CommandInput
{
	/// <summary>A string as it is, a null one as <c>""</c>.</summary>
	public static string Text(string? text) => text ?? "";

	/// <summary>
	/// A line for each of <paramref name="values"/>, each written as <c>say</c> writes it in <paramref name="culture"/> and
	/// ended by <c>\n</c>, the last one too, as the programs that read lines expect; <c>""</c> for a null sequence.
	/// </summary>
	public static string Lines(IEnumerable? values, CultureInfo culture)
	{
		if (values is null)
			return "";
		var text = new StringBuilder();
		foreach (var value in values)
			text.Append(ReqqText.Format(ReqqValue.FromObject(value), culture)).Append('\n');
		return text.ToString();
	}

	/// <summary>
	/// The input a <c>dynamic</c> or <c>object</c> value is as the command runs: <see cref="Text"/> or <see cref="Lines"/>.
	/// RQ1019 for a value that is neither, and for bytes, whose numbers a line each is not what was meant.
	/// </summary>
	public static string Of(object? value, CultureInfo culture) => value switch
	{
		null => "",
		string text => text,
		IEnumerable values and not IEnumerable<byte> => Lines(values, culture),
		_ => throw ReqqErrors.NotCommandInput(value.GetType()),
	};
}
