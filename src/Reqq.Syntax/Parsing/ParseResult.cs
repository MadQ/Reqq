using System.Collections.Immutable;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Text;

namespace Reqq.Syntax.Parsing;

/// <summary>
/// What <see cref="Parser.Parse(LexResult)"/> made of a source text: its syntax tree, and what
/// went wrong.
/// </summary>
/// <remarks>
/// The tree is a flat array of <see cref="Node"/>s in postorder: a node's children are the
/// subtrees right before it, so the root is the last node. A node's children are found from
/// the end: the last child is the node just before the parent, and each earlier child is just
/// before the subtree of the one after it (see <see cref="ChildrenReversed"/>).
/// <para>
/// No text is lost. Every token except the clause ends is owned by exactly one node, so the
/// tokens, and the gaps between them that hold blanks and comments, give back the source.
/// </para>
/// </remarks>
public sealed class ParseResult
{
	readonly Node[] nodes;

	readonly (int Start, bool Abutment, bool Checked)[]? modes;

	/// <remarks>The file's modes, <paramref name="abutment"/> and <paramref name="isChecked"/>, and its <c>#culture</c>, which the parser records for the binder.</remarks>
	internal ParseResult(LexResult lex, Node[] nodes, int count, IReadOnlyList<Diagnostic> diagnostics, bool isIncomplete, bool abutment,
		bool isChecked, string? culture, TextSpan cultureSpan, (int Start, bool Abutment, bool Checked)[]? modes, int[]? moduleStarts = null)
	{
		this.modes = modes;
		this.moduleStarts = moduleStarts;
		Lex = lex;
		this.nodes = nodes;
		Count = count;
		Diagnostics = diagnostics;
		IsIncomplete = isIncomplete;
		Abutment = abutment;
		IsChecked = isChecked;
		Culture = culture;
		CultureSpan = cultureSpan;
	}

	readonly int[]? moduleStarts;

	/// <summary>Whether the text nests too deeply (RQ0034), so that nothing may recurse over the tree: the binder binds none of it.</summary>
	public bool IsTooDeep { get; internal set; }

	/// <summary>
	/// Whether the text's <c>requires</c> were looked for and loaded (<see cref="Modules.Parse"/>), the modules found
	/// following the script. Otherwise a <c>requires</c> loaded nothing, and is an error (RQ0046).
	/// </summary>
	public bool LoadedModules => moduleStarts is not null;

	/// <summary>Whether a module requires the script itself back, which is then loaded wherever that module is; set by <see cref="Modules"/>.</summary>
	public bool IsScriptRequired { get; internal set; }

	/// <summary>Whether <paramref name="position"/> is in a module the script requires, rather than in the script itself.</summary>
	public bool InModule(int position) => moduleStarts is { Length: > 0 } && position >= moduleStarts[0];

	/// <summary>Each module's name, in the order of <see cref="moduleStarts"/> (see <see cref="ModuleName"/>); set by <see cref="Modules"/> once the text is parsed.</summary>
	internal string[]? moduleNames;

	/// <summary>
	/// The name of the module <paramref name="position"/> is in, as a trace shows it (language design §7, Modules): its
	/// path from the script's folder, made of the <c>requires</c> that loaded it, with <c>/</c> between folders,
	/// <c>lib/text.reqq</c>; null in the script itself.
	/// </summary>
	public string? ModuleName(int position)
	{
		if (!InModule(position) || moduleNames is null)
			return null;
		var at = Array.BinarySearch(moduleStarts!, position);
		return moduleNames[at >= 0 ? at : ~at - 1];
	}

	/// <summary>The script's path as the lookup of its modules gives it; null when none was asked. Set by <see cref="Modules"/>.</summary>
	internal string? scriptFile;

	/// <summary>
	/// The files that parts of the text came from, by the part's path, where that is no file's: a procedure an earlier REPL entry
	/// loaded, <c>&lt;procedure config&gt;</c>, whose <c>script.path</c> stays its own script's. A null file is none. <c>From</c> is
	/// what <see cref="InterpretedFrom"/> gave for it then: the path as the host gave it, full or not, and empty for a procedure typed in an entry.
	/// </summary>
	public IReadOnlyDictionary<string, (string? File, string From)>? PartFiles { get; set; }

