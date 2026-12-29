/// <summary>
/// The folder the command keeps things in for its user: the REPL's <c>history</c> and <c>settings</c>, the <c>grants</c> of scripts, the <c>footgun-mode</c>, and
/// what it knows of <c>packages</c>. It is <c>%LOCALAPPDATA%\.reqq</c> on Windows, and <c>$XDG_STATE_HOME/reqq</c> elsewhere (<c>~/.local/state</c> when it is not
/// set), which is a hidden place already.
/// </summary>
static class Store
{
	static readonly Lazy<string?> folder = new(Find);

	/// <summary>The path of <paramref name="name"/> in it. Null, for nothing kept, when there is no such folder (an account with no profile) or it cannot be made: never a folder relative to where reqq was started.</summary>
	public static string? PathOf(string name) => folder.Value is { } found ? Path.Combine(found, name) : null;

	static string? Find()
	{
		var root = OperatingSystem.IsWindows() ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
			// The XDG spec: a relative XDG_STATE_HOME is invalid and ignored, as an unset one is.
			: Environment.GetEnvironmentVariable("XDG_STATE_HOME") is { } state && Path.IsPathFullyQualified(state) ? state
			: Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) is { Length: > 0 } home ? Path.Combine(home, ".local", "state")
			: "";
		if (!Path.IsPathFullyQualified(root))
			return null;
		try
		{
			var found = OperatingSystem.IsWindows() ? Moved(Path.Combine(root, "Reqq"), Path.Combine(root, ".reqq")) : Path.Combine(root, "reqq");
			Directory.CreateDirectory(found);
			return found;
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
		{
			return null;
		}
	}

	/// <summary>
	/// <paramref name="now"/>, with what is in <paramref name="before"/>, where it was up to version 0.2.0: moved there, once. When it can't be, as another program has a file of it
	/// open, it is used where it is, and a later run tries again: a remembered grant or the history must not seem to be gone. Once there is a new folder an old one is left
	/// alone, being an older reqq's, which makes its own again.
	/// </summary>
	internal static string Moved(string before, string now)
	{
		if (Directory.Exists(now) || !Directory.Exists(before))
			return now;
		try
		{
			Directory.Move(before, now);
			// Empty, for a REPL that still runs with the old one: its history could not be saved without the folder, which would end it.
			Directory.CreateDirectory(before);
			return now;
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			// Another reqq that started at the same time may have been faster.
			return Directory.Exists(now) ? now : before;
		}
	}
}
