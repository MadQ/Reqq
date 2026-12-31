// Starts 'reqq --language-server' for the scripts that are open, which says what is wrong in them, and runs a script in the
// terminal, or debugs it there with the C# extension's debugger. Plain JavaScript; bundle.js puts it and its libraries into one file
// when the extension is packed.
// Without a reqq, or in a folder that is not trusted, the colors remain.
'use strict';

const fs = require('fs');
const path = require('path');
const vscode = require('vscode');
const { LanguageClient } = require('vscode-languageclient/node');

/** @type {LanguageClient | undefined} */
let client;
/** @type {vscode.LogOutputChannel} */
let log;
// Starts and stops one after the other: a setting may change while the server still starts.
let last = Promise.resolve();

exports.activate = context => {
	log = vscode.window.createOutputChannel('Reqq', { log: true });
	context.subscriptions.push(
		log,
		vscode.commands.registerCommand('reqq.run', script => start(script)),
		vscode.commands.registerCommand('reqq.fetchPackages', script => start(script, '--fetch')),
		vscode.commands.registerCommand('reqq.debug', debug),
		vscode.debug.registerDebugConfigurationProvider('reqq', { resolveDebugConfiguration }),
		vscode.commands.registerCommand('reqq.restartServer', () => inTurn(restart)),
		vscode.commands.registerCommand('reqq.stopServer', () => inTurn(stop)),
		vscode.workspace.onDidGrantWorkspaceTrust(() => inTurn(restart)),
		vscode.workspace.onDidChangeConfiguration(e => {
			if (e.affectsConfiguration('reqq.path'))
				inTurn(restart);
		}));
	// Not awaited: the editor need not wait for it.
	inTurn(restart);
};

exports.deactivate = () => inTurn(stop);

function inTurn(work) {
	last = last.then(work).catch(e => log.error(e));
	return last;
}

async function stop() {
	const running = client;
	client = undefined;
	// One that hangs or has crashed says so here, after it was ended: no reason not to start the next.
	await running?.dispose().catch(e => log.warn(e));
}

async function restart() {
	await stop();
	// Starting a program that a folder's settings may name is for trusted folders only.
	if (!vscode.workspace.isTrusted) {
		log.info('This folder is not trusted, so its scripts are not checked.');
		return;
	}

	const { program, problem, isSet } = findProgram();
	if (!program) {
		log.info(`Scripts are not checked: ${problem}`);
		// Without a reqq there are still the colors, which may be all that somebody wants. A wrong setting is a mistake.
		if (isSet)
			vscode.window.showWarningMessage(`Reqq scripts are not checked: ${problem}`);
		return;
	}

	log.info(`Starting ${program}`);
	const starting = new LanguageClient('reqq', 'Reqq',
		{ command: program, args: ['--language-server'], options: { cwd: path.dirname(program) } },
		{
			documentSelector: [{ language: 'reqq', scheme: 'file' }, { language: 'reqq', scheme: 'untitled' }],
			outputChannel: log,
			// So that a quick fix may name 'reqq.fetchPackages'. An older reqq takes no notice.
			initializationOptions: { fetchPackages: 'command' },
			// A module or a library that another program changed.
			synchronize: { fileEvents: vscode.workspace.createFileSystemWatcher('**/*.{reqq,dll}') },
		});
	try {
		await starting.start();
		client = starting;
	} catch (e) {
		log.error(e);
		vscode.window.showWarningMessage(`Reqq scripts are not checked: ${program} did not start as a language server. An older reqq has none.`);
		await starting.dispose().catch(() => { });
	}
}

/**
 * Runs a script in the terminal, or with '--fetch' only gets the NuGet packages it requires, where reqq can ask about their source: the one a menu or a button is for, else the one in the editor. The terminal runs
 * reqq itself, so there is no shell that reads the path in its own way, and '--pause' keeps it open at the end. Not a task: with no
 * folder open, VS Code starts one in the user's own folder only.
 * @param {vscode.Uri | undefined} script
 * @param {string[]} options
 */
async function start(script, ...options) {
	const file = await savedFile(script);
	const program = file && programOrWarning();
	if (!program)
		return;

	const terminal = vscode.window.createTerminal({
		name: path.basename(file),
		shellPath: program,
		shellArgs: ['--pause', ...options, file],
		cwd: path.dirname(file),
		iconPath: new vscode.ThemeIcon(options.length ? 'cloud-download' : 'play'),
		// A window that reloads must not run the script again.
		isTransient: true,
	});
	// Focused, as reqq may ask there for what the script needs.
	terminal.show();
}

/**
 * Debugs a script: the one a menu is for, else the one in the editor.
 * @param {vscode.Uri | undefined} script
 */
