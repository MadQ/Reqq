using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

/// <summary>
/// Makes Windows run <c>.reqq</c> files with the <c>reqq</c> at <paramref name="command"/> (language design §12): by name
/// in a terminal, as <c>.cmd</c> files are, by a double-click, and from Explorer's menu. All of it is under
/// <paramref name="user"/>, the current user's hive, so it takes no administrator.
/// </summary>
/// <remarks>
/// <paramref name="user"/> is a parameter as the tests have a key of their own: the real one is how their user's machine runs.
/// Nothing here tells Windows of the change; <see cref="Announce"/> does.
/// </remarks>
[SupportedOSPlatform("windows")]
sealed class Registration(RegistryKey user, string command)
{
	const string Extension = ".reqq", ProgId = "Reqq.Script", Classes = @"Software\Classes\", PathExt = "PATHEXT", Replaced = "Replaced";

	/// <summary>Where Windows looks for an extension's previewer, by the interface it has to have, <c>IPreviewHandler</c>.</summary>
	const string Preview = $@"{Extension}\shellex\{{8895b1c6-b41f-4c1c-a562-0d564250836f}}";

	/// <summary>What <see cref="Register"/> set as the previewer, and the one that was there before: values of <see cref="ProgId"/>'s key.</summary>
	const string OurPreviewer = "Previewer", ReplacedPreviewer = "ReplacedPreviewer";

	/// <summary>An editor on this machine: what a menu calls it, and its program.</summary>
	public sealed record Editor(string Name, string Path);

	/// <summary>
	/// What shows a file's text in Explorer's preview pane: what to call it, and its COM class. <paramref name="Library"/> is
	/// the file the class is in when it is ours, which is registered with it; null for a class that is registered already.
	/// </summary>
	public sealed record Previewer(string Name, string Class, string? Library = null);

	/// <summary>The class of our own previewer: <c>Library.Class</c> in Reqq.Preview.</summary>
	const string OwnClass = "{D3F5B0A4-6C1E-4F57-9B8A-52E07C9A1D36}", OwnClassKey = $@"CLSID\{OwnClass}";

	/// <summary>Registers, or registers anew: the last <c>reqq</c> to do so is the one that runs scripts.</summary>
	/// <exception cref="IOException">The registry cannot be written.</exception>
	/// <exception cref="UnauthorizedAccessException">It may not be written.</exception>
	public void Register(Editor editor, Previewer previewer)
	{
		Set(ProgId, null, "Reqq script");
		Set($@"{ProgId}\DefaultIcon", null, $"\"{command}\",0");
		// The name in 'Open with', which would be the program's file otherwise.
		Set($@"{ProgId}\shell\open", "FriendlyAppName", "Reqq");
		Set($@"{ProgId}\shell\open", "MUIVerb", "Run");
		// A terminal runs this one too, by the script's name; --pause waits only where the window is the script's own.
		// %* has no quotes: it is the rest of the line as it was typed.
		Set($@"{ProgId}\shell\open\command", null, $"\"{command}\" --pause \"%1\" %*");
		// Windows' own verb: it has the name, in the user's language, and asks for the administrator's consent.
		Set($@"{ProgId}\shell\runas", "HasLUAShield", "");
		Set($@"{ProgId}\shell\runas\command", null, $"\"{command}\" --pause \"%1\" %*");
		Set($@"{ProgId}\shell\edit", "MUIVerb", $"Edit with {editor.Name}");
		Set($@"{ProgId}\shell\edit\command", null, $"\"{editor.Path}\" \"%1\"");
		// Another program's files until now: Unregister gives them back.
		Remember(Extension, ProgId, Replaced);
		Set(Extension, null, ProgId);
		// What 'Open with' offers, for a user who chose another program and changes their mind.
		Set($@"{Extension}\OpenWithProgids", ProgId, "");

		// On the extension, not on our type, so that it holds when the user chose another program to open the files.
		string? ours;
		using (var type = user.OpenSubKey(Classes + ProgId))
			ours = type?.GetValue(OurPreviewer) as string;
		Remember(Preview, ours, ReplacedPreviewer);
		Set(ProgId, OurPreviewer, previewer.Class);
		Set(Preview, null, previewer.Class);
		// Gone when this reqq has none, as an older one's may be: nothing would use it.
		user.DeleteSubKeyTree(Classes + OwnClassKey, throwOnMissingSubKey: false);
		if (previewer.Library is { } library)
		{
			Set(OwnClassKey, null, "Reqq script previewer");
			// Windows' process for previewers, so that Explorer does not load ours into its own.
			Set(OwnClassKey, "AppID", "{6d2b5079-2f0b-48dd-ab7f-97cec514d30b}");
			Set($@"{OwnClassKey}\InprocServer32", null, library);
			Set($@"{OwnClassKey}\InprocServer32", "ThreadingModel", "Apartment");
		}

		using var environment = user.CreateSubKey("Environment");
		var (value, kind) = PathExtOf(environment);
		if (Extended(value) is { } extended)
			environment.SetValue(PathExt, extended, kind);

		// Keeps what key says now under a name of our type's, for Unregister to give back. When it says ours, we are registered
		// already, and what was kept then stands; when it says nothing, what was kept is gone since, and is not to come back.
		void Remember(string key, string? ours, string name)
		{
			string? now;
			using (var opened = user.OpenSubKey(Classes + key))
				now = opened?.GetValue(null) as string;
			if (string.IsNullOrEmpty(now))
			{
				using var type = user.OpenSubKey(Classes + ProgId, writable: true);
				type?.DeleteValue(name, throwOnMissingValue: false);
			}
			else if (now != ours)
				Set(ProgId, name, now);
		}

		void Set(string key, string? name, string text)
		{
			using var opened = user.CreateSubKey(Classes + key);
			opened.SetValue(name, text);
		}
	}

