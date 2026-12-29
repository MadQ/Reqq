namespace Reqq.Hosting.Tests;

/// <summary>
/// Modules in a REPL session and in an <c>interpret</c>'s code (language design §7, <i>Modules</i>, §9 and §13): what the
/// transcripts cannot show, as a transcript cannot edit a file between two entries, places a module's error by a path
/// that differs between operating systems, and does not see which file a <c>requires</c> was asked from.
/// </summary>
/// <remarks>
/// The resolver of these tests is a dictionary of module texts by name, each module placed at <c>lib/</c> and its name,
/// and it records every question it is asked: no file system, a module changed or removed between two entries by
/// changing the dictionary, and the file each <c>requires</c> counted from read off the record.
/// </remarks>
public class SessionModuleTests
{
	/// <summary>A module of one procedure, <c>shout</c>, that gives its text as <paramref name="body"/> says, on its third line.</summary>
	static string Shout(string body) => $"-- text\nprocedure shout(s as string) as string\n\treturn {body}\nend shout\n";

	/// <summary>
	/// A resolver over <paramref name="modules"/>: a name it holds is the module at <c>lib/name</c>, any other none. Each
	/// question goes into <paramref name="asked"/>, when given, as the name and the file it was asked from.
	/// </summary>
	static ModuleResolver Resolver(Dictionary<string, string> modules, List<(string Name, string RequiredBy)>? asked = null) =>
		(name, requiredBy) =>
		{
			asked?.Add((name, requiredBy));
			return modules.TryGetValue(name, out var text) ? new ScriptModule("lib/" + name, text) : null;
		};

	/// <summary>
	/// A module an entry requires stays for the entries after it, and is read again with each: an edit to it is in the
	/// next entry, with no <c>requires</c> again.
	/// </summary>
	/// <remarks>
	/// The module first gives its text in capitals, then, edited between the second entry and the third, in small letters
	/// with a mark: the third entry must say the edited result. Kept as text from the first load, it would say "A" twice.
	/// </remarks>
	[Test]
	public async Task An_edited_module_is_read_again_at_the_next_entry()
	{
		var output = new StringWriter { NewLine = "\n" };
		var modules = new Dictionary<string, string> { ["text.reqq"] = Shout("s.ToUpper()") };
		var session = new ReqqSession(new ReqqEngine { Output = output, Modules = Resolver(modules) });

		session.Run("""requires "text.reqq" """);
		session.Run("""shout("a")""");
		modules["text.reqq"] = Shout("""s.ToLower() || "!" """);
		session.Run("""shout("A")""");

		await Assert.That(output.ToString()).IsEqualTo("A\na!\n");
	}

	/// <summary>
	/// A compile-time error in a kept module, from an edit after the entry that required it, stops the next entry, and is
	/// placed in the module: its path, and its line counted from the module's first.
	/// </summary>
	/// <remarks>
	/// The edit makes the module's third line return a name nothing declares (RQ0100), at column 9, after a tab and
	/// <c>return </c>. The entry that meets it says "ran" if it runs, which it must not. Placed by the entry's text, the
	/// error would be past the end of its one line.
	/// </remarks>
	[Test]
	public async Task An_error_in_a_kept_module_names_the_module()
	{
		var output = new StringWriter();
		var modules = new Dictionary<string, string> { ["text.reqq"] = Shout("s") };
		var session = new ReqqSession(new ReqqEngine { Output = output, Modules = Resolver(modules) });

		session.Run("""requires "text.reqq" """);
		modules["text.reqq"] = Shout("nowhere");
		var result = session.Run("""say "ran" """);

		var diagnostic = result.Diagnostics.Single();
		await Assert.That((diagnostic.Id, diagnostic.Path, diagnostic.Line, diagnostic.Column)).IsEqualTo(("RQ0100", "lib/text.reqq", 3, 9));
		await Assert.That(output.ToString()).IsEqualTo("");
	}

