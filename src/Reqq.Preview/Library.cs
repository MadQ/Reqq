using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;

namespace Reqq.Preview;

/// <summary>What COM asks of a library that has a class: the functions it looks up by name.</summary>
[SupportedOSPlatform("windows")]
static unsafe partial class Library
{
	/// <summary>The class's ID, which <c>reqq --register</c> writes (<c>Registration.OwnPreviewer</c> in Reqq.Cli).</summary>
	static readonly Guid Class = new("d3f5b0a4-6c1e-4f57-9b8a-52e07c9a1d36");

	static readonly StrategyBasedComWrappers wrappers = new();

	const int NoSuchClass = unchecked((int)0x80040111), NoAggregation = unchecked((int)0x80040110), BadPointer = unchecked((int)0x80004003);

	[UnmanagedCallersOnly(EntryPoint = "DllGetClassObject")]
	static int GetClassObject(Guid* classId, Guid* iid, nint* instance)
	{
		if (instance is null)
			return BadPointer;
		*instance = 0;
		// An exception that left here would end the process, and with it the previews of other programs.
		try
		{
			return *classId == Class ? Give(new Factory(), *iid, out *instance) : NoSuchClass;
		}
		catch (Exception error)
		{
			return error.HResult;
		}
	}

	/// <summary>Never: a library of native .NET code cannot be unloaded. The preview process keeps it, and its file, until that process ends.</summary>
	[UnmanagedCallersOnly(EntryPoint = "DllCanUnloadNow")]
	static int CanUnloadNow() => 1;

	/// <summary>Explorer's side of the pane, from the site it gave the previewer; null when that is something else.</summary>
	public static IPreviewHandlerFrame? Frame(nint site) =>
		wrappers.GetOrCreateObjectForComInstance(site, CreateObjectFlags.None) as IPreviewHandlerFrame;

	static int Give(object instance, in Guid iid, out nint pointer)
	{
		var unknown = wrappers.GetOrCreateComInterfaceForObject(instance, CreateComInterfaceFlags.None);
		var result = Marshal.QueryInterface(unknown, iid, out pointer);
		Marshal.Release(unknown);
		return result;
	}

	[GeneratedComClass]
	sealed partial class Factory : IClassFactory
	{
		public int CreateInstance(nint outer, in Guid iid, out nint instance)
		{
			instance = 0;
			return outer != 0 ? NoAggregation : Give(new ScriptPreview(), iid, out instance);
		}

		public int LockServer(int locks) => 0;
	}
}
