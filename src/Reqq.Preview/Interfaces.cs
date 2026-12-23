using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Reqq.Preview;

// Windows' own interfaces, as shobjidl_core.h, propsys.h, oleidl.h and ocidl.h declare them, in their order of members.

[StructLayout(LayoutKind.Sequential)]
struct Rectangle
{
	public int Left, Top, Right, Bottom;
}

[GeneratedComInterface, Guid("b824b49d-22ac-4161-ac8a-9916e8fa3f7f")]
partial interface IInitializeWithStream
{
	void Initialize(nint stream, uint mode);
}

[GeneratedComInterface, Guid("8895b1c6-b41f-4c1c-a562-0d564250836f")]
partial interface IPreviewHandler
{
	void SetWindow(nint window, in Rectangle area);
	void SetRect(in Rectangle area);
	void DoPreview();
	void Unload();
	void SetFocus();
	void QueryFocus(out nint window);

	[PreserveSig]
	int TranslateAccelerator(nint message);
}

/// <summary>What the pane gives its previewer as its site: keys the previewer has no use for go back to Explorer through it.</summary>
[GeneratedComInterface, Guid("fec87aaf-35f9-447a-adb7-20234491401a")]
partial interface IPreviewHandlerFrame
{
	void GetWindowContext(nint info);

	[PreserveSig]
	int TranslateAccelerator(nint message);
}

[GeneratedComInterface, Guid("00000114-0000-0000-c000-000000000046")]
partial interface IOleWindow
{
	void GetWindow(out nint window);
	void ContextSensitiveHelp(int enter);
}

[GeneratedComInterface, Guid("fc4801a3-2ba9-11cf-a229-00aa003d7352")]
partial interface IObjectWithSite
{
	void SetSite(nint site);
	void GetSite(in Guid iid, out nint site);
}

[GeneratedComInterface, Guid("00000001-0000-0000-c000-000000000046")]
partial interface IClassFactory
{
	[PreserveSig]
	int CreateInstance(nint outer, in Guid iid, out nint instance);

	[PreserveSig]
	int LockServer(int locks);
}
