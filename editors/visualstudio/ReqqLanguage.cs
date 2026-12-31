using System.Runtime.InteropServices;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.TextManager.Interop;

namespace Reqq.VisualStudio;

/// <summary>Reqq as a language of Visual Studio's, which gives it settings of its own (<i>Tools > Options > Languages</i>). Without it a script has those of plain text, whose brackets don't close themselves.</summary>
/// <remarks>Does nothing itself: the colors are the grammar's, and the rest is the language server's.</remarks>
[Guid("c3d8b7a1-5e42-4f6d-9b0e-2a7f61d4c853")]
sealed class ReqqLanguage : IVsLanguageInfo
{
	public const string Name = "Reqq";

	public int GetLanguageName(out string name)
	{
		name = Name;
		return VSConstants.S_OK;
	}

	public int GetFileExtensions(out string extensions)
	{
		extensions = ".reqq";
		return VSConstants.S_OK;
	}

	public int GetColorizer(IVsTextLines buffer, out IVsColorizer? colorizer)
	{
		colorizer = null;
		return VSConstants.E_NOTIMPL;
	}

	public int GetCodeWindowManager(IVsCodeWindow window, out IVsCodeWindowManager? manager)
	{
		manager = null;
		return VSConstants.E_NOTIMPL;
	}
}
