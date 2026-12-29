using System.Collections.Immutable;

namespace Reqq.Syntax.Diagnostics;

/// <summary>
/// Which warnings and hints are off, as <c>#warn</c> sets them (language design §3). A setting is the set of those that are off, which counts
/// from a place in the text to the next one.
/// </summary>
public static class WarningSettings
{
	/// <summary>What is off where nothing says otherwise: RQ0666 alone, which <c>#dijkstra on</c> asks for.</summary>
	public static ImmutableHashSet<DiagnosticCode> Default { get; } = [DiagnosticCode.JumpConsideredHarmful];

	/// <summary>The setting at <paramref name="position"/>: the last of <paramref name="settings"/>, in the order of their starts, that starts at or before it; null for none is the default.</summary>
	internal static ImmutableHashSet<DiagnosticCode> At(IReadOnlyList<(int Start, ImmutableHashSet<DiagnosticCode> Off)>? settings, int position)
	{
		for (var i = (settings?.Count ?? 0) - 1; i >= 0; i--)
			if (settings![i].Start <= position)
				return settings[i].Off;
		return Default;
	}

	/// <summary>Whether <paramref name="diagnostic"/> is one to report under <paramref name="settings"/>: an error always is.</summary>
	internal static bool Reports(IReadOnlyList<(int Start, ImmutableHashSet<DiagnosticCode> Off)>? settings, in Diagnostic diagnostic) =>
		diagnostic.Severity == DiagnosticSeverity.Error || !At(settings, diagnostic.Span.Start).Contains(diagnostic.Code);

	/// <summary>The warning or hint whose ID is <paramref name="id"/>, <c>RQ0205</c>; null for an error's, or for anything else.</summary>
	internal static DiagnosticCode? Find(ReadOnlySpan<byte> id)
	{
		if (id.Length != 6 || !id.StartsWith("RQ"u8))
			return null;
		var number = 0;
		foreach (var digit in id[2..])
		{
			if (!char.IsAsciiDigit((char)digit))
				return null;
			number = number * 10 + digit - '0';
		}

		var code = (DiagnosticCode)number;
		return Enum.IsDefined(code) && new Diagnostic(code, default).Severity != DiagnosticSeverity.Error ? code : null;
	}
}