	/// <summary>
	/// An entry that defines a procedure of a name a loaded module holds is RQ0198, as a script that does is, and names
	/// the entry as the other file; it does not run, and the module's procedure stays.
	/// </summary>
	/// <remarks>
	/// Unlike a procedure of an earlier entry, which an entry replaces, a module's is changed by editing the module: an
	/// entry that replaced it would be undone at the next entry, which reads the module again. The entry after the
	/// failed one calls <c>shout</c> and gets the module's capitals, not the failed entry's text unchanged.
	/// </remarks>
	[Test]
	public async Task An_entry_that_declares_a_name_a_module_holds_is_an_error()
	{
		var output = new StringWriter { NewLine = "\n" };
		var session = new ReqqSession(new ReqqEngine { Output = output, Modules = Resolver(new() { ["text.reqq"] = Shout("s.ToUpper()") }) });

		session.Run("""requires "text.reqq" """);
		var result = session.Run("""
			procedure shout(s as string) as string
				return s
			end shout
			""");
		session.Run("""shout("a")""");

		var diagnostic = result.Diagnostics.Single();
		await Assert.That(diagnostic.Id).IsEqualTo("RQ0198");
		await Assert.That(diagnostic.Message).Contains("the entry");
		await Assert.That(output.ToString()).IsEqualTo("A\n");
	}

	/// <summary>
	/// While a kept module is not found, an entry may define one of its names, as nothing holds it then; when the module is
	/// found again it replaces that definition, as a module replaces what entries defined of its names, but with the
	/// warning RQ9004, since no entry asked for the module this time. The entry still runs: an error would leave the
	/// session stuck, as no entry can take a kept procedure back.
	/// </summary>
	/// <remarks>
	/// The module's <c>shout</c> upper-cases; the entry's own, defined while the module is gone, lower-cases, so the output
	/// tells which one ran. With the module back, the next entry must run with exactly one diagnostic, the warning RQ9004
	/// placed in the module's file, and call the module's <c>shout</c>. The entry after that must run with none: the
	/// replacement is told once.
	/// </remarks>
	[Test]
	public async Task A_module_found_again_replaces_what_an_entry_defined_meanwhile_with_a_warning()
	{
		var output = new StringWriter { NewLine = "\n" };
		var modules = new Dictionary<string, string> { ["text.reqq"] = Shout("s.ToUpper()") };
		var session = new ReqqSession(new ReqqEngine { Output = output, Modules = Resolver(modules) });

		session.Run("""requires "text.reqq" """);
		modules.Clear();
		var defined = session.Run("procedure shout(s as string) as string\n\treturn s.ToLower()\nend shout\nsay shout(\"A\")");
		modules["text.reqq"] = Shout("s.ToUpper()");
		var back = session.Run("""say shout("b")""");
		var after = session.Run("""say shout("c")""");

		await Assert.That(defined.Diagnostics).IsEmpty();
		await Assert.That(back.Ran).IsTrue();
		await Assert.That(back.Diagnostics).Count().IsEqualTo(1);
		await Assert.That(back.Diagnostics[0].Id).IsEqualTo("RQ9004");
		await Assert.That(back.Diagnostics[0].Severity).IsEqualTo(ScriptSeverity.Warning);
		await Assert.That(back.Diagnostics[0].Path).IsEqualTo("lib/text.reqq");
		await Assert.That(after.Diagnostics).IsEmpty();
		await Assert.That(output.ToString()).IsEqualTo("a\nB\nC\n");
	}

