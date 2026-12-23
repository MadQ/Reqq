using System.Buffers;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;
using System.Text;

namespace Reqq.Preview;

/// <summary>
/// The preview of one script: Explorer gives it the file as a stream and a window to be in, and it shows the text there, in
/// Windows' rich text control, to be read, selected and copied.
/// </summary>
/// <remarks>
/// It runs in <c>prevhost.exe</c>, with fewer rights than the user has, and nothing of the script runs: the text goes to the
/// parser and no further. Windows calls it on one thread. An exception becomes the error code of the call that threw it.
/// </remarks>
[GeneratedComClass]
[SupportedOSPlatform("windows")]
sealed partial class ScriptPreview : IInitializeWithStream, IPreviewHandler, IOleWindow, IObjectWithSite
{
	nint stream, parent, control, site;
	Rectangle area;

	public void Initialize(nint stream, uint mode)
	{
		Marshal.AddRef(stream);
		Release(ref this.stream);
		this.stream = stream;
	}

	public void SetWindow(nint window, in Rectangle area)
	{
		parent = window;
		if (control != 0)
			Native.SetParent(control, parent);
		SetRect(area);
	}

	public void SetRect(in Rectangle area)
	{
		this.area = area;
		if (control != 0)
			Native.MoveWindow(control, area.Left, area.Top, area.Right - area.Left, area.Bottom - area.Top, 1);
	}

	public void DoPreview()
	{
		if (control != 0 || stream == 0)
			return;
		var scheme = Native.CurrentScheme();
		var rtf = Rtf.Of(ReadText(), scheme);

		Native.LoadLibrary("Msftedit.dll");
		control = Native.CreateWindow(0, "RICHEDIT50W", null, Native.EditStyle, area.Left, area.Top, area.Right - area.Left, area.Bottom - area.Top, parent, 0, 0, 0);
		if (control == 0)
			Marshal.ThrowExceptionForHR(Marshal.GetHRForLastWin32Error());
		if (scheme != Scheme.System)
			Native.SendMessage(control, Native.SetBackground, 0, Swapped(Rtf.Background(scheme)));
		if (scheme == Scheme.Dark)
			Native.SetWindowTheme(control, "DarkMode_Explorer", null);
		Native.SetRtf(control, rtf);
		Native.SendMessage(control, Native.SetMargins, 3, 8 | 8 << 16);
		// After the text, or the pane shows each line as it is laid out.
		Native.ShowWindow(control, 5);

		// Windows' own order is blue, green, red.
		static int Swapped(int rgb) => (rgb & 0xFF) << 16 | rgb & 0xFF00 | rgb >> 16;
	}

	/// <summary>The stream's text, no more of it than is shown.</summary>
	unsafe string ReadText()
	{
		// A UTF-16 character is three bytes of UTF-8 at the most.
		var most = Rtf.Longest * 3 + 4;
		var bytes = new ArrayBufferWriter<byte>(64 * 1024);
		while (bytes.WrittenCount < most)
		{
			var room = bytes.GetSpan(64 * 1024);
			uint read = 0;
			fixed (byte* to = room)
				// ISequentialStream.Read, the first after IUnknown's three. S_FALSE is the end of the stream, with what was left of it.
				Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, byte*, uint, uint*, int>)(*(void***)stream)[3])(stream, to, (uint)room.Length, &read));
			if (read == 0)
				break;
			bytes.Advance((int)read);
		}

		var text = bytes.WrittenSpan;
		return Encoding.UTF8.GetString(text.StartsWith("\uFEFF"u8) ? text[3..] : text);
	}

	public void Unload()
	{
		if (control != 0)
			Native.DestroyWindow(control);
		control = 0;
		Release(ref stream);
	}

	public void SetFocus()
	{
		if (control != 0)
			Native.SetFocus(control);
	}

	public void QueryFocus(out nint window) => window = Native.GetFocus();

	/// <summary>A key the control doesn't take, such as Tab or F6, is Explorer's.</summary>
	public int TranslateAccelerator(nint message)
	{
		const int NotTaken = 1;
		if (site == 0)
			return NotTaken;
		return Library.Frame(site)?.TranslateAccelerator(message) ?? NotTaken;
	}

	public void GetWindow(out nint window) => window = parent;

	public void ContextSensitiveHelp(int enter) => throw new NotImplementedException();

	public void SetSite(nint site)
	{
		if (site != 0)
			Marshal.AddRef(site);
		Release(ref this.site);
		this.site = site;
	}

	public void GetSite(in Guid iid, out nint site)
	{
		site = 0;
		Marshal.ThrowExceptionForHR(this.site == 0 ? unchecked((int)0x80004005) : Marshal.QueryInterface(this.site, iid, out site));
	}

	static void Release(ref nint pointer)
	{
		if (pointer != 0)
			Marshal.Release(pointer);
		pointer = 0;
	}
}
