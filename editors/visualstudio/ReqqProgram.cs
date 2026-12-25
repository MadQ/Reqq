using System;
using System.IO;

namespace Reqq.VisualStudio;

/// <summary>Where the <c>reqq</c> program is.</summary>
static class ReqqProgram
{
	/// <summary>The program at <paramref name="set"/>, the option's value, or when that is empty the one on the <c>PATH</c>; null, and why, when there is none.</summary>
	public static string? Find(string? set, out string? problem)
	{
		problem = null;
		set = set?.Trim().Trim('"') ?? "";
		if (set.Length > 0)
		{
			if (IsProgram(set))
				return set;
			problem = $"the option for its path is not the full path of a program: {set}";
			return null;
		}

		foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
			if (In(folder.Trim().Trim('"')) is { } found)
				return found;
		problem = "there is no reqq on the PATH.";
		return null;

		static string? In(string folder)
		{
			try
			{
				return folder.Length > 0 && Path.Combine(folder, "reqq.exe") is var path && IsProgram(path) ? path : null;
			}
			catch (ArgumentException)
			{
				return null; // characters no path has
			}
		}
	}

	/// <summary>Whether <paramref name="path"/> is a file's full path: a relative one would depend on the folder Visual Studio is in at the time.</summary>
	static bool IsProgram(string path)
	{
		try
		{
			// Path.IsPathRooted takes '\x' and 'c:x' too, which .NET Framework has no method to tell apart from full ones.
			return Path.IsPathRooted(path) && string.Equals(Path.GetFullPath(path), path.Replace('/', '\\'), StringComparison.OrdinalIgnoreCase) && File.Exists(path);
		}
		catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException)
		{
			return false;
		}
	}
}
