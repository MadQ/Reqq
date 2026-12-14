using System.Buffers.Binary;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;

namespace Reqq.Emit;

/// <summary>
/// Puts the exception clauses of every method in a saved script in the order ECMA-335 II.19 asks:
/// a clause nested in another's <c>try</c> or handler comes before it.
/// </summary>
/// <remarks>
/// <see cref="System.Reflection.Emit.PersistedAssemblyBuilder"/>'s ILGenerator records a clause
/// when its handler begins and writes them in that order, so a <c>try</c> inside a <c>catch</c> or a
/// <c>finally</c> comes after the clause whose handler holds it. The JIT refuses that with an
/// InvalidProgramException when a filter is involved (a <c>try … catch</c> inside a <c>catch</c> or a
/// <c>finally</c>, a <c>try … finally</c> inside a <c>catch</c>). The runtime's own ILGenerator sorts;
/// this does the same to the written image, through the PE format rather than the builder's
/// internals. Once the builder sorts, the tables arrive sorted and this changes nothing.
/// </remarks>
static class ExceptionTables
{
	const byte FatHeader = 0x3, MoreSections = 0x8;
	const byte EHTable = 0x01, FatSection = 0x40, MoreSectionsFollow = 0x80;

	public static void Sort(byte[] image)
	{
		List<int> bodies = [];
		using (var pe = new PEReader(ImmutableCollectionsMarshal.AsImmutableArray(image)))
		{
			var headers = pe.PEHeaders;
			var metadata = pe.GetMetadataReader();
			foreach (var handle in metadata.MethodDefinitions)
			{
				var rva = metadata.GetMethodDefinition(handle).RelativeVirtualAddress;
				if (rva == 0)
					continue;
				var section = headers.SectionHeaders[headers.GetContainingSectionIndex(rva)];
				bodies.Add(rva - section.VirtualAddress + section.PointerToRawData);
			}
		}

		foreach (var body in bodies)
		{
			// A tiny header has no room for clauses; a fat one says whether sections follow the code.
			var flags = BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(body));
			if ((flags & 0x3) != FatHeader || (flags & MoreSections) == 0)
				continue;
			var at = body + (flags >> 12) * 4 + BinaryPrimitives.ReadInt32LittleEndian(image.AsSpan(body + 4));
			while (true)
			{
				at = (at + 3) & ~3;
				var kind = image[at];
				var fat = (kind & FatSection) != 0;
				var size = fat ? image[at + 1] | image[at + 2] << 8 | image[at + 3] << 16 : image[at + 1];
				if ((kind & EHTable) != 0)
					SortClauses(image.AsSpan(at + 4, size - 4), fat);
				if ((kind & MoreSectionsFollow) == 0)
					break;
				at += size;
			}
		}
	}

	/// <summary>
	/// By where each clause ends, the later of its <c>try</c> and its handler: one nested in another
	/// ends first. Clauses that end together keep their order, as the clauses of one <c>try</c> must.
	/// </summary>
	static void SortClauses(Span<byte> table, bool fat)
	{
		var width = fat ? 24 : 12;
		var count = table.Length / width;
		if (count < 2)
			return;

		var clauses = table.ToArray();
		var order = new (int End, int Index)[count];
		for (var i = 0; i < count; i++)
			order[i] = (EndOf(clauses.AsSpan(i * width, width), fat), i);
		Array.Sort(order);
		for (var i = 0; i < count; i++)
			clauses.AsSpan(order[i].Index * width, width).CopyTo(table[(i * width)..]);
	}

	static int EndOf(ReadOnlySpan<byte> clause, bool fat) => fat
		? Math.Max(Int32(clause[4..]) + Int32(clause[8..]), Int32(clause[12..]) + Int32(clause[16..]))
		: Math.Max(BinaryPrimitives.ReadUInt16LittleEndian(clause[2..]) + clause[4], BinaryPrimitives.ReadUInt16LittleEndian(clause[5..]) + clause[7]);

	static int Int32(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadInt32LittleEndian(bytes);
}
