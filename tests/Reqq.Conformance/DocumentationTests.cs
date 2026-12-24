using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Reqq.Conformance;

/// <summary>
/// What holds the documentation together: its tree (<c>docs/toc.json</c>), its links, and the pieces of the samples it shows.
/// None of it needs Reqq to run, but all of it breaks silently when a page moves or a sample changes, on GitHub and on the
/// site (<c>site/</c>) alike. That the samples do what the pages say is checked by <see cref="ConformanceTests"/>.
/// </summary>
public partial class DocumentationTests
{
	static readonly string Docs = Path.Combine(ConformanceRunner.RepositoryRoot(), "docs");

	/// <summary>
	/// Every page is in the tree, once, and the tree has no page that is not there: a page that is missing is written and never
	/// found, and one that is gone stops the site's build, which these tests do not run. The words of a page's index entries that
	/// name a heading must name one it has. The map for contributors (<c>docs/README.md</c>), the owner's notes and the session handoff are not for the site.
	/// </summary>
	[Test]
	public async Task Every_page_is_in_the_tree_once()
	{
		using var tree = JsonDocument.Parse(File.ReadAllText(Path.Combine(Docs, "toc.json")));
		List<string> listed = [], wrong = [];
		Walk(tree.RootElement);
		var pages = Pages().Where(page => page is not ("README.md" or "ScratchPad.md") && !page.StartsWith("sessions/", StringComparison.Ordinal)).ToHashSet();

		wrong.AddRange(pages.Except(listed).Select(page => $"{page} is not in toc.json"));
		wrong.AddRange(listed.Where(page => !pages.Contains(page)).Select(page => $"{page} is in toc.json and does not exist"));
		wrong.AddRange(listed.GroupBy(page => page).Where(page => page.Count() > 1).Select(page => $"{page.Key} is in toc.json more than once"));
		await Assert.That(wrong).IsEmpty();

		void Walk(JsonElement items)
		{
			foreach (var item in items.EnumerateArray())
				if (item.TryGetProperty("items", out var children))
					Walk(children);
				else if (item.TryGetProperty("folder", out var folder))
					listed.AddRange(Pages().Where(page => page.StartsWith(folder.GetString() + "/", StringComparison.Ordinal)));
				else
				{
					var page = item.GetProperty("page").GetString()!;
					listed.Add(page);
					if (item.TryGetProperty("words", out var words) && File.Exists(Path.Combine(Docs, page)))
						wrong.AddRange(words.EnumerateObject().Where(word => word.Value.GetString() is { Length: > 0 } anchor && !Anchors(page).Contains(anchor))
							.Select(word => $"toc.json: '{word.Name}' is at #{word.Value.GetString()}, which {page} does not have"));
				}
		}
	}

	/// <summary>
	/// Every relative link in the documentation leads to a file that is there, and to a heading it has. A heading is renamed far more often than the
	/// pages that link to it are read, and a link to a heading that is gone still opens the page, at its top, so nobody notices.
	/// </summary>
	/// <remarks>Links in code, in a fence or between backticks, are text. A heading's anchor is the one GitHub gives it, which the site's are the same as.</remarks>
	[Test]
	public async Task Every_link_leads_somewhere()
	{
		List<string> broken = [];
		foreach (var page in Pages().Where(page => page != "ScratchPad.md"))
			foreach (Match link in Link().Matches(Code().Replace(File.ReadAllText(Path.Combine(Docs, page)), "")))
			{
				var (path, anchor) = (Uri.UnescapeDataString(link.Groups[1].Value), link.Groups[2].Value);
				var target = path.Length == 0 ? page : Path.GetRelativePath(Docs, Path.GetFullPath(Path.Combine(Docs, Path.GetDirectoryName(page)!, path))).Replace('\\', '/');
				var file = Path.Combine(Docs, target);
				if (!File.Exists(file) && !Directory.Exists(file))
					broken.Add($"{page}: {link.Groups[0].Value} is not there");
				else if (anchor.Length > 0 && target.EndsWith(".md", StringComparison.Ordinal) && !Anchors(target).Contains(anchor))
					broken.Add($"{page}: {link.Groups[0].Value} has no such heading");
			}

		await Assert.That(broken).IsEmpty();
	}