	/// <summary>
	/// An entry that requires a kept module again, to bring it back, asked for it: the module replaces what an entry
	/// defined of its names while it was gone, as RQ9004 says otherwise, but with no warning, which would tell the user
	/// what they just asked for.
	/// </summary>
	/// <remarks>
	/// As in the test above, the entry's own <c>shout</c> lower-cases and the module's upper-cases. The entry that brings
	/// the module back says <c>requires</c> it in the same entry as the call: it must run with no diagnostic and call the
	/// module's <c>shout</c>.
	/// </remarks>
	[Test]
	public async Task Requiring_a_module_again_replaces_what_an_entry_defined_meanwhile_with_no_warning()
	{
		var output = new StringWriter { NewLine = "\n" };
		var modules = new Dictionary<string, string> { ["text.reqq"] = Shout("s.ToUpper()") };
		var session = new ReqqSession(new ReqqEngine { Output = output, Modules = Resolver(modules) });

		session.Run("""requires "text.reqq" """);
		modules.Clear();
		session.Run("procedure shout(s as string) as string\n\treturn s.ToLower()\nend shout");
		modules["text.reqq"] = Shout("s.ToUpper()");
		var back = session.Run("requires \"text.reqq\"\nsay shout(\"b\")");

		await Assert.That(back.Ran).IsTrue();
		await Assert.That(back.Diagnostics).IsEmpty();
		await Assert.That(output.ToString()).IsEqualTo("B\n");
	}

	/// <summary>
	/// A kept module the resolver does not find is left out of that entry only: the entries meanwhile run, with nothing of
	/// it, and once the resolver finds it again it is back, with no <c>requires</c> again. A file an editor holds while it
	/// saves, which a file resolver cannot read for a moment, is not lost to the session.
	/// </summary>
	/// <remarks>
	/// The module is removed from the dictionary after the entry that required it. The next entry, which does not use it,
	/// must run with no diagnostic; the one after, which calls its procedure, must fail to compile, as the procedure is
	/// gone with the module. The module is then put back, and the last entry's call must say its result: a session that
	/// forgot the module at the first miss would fail it, which is what makes this test fail if forgetting comes back.
	/// </remarks>
	[Test]
	public async Task A_kept_module_that_is_gone_is_back_when_found_again()
	{
		var output = new StringWriter { NewLine = "\n" };
		var modules = new Dictionary<string, string> { ["text.reqq"] = Shout("s.ToUpper()") };
		var session = new ReqqSession(new ReqqEngine { Output = output, Modules = Resolver(modules) });

		session.Run("""requires "text.reqq" """);
		modules.Clear();
		var still = session.Run("""say "still here" """);
		var gone = session.Run("""shout("a")""");
		modules["text.reqq"] = Shout("s.ToUpper()");
		var back = session.Run("""shout("b")""");

		await Assert.That(still.Diagnostics).IsEmpty();
		await Assert.That(gone.Ran).IsFalse();
		await Assert.That(back.Diagnostics).IsEmpty();
		await Assert.That(output.ToString()).IsEqualTo("still here\nB\n");
	}

	/// <summary>
	/// An entry's <c>requires</c> is asked from no file, as an entry has none, while the session has no <see cref="ReqqSession.Folder"/>, and a script's that <c>#load</c> runs
	/// (<see cref="ReqqSession.RunScript"/>) from the script's path; both stay in the session and are asked again, from
	/// the same file, with the next entry.
	/// </summary>
	/// <remarks>
	/// The resolver's record says which file each question counted from: <c>""</c> for the entry, so a file resolver takes
	/// the folder it was made for, and <c>scripts/main.reqq</c> for the script, so it takes the script's folder. The last
	/// entry asks both again, from where they were first asked. The script's own path is asked too, as required by itself,
	/// which is how the engine learns which file the script is; that question is no <c>requires</c> and is not kept.
	/// </remarks>
	[Test]
	public async Task An_entry_requires_from_no_file_and_a_loaded_script_from_its_own()
	{
		var asked = new List<(string Name, string RequiredBy)>();
		var modules = new Dictionary<string, string> { ["text.reqq"] = Shout("s"), ["more.reqq"] = "constant More = 1\n" };
		var session = new ReqqSession(new ReqqEngine { Output = TextWriter.Null, Modules = Resolver(modules, asked) });

		session.Run("""requires "text.reqq" """);
		session.RunScript("""requires "more.reqq" """, "scripts/main.reqq");
		asked.Clear();
		session.Run("More");

		await Assert.That(asked).IsEquivalentTo([("text.reqq", ""), ("more.reqq", "scripts/main.reqq")]);
	}

