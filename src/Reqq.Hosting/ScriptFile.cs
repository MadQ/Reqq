namespace Reqq.Hosting;

/// <summary>
/// A script or a module beside the one an editor asks about, which may name what that one declares (<see cref="ReqqEngine.FindReferences"/>,
/// <see cref="ReqqEngine.Rename"/>).
/// </summary>
/// <param name="path">Where it is, as the engine's <see cref="ReqqEngine.Modules"/> spells it. Not empty.</param>
/// <param name="source">Its text, which counts where another script requires it too, whatever <see cref="ReqqEngine.Modules"/> gives.</param>
public sealed class ScriptFile(string path, string source)
{
	/// <summary>Where it is.</summary>
	public string Path { get; } = path is null ? throw new ArgumentNullException(nameof(path))
		: path.Length == 0 ? throw new ArgumentException("A script that others may require has a path.", nameof(path))
		: path;

	/// <summary>Its text.</summary>
	public string Source { get; } = source ?? throw new ArgumentNullException(nameof(source));

	/// <summary>Libraries that it has without a <c>requires library</c>, as for <see cref="ReqqEngine.Build"/>; null for none.</summary>
	/// <remarks>
	/// They are asked for each time the script is compiled, right before that, and only then. So a host whose <see cref="ReqqEngine.Libraries"/> or
	/// <see cref="ReqqEngine.Packages"/> answers differently for each script hears here which one is next.
	/// </remarks>
	public IEnumerable<ScriptLibrary>? References { get; init; }
}
