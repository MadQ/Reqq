namespace Reqq.Repl;

/// <summary>
/// Writes the REPL's trace lines dimmed (language design §7, <i>Tracing</i>, and §13), so they stand apart from
/// what the entries say: each line between the terminal's "faint" and "normal intensity" codes, which leave its
/// colors to the user's theme. For a console; the <c>NO_COLOR</c> environment variable turns it off, as it turns
/// off the editor's colors.
/// </summary>
/// <param name="inner">Where the lines go: the console's standard error, as the <c>reqq</c> command writes them.</param>
public sealed class ReplTraceWriter(TextWriter inner) : TextWriter
{
	const string Faint = "\e[2m";
	const string Normal = "\e[22m";

	readonly bool colors = string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NO_COLOR"));

	/// <summary>Whether the next character starts a line, before which the faint code goes.</summary>
	bool atLineStart = true;

	/// <inheritdoc/>
	public override System.Text.Encoding Encoding => inner.Encoding;

	/// <inheritdoc/>
	public override void Write(char value) => Write(new ReadOnlySpan<char>(in value));

	/// <inheritdoc/>
	public override void Write(string? value) => Write(value.AsSpan());

	/// <inheritdoc/>
	public override void Write(char[] buffer, int index, int count) => Write(buffer.AsSpan(index, count));

	/// <inheritdoc/>
	public override void Write(ReadOnlySpan<char> buffer)
	{
		if (!colors)
		{
			inner.Write(buffer);
			return;
		}

		while (!buffer.IsEmpty)
		{
			var end = buffer.IndexOfAny('\r', '\n');
			var text = end < 0 ? buffer : buffer[..end];
			if (!text.IsEmpty)
			{
				if (atLineStart)
					inner.Write(Faint);
				atLineStart = false;
				inner.Write(text);
			}

			if (end < 0)
				return;

			// Back to normal before the line break, \r\n included, so the next prompt is not dimmed.
			if (!atLineStart)
				inner.Write(Normal);
			inner.Write(buffer[end]);
			atLineStart = true;
			buffer = buffer[(end + 1)..];
		}
	}

	/// <inheritdoc/>
	public override void Flush() => inner.Flush();
}
