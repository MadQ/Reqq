using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Reqq.LanguageServer;

/// <summary>
/// The messages of the Language Server Protocol's base protocol: JSON in UTF-8 after a header with its length in bytes,
/// <c>Content-Length: 42</c> and an empty line, lines ending in CR LF.
/// </summary>
/// <remarks>Our own rather than a library's: it is this file, and a server that starts with an editor should start fast.</remarks>
sealed class MessageStream(Stream input, Stream output)
{
	readonly BufferedStream input = new(input);

	/// <summary>The next message, or null when the other side is gone. One that is no JSON comes as a <see cref="JsonException"/>, and the next can still be read.</summary>
	/// <exception cref="InvalidDataException">A header has no length, so where the next message starts cannot be known.</exception>
	public JsonNode? Read(out bool ended)
	{
		ended = false;
		var length = -1;
		while (true)
		{
			if (ReadLine() is not { } line)
			{
				ended = true;
				return null;
			}

			if (line.Length == 0)
				break;
			// 'Content-Type' is the only other one, and always says the same.
			if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)
				&& !int.TryParse(line.AsSpan("Content-Length:".Length), NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out length))
				length = -1;
		}

		if (length < 0)
			throw new InvalidDataException("A message without a valid Content-Length.");
		var body = new byte[length];
		if (input.ReadAtLeast(body, length, throwOnEndOfStream: false) < length)
		{
			ended = true;
			return null;
		}

		return JsonNode.Parse(body);
	}

	/// <summary>Writes <paramref name="message"/> with its header. One thread at a time.</summary>
	/// <exception cref="EditorGoneException">Nobody reads any more.</exception>
	public void Write(JsonObject message)
	{
		var body = Encoding.UTF8.GetBytes(message.ToJsonString());
		try
		{
			output.Write(Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n"));
			output.Write(body);
			output.Flush();
		}
		catch (IOException e)
		{
			throw new EditorGoneException(e);
		}
	}

	/// <summary>A line of a header without its end; null at the end of the stream.</summary>
	string? ReadLine()
	{
		var line = new StringBuilder();
		while (true)
			switch (input.ReadByte())
			{
				case -1:
					return null;
				case '\n':
					return line.Length > 0 && line[^1] == '\r' ? line.ToString(0, line.Length - 1) : line.ToString();
				case var b:
					line.Append((char)b);
					break;
			}
	}
}

/// <summary>The editor's end of the connection is closed. A type of its own, so that it is not taken for a file's error, such as one of a module resolver.</summary>
sealed class EditorGoneException(IOException inner) : Exception(inner.Message, inner);
