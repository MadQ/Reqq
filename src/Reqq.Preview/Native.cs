using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace Reqq.Preview;

/// <summary>The functions of Windows the preview needs.</summary>
[SupportedOSPlatform("windows")]
static unsafe partial class Native
{
	/// <summary>A child that scrolls both ways, of many lines that don't wrap, read only, and keeps its selection visible; hidden until it is filled.</summary>
	public const uint EditStyle = 0x4000_0000 | 0x0030_0000 | 0x0004 | 0x0040 | 0x0080 | 0x0800 | 0x0100;

	/// <summary>Messages of the rich text control: <c>EM_SETBKGNDCOLOR</c> and <c>EM_SETMARGINS</c>.</summary>
	public const uint SetBackground = 0x0443, SetMargins = 0x00D3;

	const uint SetTextEx = 0x0461, LimitText = 0x0435;

	/// <summary>Gives the control its text; RTF is told from plain text by how it starts.</summary>
	public static void SetRtf(nint control, string rtf)
	{
		// Its limit is 32,767 characters otherwise.
		SendMessage(control, LimitText, 0, int.MaxValue);
		var bytes = new byte[Encoding.ASCII.GetByteCount(rtf) + 1];
		Encoding.ASCII.GetBytes(rtf, bytes);
		// SETTEXTEX: default flags, the ANSI code page.
		var how = stackalloc uint[2];
		how[0] = 0;
		how[1] = 0;
		fixed (byte* text = bytes)
			SendMessage(control, SetTextEx, (nint)how, (nint)text);
	}

	/// <summary>A contrast theme's own colors, or else what Windows' setting for apps says, light when it says nothing.</summary>
	public static Scheme CurrentScheme()
	{
		var contrast = new HighContrast { Size = (uint)sizeof(HighContrast) };
		if (SystemParametersInfo(0x0042, contrast.Size, &contrast, 0) != 0 && (contrast.Flags & 1) != 0)
			return Scheme.System;
		uint light = 1, size = 4;
		const uint Dword = 0x10;
		return RegGetValue(unchecked((nint)(int)0x8000_0001), @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", Dword, null, &light, &size) == 0 && light == 0
			? Scheme.Dark
			: Scheme.Light;
	}

	[StructLayout(LayoutKind.Sequential)]
	struct HighContrast
	{
		public uint Size, Flags;
		public nint DefaultScheme;
	}

	[LibraryImport("user32", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
	public static partial nint CreateWindow(uint extended, string name, string? text, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);

	[LibraryImport("user32", EntryPoint = "SendMessageW")]
	public static partial nint SendMessage(nint window, uint message, nint first, nint second);

	[LibraryImport("user32")]
	public static partial int MoveWindow(nint window, int x, int y, int width, int height, int repaint);

	[LibraryImport("user32")]
	public static partial int ShowWindow(nint window, int how);

	[LibraryImport("user32")]
	public static partial nint SetParent(nint window, nint parent);

	[LibraryImport("user32")]
	public static partial int DestroyWindow(nint window);

	[LibraryImport("user32")]
	public static partial nint SetFocus(nint window);

	[LibraryImport("user32")]
	public static partial nint GetFocus();

	[LibraryImport("user32", EntryPoint = "SystemParametersInfoW")]
	private static partial int SystemParametersInfo(uint action, uint size, void* value, uint update);

	[LibraryImport("kernel32", EntryPoint = "LoadLibraryW", StringMarshalling = StringMarshalling.Utf16)]
	public static partial nint LoadLibrary(string name);

	[LibraryImport("uxtheme", StringMarshalling = StringMarshalling.Utf16)]
	public static partial int SetWindowTheme(nint window, string? name, string? classes);

	[LibraryImport("advapi32", EntryPoint = "RegGetValueW", StringMarshalling = StringMarshalling.Utf16)]
	private static partial int RegGetValue(nint hive, string key, string value, uint kinds, uint* kind, void* data, uint* size);
}
