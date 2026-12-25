using System.Threading.Tasks;
using Microsoft.VisualStudio.Imaging;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Task = System.Threading.Tasks.Task;

namespace Reqq.VisualStudio;

/// <summary>The bar in the main window that says why scripts are not checked, and opens the option for it. The colors stay without a <c>reqq</c>.</summary>
sealed class MissingProgramBar : IVsInfoBarUIEvents
{
	/// <summary>The one that is shown, until the server is started again.</summary>
	static IVsInfoBarUIElement? shown;

	uint cookie;

	public static async Task ShowAsync(string problem)
	{
		await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
		shown?.Close();
		var shell = await AsyncServiceProvider.GlobalProvider.GetServiceAsync<SVsShell, IVsShell>();
		var factory = await AsyncServiceProvider.GlobalProvider.GetServiceAsync<SVsInfoBarUIFactory, IVsInfoBarUIFactory>();
		if (shell.GetProperty((int)__VSSPROPID7.VSSPROPID_MainWindowInfoBarHost, out var host) != 0 || host is not IVsInfoBarHost bars)
			return;
		var bar = factory.CreateInfoBar(new InfoBarModel(
			[new InfoBarTextSpan($"Reqq scripts are not checked: {problem}")], [new InfoBarHyperlink("Set its path")], KnownMonikers.StatusInformation, isCloseButtonVisible: true));
		var events = new MissingProgramBar();
		bar.Advise(events, out events.cookie);
		bars.AddInfoBar(bar);
		shown = bar;
	}

	/// <summary>Takes the bar away, if there is one.</summary>
	public static async Task HideAsync()
	{
		await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
		shown?.Close();
	}

	public void OnActionItemClicked(IVsInfoBarUIElement infoBarUIElement, IVsInfoBarActionItem actionItem)
	{
		ThreadHelper.ThrowIfNotOnUIThread();
		infoBarUIElement.Close();
		ReqqPackage.ShowOptionsAsync().FileAndForget("reqq/options");
	}

	public void OnClosed(IVsInfoBarUIElement infoBarUIElement)
	{
		ThreadHelper.ThrowIfNotOnUIThread();
		infoBarUIElement.Unadvise(cookie);
		if (shown == infoBarUIElement)
			shown = null;
	}
}
