using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Reqq.Hosting;
using Reqq.Runtime;

namespace Reqq.Conformance;

/// <summary>
/// Makes the pages of the API reference, <c>docs/api/</c>, from the XML comments: a page for each public type (but one hidden from editors, which only a built program calls) of
/// <c>Reqq.Hosting</c>, and for the two exceptions of <c>Reqq.Runtime</c> that a host catches. The signatures come from the assembly,
/// as the compiler's XML file has none.
/// </summary>
/// <remarks>
/// The pages are in Git, so that they can be read and linked to on GitHub as the others are; that they are as the comments say is
/// a test's to check (<see cref="DocumentationTests.The_API_reference_is_what_the_comments_say"/>).
/// </remarks>
static partial class ApiReference
{
	/// <summary>Where the types of .NET are described: a name of it, in lower case, behind this is its page.</summary>
	const string DotNet = "https://learn.microsoft.com/dotnet/api/";

	const BindingFlags Declared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

	static readonly Type[] types = [.. typeof(ReqqEngine).Assembly.GetExportedTypes().Where(type => !type.IsDefined(typeof(System.ComponentModel.EditorBrowsableAttribute), false)), typeof(ReqqException), typeof(ReqqCanceledException)];

	static readonly NullabilityInfoContext nullability = new();

	/// <summary>The pages by their file names, each with its text.</summary>
	public static Dictionary<string, string> Pages(string docs)
	{
		var comments = new Dictionary<string, XElement>();
		foreach (var assembly in types.Select(type => type.Assembly).Distinct())
			foreach (var member in XDocument.Load(Path.ChangeExtension(assembly.Location, ".xml"), LoadOptions.PreserveWhitespace).Descendants("member"))
				comments.Add(member.Attribute("name")!.Value, member);

		var writer = new Writer(comments, new()
		{
			["language design"] = Sections(docs, "language-design.md"),
			[".NET interop"] = Sections(docs, "dotnet-interop.md"),
			["numeric model"] = Sections(docs, "numeric-model.md"),
		});
		var pages = types.ToDictionary(FileOf, writer.Page);
		pages.Add("README.md", writer.Overview());
		return pages;
	}

	static string FileOf(Type type) => type.Name.ToLowerInvariant() + ".md";

	/// <summary>The anchors of a design note's numbered sections, by number: the comments name them as §12.</summary>
	static Dictionary<string, string> Sections(string docs, string note) =>
		Section().Matches(File.ReadAllText(Path.Combine(docs, "design", note)).Replace("\r\n", "\n"))
			.ToDictionary(heading => heading.Groups[1].Value, heading => $"../design/{note}#{Regex.Replace(heading.Groups[0].Value[3..].ToLowerInvariant(), @"[^\w -]", "").Replace(' ', '-')}");

	[GeneratedRegex(@"^## (\d+)\. .+$", RegexOptions.Multiline)]
	private static partial Regex Section();

	/// <summary>The name of <paramref name="member"/> in the XML file: <c>M:Reqq.Hosting.ReqqEngine.Allow(System.ReadOnlySpan{System.Type})</c>.</summary>
	static string Id(MemberInfo member)
	{
		return member switch
		{
			Type type => "T:" + type.FullName,
			PropertyInfo => $"P:{member.DeclaringType!.FullName}.{member.Name}",
			FieldInfo => $"F:{member.DeclaringType!.FullName}.{member.Name}",
			MethodBase method => $"M:{member.DeclaringType!.FullName}.{member.Name.Replace('.', '#')}{(method.IsGenericMethod ? $"``{method.GetGenericArguments().Length}" : "")}" +
				(method.GetParameters() is { Length: > 0 } parameters ? $"({string.Join(",", parameters.Select(parameter => Name(parameter.ParameterType)))})" : ""),
			_ => throw new InvalidOperationException($"The API reference has no place for {member}."),
		};

		static string Name(Type type) =>
			type.IsGenericMethodParameter ? "``" + type.GenericParameterPosition
			: type.IsGenericParameter ? "`" + type.GenericParameterPosition
			: type.IsArray ? Name(type.GetElementType()!) + "[]"
			: type.IsByRef ? Name(type.GetElementType()!) + "@"
			: type.IsGenericType ? $"{type.GetGenericTypeDefinition().FullName!.Split('`')[0]}{{{string.Join(",", type.GetGenericArguments().Select(Name))}}}"
			: type.FullName!;
	}

