using System.Runtime.Versioning;
using System.Security;
using Microsoft.Win32;

/// <summary>
/// Remembered grants in the registry key <paramref name="path"/> of <paramref name="hive"/>: a value for each script, named
/// by its full path (a value's name takes any path, and ignores case as Windows' file names do), its lines a multi-string.
/// </summary>
[SupportedOSPlatform("windows")]
sealed class GrantRegistry(RegistryHive hive, string path) : RememberedGrants
{
	/// <inheritdoc/>
	public override IReadOnlyList<string> Of(string script)
	{
		try
		{
			using var root = Root();
			using var key = root.OpenSubKey(path);
			return key?.GetValue(script) as string[] ?? [];
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException or ArgumentException)
		{
			return [];
		}
	}

	/// <inheritdoc/>
	public override void Set(string script, IReadOnlyCollection<string> lines)
	{
		if (!CanHold(script))
			throw new IOException("no grant can be kept for this path");
		Change(root =>
		{
			using var key = root.CreateSubKey(path);
			key.SetValue(script, lines.ToArray(), RegistryValueKind.MultiString);
			return true;
		});
	}

	/// <inheritdoc/>
	public override bool Forget(string script) => Change(root =>
	{
		// Looked at first without asking to write, so a key that is not there is no error for anyone.
		using (var readable = root.OpenSubKey(path))
			if (readable?.GetValue(script) is null)
				return false;
		using var key = root.OpenSubKey(path, writable: true);
		key?.DeleteValue(script, throwOnMissingValue: false);
		return key is not null;
	});

	/// <summary>Runs <paramref name="change"/>, with what the registry throws in the words of <see cref="RememberedGrants"/>.</summary>
	bool Change(Func<RegistryKey, bool> change)
	{
		try
		{
			using var root = Root();
			return change(root);
		}
		catch (SecurityException e)
		{
			throw new UnauthorizedAccessException(e.Message, e);
		}
		// A path longer than a value's name may be, or lines longer than a value.
		catch (ArgumentException e)
		{
			throw new IOException(e.Message, e);
		}
	}

	/// <summary>The hive as 64-bit programs see it, whichever this is: one list, not one for each.</summary>
	RegistryKey Root() => RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
}
