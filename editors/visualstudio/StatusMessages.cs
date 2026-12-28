using System.Threading.Tasks;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using StreamJsonRpc;

namespace Reqq.VisualStudio;

/// <summary>
/// Gets the server's own messages, which are not the protocol's: a text for the status bar. The server sends one as the options of the handshake ask for it
/// (<see cref="ReqqLanguageClient.InitializationOptions"/>). Public, as the methods are called by their names.
/// </summary>
/// <remarks>
/// Such as why a name can't be changed: Visual Studio doesn't show the error a rename is refused with, and shows the protocol's <c>window/showMessage</c> in
/// a bar over the editor that has to be closed.
/// </remarks>
public sealed class StatusMessages
{
	/// <summary>Shows <paramref name="message"/> until something else is shown there.</summary>
	[JsonRpcMethod("reqq/status")]
	public async Task ShowAsync(string message)
	{
		await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
		if (await AsyncServiceProvider.GlobalProvider.GetServiceAsync(typeof(SVsStatusbar)) is not IVsStatusbar bar)
			return;
		// Frozen by something that shows its progress there, it would drop the text.
		if (bar.IsFrozen(out var frozen) == 0 && frozen != 0)
			bar.FreezeOutput(0);
		bar.SetText(message);
	}
}
