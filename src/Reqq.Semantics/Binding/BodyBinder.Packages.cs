using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Reqq.Semantics.Symbols;
using Reqq.Syntax.Diagnostics;
using Reqq.Syntax.Lexing;
using Reqq.Syntax.Parsing;

namespace Reqq.Semantics.Binding;

/// <summary>
/// <c>requires package</c> (docs/design/packages.md): the host's lookup finds all the packages of the program together, and what is in
/// them is then as a <c>requires library</c>'s is.
/// </summary>
sealed partial class BodyBinder
{
	/// <summary>A version that is one version: <c>*</c>, <c>2.1.*</c> and <c>[2.0,3.0)</c> are ranges, which NuGet takes elsewhere.</summary>
	[GeneratedRegex(@"^[0-9]+(\.[0-9]+){1,3}(-[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*)?(\+[0-9A-Za-z.-]+)?\z", RegexOptions.CultureInvariant)]
	private static partial Regex ExactVersion();

	/// <summary>What NuGet takes for a package's name.</summary>
	[GeneratedRegex(@"^[0-9A-Za-z_]+([.-][0-9A-Za-z_]+)*\z", RegexOptions.CultureInvariant)]
	private static partial Regex PackageId();

	/// <summary>Loads the packages the top level's clauses name, after its libraries and before a <c>use</c> of what is in them is bound.</summary>
	public void BindPackages(SyntaxNode[] clauses)
	{
		var tree = program.Tree;
		List<(PackageRequest Package, SyntaxNode Name, SyntaxNode Version)> asked = [];
		var bad = false;
		foreach (var clause in clauses)
		{
			if (clause.Kind != NodeKind.RequiresPackage)
				continue;
			var (name, versionNode) = (clause.Children[1], clause.Children[2]);
			if (versionNode.IsMissing)
			{
				bad = true; // reported by the parser
				continue;
			}

			var (id, version) = (Decode(name), Decode(versionNode));
			if (!PackageId().IsMatch(id))
			{
				Report(DiagnosticCode.PackageNotFound, name, id, "that is no package's name");
				bad = true;
			}
			else if (!ExactVersion().IsMatch(version))
			{
				Report(DiagnosticCode.PackageNotFound, versionNode, id, $"'{version}' is not one exact version, such as 2.1.35");
				bad = true;
			}
			else if (asked.Find(other => other.Package.Is(id)) is { Package.Id: not null } first)
			{
				if (first.Package.Version.Equals(PackageRequest.NormalVersion(version), StringComparison.OrdinalIgnoreCase))
					continue;
				var (path, position) = tree.Source.GetPlace(first.Name.Span.Start);
				Report(DiagnosticCode.PackageInTwoVersions, versionNode, id, $"{version} here, and {first.Package.Version} in line {position.Line + 1}{(path.Length > 0 ? $" of '{path}'" : "")}");
				bad = true;
			}
			else
				asked.Add((new(id, PackageRequest.NormalVersion(version), tree.PathOf(clause.Span.Start)), name, versionNode));
		}

		if (asked.Count == 0)
			return;

		// Those of the script around an interpret, or of a session's entries so far.
		var had = program.Types.Packages.Required;
		asked.RemoveAll(a => had.Any(own => own.Is(a.Package.Id) && own.Version.Equals(a.Package.Version, StringComparison.OrdinalIgnoreCase)));
		// An interpret's were settled before the run: nothing is fetched, or asked, in the middle of one.
		if (program.IsInterpreted)
		{
			foreach (var (package, name, _) in asked)
				Report(DiagnosticCode.PackageRefused, name, package.Id, "the code of an 'interpret' has only the packages that its script requires itself, in the same version");
			return;
		}

		foreach (var (package, _, version) in asked)
			if (had.FirstOrDefault(own => own.Is(package.Id)) is { Id: not null } loaded)
			{
				Report(DiagnosticCode.PackageInTwoVersions, version, package.Id, $"{package.Version} here, and {loaded.Version} in an entry before, which stays loaded");
				bad = true;
			}

		if (asked.Count == 0)
			return;

		if (program.Types.Packages.Lookup is not { } lookup)
		{
			foreach (var (_, name, _) in asked)
				Report(DiagnosticCode.NoPackageResolver, name);
			return;
		}

		// Nothing is fetched for a program that can't run.
		if (bad)
			return;
		// With those of the session, as one version of what they need has to suit all; the new ones last.
		ImmutableArray<PackageRequest> packages = [.. had, .. asked.Select(a => a.Package)];
		program.IsAskingHost = true;
		var found = lookup(packages);
		program.IsAskingHost = false;
		program.PackageLoad = (packages, found);
		program.FirstPackage = (asked[0].Package.Id, asked[0].Name.Span);
		foreach (var problem in found.Problems)
		{
			var at = asked.Find(a => a.Package.Is(problem.Id));
			Report(problem.Refused ? DiagnosticCode.PackageRefused : DiagnosticCode.PackageNotFound, at.Package.Id is null ? asked[0].Name : at.Name, problem.Id, problem.Reason);
		}

		if (found.Problems.IsEmpty)
			program.Types = program.Types.WithPackages(packages, found.Libraries, found.Owners);

		string Decode(SyntaxNode node) => Literals.DecodeString(tree.Lex, tree.Lex.Tokens[tree[node.Index].Token]);
	}
}
