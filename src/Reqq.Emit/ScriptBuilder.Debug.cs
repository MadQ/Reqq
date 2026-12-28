using System.Diagnostics;
using System.Diagnostics.SymbolStore;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Parsing;

namespace Reqq.Emit;

// The debug information of a built program, and of a script that is run for a debugger (docs/design/compiler.md, slice 4): a portable PDB, which says of the code
// which clause it is, and which local is which variable. A debugger for .NET reads it, and so does a .NET stack trace. Any other script to run has none.
sealed partial class ScriptBuilder
{
	/// <summary>
	/// C#'s, not one of Reqq's own: a debugger picks what evaluates and shows variables by the language, and this one is there wherever .NET is debugged.
	/// </summary>
	static readonly Guid Language = new("3f5162f8-07c6-11d3-9053-00c04fa302a1");

	static readonly Guid Sha256 = new("8829d00f-11b8-4213-878b-770e8597ac16");

	/// <summary>Whether the program, or the script to run, is for a debugger: the JIT then leaves its code as it is, so each variable is there to see and each clause to stop at.</summary>
	bool debug;

	readonly Dictionary<string, ISymbolDocumentWriter> documents = new(StringComparer.Ordinal);

	/// <summary>The bytes of the PDB, once the assembly is made; null for code that gets none (<see cref="HasSymbols"/>).</summary>
	byte[]? symbols;

	/// <summary>Whether the code gets debug information: a program's does, and that of a script to run for a debugger.</summary>
	public bool HasSymbols => programName is not null || debug;

	/// <summary>
	/// Marks what <paramref name="il"/> emits next as the clause, or the part of one, at <paramref name="node"/>, up to <paramref name="end"/>
	/// (<see cref="EndOf"/>), a byte offset.
	/// </summary>
	public void MarkPoint(ILGenerator il, SyntaxNode node, int end)
	{
		var source = program.Syntax.Source;
		var (path, from) = source.GetPlace(node.Span.Start);
		var to = source.GetPlace(end).Position;
		// What the format can hold: a longer line than anyone writes still has its number.
		const int lastColumn = 0xFFFE;
		var startColumn = Math.Min(from.Character + 1, lastColumn - 1);
		var endColumn = Math.Min(to.Character + 1, lastColumn);
		if (to.Line <= from.Line && endColumn <= startColumn)
			endColumn = startColumn + 1;
		il.MarkSequencePoint(DocumentOf(path), from.Line + 1, startColumn, Math.Max(from.Line, to.Line) + 1, endColumn);
	}

	/// <summary>Marks what <paramref name="il"/>, of <paramref name="procedure"/> or of the top level, emits next as no clause's: a debugger steps over it.</summary>
	/// <remarks>
	/// The place is in the procedure's own file, a module's too: with points in two files, <see cref="PersistedAssemblyBuilder"/> writes them by file and not in
	/// the code's order, and neither a debugger nor a stack trace finds a line of the method [tried].
	/// </remarks>
	public void MarkHidden(ILGenerator il, ProcedureSymbol? procedure)
	{
		var source = program.Syntax.Source;
		var path = procedure is null ? source.Path : source.GetPlace(procedure.Body.Syntax.Span.Start).Path;
		il.MarkSequencePoint(DocumentOf(path), SequencePoint.HiddenLine, 0, SequencePoint.HiddenLine, 0);
	}

	/// <summary>
	/// Where the clause at <paramref name="node"/> ends for a debugger, a byte offset: a block's, with its header. Null for what is no clause to stop
	/// at: a procedure, whose declaration does nothing.
	/// </summary>
	public static int? EndOf(SyntaxNode node)
	{
		var end = node.Span.End;
		switch (node.Kind)
		{
			case NodeKind.CompilationUnit or NodeKind.Procedure:
				return null;
			case NodeKind.If or NodeKind.When:
				return node.Children[0].Span.End;
			case NodeKind.Do or NodeKind.Select or NodeKind.Change or NodeKind.Otherwise or NodeKind.Try or NodeKind.Catch or NodeKind.Finally:
				var last = end;
				for (var i = node.Tree[node.Index].Token; node.Tree.Lex[i] is var token && token.Start < end; i++)
				{
					if (token.Kind == TokenKind.EndOfClause)
						return last;
					last = token.End;
				}

				return end;
			default:
				return end;
		}
	}

