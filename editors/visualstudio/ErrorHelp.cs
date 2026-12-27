using System.ComponentModel.Composition;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.TableControl;
using Microsoft.VisualStudio.Shell.TableManager;
using Microsoft.VisualStudio.Utilities;

namespace Reqq.VisualStudio;

/// <summary>Opens the page of an <c>RQnnnn</c> error for F1 in the error list, <em>Show Error Help</em> and a click on the code.</summary>
/// <remarks>
/// Only for an error without a link of its own: those of a build, as MSBuild reads them from what <c>reqq</c> writes, and that has no place for a link.
/// Visual Studio would search Microsoft's pages for the code. What the language server finds comes with a link, which Visual Studio opens.
/// </remarks>
[Export(typeof(ITableControlEventProcessorProvider)), Name("Reqq error help"), Order(Before = "Default Priority")]
[ManagerType("ErrorsTable"), DataSourceType("*"), DataSource("*")]
sealed class ErrorHelpProvider : ITableControlEventProcessorProvider
{
	public ITableControlEventProcessor GetAssociatedEventProcessor(IWpfTableControl tableControl) => new ErrorHelp();

	sealed class ErrorHelp : TableControlEventProcessorBase
	{
		public override void PreprocessNavigateToHelp(ITableEntryHandle entry, TableEntryEventArgs e)
		{
			if (e.Handled
				|| entry.TryGetValue(StandardTableKeyNames.HelpLink, out string link) && !string.IsNullOrEmpty(link)
				|| !entry.TryGetValue(StandardTableKeyNames.ErrorCode, out string code) || code is null || !Regex.IsMatch(code, @"\ARQ[0-9]{4}\z"))
				return;

			// The address that reqq itself links to (ScriptDiagnostic.HelpLink).
			VsShellUtilities.OpenSystemBrowser($"https://madq.github.io/Reqq/diagnostics/{code.ToLowerInvariant()}/");
			e.Handled = true;
		}
	}
}