async function debug(script) {
	const file = await savedFile(script);
	if (file)
		await vscode.debug.startDebugging(vscode.workspace.getWorkspaceFolder(vscode.Uri.file(file)), { type: 'reqq', request: 'launch', name: path.basename(file), program: file });
}

/**
 * Makes a 'reqq' configuration, of a launch.json or the empty one of F5 without any, into one for the C# extension's debugger, which
 * debugs 'reqq --debug' as any .NET program. So there is no debugger here, and this type never starts one.
 * @param {vscode.WorkspaceFolder | undefined} folder
 * @param {vscode.DebugConfiguration} config
 */
async function resolveDebugConfiguration(folder, config) {
	if (!vscode.workspace.isTrusted)
		return undefined;
	const { program: given = await savedFile(), args = [], reqqArgs = [], ...rest } = config;
	const program = given && programOrWarning();
	if (!program || !await hasDebugger())
		return undefined;

	// One that begins with a variable, such as ${workspaceFolder}, gets its value only after this, and is no relative path.
	const script = folder && !given.startsWith('${') ? path.resolve(folder.uri.fsPath, given) : given;
	return {
		// Where reqq can ask for what the script needs, and the script can read what is typed.
		console: 'integratedTerminal',
		internalConsoleOptions: 'neverOpen',
		// The script's folder. ${workspaceFolder}/a/b.reqq gives ${workspaceFolder}/a, and one that is a variable alone, such as ${input:script}, says none.
		cwd: script === '${file}' ? '${fileDirname}' : /[\\/]/.test(script) ? path.dirname(script) : folder?.uri.fsPath,
		...rest,
		name: rest.name || path.basename(script),
		type: 'coreclr',
		request: 'launch',
		program,
		args: [...reqqArgs, '--debug', script, ...args],
	};
}

/** Whether the debugger is there. When it is not, says so, and offers the page of the extension that has it. */
async function hasDebugger() {
	const id = 'ms-dotnettools.csharp';
	if (vscode.extensions.getExtension(id))
		return true;
	const show = 'Show Extension';
	// Not awaited by who asks: the message may stay for as long as it likes.
	vscode.window.showWarningMessage("Debugging a Reqq script needs Microsoft's C# extension, which has the debugger for .NET.", show).then(answer => {
		if (answer === show)
			vscode.commands.executeCommand('extension.open', id);
	});
	return false;
}

/**
 * The file of a script, saved, as the file is what runs: of the one given, else of the one in the editor. None when there is no script, when the folder is
 * not trusted, or when the user says no to a question, such as where to save a new one.
 * @param {vscode.Uri | undefined} script
 */
async function savedFile(script) {
	if (!script) {
		const active = vscode.window.activeTextEditor?.document;
		script = active?.languageId === 'reqq' ? active.uri : undefined;
	}
	if (!script || !vscode.workspace.isTrusted)
		return undefined;

	const open = vscode.workspace.textDocuments.find(d => d.uri.toString() === script.toString());
	if (open?.isDirty || open?.isUntitled)
		script = await vscode.workspace.save(script);
	return script?.scheme === 'file' ? script.fsPath : undefined;
}

/** The reqq to start. Without one, says what is wrong, and gives none. */
function programOrWarning() {
	const { program, problem } = findProgram();
	if (!program) {
		const settings = 'Open Settings';
		vscode.window.showWarningMessage(`The script cannot run: ${problem}`, settings).then(answer => {
			if (answer === settings)
				vscode.commands.executeCommand('workbench.action.openSettings', 'reqq.path');
		});
	}
	return program;
}

/** The reqq to start: the setting's, else the one on the PATH. Without one, what is wrong. */
function findProgram() {
	const set = vscode.workspace.getConfiguration('reqq').get('path', '').trim();
	if (!set) {
		const program = findOnPath();
		return program ? { program } : { problem: "there is no reqq on the PATH. The setting 'reqq.path' can say where it is." };
	}
	return path.isAbsolute(set) && isFile(set) ? { program: set, isSet: true }
		: { problem: `'reqq.path' is not the full path of a program: ${set}`, isSet: true };
}

/**
 * The full path of the reqq on the PATH. Looked up here because Windows would look in the current folder first, which may
 * be anybody's.
 */
function findOnPath() {
	const name = process.platform === 'win32' ? 'reqq.exe' : 'reqq';
	for (const folder of (process.env.PATH ?? '').split(path.delimiter)) {
		const unquoted = folder.replace(/^"(.*)"$/, '$1');
		if (path.isAbsolute(unquoted) && isFile(path.join(unquoted, name)))
			return path.join(unquoted, name);
	}
	return undefined;
}

function isFile(file) {
	try {
		return fs.statSync(file).isFile();
	} catch {
		return false;
	}
}