	/// <summary>
	/// A piece of a sample that a page shows (<see cref="ConformanceRunner.Excerpt"/>) is in the sample, word for word: the sample is run by
	/// <see cref="SampleTests"/>, the piece is not, so a change to the sample alone would leave the page showing code that is gone.
	/// </summary>
	[Test]
	public async Task A_piece_of_a_sample_is_in_the_sample()
	{
		List<string> wrong = [];
		foreach (var page in Pages())
			foreach (Match piece in ConformanceRunner.Excerpt().Matches(File.ReadAllText(Path.Combine(Docs, page)).Replace("\r\n", "\n")))
			{
				var file = Path.Combine(ConformanceRunner.RepositoryRoot(), piece.Groups[1].Value);
				if (!File.Exists(file) || !File.ReadAllText(file).Replace("\r\n", "\n").Contains(piece.Groups[2].Value, StringComparison.Ordinal))
					wrong.Add($"{page}: {piece.Groups[1].Value} does not have\n{piece.Groups[2].Value}");
			}

		await Assert.That(wrong).IsEmpty();
	}

	/// <summary>
	/// The C# of the pages on embedding (<c>docs/hosting/</c>) is in the examples of <c>samples/Embed</c>, which compile, but for the
	/// indentation it has there; and the output a page shows below a piece is in what that example writes, whole lines of it. A fence of C# that
	/// names no example is wrong too: nothing would check it. The examples run at the same time, as they share nothing.
	/// </summary>
	[Test]
	public async Task The_embedding_pages_show_code_that_runs()
	{
		var written = new Dictionary<string, string>();
		await Task.WhenAll(Reqq.Samples.Embed.Examples.All.Select(async example =>
		{
			var output = new StringWriter { NewLine = "\n" };
			await Task.Run(() => example.Value(output));
			lock (written)
				written.Add(example.Key, "\n" + output.ToString().Replace("\r\n", "\n"));
		}));

		List<string> wrong = [];
		foreach (var page in Pages().Where(page => page.StartsWith("hosting/", StringComparison.Ordinal)))
		{
			var text = File.ReadAllText(Path.Combine(Docs, page)).Replace("\r\n", "\n");
			var pieces = ConformanceRunner.CSharpPiece().Matches(text);
			if (pieces.Count != CSharpFence().Count(text))
				wrong.Add($"{page}: {CSharpFence().Count(text) - pieces.Count} C# fences without '<!-- from: samples/Embed/… -->' above them");
			foreach (Match piece in pieces)
			{
				var file = Path.Combine(ConformanceRunner.RepositoryRoot(), piece.Groups[1].Value);
				var source = File.Exists(file) ? "\n" + File.ReadAllText(file).Replace("\r\n", "\n") : "";
				if (!Enumerable.Range(0, 5).Any(tabs => source.Contains("\n" + LineStart().Replace(piece.Groups[3].Value, new string('\t', tabs)), StringComparison.Ordinal)))
					wrong.Add($"{page}: {piece.Groups[1].Value} does not have\n{piece.Groups[3].Value}");
				if (piece.Groups[4].Success && !(written.TryGetValue(piece.Groups[2].Value, out var output) && output.Contains("\n" + piece.Groups[4].Value, StringComparison.Ordinal)))
					wrong.Add($"{page}: {piece.Groups[2].Value} does not write\n{piece.Groups[4].Value}");
			}
		}

		await Assert.That(wrong).IsEmpty();
	}

