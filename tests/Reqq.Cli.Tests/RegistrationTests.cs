using System.Runtime.Versioning;
using Microsoft.Win32;

/// <summary>
/// What <c>--register</c> writes to the registry, and that <c>--unregister</c> takes it all back. Every test has a key of its
/// own under the current user, which stands for the user's hive and is deleted at its end: the real <c>PATHEXT</c> and
/// file types are how the machine of whoever runs the tests works, and are never touched. That Windows then runs a
/// script by its name, with its arguments, pipes and exit code, is for a check by hand, as it needs the real ones.
/// </summary>
public class RegistrationTests
{
	const string Command = @"C:\Program Files\Reqq\reqq.exe";

	/// <summary>A previewer; its class is made up, as nothing loads it.</summary>
	[SupportedOSPlatform("windows")]
	static readonly Registration.Previewer Text = new("Text", "{11111111-0000-0000-0000-000000000000}");

	const string Preview = @"Software\Classes\.reqq\shellex\{8895b1c6-b41f-4c1c-a562-0d564250836f}";

	/// <summary>
	/// The user's <c>PATHEXT</c> with <c>.REQQ</c>, and without it again. A user's value takes the place of the machine's, so
	/// getting this wrong would stop <c>.exe</c> or <c>.cmd</c> from being found by name in every new terminal.
	/// </summary>
	/// <remarks>
	/// Without a value of the user's, the new one must name the machine's (<c>%PATHEXT%</c>) rather than replace it, and
	/// taking it back leaves none (null). One the user has stays as it is around ours, an ending semicolon aside; one
	/// that has <c>.reqq</c> already, in any case, is left alone (null for no change). <c>.REQQX</c> is not ours.
	/// </remarks>
	[Test]
	[Arguments(null, "%PATHEXT%;.REQQ", null)]
	[Arguments("", "%PATHEXT%;.REQQ", null)]
	[Arguments(".COM;.EXE;.RB", ".COM;.EXE;.RB;.REQQ", ".COM;.EXE;.RB")]
	[Arguments(".COM;.EXE;", ".COM;.EXE;.REQQ", ".COM;.EXE")]
	[Arguments(".COM;.reqq;.EXE", null, ".COM;.EXE")]
	[Arguments(".EXE;.REQQX", ".EXE;.REQQX;.REQQ", ".EXE;.REQQX")]
	public async Task Path_extensions_keep_what_the_user_had(string? before, string? registered, string? unregistered)
	{
		if (!OperatingSystem.IsWindows())
			return;
		await Assert.That(Registration.Extended(before)).IsEqualTo(registered);
		await Assert.That(Registration.Reduced(registered ?? before!)).IsEqualTo(unregistered);
	}

	/// <summary>
	/// Registering twice, from two places, and unregistering once leaves the registry as it was: no key, and no
	/// <c>PATHEXT</c> of the user's. In between, the second place is the one that runs scripts, and its path, which has a
	/// blank, is in quotes, as is the script's: Windows would run <c>C:\Program.exe</c> otherwise.
	/// </summary>
	/// <remarks>
	/// The whole tree is compared, by the names of its keys and values, so a key that a later version writes and forgets to
	/// delete fails this. <c>PATHEXT</c> must be of the kind that expands, or <c>%PATHEXT%</c> would be taken as an extension.
	/// </remarks>
	[Test]
	public async Task Unregistering_leaves_nothing()
	{
		if (!OperatingSystem.IsWindows())
			return;
		using var user = new TemporaryKey();
		user.Key.CreateSubKey(@"Software\Classes").Dispose();
		user.Key.CreateSubKey("Environment").Dispose();
		var before = Tree(user.Key);

		new Registration(user.Key, @"C:\old\reqq.exe").Register(new("Notepad", @"C:\notepad.exe"), Text);
		var registration = new Registration(user.Key, Command);
		registration.Register(new("Code & Co", @"C:\My Editor\code.exe"), Text);

		await Assert.That(Value(@"Software\Classes\.reqq", "")).IsEqualTo("Reqq.Script");
		await Assert.That(Value(@"Software\Classes\Reqq.Script\shell\open\command", "")).IsEqualTo($"\"{Command}\" --pause \"%1\" %*");
		await Assert.That(Value(@"Software\Classes\Reqq.Script\shell\runas\command", "")).IsEqualTo($"\"{Command}\" --pause \"%1\" %*");
		await Assert.That(Value(@"Software\Classes\Reqq.Script\shell\edit\command", "")).IsEqualTo("\"C:\\My Editor\\code.exe\" \"%1\"");
		await Assert.That(Value(Preview, "")).IsEqualTo(Text.Class);
		await Assert.That(Value("Environment", "PATHEXT")).IsEqualTo("%PATHEXT%;.REQQ");
		using (var environment = user.Key.OpenSubKey("Environment")!)
			await Assert.That(environment.GetValueKind("PATHEXT")).IsEqualTo(RegistryValueKind.ExpandString);

		await Assert.That(registration.Unregister()).IsTrue();
		await Assert.That(Tree(user.Key)).IsEquivalentTo(before);
		await Assert.That(registration.Unregister()).IsFalse();

		object? Value(string key, string name)
		{
			if (!OperatingSystem.IsWindows())
				return null;
			using var opened = user.Key.OpenSubKey(key);
			return opened?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
		}
	}

