namespace Reqq.LanguageServer;

/// <summary>The <c>file:</c> URIs that editors name documents by, and the paths Reqq knows them by.</summary>
static class FileUris
{
	/// <summary>How this system tells whether two paths are one file.</summary>
	public static readonly StringComparer Paths = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

	/// <summary>
	/// The path of <paramref name="uri"/>, or <c>""</c> for a document that is no file, such as one never saved
	/// (<c>untitled:Untitled-1</c>).
	/// </summary>
	/// <remarks>
	/// Not <see cref="Uri.LocalPath"/>: Visual Studio Code writes a drive's colon as <c>%3A</c>, which that leaves with a slash
	/// before the drive, <c>/c:/x</c>.
	/// </remarks>
	public static string ToPath(string uri)
	{
		const string scheme = "file://";
		if (!uri.StartsWith(scheme, StringComparison.OrdinalIgnoreCase))
			return "";
		var rest = uri.AsSpan(scheme.Length);
		var slash = rest.IndexOf('/');
		if (slash < 0)
			return "";
		var host = Uri.UnescapeDataString(rest[..slash]);
		var path = Uri.UnescapeDataString(rest[slash..]);
		if (!OperatingSystem.IsWindows())
			return path;
		path = path.Replace('/', '\\');
		return host.Length > 0 && !host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ? $@"\\{host}{path}"
			: path is ['\\', _, ':', ..] ? path[1..]
			: path;
	}

	/// <summary>The URI of the file at <paramref name="path"/>, a full path.</summary>
	public static string FromPath(string path)
	{
		var parts = path.Replace('\\', OperatingSystem.IsWindows() ? '/' : '\\').Split('/');
		var escaped = string.Join('/', parts.Select(Uri.EscapeDataString));
		// '//host/share/x' is a share's, '/home/x' has its slash, and 'c:/x' needs one.
		return path.StartsWith(@"\\", StringComparison.Ordinal) && OperatingSystem.IsWindows() ? $"file:{escaped}"
			: escaped.StartsWith('/') ? $"file://{escaped}"
			: $"file:///{escaped}";
	}
}
