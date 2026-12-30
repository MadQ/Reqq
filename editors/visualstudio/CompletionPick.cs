using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Editor;
using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion;
using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion.Data;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;
using Task = System.Threading.Tasks.Task;

namespace Reqq.VisualStudio;

/// <summary>Picks the calls of the completion menu, whose brackets the caret goes between: Visual Studio would put the server's mark for it, <c>$0</c>, into the text.</summary>
[Export(typeof(IAsyncCompletionCommitManagerProvider)), Name("Reqq calls"), ContentType(ReqqContent.Name), Order(Before = "default")]
[TextViewRole(PredefinedTextViewRoles.Editable)]
[method: ImportingConstructor]
sealed class CompletionPickProvider(IVsEditorAdaptersFactoryService adapters, IAsyncCompletionBroker broker) : IAsyncCompletionCommitManagerProvider
{
	public IAsyncCompletionCommitManager GetOrCreate(ITextView view) =>
		view.Properties.GetOrCreateSingletonProperty(() => new CompletionPick(view, adapters, broker));
}

sealed class CompletionPick : IAsyncCompletionCommitManager
{
	/// <summary>Where the caret goes, as the server marks it.</summary>
	const string Mark = "($0)";

	readonly IVsEditorAdaptersFactoryService adapters;

	public CompletionPick(ITextView view, IVsEditorAdaptersFactoryService adapters, IAsyncCompletionBroker broker)
	{
		this.adapters = adapters;
		view.TextBuffer.PostChanged += (_, _) =>
		{
			// A menu that a letter opened stays when the letter is deleted, and then lists everything there is. After a dot that is what one wants to see.
			if (broker.GetSession(view) is { } session && session.ApplicableToSpan.GetSpan(view.TextSnapshot) is { IsEmpty: true, Start: var at }
				&& (at == 0 || at.Snapshot[at - 1] != '.'))
				session.Dismiss();
		};
	}

	public IEnumerable<char> PotentialCommitCharacters => [];

	/// <summary>Leaves that to the server's list.</summary>
	public bool ShouldCommitCompletion(IAsyncCompletionSession session, SnapshotPoint location, char typedChar, CancellationToken token) => false;

	public CommitResult TryCommit(IAsyncCompletionSession session, ITextBuffer buffer, CompletionItem item, char typedChar, CancellationToken token)
	{
		var word = session.ApplicableToSpan.GetSpan(buffer.CurrentSnapshot);
		// Enter after a word that is all there is for the next line, as a line often ends in one, without the ';' of C#.
		if (typedChar == '\n' && word.GetText() == item.InsertText)
			return new(true, CommitBehavior.RaiseFurtherReturnKeyAndTabKeyCommandHandlers);
		// A call that takes nothing brings both brackets, which a typed one would come after.
		var brackets = item.InsertText.EndsWith(Mark, StringComparison.Ordinal) ? Mark : typedChar == '(' && item.InsertText.EndsWith("()", StringComparison.Ordinal) ? "()" : null;
		if (brackets is null)
			return CommitResult.Unhandled;
		buffer.Replace(word, item.InsertText.Substring(0, item.InsertText.Length - brackets.Length));
		// A blank that picks it follows the name, which is then not called.
		if (typedChar == ' ')
			return CommitResult.Handled;
		TypeAsync(session.TextView, '(').FileAndForget("reqq/pick");
		// A bracket that picks it is typed that way too, and not by the editor, which then doesn't show what the call takes.
		return new(true, CommitBehavior.SuppressFurtherTypeCharCommandHandlers);
	}

	/// <summary>Types a character, once the pick is done and before the next key. The editor then closes the bracket, lets ')' be typed over, and shows what the call takes, which it doesn't for a text put in.</summary>
	async Task TypeAsync(ITextView view, char character)
	{
		await Task.Yield();
		await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
		if (view.IsClosed || adapters.GetViewAdapter(view) is not IOleCommandTarget target)
			return;
		var input = Marshal.AllocCoTaskMem(32); // a VARIANT is 24 bytes at most
		try
		{
			Marshal.GetNativeVariantForObject((ushort)character, input);
			var commands = VSConstants.VSStd2K;
			_ = target.Exec(ref commands, (uint)VSConstants.VSStd2KCmdID.TYPECHAR, 0, input, IntPtr.Zero);
		}
		finally
		{
			Marshal.FreeCoTaskMem(input);
		}
	}
}