	/// <summary>Writes C#, as a reader would have written it.</summary>
	static class Signature
	{
		public static string Of(MemberInfo member) => member switch
		{
			Type type => OfType(type),
			ConstructorInfo constructor => $"public {constructor.DeclaringType!.Name}({Parameters(constructor)})",
			MethodInfo method => $"public {Modifiers(method)}{Name(nullability.Create(method.ReturnParameter))} {method.Name}{TypeParameters(method)}({Parameters(method)})",
			PropertyInfo property => $"public {Modifiers(property.GetMethod!)}{Name(nullability.Create(property))} {property.Name} {{ get; {Setter(property)}}}",
			FieldInfo { IsLiteral: true } constant => $"public const {Name(constant.FieldType)} {constant.Name} = {Value(constant.GetRawConstantValue(), constant.FieldType)}",
			_ => throw new InvalidOperationException($"The API reference has no signature for {member}."),
		};

		static string OfType(Type type)
		{
			if (type.BaseType == typeof(MulticastDelegate))
			{
				var invoke = type.GetMethod("Invoke")!;
				return $"public delegate {Name(nullability.Create(invoke.ReturnParameter))} {type.Name}({Parameters(invoke)})";
			}

			var kind = type.IsEnum ? "enum" : type.IsValueType ? "readonly struct" : type is { IsAbstract: true, IsSealed: true } ? "static class" : "sealed class";
			if (!type.IsEnum && type.IsValueType && !type.IsDefined(typeof(System.Runtime.CompilerServices.IsReadOnlyAttribute)) || type is { IsClass: true, IsSealed: false })
				throw new InvalidOperationException($"The API reference has no signature for a type such as {type}.");
			var bases = type.IsEnum ? [] : (type.BaseType == typeof(object) || type.IsValueType ? [] : new[] { type.BaseType!.Name }).Concat(type.GetInterfaces().Except(type.BaseType!.GetInterfaces()).Select(each => each.Name));
			var list = string.Join(", ", bases);
			return $"public {kind} {type.Name}{(list.Length > 0 ? " : " + list : "")}";
		}

		static string Modifiers(MethodInfo method) =>
			method.IsStatic ? "static " : method.IsVirtual && !method.IsFinal && method.GetBaseDefinition() != method ? "override " : "";

		static string Setter(PropertyInfo property) =>
			property.SetMethod is not { IsPublic: true } setter ? ""
			: setter.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(System.Runtime.CompilerServices.IsExternalInit)) ? "init; " : "set; ";

		static string TypeParameters(MethodInfo method) => method.IsGenericMethod ? $"<{string.Join(", ", method.GetGenericArguments().Select(each => each.Name))}>" : "";

		static string Parameters(MethodBase method) => string.Join(", ", method.GetParameters().Select(parameter =>
			(parameter.IsDefined(typeof(System.Runtime.CompilerServices.ParamCollectionAttribute)) || parameter.IsDefined(typeof(ParamArrayAttribute)) ? "params " : "") +
			$"{Name(nullability.Create(parameter))} {parameter.Name}{(parameter.HasDefaultValue ? " = " + Value(parameter.DefaultValue, parameter.ParameterType) : "")}"));

		static string Value(object? value, Type type) => value switch
		{
			null => type.IsValueType ? "default" : "null",
			string text => $"\"{text}\"",
			bool flag => flag ? "true" : "false",
			_ => Convert.ToString(value, CultureInfo.InvariantCulture)!,
		};

		static string Name(NullabilityInfo info)
		{
			var mark = !info.Type.IsValueType && info.ReadState == NullabilityState.Nullable ? "?" : "";
			if (info.ElementType is { } element)
				return $"{Name(element)}[]{mark}";
			return info.GenericTypeArguments.Length > 0 && Nullable.GetUnderlyingType(info.Type) is null
				? $"{info.Type.Name.Split('`')[0]}<{string.Join(", ", info.GenericTypeArguments.Select(Name))}>{mark}"
				: Name(info.Type) + mark;
		}