	/// <summary>
	/// The API reference (<c>docs/api/</c>) is what the XML comments and the signatures in the source say: the pages are made from them
	/// (<see cref="ApiReference"/>), and a change to a comment alone would leave its page as it was. A page of a type that is gone is wrong too.
	/// With the environment variable <c>REQQ_UPDATE_API</c> set to anything, this test writes the pages instead.
	/// </summary>
	[Test]
	public async Task The_API_reference_is_what_the_comments_say()
	{
		var folder = Path.Combine(Docs, "api");
		var pages = ApiReference.Pages(Docs);
		if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("REQQ_UPDATE_API")))
		{
			Directory.CreateDirectory(folder);
			foreach (var file in Directory.EnumerateFiles(folder, "*.md").Where(file => !pages.ContainsKey(Path.GetFileName(file))))
				File.Delete(file);
			foreach (var (name, text) in pages)
				File.WriteAllText(Path.Combine(folder, name), text);
		}

		var wrong = Directory.EnumerateFiles(folder, "*.md").Select(file => Path.GetFileName(file)).Union(pages.Keys)
			.Where(name => !pages.TryGetValue(name, out var text) || !File.Exists(Path.Combine(folder, name)) || File.ReadAllText(Path.Combine(folder, name)).Replace("\r\n", "\n") != text);
		await Assert.That(wrong).IsEmpty().Because("the comments changed: run this test with REQQ_UPDATE_API=1 to make docs/api/ again");
	}

	/// <summary>The start of a fence of C#.</summary>
	[GeneratedRegex("^```csharp$", RegexOptions.Multiline)]
	private static partial Regex CSharpFence();

	/// <summary>The start of a line that has something on it: an empty one is not indented.</summary>
	[GeneratedRegex(@"^(?=[^\n])", RegexOptions.Multiline)]
	private static partial Regex LineStart();
	/// <summary>Every Markdown file under <c>docs/</c>, by its path from there.</summary>
	static IEnumerable<string> Pages() =>
		Directory.EnumerateFiles(Docs, "*.md", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(Docs, file).Replace('\\', '/')).Order(StringComparer.Ordinal);

	static readonly System.Collections.Concurrent.ConcurrentDictionary<string, HashSet<string>> anchors = new();

	/// <summary>
	/// The anchors of <paramref name="page"/>'s headings, as GitHub makes them: lower case, letters, digits, hyphens and underscores only, a hyphen for each blank,
	/// and a number after one the page has already.
	/// </summary>
	static HashSet<string> Anchors(string page) => anchors.GetOrAdd(page, static page =>
	{
		HashSet<string> found = [];
		foreach (Match heading in Heading().Matches(Fence().Replace(File.ReadAllText(Path.Combine(Docs, page)).Replace("\r\n", "\n"), "")))
		{
			var anchor = new StringBuilder();
			// A link in a heading shows its text alone.
			foreach (var c in Regex.Replace(heading.Groups[1].Value.Trim(), @"\[([^\]]*)\]\([^)]*\)", "$1").ToLowerInvariant())
				if (c == ' ')
					anchor.Append('-');
				else if (char.IsLetterOrDigit(c) || c is '-' or '_')
					anchor.Append(c);
			var name = anchor.ToString();
			for (var again = 1; !found.Add(name); again++)
				name = $"{anchor}-{again}";
		}
		return found;
	});

	[GeneratedRegex(@"\]\((?![a-z]+:)([^)#\s]*)(?:#([^)\s]*))?\)")]
	private static partial Regex Link();

	[GeneratedRegex(@"^#{1,6} (.+)$", RegexOptions.Multiline)]
	private static partial Regex Heading();

	[GeneratedRegex(@"^[ \t]*(`{3,})[^\n]*\n.*?^[ \t]*\1[ \t]*$", RegexOptions.Multiline | RegexOptions.Singleline)]
	private static partial Regex Fence();

	/// <summary>A fence, or code between backticks.</summary>
	[GeneratedRegex(@"^[ \t]*(`{3,})[^\n]*\n.*?^[ \t]*\1[ \t]*\r?$|(`+)(?!`).+?(?<!`)\2(?!`)", RegexOptions.Multiline | RegexOptions.Singleline)]
	private static partial Regex Code();
}
