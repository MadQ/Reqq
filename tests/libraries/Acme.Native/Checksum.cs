using System.Runtime.InteropServices;
using System.Text;

namespace Acme.Native;

/// <summary>Has native code compute something, by the name a package's native library has on every system: <c>acme_crc.dll</c>, <c>libacme_crc.so</c>, <c>libacme_crc.dylib</c>.</summary>
public static class Checksum
{
	/// <summary>The CRC-32 of <paramref name="text"/>'s UTF-8.</summary>
	public static long Of(string text)
	{
		var bytes = Encoding.UTF8.GetBytes(text);
		return Crc32(0, bytes, bytes.Length);
	}

	[DllImport("acme_crc", EntryPoint = "CompressionNative_Crc32")]
	static extern uint Crc32(uint crc, byte[] buffer, int length);
}