	/// <summary>
	/// With <see cref="ReqqSession.Folder"/> set, as a REPL's <c>#cd</c> does, an entry's <c>requires</c> counts from that folder, of a module and of a library,
	/// also in the code it interprets; and a module required before is asked for from the folder it was required in, so that leaving the folder neither
	/// loses it nor puts another of its name in its place.
	/// </summary>
	/// <remarks>
	/// The record of the questions says it all. The same name is required before the first folder is set, in it and in a second one, as each may have its own:
	/// so the last entry, which requires nothing, must ask for it from all three, and only once each. The kept question from no folder is the one to
	/// get wrong: it looks like an entry's own, and was asked from the folder of the moment. The library's resolver finds none, as only its question counts.
	/// </remarks>
	[Test]
	public async Task Entries_require_from_the_sessions_folder_and_keep_what_they_required_in_another()
	{
		var asked = new List<(string Name, string RequiredBy)>();
		var libraries = new List<string>();
		var engine = new ReqqEngine
		{
			Output = TextWriter.Null, Modules = Resolver(new() { ["text.reqq"] = Shout("s"), ["more.reqq"] = "constant More = 1\n" }, asked),
			Libraries = (_, requiredBy) =>
			{
				libraries.Add(requiredBy);
				return null;
			},
		};
		var session = new ReqqSession(engine);
		var root = Path.GetPathRoot(Path.GetTempPath())!;
		var (one, two) = (Path.Combine(root, "one"), Path.Combine(root, "two") + Path.DirectorySeparatorChar);

		session.Run("""requires "text.reqq" """);
		session.Folder = one;
		session.Run("shout(\"a\")");
		session.Run("""requires "text.reqq" """);
		session.Folder = two;
		session.Run("""requires "text.reqq" """);
		session.Run("""requires library "none.dll" """);
		asked.Clear();
		session.Run("1");
		await Assert.That(asked).IsEquivalentTo([("text.reqq", ""), ("text.reqq", one + Path.DirectorySeparatorChar), ("text.reqq", two)]);
		await Assert.That(libraries).IsEquivalentTo([two]);

		asked.Clear();
		session.Run("""interpret "requires \"more.reqq\"" """);
		await Assert.That(asked).Contains(("more.reqq", two));
		await Assert.That(() => session.Folder = "relative").Throws<ArgumentException>();
	}

	/// <summary>
	/// The code that a loaded script's procedure interprets requires from that script's file, also when an entry calls the procedure later, from another folder:
	/// the file the <c>interpret</c> is in, as in any script. It was asked from the entry, so beside a <c>#cd</c> the module was gone.
	/// </summary>
	/// <remarks>
	/// The path is asked as the host gave it, full or not: a <c>#load</c> gives it as typed, and no full one is known of a script with no <c>requires</c> of its own. The same
	/// procedure typed at the prompt has no file, so its code counts from the session's folder, though a loaded script calls it: that is the second question.
	/// </remarks>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task Code_a_loaded_procedure_interprets_requires_from_its_script(bool full)
	{
		const string Interprets = """
			procedure run()
				interpret "requires \"text.reqq\""
			end
			""";
		var asked = new List<(string Name, string RequiredBy)>();
		var session = new ReqqSession(new ReqqEngine { Output = TextWriter.Null, Modules = Resolver(new() { ["text.reqq"] = Shout("s") }, asked) });
		var root = Path.GetPathRoot(Path.GetTempPath())!;
		var script = full ? Path.Combine(root, "one", "tools.reqq") : "one/tools.reqq";
		var two = Path.Combine(root, "two") + Path.DirectorySeparatorChar;

		session.RunScript(Interprets, script);
		session.Folder = two;
		session.Run("run()");
		session.Run(Interprets);
		session.RunScript("run()", "three/main.reqq");

		await Assert.That(asked.Where(question => question.Name == "text.reqq").Distinct()).IsEquivalentTo([("text.reqq", script), ("text.reqq", two)]);
	}