		static string Name(Type type) =>
			Nullable.GetUnderlyingType(type) is { } underlying ? Name(underlying) + "?"
			: type == typeof(void) ? "void" : type == typeof(object) ? "object" : type == typeof(string) ? "string" : type == typeof(bool) ? "bool"
			: type == typeof(int) ? "int" : type == typeof(long) ? "long" : type == typeof(double) ? "double" : type.Name;
	}

	/// <summary>Writes the pages.</summary>
	sealed partial class Writer(Dictionary<string, XElement> comments, Dictionary<string, Dictionary<string, string>> notes)
	{
		public string Overview()
		{
			var text = new StringBuilder("""
				# API reference

				The types a .NET program uses to run Reqq scripts, made from the comments in the source. Start with
				[Run a script from C#](../hosting/run-a-script.md) to see them at work.

				The types are in the namespace `Reqq.Hosting`, but for the two exceptions, which are in `Reqq.Runtime`.

				| Type | |
				|---|---|

				""");
			foreach (var type in types.OrderBy(type => type.Name, StringComparer.Ordinal))
				text.Append($"| [`{type.Name}`]({FileOf(type)}) | {Text(First(Comment(type).Element("summary")!)).Replace("|", "\\|")} |\n");
			return text.ToString();
		}

		public string Page(Type type)
		{
			var text = new StringBuilder($"# {type.Name}\n");
			Describe(text, type);
			if (type.IsEnum)
			{
				text.Append("\n## Values\n\n");
				foreach (var field in type.GetFields(Declared).Where(field => field.IsLiteral))
					text.Append($"- `{field.Name}` ({Convert.ToInt64(field.GetRawConstantValue(), CultureInfo.InvariantCulture)}): {Text(Comment(field).Element("summary")!)}\n");
				return text.ToString();
			}

			if (type.BaseType == typeof(MulticastDelegate))
				return text.ToString();
			Members("Constructors", type.GetConstructors(Declared));
			Members("Fields", type.GetFields(Declared));
			Members("Properties", type.GetProperties(Declared));
			Members("Methods", type.GetMethods(Declared).Where(method => !method.IsSpecialName));
			return text.ToString();

			// The overloads of a method share a heading, so that a link to it needs no number.
			void Members(string title, IEnumerable<MemberInfo> members)
			{
				var groups = members.GroupBy(member => member is ConstructorInfo ? type.Name : member.Name).OrderBy(group => group.Key, StringComparer.Ordinal).ToArray();
				if (groups.Length == 0)
					return;
				text.Append($"\n## {title}\n");
				foreach (var group in groups)
				{
					text.Append($"\n### {group.Key}\n");
					foreach (var member in group.OrderBy(member => (member as MethodBase)?.GetParameters().Length).ThenBy(Id, StringComparer.Ordinal))
						Describe(text, member);
				}
			}
		}

		/// <summary>The signature of <paramref name="member"/> and all its comment says.</summary>
		void Describe(StringBuilder text, MemberInfo member)
		{
			var comment = Comment(member);
			text.Append($"\n```csharp\n{Signature.Of(member)}\n```\n");
			Paragraphs(comment.Element("summary"));
			// The parameters of a primary constructor are in its type's comment.
			if (member is not Type || member is Type { BaseType: var parent } && parent == typeof(MulticastDelegate))
			{
				List("typeparam");
				List("param");
			}

			if (comment.Element("returns") is { } returns)
				text.Append($"\nReturns: {Text(returns)}\n");
			var exceptions = comment.Elements("exception").ToArray();
			if (exceptions.Length > 0)
				text.Append("\nThrows:\n\n").AppendJoin("", exceptions.Select(each => $"- {Reference(each.Attribute("cref")!.Value)}: {Text(each)}\n"));
			Paragraphs(comment.Element("remarks"));

			void List(string kind)
			{
				var each = comment.Elements(kind).ToArray();
				if (each.Length > 0)
					text.Append('\n').AppendJoin("", each.Select(one => $"- `{one.Attribute("name")!.Value}`: {Text(one)}\n"));
			}

			// What is outside a <para> is a paragraph of its own, up to the next.
			void Paragraphs(XElement? element)
			{
				var loose = new XElement("para");
				foreach (var node in element?.Nodes() ?? [])
					if (node is XElement { Name.LocalName: "para" or "code" } block)
					{
						Paragraph(loose);
						loose.RemoveNodes();
						if (block.Name.LocalName == "para")
							Paragraph(block);
						else
							text.Append($"\n```csharp\n{Unindented(block.Value)}\n```\n");
					}
					else
						loose.Add(node);
				Paragraph(loose);
			}

			void Paragraph(XElement paragraph)
			{
				if (Text(paragraph) is { Length: > 0 } words)
					text.Append($"\n{words}\n");
			}
		}

		/// <summary>The comment of <paramref name="member"/>. A public member without one is an error, as its page would be empty.</summary>
		XElement Comment(MemberInfo member)
		{
			if (comments.TryGetValue(Id(member), out var comment) && comment.Element("inheritdoc") is null)
				return comment;
			return member switch
			{
				// One the compiler makes, or a primary one, whose parameters are in the type's comment.
				ConstructorInfo => new XElement("member", new XElement("summary", $"Makes a {member.DeclaringType!.Name}."), comments[Id(member.DeclaringType!)].Elements("param")),
				MethodInfo { Name: "ToString" } => new XElement("member", new XElement("summary", "The value as a text, for a log or a debugger.")),
				_ => throw new InvalidOperationException($"{Id(member)} has no comment."),
			};
		}

		/// <summary>A comment's text as Markdown, on one line.</summary>
		string Text(XElement element)
		{
			var text = new StringBuilder();
			foreach (var node in element.Nodes())
				text.Append(node switch
				{
					XText plain => Plain(plain.Value),
					XElement { Name.LocalName: "see" } see when see.Attribute("cref") is { } cref => Reference(cref.Value),
					XElement { Name.LocalName: "see" } see => $"`{see.Attribute("langword")!.Value}`",
					XElement { Name.LocalName: "paramref" or "typeparamref" } name => $"`{name.Attribute("name")!.Value}`",
					XElement { Name.LocalName: "c" } code => Code(code.Value),
					XElement { Name.LocalName: "i" } italic => $"*{Text(italic)}*",
					XElement { Name.LocalName: "para" } paragraph => Text(paragraph) + " ",
					XElement other => throw new InvalidOperationException($"The API reference does not know <{other.Name}>."),
					_ => "",
				});
			return Blanks().Replace(text.ToString(), " ").Trim();
		}

		static string Code(string code) => code.Contains('`') ? $"`` {code} ``" : $"`{code}`";

		/// <summary>Text with what Markdown would read as its own escaped, and links where it names a design note's section or an error.</summary>
		string Plain(string text)
		{
			text = Special().Replace(text, "\\$0");
			text = Note().Replace(text, note => notes[note.Groups[1].Value].TryGetValue(note.Groups[2].Value, out var link)
				? $"[{note.Groups[1].Value} §{note.Groups[2].Value}]({link})"
				: throw new InvalidOperationException($"No design note has the section of '{note.Value}'."));
			return Diagnostic().Replace(text, "[$0](../diagnostics/$0.md)");
		}

		/// <summary>The first sentence of a summary: up to a full stop, or a colon, with a blank after it.</summary>
		static XElement First(XElement summary)
		{
			var first = new XElement("summary");
			foreach (var node in summary.Nodes())
			{
				if (node is XText text && SentenceEnd().Match(text.Value) is { Success: true } end)
				{
					first.Add(new XText(text.Value[..end.Index] + "."));
					break;
				}

				first.Add(node);
			}

			return first;
		}

		/// <summary>A link to what a <c>cref</c> names, if it has a page.</summary>
		static string Reference(string cref)
		{
			var name = cref[2..].Split('(')[0];
			var type = cref[0] == 'T' ? name : name[..name.LastIndexOf('.')];
			var member = cref[0] == 'T' ? "" : name[(name.LastIndexOf('.') + 1)..].Split('`')[0];
			var typeName = type[(type.LastIndexOf('.') + 1)..].Split('`')[0];
			if (types.FirstOrDefault(each => each.FullName == type) is { } own)
			{
				var isValue = own.IsEnum && member.Length > 0;
				var shown = member is "" or "#ctor" ? typeName : isValue || member == "Of" ? $"{typeName}.{member}" : member;
				return $"[`{shown}`]({FileOf(own)}{(member.Length == 0 || isValue ? "" : "#" + (member == "#ctor" ? typeName : member).ToLowerInvariant())})";
			}

			var text = member.Length == 0 ? typeName : $"{typeName}.{member}";
			return type.StartsWith("System.", StringComparison.Ordinal)
				? $"[`{text}`]({DotNet}{(member.Length == 0 ? type : $"{type}.{member}").Replace('`', '-').ToLowerInvariant()})"
				: throw new InvalidOperationException($"The comment names {cref}, which a reader of the API reference can't look up.");
		}

		static string Unindented(string code)
		{
			var lines = code.Replace("\r\n", "\n").Trim('\n').TrimEnd().Split('\n');
			var indent = lines.Where(line => line.Trim().Length > 0).Min(line => line.Length - line.TrimStart().Length);
			return string.Join("\n", lines.Select(line => line.Length >= indent ? line[indent..] : ""));
		}

		[GeneratedRegex(@"\s+")]
		private static partial Regex Blanks();

		[GeneratedRegex(@"[\\`*_<\[\]]")]
		private static partial Regex Special();

		[GeneratedRegex(@"(language design|\.NET interop|numeric model)\s+§(\d+)")]
		private static partial Regex Note();

		[GeneratedRegex(@"\bRQ\d{4}\b")]
		private static partial Regex Diagnostic();

		[GeneratedRegex(@"[.:](?=\s|$)")]
		private static partial Regex SentenceEnd();
	}
}
