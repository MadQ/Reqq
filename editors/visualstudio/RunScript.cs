using System;
using System.ComponentModel;
using System.ComponentModel.Composition;
using System.Diagnostics;
using System.IO;
using EnvDTE;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Editor;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.TextManager.Interop;
using Microsoft.VisualStudio.Utilities;
using Constants = Microsoft.VisualStudio.OLE.Interop.Constants;
using Process = System.Diagnostics.Process;
using Task = System.Threading.Tasks.Task;

namespace Reqq.VisualStudio;

/// <summary>Runs or debugs the script that is open in a console window, as Ctrl+F5 and F5 do a console program of C#, or fetches the packages it requires.</summary>
/// <remarks>
/// The window is a new one, so <c>reqq</c> can ask there for what the script needs, and <c>--pause</c> keeps it open at the end. Not Visual Studio's own terminal
/// pane: it has no documented API for an extension.
/// </remarks>
static class RunScript
{
	/// <summary>The menu commands, by the names of Commands.vsct.</summary>
	public static readonly Guid CommandSet = new("b1f4e6a2-92d3-4c0a-8f6e-7a5d3c1b0e94");
	public const int CommandId = 0x0100, DebugCommandId = 0x0101, FetchCommandId = 0x0102;

	/// <summary>Visual Studio's debugger for .NET, not for .NET Framework, which has another.</summary>
	static readonly Guid CoreClr = new("2e36f1d4-b23c-435d-ab41-18e608940038");

	/// <summary>Does what <paramref name="command"/>, one of the menu commands, says.</summary>
	public static async Task RunAsync(int command)
	{
		await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
		if (await AsyncServiceProvider.GlobalProvider.GetServiceAsync(typeof(DTE)) is not DTE { ActiveDocument: { } document })
			return;
		// What runs is the file. Still not saved: the user said no to a question, about a read-only file say.
		if (!document.Saved && (document.Save() != vsSaveStatus.vsSaveSucceeded || !document.Saved))
			return;
		var script = document.FullName;

		var options = await ReqqPackage.OptionsAsync();
		if (ReqqProgram.Find(options.Path, out var problem) is not { } program)
		{
			await MissingProgramBar.ShowAsync($"The script cannot run: {problem}");
			return;
		}

		if (command == DebugCommandId)
		{
			Debug(program, script);
			return;
		}

		try
		{
			// The shell gives it a window of its own, in the terminal the user has chosen in Windows.
			using var process = Process.Start(new ProcessStartInfo(program, $"--pause {(command == FetchCommandId ? "--fetch " : "")}\"{script}\"") { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(script) });
		}
		catch (Win32Exception e)
		{
			await MissingProgramBar.ShowAsync($"The script cannot run: {program}: {e.Message}");
		}
	}

	/// <summary>Has the debugger start <c>reqq --debug</c>, which is a .NET program to it, with the script's code in it.</summary>
	static void Debug(string program, string script)
	{
		ThreadHelper.ThrowIfNotOnUIThread();
		var target = new VsDebugTargetInfo4
		{
			dlo = (uint)DEBUG_LAUNCH_OPERATION.DLO_CreateProcess, guidLaunchDebugEngine = CoreClr,
			bstrExe = program, bstrArg = $"--pause --debug \"{script}\"", bstrCurDir = Path.GetDirectoryName(script),
		};
		try
		{
			((IVsDebugger4)Package.GetGlobalService(typeof(SVsShellDebugger))).LaunchDebugTargets4(1, [target], new VsDebugTargetProcessInfo[1]);
		}
		catch (Exception e) when (!ErrorHandler.IsCriticalException(e))
		{
			// Any exception, as .NET makes other ones than COMException of some results, such as a refused access.
			// The debugger's own words for what is wrong, in the box that it shows them in.
			((IVsUIShell)Package.GetGlobalService(typeof(SVsUIShell))).ReportErrorInfo(e.HResult);
		}
	}
}

/// <summary>
/// Has Ctrl+F5, <i>Start Without Debugging</i>, run the script in the editor, and F5 debug it, unless a solution is open: then they start the solution's program, as everywhere.
/// </summary>
[Export(typeof(IVsTextViewCreationListener)), ContentType(ReqqContent.Name), TextViewRole(PredefinedTextViewRoles.PrimaryDocument)]
sealed class RunOnF5 : IVsTextViewCreationListener
{
	public void VsTextViewCreated(IVsTextView view)
	{
		var filter = new Filter();
		if (view.AddCommandFilter(filter, out var next) == VSConstants.S_OK)
			filter.Next = next;
	}

	/// <summary>Sees the commands before the editor does.</summary>
	sealed class Filter : IOleCommandTarget
	{
		public IOleCommandTarget? Next;

		public int QueryStatus(ref Guid group, uint count, OLECMD[] commands, IntPtr text)
		{
			ThreadHelper.ThrowIfNotOnUIThread();
			if (count == 1 && IsOurs(group, commands[0].cmdID, out _))
			{
				commands[0].cmdf = (uint)(OLECMDF.OLECMDF_SUPPORTED | OLECMDF.OLECMDF_ENABLED);
				return VSConstants.S_OK;
			}
			return Next?.QueryStatus(ref group, count, commands, text) ?? (int)Constants.OLECMDERR_E_NOTSUPPORTED;
		}

		public int Exec(ref Guid group, uint id, uint options, IntPtr input, IntPtr output)
		{
			ThreadHelper.ThrowIfNotOnUIThread();
			if (IsOurs(group, id, out var debug))
			{
				RunScript.RunAsync(debug ? RunScript.DebugCommandId : RunScript.CommandId).FileAndForget("reqq/run");
				return VSConstants.S_OK;
			}
			return Next?.Exec(ref group, id, options, input, output) ?? (int)Constants.OLECMDERR_E_NOTSUPPORTED;
		}

		static bool IsOurs(Guid group, uint id, out bool debug)
		{
			ThreadHelper.ThrowIfNotOnUIThread();
			// While something is debugged, F5 is Continue.
			debug = id == (uint)VSConstants.VSStd97CmdID.Start && !KnownUIContexts.DebuggingContext.IsActive;
			return group == VSConstants.GUID_VSStandardCommandSet97 && (debug || id == (uint)VSConstants.VSStd97CmdID.StartNoDebug) && !SolutionIsOpen();
		}

		/// <summary>Whether there is a solution or a project. A folder that is open is none, though Visual Studio calls it one.</summary>
		static bool SolutionIsOpen()
		{
			ThreadHelper.ThrowIfNotOnUIThread();
			return Package.GetGlobalService(typeof(SVsSolution)) is IVsSolution solution
				&& Is(solution, (int)__VSPROPID.VSPROPID_IsSolutionOpen) && !Is(solution, (int)__VSPROPID7.VSPROPID_IsInOpenFolderMode);

			static bool Is(IVsSolution solution, int property)
			{
				ThreadHelper.ThrowIfNotOnUIThread();
				return solution.GetProperty(property, out var value) == VSConstants.S_OK && value is true;
			}
		}
	}
}
