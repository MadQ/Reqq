using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.TextManager.Interop;

namespace Reqq.VisualStudio;

/// <summary>What the user set for Reqq in <i>Tools > Options > Languages</i> and Visual Studio's client for language servers doesn't look at: whether menus open by themselves.</summary>
/// <remarks>Kept here, as a request can come on any thread, and the options can only be read on the main one.</remarks>
sealed class ReqqPreferences : IVsTextManagerEvents2
{
	static ReqqPreferences? listening;

	// Until they are read, as they are when nobody changed them.
	static volatile bool listMembers = true, listParameters = true;

	/// <summary>Whether completions show as one types, and not only for Ctrl+Space.</summary>
	public static bool ListMembers => listMembers;

	/// <summary>Whether <c>(</c> and <c>,</c> show what a call takes, and not only Ctrl+Shift+Space.</summary>
	public static bool ListParameters => listParameters;

	/// <summary>Reads them, and again whenever they change.</summary>
	public static async Task FollowAsync(CancellationToken token)
	{
		await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync(token);
		if (listening is not null || await AsyncServiceProvider.GlobalProvider.GetServiceAsync(typeof(SVsTextManager)) is not IVsTextManager2 texts)
			return;
		var language = new LANGPREFERENCES2[] { new() { guidLang = typeof(ReqqLanguage).GUID } };
		if (ErrorHandler.Succeeded(texts.GetUserPreferences2(null, null, language, null)))
			Take(language[0]);
		if (texts is not IConnectionPointContainer points)
			return;
		var events = typeof(IVsTextManagerEvents2).GUID;
		points.FindConnectionPoint(ref events, out var point);
		// Never taken back: they are followed for as long as Visual Studio runs.
		point?.Advise(listening = new(), out _);
	}

	static void Take(LANGPREFERENCES2 language) => (listMembers, listParameters) = (language.fAutoListMembers != 0, language.fAutoListParams != 0);

	public int OnUserPreferencesChanged2(VIEWPREFERENCES2[]? view, FRAMEPREFERENCES2[]? frame, LANGPREFERENCES2[]? language, FONTCOLORPREFERENCES2[]? colors)
	{
		if (language is { Length: > 0 } && language[0] is var changed && changed.guidLang == typeof(ReqqLanguage).GUID)
			Take(changed);
		return VSConstants.S_OK;
	}

	public int OnRegisterMarkerType(int type) => VSConstants.S_OK;
	public int OnRegisterView(IVsTextView view) => VSConstants.S_OK;
	public int OnUnregisterView(IVsTextView view) => VSConstants.S_OK;
	public int OnReplaceAllInFilesBegin() => VSConstants.S_OK;
	public int OnReplaceAllInFilesEnd() => VSConstants.S_OK;
}