	/// <summary>Takes back what <see cref="Register"/> did, whichever <c>reqq</c> did it, and says whether there was anything.</summary>
	/// <exception cref="IOException">The registry cannot be written.</exception>
	/// <exception cref="UnauthorizedAccessException">It may not be written.</exception>
	public bool Unregister()
	{
		bool found;
		string? replaced, previewer, replacedPreviewer;
		using (var type = user.OpenSubKey(Classes + ProgId))
		{
			found = type is not null;
			replaced = type?.GetValue(Replaced) as string;
			previewer = type?.GetValue(OurPreviewer) as string;
			replacedPreviewer = type?.GetValue(ReplacedPreviewer) as string;
		}

		using (var extension = user.OpenSubKey(Classes + Extension, writable: true))
		{
			// Another program's, if one took the extension since.
			if (extension?.GetValue(null) is ProgId)
			{
				if (replaced is null)
					extension.DeleteValue("");
				else
					extension.SetValue("", replaced);
				found = true;
			}

			using (var with = extension?.OpenSubKey("OpenWithProgids", writable: true))
				with?.DeleteValue(ProgId, throwOnMissingValue: false);
			DeleteEmpty(extension, "OpenWithProgids");
		}

		using (var preview = user.OpenSubKey(Classes + Preview, writable: true))
			if (previewer is not null && preview?.GetValue(null) as string == previewer)
			{
				if (replacedPreviewer is null)
					preview!.DeleteValue("");
				else
					preview!.SetValue("", replacedPreviewer);
			}

		using (var shellex = user.OpenSubKey($@"{Classes}{Extension}\shellex", writable: true))
			DeleteEmpty(shellex, Preview[(Preview.LastIndexOf('\\') + 1)..]);
		using (var extension = user.OpenSubKey(Classes + Extension, writable: true))
			DeleteEmpty(extension, "shellex");

		using (var classes = user.OpenSubKey(Classes.TrimEnd('\\'), writable: true))
			DeleteEmpty(classes, Extension);
		user.DeleteSubKeyTree(Classes + OwnClassKey, throwOnMissingSubKey: false);
		// "CLSID" is every program's: it goes only when it is empty, as it is when ours was the first.
		using (var classes = user.OpenSubKey(Classes.TrimEnd('\\'), writable: true))
			DeleteEmpty(classes, "CLSID");
		// After all that it says to give back, so that an error on the way leaves it for another try.
		user.DeleteSubKeyTree(Classes + ProgId, throwOnMissingSubKey: false);

		using var environment = user.OpenSubKey("Environment", writable: true);
		if (environment is not null && PathExtOf(environment) is var (value, kind) && value is not null && Reduced(value) is var reduced && reduced != value)
		{
			if (reduced is null)
				environment.DeleteValue(PathExt);
			else
				environment.SetValue(PathExt, reduced, kind);
			found = true;
		}

		return found;

		static void DeleteEmpty(RegistryKey? parent, string name)
		{
			bool empty;
			using (var key = parent?.OpenSubKey(name))
				empty = key is { SubKeyCount: 0, ValueCount: 0 };
			if (empty)
				parent!.DeleteSubKey(name);
		}
	}

