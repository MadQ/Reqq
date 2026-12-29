namespace Reqq.Cli.Tests;

/// <summary>
/// The move of the command's folder on Windows from <c>Reqq</c> to <c>.reqq</c> (<see cref="Store.Moved"/>), tried on folders of the test's own: the real one is the user's. What is at
/// stake is what the user can't see go: the history, and the grants they answered "always" to.
/// </summary>
public class StoreTests
{
	/// <summary>
	/// What the old folder has is in the new one, folders in it too, and a second run changes nothing. The old one is left, empty: a REPL that was started before the move saves its
	/// history there, and ended with an exception, its variables lost, when the folder was gone.
	/// </summary>
	[Test]
	public async Task The_old_folder_becomes_the_new_one()
	{
		using var root = new Root();
		root.Write(root.Before, "history", "old");
		root.Write(Path.Combine(root.Before, "packages"), "a.json", "{}");

		await Assert.That(Store.Moved(root.Before, root.Now)).IsEqualTo(root.Now);
		await Assert.That(Store.Moved(root.Before, root.Now)).IsEqualTo(root.Now);
		await Assert.That(File.ReadAllText(Path.Combine(root.Now, "history"))).IsEqualTo("old");
		await Assert.That(File.Exists(Path.Combine(root.Now, "packages", "a.json"))).IsTrue();
		await Assert.That(Directory.EnumerateFileSystemEntries(root.Before)).IsEmpty();
	}

	/// <summary>With a new folder there, an old one is another version's, still in use: neither is touched, and nothing of the new one is written over.</summary>
	[Test]
	public async Task A_new_folder_is_never_written_over()
	{
		using var root = new Root();
		root.Write(root.Before, "history", "old");
		root.Write(root.Now, "history", "new");

		await Assert.That(Store.Moved(root.Before, root.Now)).IsEqualTo(root.Now);
		await Assert.That(File.ReadAllText(Path.Combine(root.Now, "history"))).IsEqualTo("new");
		await Assert.That(File.ReadAllText(Path.Combine(root.Before, "history"))).IsEqualTo("old");
	}

	/// <summary>
	/// A folder with an open file can't be moved on Windows. Then it goes on being used, rather than an empty new one, which would be taken for the real one from then on; the
	/// next run moves it. Elsewhere an open file stops no move, and there is none to make.
	/// </summary>
	[Test]
	public async Task A_folder_in_use_is_used_where_it_is()
	{
		if (!OperatingSystem.IsWindows())
			return;
		using var root = new Root();
		root.Write(root.Before, "history", "old");
		using (File.Open(Path.Combine(root.Before, "history"), FileMode.Open, FileAccess.Read, FileShare.Read))
		{
			await Assert.That(Store.Moved(root.Before, root.Now)).IsEqualTo(root.Before);
			await Assert.That(Directory.Exists(root.Now)).IsFalse();
		}

		await Assert.That(Store.Moved(root.Before, root.Now)).IsEqualTo(root.Now);
	}

	/// <summary>A temporary folder for one test, with the names of the two in it.</summary>
	sealed class Root : IDisposable
	{
		readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("reqq-store-");

		public string Before => Path.Combine(folder.FullName, "Reqq");
		public string Now => Path.Combine(folder.FullName, ".reqq");

		public void Write(string to, string name, string text)
		{
			Directory.CreateDirectory(to);
			File.WriteAllText(Path.Combine(to, name), text);
		}

		public void Dispose() => folder.Delete(recursive: true);
	}
}
