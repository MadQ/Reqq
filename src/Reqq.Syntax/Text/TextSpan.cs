namespace Reqq.Syntax.Text;

/// <summary>A range of a <see cref="SourceText"/>, in UTF-8 byte offsets.</summary>
public readonly record struct TextSpan(int Start, int Length)
{
	/// <summary>The offset just past the span.</summary>
	public int End => Start + Length;

	/// <summary>Creates the span from <paramref name="start"/> up to, not including, <paramref name="end"/>.</summary>
	public static TextSpan FromBounds(int start, int end) => new(start, end - start);

	/// <inheritdoc/>
	public override string ToString() => $"[{Start}..{End})";
}