	/// <summary>
	/// The user's <c>PATHEXT</c>, <paramref name="value"/>, with <c>.REQQ</c>; null when it has it. A user's value takes the
	/// place of the machine's, so where there is none the new one starts with <c>%PATHEXT%</c>, which is the machine's as it
	/// is at each logon, and not a copy of the list as it is today.
	/// </summary>
	public static string? Extended(string? value) =>
		string.IsNullOrWhiteSpace(value) ? "%PATHEXT%;.REQQ"
		: Has(value) ? null
		: value.TrimEnd(';') + ";.REQQ";

	/// <summary>The user's <c>PATHEXT</c>, <paramref name="value"/>, without <c>.REQQ</c>; null when nothing of the user's own is left.</summary>
	public static string? Reduced(string value)
	{
		if (!Has(value))
			return value;
		var rest = string.Join(';', value.Split(';').Where(extension => !IsOurs(extension)));
		return rest.Trim(';', ' ') is "" || rest.Equals("%PATHEXT%", StringComparison.OrdinalIgnoreCase) ? null : rest;
	}

	static bool Has(string value) => value.Split(';').Any(IsOurs);

	static bool IsOurs(string extension) => extension.Trim().Equals(Extension, StringComparison.OrdinalIgnoreCase);

	/// <summary>The user's <c>PATHEXT</c> as it is written, <c>%…%</c> and all, and its kind; one that expands when it is empty or not there, as the new one names the machine's.</summary>
	static (string? Value, RegistryValueKind Kind) PathExtOf(RegistryKey environment) =>
		environment.GetValue(PathExt, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string value && !string.IsNullOrWhiteSpace(value)
			? (value, environment.GetValueKind(PathExt))
			: (null, RegistryValueKind.ExpandString);

	/// <summary>The editors found on this machine, a code editor first; Notepad, the last, is always there.</summary>
	public static IReadOnlyList<Editor> Editors()
	{
		(string Name, string Program)[] known =
		[
			("Visual Studio Code", "Code.exe"), ("Visual Studio Code Insiders", "Code - Insiders.exe"), ("Cursor", "Cursor.exe"),
			("Notepad++", "notepad++.exe"), ("Sublime Text", "sublime_text.exe"), ("Visual Studio", "devenv.exe"),
		];
		return
		[
			.. known.Select(editor => (editor.Name, Path: Find(editor.Program))).Where(editor => editor.Path is not null).Select(editor => new Editor(editor.Name, editor.Path!)),
			new Editor("Notepad", Path.Combine(Environment.SystemDirectory, "notepad.exe")),
		];

		// Where installers say what their program is: for Win+R, and for 'Open with'.
		static string? Find(string program)
		{
			foreach (var hive in (RegistryKey[])[Registry.CurrentUser, Registry.LocalMachine])
				foreach (var key in (string[])[$@"Software\Microsoft\Windows\CurrentVersion\App Paths\{program}", $@"{Classes}Applications\{program}\shell\open\command"])
				{
					using var opened = hive.OpenSubKey(key);
					if (opened?.GetValue(null) is not string text)
						continue;
					// A path, in quotes or not, with or without arguments after it.
					var end = text.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
					var path = end < 0 ? "" : text[..(end + 4)].TrimStart('"', ' ');
					if (Path.IsPathFullyQualified(path) && File.Exists(path))
						return path;
				}

			return null;
		}
	}

	/// <summary>
	/// Our own previewer, which colors the text, when its library is in <paramref name="folder"/>, where reqq's own are, and
	/// made for this Windows' processor. Otherwise PowerToys' of source code, when it is installed and turned on, which is when it registers
	/// itself, and Windows' own of plain text without it. PowerToys shows an extension it does not know as plain text too.
	/// </summary>
	public static Previewer FindPreviewer(string folder)
	{
		var own = Path.Combine(folder, "reqq-preview.dll");
		if (RuntimeInformation.OSArchitecture == Architecture.X64 && File.Exists(own))
			return new("reqq's own previewer, in color", OwnClass, own);

		const string PowerToys = "{D8034CFA-F34B-41FE-AD45-62FCBB52A6DA}";
		foreach (var hive in (RegistryKey[])[Registry.CurrentUser, Registry.LocalMachine])
		{
			using var server = hive.OpenSubKey($@"{Classes}CLSID\{PowerToys}\InprocServer32");
			if (server?.GetValue(null) is string library && File.Exists(library.Trim('"')))
				return new("PowerToys", PowerToys);
		}

		return new("Windows' text previewer", "{1531d583-8375-4d3f-b5fb-d23bbd169f22}");
	}

	/// <summary>
	/// The program that opens <c>.reqq</c> files in place of <c>reqq</c>, as the user chose it in 'Open with'; null when
	/// it is <c>reqq</c>. Windows keeps that choice above every registration, and signs it, so only the user can change it.
	/// </summary>
	public static string? ChosenInstead() =>
		Query(AssocProgId) is null or ProgId ? null : Query(AssocFriendlyAppName) ?? "another program";

	static string? Query(int what)
	{
		var text = new char[1024];
		var length = text.Length;
		return AssocQueryStringW(0, what, Extension, null, text, ref length) == 0 && length > 1 ? new string(text, 0, length - 1) : null;
	}

	/// <summary>Tells Explorer of the change, so that the terminals it opens from now on have the new <c>PATHEXT</c>, and its icons and menus follow.</summary>
	public static void Announce()
	{
		// To every window, waiting at most a second for one that hangs.
		SendMessageTimeoutW(0xFFFF, SettingChange, 0, "Environment", AbortIfHung, 1000, out _);
		SHChangeNotify(AssociationsChanged, 0, 0, 0);
	}

	const int AssocFriendlyAppName = 4, AssocProgId = 20, AssociationsChanged = 0x08000000;
	const uint SettingChange = 0x001A, AbortIfHung = 2;

	[DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
	static extern int AssocQueryStringW(int flags, int what, string association, string? extra, [Out] char[] text, ref int length);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
	static extern nint SendMessageTimeoutW(nint window, uint message, nint wParam, string lParam, uint flags, uint timeout, out nint result);

	[DllImport("shell32.dll", ExactSpelling = true)]
	static extern void SHChangeNotify(int change, uint flags, nint item1, nint item2);

	/// <summary>
	/// Whether this process has a window of its own that somebody can see: a double-click opened it, and it closes when the
	/// process ends. Not when another process shares the console, as a terminal's shell does; nor in a session with no
	/// desktop, as a scheduled task's may be, or when it was started hidden, where nobody could press a key.
	/// </summary>
	/// <remarks>Asked of how the process was started, not of the window: in Windows Terminal, the console's own is always hidden.</remarks>
	public static bool OwnsWindow()
	{
		if (!Environment.UserInteractive || GetConsoleProcessList(new uint[2], 2) != 1)
			return false;
		GetStartupInfoW(out var start);
		return (start.Flags & UseShowWindow) == 0 || start.ShowWindow != Hidden;
	}

	const int UseShowWindow = 1, Hidden = 0;

	[StructLayout(LayoutKind.Sequential)]
	struct StartupInfo
	{
		public int Size;
		public nint Reserved, Desktop, Title;
		public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
		public short ShowWindow, Reserved2Size;
		public nint Reserved2, Input, Output, Error;
	}

	[DllImport("kernel32.dll", ExactSpelling = true)]
	static extern void GetStartupInfoW(out StartupInfo info);

	[DllImport("kernel32.dll", ExactSpelling = true)]
	static extern uint GetConsoleProcessList([Out] uint[] processes, uint count);
}
