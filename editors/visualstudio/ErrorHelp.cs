using System;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Shell.TableControl;
using Microsoft.VisualStudio.Shell.TableManager;

namespace Reqq.VisualStudio;

/// <summary>Opens the page of an <c>RQnnnn</c> error for F1 in the error list, and for <em>Show Error Help</em>, which is the same command.</summary>
/// <remarks>
/// Only for an error without a link of its own, such as those of a build: MSBuild reads them from what <c>reqq</c> writes, and that has no place for a link. Visual Studio
/// then says that there is no help, and asks no <c>ITableControlEventProcessor</c>, which would be the way otherwise. So the command is taken before the list gets it.
/// </remarks>
sealed class ErrorHelp : IOleCommandTarget
{
	/// <summary>Visual Studio then asks the next one, in the end the error list.</summary>
	const int NotOurs = (int)Microsoft.VisualStudio.OLE.Interop.Constants.OLECMDERR_E_NOTSUPPORTED;

	/// <summary>Asks to see the commands first. For good: it goes with Visual Studio.</summary>
	public static async Task RegisterAsync(IAsyncServiceProvider services)
	{
		var register = await services.GetServiceAsync(typeof(SVsRegisterPriorityCommandTarget));
		await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
		(register as IVsRegisterPriorityCommandTarget)?.RegisterPriorityCommandTarget(0, new ErrorHelp(), out _);
	}

	public int QueryStatus(ref Guid group, uint count, OLECMD[] commands, IntPtr text)
	{
		ThreadHelper.ThrowIfNotOnUIThread();
		if (count != 1 || !IsHelp(group, commands[0].cmdID) || Page() is null)
			return NotOurs;
		commands[0].cmdf |= (uint)(OLECMDF.OLECMDF_SUPPORTED | OLECMDF.OLECMDF_ENABLED);
		return VSConstants.S_OK;
	}

	public int Exec(ref Guid group, uint id, uint options, IntPtr input, IntPtr output)
	{
		ThreadHelper.ThrowIfNotOnUIThread();
		if (!IsHelp(group, id) || Page() is not { } page)
			return NotOurs;
		VsShellUtilities.OpenSystemBrowser(page);
		return VSConstants.S_OK;
	}

	static bool IsHelp(Guid group, uint id) => id == (uint)VSConstants.VSStd97CmdID.F1Help && group == VSConstants.GUID_VSStandardCommandSet97;

	/// <summary>The page for the error that is selected in the error list, or null when that isn't the active window, or the error isn't ours or has a link.</summary>
	static string? Page()
	{
		ThreadHelper.ThrowIfNotOnUIThread();
		if (Package.GetGlobalService(typeof(SVsShellMonitorSelection)) is not IVsMonitorSelection selection
			|| ErrorHandler.Failed(selection.GetCurrentElementValue((uint)VSConstants.VSSELELEMID.SEID_WindowFrame, out var active)) || active is not IVsWindowFrame frame
			|| ErrorHandler.Failed(frame.GetGuidProperty((int)__VSFPROPID.VSFPROPID_GuidPersistenceSlot, out var window)) || window != new Guid(ToolWindowGuids80.ErrorList)
			|| (Package.GetGlobalService(typeof(SVsErrorList)) as IErrorList)?.TableControl.SelectedOrFirstEntry is not { } entry
			|| entry.TryGetValue(StandardTableKeyNames.HelpLink, out string link) && !string.IsNullOrEmpty(link)
			|| !entry.TryGetValue(StandardTableKeyNames.ErrorCode, out string code) || code is null || !Regex.IsMatch(code, @"\ARQ[0-9]{4}\z"))
			return null;

		// The address that reqq itself links to (ScriptDiagnostic.HelpLink).
		return $"https://madq.github.io/Reqq/diagnostics/{code.ToLowerInvariant()}/";
	}
}