	/// <summary>
	/// The full path of the file that <paramref name="position"/> is in, the script's or a module's, for <c>script.path</c>
	/// (language design §7, Script arguments); null where it has none, as a script from standard input or a name a host made up.
	/// A path that is not full is no answer: what it is relative to is not known here, and the host may not want it told.
	/// </summary>
	public string? FileOf(int position)
	{
		if (PartFiles is not null && PartFiles.TryGetValue(Source.GetPlace(position).Path, out var kept))
			return kept.File;
		var path = PathOf(position);
		return Path.IsPathFullyQualified(path) ? path : null;
	}

	/// <summary>
	/// The path of the file that <paramref name="position"/> is in, as the host gave it, full or not, which what the file names
	/// counts from: for an <c>interpret</c>'s code, the file the <c>interpret</c> is in. Empty for none, as in a REPL entry.
	/// </summary>
	public string PathOf(int position) => InModule(position) ? Source.GetPlace(position).Path : scriptFile ?? Source.Path;

	/// <summary>
	/// The file that the code of an <c>interpret</c> at <paramref name="position"/> counts its <c>requires</c> from: the module's, that of the script a procedure was loaded
	/// from by an earlier REPL entry (<see cref="PartFiles"/>), or the program's own, empty for an entry's.
	/// </summary>
	public string InterpretedFrom(int position)
	{
		var part = Source.GetPlace(position).Path;
		return InModule(position) ? part : PartFiles is not null && PartFiles.TryGetValue(part, out var kept) ? kept.From : Source.Path;
	}

	/// <summary>The tokens the tree was parsed from.</summary>
	public LexResult Lex { get; }

	/// <summary>The text that was parsed.</summary>
	public SourceText Source => Lex.Source;

	/// <summary>The number of nodes.</summary>
	public int Count { get; }

	/// <summary>The nodes, in postorder.</summary>
	public ReadOnlySpan<Node> Nodes => nodes.AsSpan(0, Count);

