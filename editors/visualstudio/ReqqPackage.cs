using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.VisualStudio.ComponentModelHost;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Task = System.Threading.Tasks.Task;

namespace Reqq.VisualStudio;

/// <summary>The package, which is there for the options page alone.</summary>
[PackageRegistration(UseManagedResourcesOnly = true, AllowsBackgroundLoading = true)]
[Guid(Id)]
[ProvideOptionPage(typeof(ReqqOptions), "Reqq", "General", 0, 0, supportsAutomation: true)]
sealed class ReqqPackage : AsyncPackage
{
	const string Id = "5d0c1f0e-6a4b-4f0b-9d0b-6f1c4e0a7b52";

	/// <summary>The options as they are now, which loads the package.</summary>
	public static async Task<ReqqOptions> OptionsAsync()
	{
		var package = await LoadAsync();
		return (ReqqOptions)package.GetDialogPage(typeof(ReqqOptions));
	}

	/// <summary>Opens the options page.</summary>
	public static async Task ShowOptionsAsync()
	{
		var package = await LoadAsync();
		package.ShowOptionPage(typeof(ReqqOptions));
	}

	/// <summary>The package, loaded; back on the main thread, which its pages need.</summary>
	static async Task<ReqqPackage> LoadAsync()
	{
		var shell = await AsyncServiceProvider.GlobalProvider.GetServiceAsync<SVsShell, IVsShell7>();
		await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
		var id = new Guid(Id);
		return (ReqqPackage)await shell.LoadPackageAsync(ref id);
	}
}

/// <summary>The page <i>Tools > Options > Reqq</i>. Visual Studio keeps what is set there for the user, not for a folder or a solution.</summary>
/// <remarks>Public, as Visual Studio hands it to scripts, the <c>DTE.Properties</c> of a macro say, through COM.</remarks>
[Guid("0b2f3f0f-0f5c-4f5e-8d3b-0d6a5b0c9e11")]
public sealed class ReqqOptions : DialogPage
{
	[Category("Language server"), DisplayName("Path of reqq")]
	[Description("The full path of the reqq program that checks scripts. When empty, reqq is looked for on the PATH.")]
	public string Path { get; set; } = "";

	/// <summary>The server that runs is the old path's.</summary>
	protected override void OnApply(PageApplyEventArgs e)
	{
		base.OnApply(e);
		if (e.ApplyBehavior == ApplyKind.Apply)
			RestartAsync().FileAndForget("reqq/restart");
	}

	static async Task RestartAsync()
	{
		var parts = await AsyncServiceProvider.GlobalProvider.GetServiceAsync<SComponentModel, IComponentModel>();
		await parts.GetService<ReqqLanguageClient>().RestartAsync();
	}
}
