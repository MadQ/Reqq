using Reqq.Semantics.Binding;
using Reqq.Syntax.Parsing;
using Reqq.Syntax.Text;

namespace Reqq.Hosting;

/// <summary>
/// The programs an engine compiled lately, by source and path, the most recently used last. A host
/// or a REPL that runs the same script again gets the same <see cref="BoundProgram"/>, and with it
/// the IL tier's compiled image, which <see cref="Emit.ScriptCompiler"/> keeps for as long as the
/// program lives.
/// </summary>
/// <remarks>
/// A short list searched in order: with this few entries a scan beats hashing whole sources, and a
/// match compares the (short) path before the source. Thread-safe; two threads that compile the same
/// new script at once both compile it, and both results are correct.
/// </remarks>
sealed class ProgramCache
{
	const int Capacity = 16;

	readonly List<(string Source, string Path, BoundProgram Program)> entries = [];
	readonly Lock gate = new();

	/// <summary>The program for <paramref name="source"/> at <paramref name="path"/>: the cached one, or a new one, cached.</summary>
	public BoundProgram Get(string source, string path)
	{
		lock (gate)
		{
			for (var i = entries.Count - 1; i >= 0; i--)
			{
				var entry = entries[i];
				if (entry.Path == path && entry.Source == source)
				{
					entries.RemoveAt(i);
					entries.Add(entry);
					return entry.Program;
				}
			}
		}

		var program = Binder.Bind(Parser.Parse(SourceText.From(source, path)));
		lock (gate)
		{
			entries.Add((source, path, program));
			if (entries.Count > Capacity)
				entries.RemoveAt(0);
		}

		return program;
	}
}
