using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.ComponentModelHost;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Utilities.UnifiedSettings;
using Task = System.Threading.Tasks.Task;

namespace Reqq.VisualStudio;

/// <summary>
/// The path of <c>reqq</c> under <i>Languages > Reqq</i> in the options of Visual Studio 2026 (registration.json), and which <c>reqq</c> is in use. It is a view of
/// <see cref="ReqqOptions"/>, which keeps the value, so the page that 2022 shows has the same one.
/// </summary>
[Guid(Id)]
sealed class ReqqSettings : IExternalSettingsProvider
{
	/// <summary>As registration.json has it, for Visual Studio to ask the package for this service.</summary>
	public const string Id = "6f2d9c4e-1b7a-4e35-8c60-d94a3f5b2e17";

	readonly ReqqLanguageClient client;

	ReqqSettings(ReqqLanguageClient client)
	{
		this.client = client;
		// The path may have been set elsewhere, by a macro say.
		client.ProgramChanged += () =>
		{
			SettingValuesChanged?.Invoke(this, ExternalSettingsChangedEventArgs.SomeOrAll);
			DynamicMessageTextChanged?.Invoke(this, DynamicMessageTextChangedEventArgs.RefreshAllMessages);
		};
	}

	public static async Task<object?> CreateAsync()
	{
		var parts = await AsyncServiceProvider.GlobalProvider.GetServiceAsync<SComponentModel, IComponentModel>();
		return new ReqqSettings(parts.GetService<ReqqLanguageClient>());
	}

	public event EventHandler<ExternalSettingsChangedEventArgs>? SettingValuesChanged;
	public event EventHandler<DynamicMessageTextChangedEventArgs>? DynamicMessageTextChanged;

#pragma warning disable CS0067 // There are no choices, and nothing here fails.
	public event EventHandler<EnumSettingChoicesChangedEventArgs>? EnumSettingChoicesChanged;
	public event EventHandler? ErrorConditionResolved;
#pragma warning restore CS0067

	/// <summary>The path, which is the only setting there is.</summary>
	public async Task<ExternalSettingOperationResult<T>> GetValueAsync<T>(string moniker, CancellationToken cancellationToken) where T : notnull =>
		ExternalSettingOperationResult.ConvertSuccessResult<T>((await ReqqPackage.OptionsAsync()).Path);

	public async Task<ExternalSettingOperationResult> SetValueAsync<T>(string moniker, T value, CancellationToken cancellationToken) where T : notnull
	{
		await (await ReqqPackage.OptionsAsync()).SetPathAsync(value as string ?? "");
		return await ExternalSettingOperationResult.SuccessResultTask();
	}

	/// <summary>Which <c>reqq</c> is in use, or else why none is.</summary>
	public async Task<string> GetMessageTextAsync(string messageId, CancellationToken cancellationToken)
	{
		var set = (await ReqqPackage.OptionsAsync()).Path;
		if (client.Running is { } running)
			return $"In use: {Named(running)}";
		return ReqqProgram.Find(set, out var problem) is { } found ? $"For the next script: {Named(found)}" : $"No reqq is in use: {problem}";

		string Named(string program) => $"{program}{Version(program)}, {(string.IsNullOrWhiteSpace(set) ? "found on the PATH" : "from this setting")}";
	}

	public Task<ExternalSettingOperationResult<System.Collections.Generic.IReadOnlyList<EnumChoice>>> GetEnumChoicesAsync(string enumSettingMoniker, CancellationToken cancellationToken) =>
		throw new NotSupportedException();

	public Task OpenBackingStoreAsync(CancellationToken cancellationToken) => Task.CompletedTask;

	/// <summary>The version the file names, without the commit after it; empty when it names none.</summary>
	static string Version(string program)
	{
		try
		{
			return FileVersionInfo.GetVersionInfo(program).ProductVersion is { Length: > 0 } version ? $" ({version.Split('+')[0]})" : "";
		}
		catch (System.IO.FileNotFoundException)
		{
			return ""; // deleted since, which a program that runs can't be, but one that is only found can
		}
	}
}