	/// <summary>
	/// The file resolvers take a session's folder that is a drive's root, <c>/</c> or <c>C:\</c>, for that: it has no folder above it, and they fell back to the
	/// one they were made for.
	/// </summary>
	/// <remarks>
	/// No file can be made in the root itself, so the module is named by its whole way from there, and the resolver is made for another folder, where that
	/// way leads nowhere.
	/// </remarks>
	[Test]
	public async Task A_file_resolver_counts_from_a_root()
	{
		var folder = Directory.CreateTempSubdirectory("reqq").FullName;
		try
		{
			var file = Path.Combine(folder, "m.reqq");
			File.WriteAllText(file, "constant M = 1\n");
			var root = Path.GetPathRoot(file)!;

			var found = ModuleResolvers.Files(folder)(Path.GetRelativePath(root, file), root);

			await Assert.That(found?.Path).IsEqualTo(file);
		}
		finally
		{
			Directory.Delete(folder, recursive: true);
		}
	}

	/// <summary>
	/// The code of an <c>interpret</c> may <c>requires</c> a module, asked from the file the <c>interpret</c> is in, and
	/// sees what the module holds, on both tiers: the code is compiled when the <c>interpret</c> runs, by the host, with
	/// the script's resolver.
	/// </summary>
	/// <remarks>
	/// The script is at <c>app/main.reqq</c>; the code requires <c>text.reqq</c> and calls its procedure. The record must
	/// hold that question from <c>app/main.reqq</c>, the file a file resolver would count from, and the code must say the
	/// procedure's result. The two tiers forced, as the conformance suite runs them, as each passes the interpret's place
	/// its own way.
	/// </remarks>
	[Test]
	[Arguments(ExecutionTier.Interpreter)]
	[Arguments(ExecutionTier.Compiled)]
	public async Task Interpreted_code_requires_from_the_file_of_the_interpret(ExecutionTier tier)
	{
		var asked = new List<(string Name, string RequiredBy)>();
		var output = new StringWriter { NewLine = "\n" };
		var engine = new ReqqEngine { Output = output, Tier = tier, Modules = Resolver(new() { ["text.reqq"] = Shout("s.ToUpper()") }, asked) };

		var result = engine.Run("""interpret "requires \"text.reqq\"; say shout(\"a\")" """, "app/main.reqq");

		await Assert.That(result.Diagnostics).IsEmpty();
		await Assert.That(output.ToString()).IsEqualTo("A\n");
		await Assert.That(asked).Contains(("text.reqq", "app/main.reqq"));
	}

	/// <summary>
	/// A session whose engine loads no modules makes an entry's <c>requires</c> RQ0046, as a script's is, and the entry
	/// does not run.
	/// </summary>
	/// <remarks>The entry would say "ran" if it ran: the sandbox's default, which the transcripts cannot show, as their engine always has a resolver.</remarks>
	[Test]
	public async Task Without_a_resolver_an_entry_requires_is_an_error()
	{
		var output = new StringWriter();
		var result = new ReqqSession(new ReqqEngine { Output = output }).Run("""
			requires "text.reqq"
			say "ran"
			""");

		await Assert.That(string.Join(" ", result.Diagnostics.Select(d => d.Id))).IsEqualTo("RQ0046");
		await Assert.That(output.ToString()).IsEqualTo("");
	}

	/// <summary>
	/// Completion offers a loaded module's procedures and constants with the session's own, each with its first line, so
	/// a REPL user sees what a <c>requires</c> brought in.
	/// </summary>
	/// <remarks>
	/// After the entry that requires the module, completing <c>sh</c> must offer <c>shout</c> as a procedure, with the line
	/// that declares it as its detail.
	/// </remarks>
	[Test]
	public async Task Completion_offers_a_module_s_procedures()
	{
		var session = new ReqqSession(new ReqqEngine { Output = TextWriter.Null, Modules = Resolver(new() { ["text.reqq"] = Shout("s") }) });
		session.Run("""requires "text.reqq" """);

		var item = session.Complete("sh", 2).Items.Single(i => i.Text == "shout");

		await Assert.That(item.Kind).IsEqualTo(ScriptCompletionKind.Procedure);
		await Assert.That(item.Detail).IsEqualTo("procedure shout(s as string) as string");
	}
}
