// Starts 'reqq --language-server' for the scripts that are open, which says what is wrong in them, and runs a script in the
// terminal. Plain JavaScript, so that packing the extension needs no build. Without a reqq, or in a folder that is not trusted, the colors remain.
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
		vscode.commands.registerCommand('reqq.run', run),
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
 * Runs a script in the terminal: the one a menu or a button is for, else the one in the editor. The terminal runs
 * reqq itself, so there is no shell that reads the path in its own way, and '--pause' keeps it open at the end. Not a task: with no
 * folder open, VS Code starts one in the user's own folder only.
 * @param {vscode.Uri | undefined} script
 */
async function run(script) {
	script ??= vscode.window.activeTextEditor?.document.uri;
	if (!script || !vscode.workspace.isTrusted)
		return;

	// What runs is the file. No file comes back when the user says no to a question, such as where to save a new one.
	const open = vscode.workspace.textDocuments.find(d => d.uri.toString() === script.toString());
	if (open?.isDirty || open?.isUntitled)
		script = await vscode.workspace.save(script);
	if (script?.scheme !== 'file')
		return;

	const { program, problem } = findProgram();
	if (!program) {
		const settings = 'Open Settings';
		if (await vscode.window.showWarningMessage(`The script cannot run: ${problem}`, settings) === settings)
			vscode.commands.executeCommand('workbench.action.openSettings', 'reqq.path');
		return;
	}

	const file = script.fsPath;
	const terminal = vscode.window.createTerminal({
		name: path.basename(file),
		shellPath: program,
		shellArgs: ['--pause', file],
		cwd: path.dirname(file),
		iconPath: new vscode.ThemeIcon('play'),
		// A window that reloads must not run the script again.
		isTransient: true,
	});
	// Focused, as reqq may ask there for what the script needs.
	terminal.show();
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