	/// <summary>
	/// Unregistering leaves what others wrote: the extension, when another program took it since, that program's entry in
	/// "Open with", and a <c>PATHEXT</c> of the user's own, which keeps its kind too.
	/// </summary>
	/// <remarks>The other program is registered after ours, as an editor installed later would be, so ours must look at who has the extension now.</remarks>
	[Test]
	public async Task Unregistering_leaves_what_others_wrote()
	{
		if (!OperatingSystem.IsWindows())
			return;
		using var user = new TemporaryKey();
		using var environment = user.Key.CreateSubKey("Environment");
		environment.SetValue("PATHEXT", ".EXE;.RB", RegistryValueKind.String);
		var registration = new Registration(user.Key, Command);
		registration.Register(new("Notepad", @"C:\notepad.exe"), Text);
		using var extension = user.Key.CreateSubKey(@"Software\Classes\.reqq");
		extension.SetValue("", "Other.Editor");
		using var with = extension.CreateSubKey("OpenWithProgids");
		with.SetValue("Other.Editor", "");

		await Assert.That(registration.Unregister()).IsTrue();

		await Assert.That(extension.GetValue("")).IsEqualTo("Other.Editor");
		await Assert.That(with.GetValueNames()).IsEquivalentTo(["Other.Editor"]);
		await Assert.That(environment.GetValue("PATHEXT")).IsEqualTo(".EXE;.RB");
		await Assert.That(environment.GetValueKind("PATHEXT")).IsEqualTo(RegistryValueKind.String);
	}

	/// <summary>
	/// A <c>PATHEXT</c> of the user's that is there and empty, of the kind that does not expand, becomes one that does:
	/// <c>%PATHEXT%</c> would otherwise be taken as it is written, and no program found by its name in a new terminal.
	/// </summary>
	[Test]
	public async Task An_empty_path_extension_value_expands_after_registering()
	{
		if (!OperatingSystem.IsWindows())
			return;
		using var user = new TemporaryKey();
		using var environment = user.Key.CreateSubKey("Environment");
		environment.SetValue("PATHEXT", " ", RegistryValueKind.String);

		new Registration(user.Key, Command).Register(new("Notepad", @"C:\notepad.exe"), Text);

		await Assert.That(environment.GetValueKind("PATHEXT")).IsEqualTo(RegistryValueKind.ExpandString);
		await Assert.That(environment.GetValue("PATHEXT", null, RegistryValueOptions.DoNotExpandEnvironmentNames)).IsEqualTo("%PATHEXT%;.REQQ");
	}

	/// <summary>
	/// A program that had <c>.reqq</c> files before has them again after unregistering, also when <c>reqq</c> was registered
	/// twice: the second time, the extension is ours already, and must not be taken for the program that was there first.
	/// </summary>
	[Test]
	public async Task Unregistering_gives_the_extension_back()
	{
		if (!OperatingSystem.IsWindows())
			return;
		using var user = new TemporaryKey();
		using var extension = user.Key.CreateSubKey(@"Software\Classes\.reqq");
		extension.SetValue("", "Other.Editor");
		var registration = new Registration(user.Key, Command);

		registration.Register(new("Notepad", @"C:\notepad.exe"), Text);
		registration.Register(new("Notepad", @"C:\notepad.exe"), Text);
		await Assert.That(extension.GetValue("")).IsEqualTo("Reqq.Script");
		registration.Unregister();

		await Assert.That(extension.GetValue("")).IsEqualTo("Other.Editor");
	}

	/// <summary>
	/// The previewer that was there before comes back after unregistering, though <c>reqq</c> was registered twice, with
	/// another previewer the second time, as after PowerToys is installed. One that somebody set after us stays.
	/// </summary>
	/// <remarks>The second registration must take the first one's previewer for its own, not for one to give back.</remarks>
	[Test]
	[Arguments(null, "{before}")]
	[Arguments("{after}", "{after}")]
	public async Task Unregistering_gives_the_previewer_back(string? setAfterwards, string expected)
	{
		if (!OperatingSystem.IsWindows())
			return;
		using var user = new TemporaryKey();
		using var preview = user.Key.CreateSubKey(Preview);
		preview.SetValue("", "{before}");
		var registration = new Registration(user.Key, Command);

		registration.Register(new("Notepad", @"C:\notepad.exe"), Text);
		registration.Register(new("Notepad", @"C:\notepad.exe"), new("PowerToys", "{22222222-0000-0000-0000-000000000000}"));
		await Assert.That(preview.GetValue("")).IsEqualTo("{22222222-0000-0000-0000-000000000000}");
		if (setAfterwards is not null)
			preview.SetValue("", setAfterwards);
		registration.Unregister();

		await Assert.That(preview.GetValue("")).IsEqualTo(expected);
	}

