using System.Text;

/// <summary>
/// The grants the user gave scripts with "always" (<see cref="GrantPrompt"/>), each for a script's full path: a grant as
/// <c>--allow</c> takes it, or <see cref="Shell"/>. An elevated run's also holds a line for each file the answer was given
/// for (<see cref="ApprovedFiles"/>).
/// </summary>
/// <remarks>
/// There are two of these, and neither knows of the other's answers (language design §12): the user's, a file of their own
/// that any program of theirs can write, so an elevated run must not believe it; and the administrators', kept where only
/// they can write.
/// </remarks>
abstract class RememberedGrants
{
	/// <summary>The grant of running programs. A blank and no comma: no type or namespace has such a name.</summary>
	public const string Shell = "address shell";

	/// <summary>How paths compare: as the platform's file systems usually do. Where that is wrong, a script is asked about again, or a file of the same name in other case shares its grants.</summary>
	public static readonly StringComparer PathComparer = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

	/// <summary>
	/// Whether <paramref name="script"/>, a full path, can be a line's, and names the same script each time. Not one with the
	/// characters that end its part, which a name may hold outside Windows; nor one that is no valid UTF-16, as a name may be
	/// on Windows, which UTF-8 cannot write; nor a device or an open file by its number (<c>/dev/fd/63</c>, which is what
	/// bash passes for <c>&lt;(curl …)</c>), as the next script by that name is another.
	/// </summary>
	public static bool CanHold(string script) =>
		script.AsSpan().IndexOfAny("\t\r\n") < 0
		&& !script.EnumerateRunes().Contains(Rune.ReplacementChar)
		&& !script.StartsWith("/dev/", StringComparison.Ordinal) && !script.StartsWith("/proc/", StringComparison.Ordinal)
		&& !script.StartsWith(@"\\.\", StringComparison.Ordinal);

	/// <summary>
	/// The administrators' answers, for an elevated run: in the registry's <c>HKLM\Software\Reqq</c> on Windows, and in a
	/// file under <c>/var</c> elsewhere, in a folder that only root can write to or make.
	/// </summary>
	/// <remarks>
	/// Not <c>%ProgramData%</c>: every user may make a folder there, and one made first is its maker's. On macOS not
	/// <c>/Library/Application Support</c> either, which the group of administrators can write to without being elevated.
	/// </remarks>
	public static RememberedGrants Elevated() => OperatingSystem.IsWindows()
		? new GrantRegistry(Microsoft.Win32.RegistryHive.LocalMachine, @"Software\Reqq\Grants")
		: new GrantFile(OperatingSystem.IsMacOS() ? "/var/db/reqq/grants" : "/var/lib/reqq/grants");

	/// <summary>What is remembered for the script at the full path <paramref name="script"/>; nothing when it cannot be read, as asking again does no harm.</summary>
	public abstract IReadOnlyList<string> Of(string script);

	/// <summary>Remembers <paramref name="lines"/> for the script at the full path <paramref name="script"/>, in place of what was.</summary>
	/// <exception cref="IOException">It cannot be written, or <see cref="CanHold"/> says no.</exception>
	/// <exception cref="UnauthorizedAccessException">It may not be written.</exception>
	public abstract void Set(string script, IReadOnlyCollection<string> lines);

	/// <summary>Removes what is remembered for the script at the full path <paramref name="script"/>, and says whether anything was.</summary>
	/// <exception cref="IOException">It cannot be written.</exception>
	/// <exception cref="UnauthorizedAccessException">It may not be written.</exception>
	public abstract bool Forget(string script);
}