	/// <summary>A node by its index.</summary>
	public ref readonly Node this[int index]
	{
		get
		{
			ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, (uint)Count, nameof(index));
			return ref nodes[index];
		}
	}

	/// <summary>The index of the root, a <see cref="NodeKind.CompilationUnit"/>.</summary>
	public int Root => Count - 1;

	/// <summary>The problems the lexer and the parser found, in source order.</summary>
	public IReadOnlyList<Diagnostic> Diagnostics { get; }

	/// <summary>
	/// Whether the text ended inside something that can go on to another line: what makes
	/// <see cref="LexResult.IsIncomplete"/> true, an open block (<c>do</c>, <c>select</c>,
	/// <c>procedure</c>, a block lambda), or a <c>then</c>, <c>else</c> or <c>when … then</c>
	/// with nothing after it. The REPL reads another line when it is set, instead of reporting
	/// the errors.
	/// </summary>
	public bool IsIncomplete { get; }

	/// <summary>Whether any diagnostic is an error.</summary>
	public bool HasErrors => Diagnostics.Count > 0;

	/// <summary>Whether blank concatenation and abuttal are on for the file: <c>#abutment on</c>, the default.</summary>
	public bool Abutment { get; }

	/// <summary>
	/// Whether blank concatenation is on at <paramref name="position"/>: <see cref="Abutment"/>, except in
	/// a part of a REPL entry that was parsed in another mode (<see cref="Parser.ParseEntry"/>).
	/// </summary>
	public bool AbutmentAt(int position)
	{
		if (modes is null)
			return Abutment;
		var mode = Abutment;
		foreach (var (start, abutment, _) in modes)
		{
			if (start > position)
				break;
			mode = abutment;
		}
		return mode;
	}

	/// <summary>
	/// Whether integer arithmetic and numeric conversions are checked for the file (numeric model §6):
	/// <c>#checked on</c>, the default, unless the caller gave another (the code of an <c>interpret</c>
	/// takes its script's).
	/// </summary>
	public bool IsChecked { get; }

	/// <summary>Whether arithmetic is checked at <paramref name="position"/>: <see cref="IsChecked"/>, except in a part of a REPL entry with another mode, as <see cref="AbutmentAt"/>.</summary>
	public bool CheckedAt(int position)
	{
		if (modes is null)
			return IsChecked;
		var mode = IsChecked;
		foreach (var (start, _, isChecked) in modes)
		{
			if (start > position)
				break;
			mode = isChecked;
		}
		return mode;
	}

	/// <summary>The warnings that are off from each place on, as the parser read them; null for the default throughout.</summary>
	internal IReadOnlyList<(int Start, ImmutableHashSet<DiagnosticCode> Off)>? warnings;

	/// <summary>The warnings and hints that are off at <paramref name="position"/> (<c>#warn</c>, language design §3).</summary>
	public ImmutableHashSet<DiagnosticCode> WarningsOffAt(int position) => WarningSettings.At(warnings, position);

	/// <summary>Whether <paramref name="diagnostic"/> is one to report: an error, or a warning that no <c>#warn</c> turned off where it is. <see cref="Diagnostics"/> has those alone.</summary>
	public bool Reports(Diagnostic diagnostic) => WarningSettings.Reports(warnings, diagnostic);

	/// <summary>The name the file's <c>#culture</c> gives, <c>""</c> when it gives none; <see langword="null"/> without a <c>#culture</c>.</summary>
	public string? Culture { get; }

	/// <summary>Where the file's <c>#culture</c> is, for a diagnostic about its name.</summary>
	public TextSpan CultureSpan { get; }

	/// <summary>The children of <paramref name="node"/>, last first. Allocates nothing.</summary>
	public ReverseChildEnumerator ChildrenReversed(int node)
	{
		ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)node, (uint)Count, nameof(node));
		return new(nodes, node);
	}

	/// <summary>The children of <paramref name="node"/>, in source order. Allocates the array.</summary>
	public int[] GetChildren(int node)
	{
		var count = 0;
		foreach (var _ in ChildrenReversed(node))
			count++;

		var children = new int[count];
		foreach (var child in ChildrenReversed(node))
			children[--count] = child;
		return children;
	}

	/// <summary>The token <paramref name="node"/> stands for (see <see cref="Node.Token"/>).</summary>
	public ref readonly Token GetToken(int node) => ref Lex[this[node].Token];

	/// <summary>The text of the token a node owns, or <c>""</c> for an implicit or missing node.</summary>
	public string GetText(int node) => this[node].OwnsToken ? Lex.GetString(GetToken(node)) : "";

	/// <summary>
	/// The source a node covers: from the first token of its subtree to the last. A missing leaf
	/// covers nothing, at the token it was expected before.
	/// </summary>
	public TextSpan GetSpan(int node)
	{
		ref readonly var n = ref this[node];
		var start = int.MaxValue;
		var end = int.MinValue;
		foreach (ref readonly var descendant in nodes.AsSpan(node - n.SubtreeSize + 1, n.SubtreeSize))
		{
			if (!descendant.OwnsToken)
				continue;
			ref readonly var token = ref Lex[descendant.Token];
			start = Math.Min(start, token.Start);
			end = Math.Max(end, token.End);
		}

		return start == int.MaxValue ? new(Lex[n.Token].Start, 0) : TextSpan.FromBounds(start, end);
	}

	/// <summary>Enumerates a node's children from the last to the first.</summary>
	public struct ReverseChildEnumerator
	{
		readonly Node[] nodes;
		readonly int first;
		int next;

		internal ReverseChildEnumerator(Node[] nodes, int parent)
		{
			this.nodes = nodes;
			first = parent - nodes[parent].SubtreeSize + 1;
			next = parent - 1;
			Current = -1;
		}

		/// <summary>The index of the current child.</summary>
		public int Current { get; private set; }

		/// <summary>Moves to the child before the current one.</summary>
		public bool MoveNext()
		{
			if (next < first)
				return false;
			Current = next;
			next -= nodes[next].SubtreeSize;
			return true;
		}

		/// <summary>Lets <c>foreach</c> use the enumerator directly.</summary>
		public readonly ReverseChildEnumerator GetEnumerator() => this;
	}
}