	/// <summary>
	/// The file <paramref name="path"/>, the script's or a module's, by its full path where it is a file here, so that a debugger opens it; with
	/// the hash of its bytes, by which the debugger tells whether it has changed since.
	/// </summary>
	ISymbolDocumentWriter DocumentOf(string path)
	{
		if (documents.TryGetValue(path, out var document))
			return document;
		var text = program.Syntax.Source.GetText(path);
		var name = path.Length > 0 ? path : (programName ?? "script") + ".reqq";
		byte[]? hash = null;
		try
		{
			if (File.Exists(path))
			{
				name = Path.GetFullPath(path);
				var bytes = File.ReadAllBytes(path);
				// The file's bytes, which may start with a mark of their encoding; unless the host gave another text than the file's.
				using var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8);
				if (Encoding.UTF8.GetBytes(reader.ReadToEnd()).AsSpan().SequenceEqual(text.Span))
					hash = SHA256.HashData(bytes);
			}
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			// Then the hash of the text will do.
		}

		documents[path] = document = module.DefineDocument(name, Language);
		document.SetCheckSum(Sha256, hash ?? SHA256.HashData(text.Span));
		return document;
	}

	/// <summary>
	/// The bytes of <paramref name="assembly"/>, whose types are made, with its PDB in <see cref="symbols"/>: a program that starts at <paramref name="main"/>, or a
	/// library when that is null. <see cref="PersistedAssemblyBuilder.Save(Stream)"/> writes neither an entry point nor a PDB: that takes its metadata, and a writer of our own.
	/// </summary>
	byte[] ImageWithSymbols(PersistedAssemblyBuilder assembly, string name, MethodBuilder? main)
	{
		var metadata = assembly.GenerateMetadata(out var code, out var mapped, out var debugging);
		// The method has its token only now.
		var start = main is null ? default : MetadataTokens.MethodDefinitionHandle(main.MetadataToken & 0xFFFFFF);
		var pdb = new PortablePdbBuilder(debugging, metadata.GetRowCounts(), start,
			content => BlobContentId.FromHash(SHA256.HashData(content.SelectMany(blob => blob.GetBytes()).ToArray())));
		var pdbImage = new BlobBuilder();
		var pdbId = pdb.Serialize(pdbImage);
		symbols = pdbImage.ToArray();
		// By its name alone, as a debugger looks for it beside the program too, and which folder that will be is not known here.
		var directory = new DebugDirectoryBuilder();
		directory.AddCodeViewEntry(name + ".pdb", pdbId, pdb.FormatVersion);
		var characteristics = Characteristics.ExecutableImage | (main is null ? Characteristics.Dll : 0);
		var pe = new ManagedPEBuilder(new PEHeaderBuilder(imageCharacteristics: characteristics), new MetadataRootBuilder(metadata), code, mapped,
			debugDirectoryBuilder: directory, entryPoint: start);
		var image = new BlobBuilder();
		pe.Serialize(image);
		return image.ToArray();
	}
	/// <summary>What the JIT may do with the program's code: with <see cref="debug"/>, nothing that a debugger would show.</summary>
	CustomAttributeBuilder Debuggable() =>
		new(typeof(DebuggableAttribute).GetConstructor([typeof(DebuggableAttribute.DebuggingModes)])!,
			[DebuggableAttribute.DebuggingModes.IgnoreSymbolStoreSequencePoints
				| (debug ? DebuggableAttribute.DebuggingModes.Default | DebuggableAttribute.DebuggingModes.DisableOptimizations : 0)]);
}
