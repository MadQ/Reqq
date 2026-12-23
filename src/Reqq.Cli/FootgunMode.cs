using System.Runtime.Versioning;
using System.Security;
using Microsoft.Win32;

/// <summary>
/// Footgun mode (language design §12): a setting that runs every script as <c>--dangerously-grant-all</c> runs one. There are
/// two, the user's own and the machine's, each in a place of its own.
/// </summary>
/// <remarks>
/// The user's can be written by any program of theirs, which could do all that a script may do by it already. An elevated
/// run is where that would give it more, so such a run believes the machine's alone, which only an administrator can write.
/// </remarks>
abstract class FootgunMode
{
	/// <summary>Whether it is on. Off when it cannot be read: the sandbox is what a mistake gets.</summary>
	public abstract bool IsOn { get; }

	/// <summary>Turns it on or off.</summary>
	/// <exception cref="IOException">It cannot be written.</exception>
	/// <exception cref="UnauthorizedAccessException">It may not be written.</exception>
	public abstract void Set(bool on);

	/// <summary>
	/// The machine's: in the registry's <c>HKLM\Software\Reqq</c> on Windows, beside the answers of elevated runs, and
	/// <c>/etc/reqq/footgun-mode</c> elsewhere, which everyone can read, as root's answers under <c>/var</c> are not.
	/// </summary>
	public static FootgunMode Machine() => OperatingSystem.IsWindows()
		? new FootgunRegistry(RegistryHive.LocalMachine, @"Software\Reqq")
		: new FootgunFile("/etc/reqq/footgun-mode");
}

/// <summary>Footgun mode as the file <paramref name="file"/>: on while it is there.</summary>
sealed class FootgunFile(string file) : FootgunMode
{
	/// <inheritdoc/>
	public override bool IsOn => File.Exists(file);

	/// <inheritdoc/>
	public override void Set(bool on)
	{
		if (!on)
		{
			// Deleting a file that is not there is no error; one in a folder that is not there is.
			if (File.Exists(file))
				File.Delete(file);
			return;
		}

		var folder = Path.GetDirectoryName(file)!;
		var made = !Directory.Exists(folder);
		Directory.CreateDirectory(folder);
		File.WriteAllText(file, "While this file is here, reqq runs scripts with no sandbox. 'reqq --footgun-mode off' deletes it.\n");
		if (OperatingSystem.IsWindows())
			return;

		// For its owner to write and all to read. Set, not asked for as the two are made: a umask takes from what is asked for, and
		// with root's at 077 the machine's mode would be on for nobody but root. A folder that was there keeps its own.
		const UnixFileMode read = UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
		if (made)
			File.SetUnixFileMode(folder, read | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
		File.SetUnixFileMode(file, read | UnixFileMode.UserWrite);
	}
}

/// <summary>Footgun mode as the value <c>FootgunMode</c>, 1 when it is on, of the registry key <paramref name="path"/> of <paramref name="hive"/>.</summary>
[SupportedOSPlatform("windows")]
sealed class FootgunRegistry(RegistryHive hive, string path) : FootgunMode
{
	const string Name = "FootgunMode";

	/// <inheritdoc/>
	public override bool IsOn
	{
		get
		{
			try
			{
				using var root = Root();
				using var key = root.OpenSubKey(path);
				return key?.GetValue(Name) is 1;
			}
			catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException)
			{
				return false;
			}
		}
	}

	/// <inheritdoc/>
	public override void Set(bool on)
	{
		try
		{
			using var root = Root();
			if (on)
			{
				using var key = root.CreateSubKey(path);
				key.SetValue(Name, 1, RegistryValueKind.DWord);
			}
			else
			{
				using var key = root.OpenSubKey(path, writable: true);
				key?.DeleteValue(Name, throwOnMissingValue: false);
			}
		}
		catch (SecurityException e)
		{
			throw new UnauthorizedAccessException(e.Message, e);
		}
	}

	/// <summary>The hive as 64-bit programs see it, whichever this is: one setting, not one for each.</summary>
	RegistryKey Root() => RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
}
