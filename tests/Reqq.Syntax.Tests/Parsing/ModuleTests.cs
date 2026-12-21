using Reqq.Syntax.Parsing;
using Reqq.Syntax.Text;

namespace Reqq.Syntax.Tests.Parsing;

/// <summary>Loading the modules a script requires (language design § 7, Modules), as the parser sees them.</summary>
public class ModuleTests
{
	/// <summary>
	/// A module's name, which a trace line shows before the line number (issue #20), is its path from the script's
	/// folder, made of the <c>requires</c> that loaded it, not of the path the lookup gives it: the lookup's root and the
	/// current folder are not the script's folder in general (a host, the conformance runner, the REPL). A
	/// <c>requires</c> counts from the folder of the file it is in, so the script's <c>"lib/a.reqq"</c> is
	/// <c>lib/a.reqq</c>; that module's <c>"../shared/./b.reqq"</c> folds to <c>shared/b.reqq</c>; and that one's
	/// <c>"../../up.reqq"</c>, which leaves the script's folder, keeps the <c>..</c> it cannot fold:
	/// <c>../up.reqq</c>. The lookup here is a test double that knows each module by the name it is required by and
	/// gives it a path under <c>/root</c> unlike that name, so a name taken from the path would show. A position in
	/// the script itself has no module name.
	/// </summary>
	[Test]
	public async Task A_module_is_named_by_the_requires_that_loaded_it()
	{
		var modules = new Dictionary<string, (string Path, string Text)>
		{
			["lib/a.reqq"] = ("/root/x/lib/a.reqq", "requires \"../shared/./b.reqq\"\nprocedure pa\n\tnop\nend"),
			["../shared/./b.reqq"] = ("/root/x/shared/b.reqq", "requires \"../../up.reqq\"\nprocedure pb\n\tnop\nend"),
			["../../up.reqq"] = ("/root/up.reqq", "procedure pu\n\tnop\nend"),
		};
		ModuleLookup lookup = (name, _) => modules.TryGetValue(name, out var module) ? new ModuleText(module.Path, module.Text) : null;

		var tree = Modules.Parse(SourceText.From("requires \"lib/a.reqq\"\nsay 1", "main.reqq"), abutment: true, isChecked: true, lookup, out _);
		var text = tree.Source.ToString();

		await Assert.That(tree.Diagnostics).IsEmpty();
		await Assert.That(tree.ModuleName(text.IndexOf("say", StringComparison.Ordinal))).IsNull();
		await Assert.That(tree.ModuleName(text.IndexOf("procedure pa", StringComparison.Ordinal))).IsEqualTo("lib/a.reqq");
		await Assert.That(tree.ModuleName(text.IndexOf("procedure pb", StringComparison.Ordinal))).IsEqualTo("shared/b.reqq");
		await Assert.That(tree.ModuleName(text.IndexOf("procedure pu", StringComparison.Ordinal))).IsEqualTo("../up.reqq");
	}
}