	/// <summary>
	/// Our own previewer is found among the libraries of the <c>reqq</c> that registers, and registered with the extension: its library, and
	/// the process of Windows' it runs in. Registering again from a place without it takes the class away, and unregistering
	/// leaves nothing of it, but leaves the class another program registered.
	/// </summary>
	/// <remarks>
	/// The library is an empty file in a folder of the test's own, as registering does not load it. Without the
	/// <c>AppID</c> Explorer cannot start it at all; that Windows then shows a script is a check by hand.
	/// </remarks>
	[Test]
	public async Task The_own_previewer_is_registered_and_taken_away()
	{
		if (!OperatingSystem.IsWindows() || System.Runtime.InteropServices.RuntimeInformation.OSArchitecture != System.Runtime.InteropServices.Architecture.X64)
			return;
		const string Classes = @"Software\Classes\CLSID";
		using var user = new TemporaryKey();
		var folder = Directory.CreateTempSubdirectory("reqq-previewer").FullName;
		try
		{
			var command = Path.Combine(folder, "reqq.exe");
			await Assert.That(Registration.FindPreviewer(folder).Library).IsNull().Because("it is not there yet");
			var library = Path.Combine(folder, "reqq-preview.dll");
			File.WriteAllText(library, "");
			var own = Registration.FindPreviewer(folder);
			await Assert.That(own.Library).IsEqualTo(library);

			var registration = new Registration(user.Key, command);
			registration.Register(new("Notepad", @"C:\notepad.exe"), own);
			using (var preview = user.Key.OpenSubKey(Preview)!)
				await Assert.That(preview.GetValue("")).IsEqualTo(own.Class);
			using (var type = user.Key.OpenSubKey($@"{Classes}\{own.Class}")!)
				await Assert.That(type.GetValue("AppID")).IsEqualTo("{6d2b5079-2f0b-48dd-ab7f-97cec514d30b}");
			using (var server = user.Key.OpenSubKey($@"{Classes}\{own.Class}\InprocServer32")!)
				await Assert.That(server.GetValue("")).IsEqualTo(library);

			registration.Register(new("Notepad", @"C:\notepad.exe"), Text);
			using (var type = user.Key.OpenSubKey($@"{Classes}\{own.Class}"))
				await Assert.That(type).IsNull();

			registration.Register(new("Notepad", @"C:\notepad.exe"), own);
			user.Key.CreateSubKey($@"{Classes}\{{other}}").Dispose();
			registration.Unregister();
			using (var classes = user.Key.OpenSubKey(Classes)!)
				await Assert.That(classes.GetSubKeyNames()).IsEquivalentTo(["{other}"]);
		}
		finally
		{
			Directory.Delete(folder, recursive: true);
		}
	}

	/// <summary>
	/// A program and a previewer that were there at the first registration, and are gone at the second, do not come back
	/// after unregistering: somebody removed them, as an uninstaller does.
	/// </summary>
	[Test]
	public async Task Unregistering_does_not_bring_back_what_was_removed()
	{
		if (!OperatingSystem.IsWindows())
			return;
		using var user = new TemporaryKey();
		user.Key.CreateSubKey(@"Software\Classes").Dispose();
		user.Key.CreateSubKey("Environment").Dispose();
		var before = Tree(user.Key);
		var registration = new Registration(user.Key, Command);
		using (var extension = user.Key.CreateSubKey(@"Software\Classes\.reqq"))
			extension.SetValue("", "Other.Editor");
		using (var preview = user.Key.CreateSubKey(Preview))
			preview.SetValue("", "{before}");
		registration.Register(new("Notepad", @"C:\notepad.exe"), Text);

		user.Key.DeleteSubKeyTree(@"Software\Classes\.reqq");
		registration.Register(new("Notepad", @"C:\notepad.exe"), Text);
		registration.Unregister();

		await Assert.That(Tree(user.Key)).IsEquivalentTo(before);
	}

	/// <summary>The path of every key and value under <paramref name="key"/>.</summary>
	[SupportedOSPlatform("windows")]
	static List<string> Tree(RegistryKey key, string path = "")
	{
		List<string> names = [.. key.GetValueNames().Select(name => $"{path}[{name}]")];
		foreach (var name in key.GetSubKeyNames())
		{
			names.Add($@"{path}\{name}");
			using var child = key.OpenSubKey(name)!;
			names.AddRange(Tree(child, $@"{path}\{name}"));
		}

		return names;
	}

	/// <summary>A key that stands for a user's hive, deleted with all that is in it at the test's end.</summary>
	[SupportedOSPlatform("windows")]
	sealed class TemporaryKey : IDisposable
	{
		readonly string name = $@"Software\Reqq.Tests.{Guid.NewGuid():N}";

		public TemporaryKey() => Key = Registry.CurrentUser.CreateSubKey(name);

		public RegistryKey Key { get; }

		public void Dispose()
		{
			Key.Dispose();
			Registry.CurrentUser.DeleteSubKeyTree(name, throwOnMissingSubKey: false);
		}
	}
}
