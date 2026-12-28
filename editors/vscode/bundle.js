// Makes dist/extension.js of extension.js and the libraries it uses: one file, which Visual Studio Code loads sooner than the 188 they are by themselves.
// 'vsce package' runs it first (package.json, vscode:prepublish). The libraries' licenses go beside it, from the libraries that are really in it, so
// that the list is never out of date.
'use strict';

const fs = require('fs');
const path = require('path');

const read = folder => JSON.parse(fs.readFileSync(path.join(__dirname, folder, 'package.json'), 'utf8'));

const result = require('esbuild').buildSync({
	absWorkingDir: __dirname,
	entryPoints: ['extension.js'],
	outfile: 'dist/extension.js',
	bundle: true,
	minify: true,
	platform: 'node',
	target: 'node20', // Visual Studio Code 1.91's, the lowest in package.json
	external: ['vscode'], // the editor itself
	metafile: true,
	logLevel: 'warning',
});

// And what those depend on, used or not: minimatch comes as one file already, with the libraries it uses in it, which nothing here can see.
const folders = new Set();
function add(folder) {
	if (folders.has(folder))
		return;
	folders.add(folder);
	for (const name of Object.keys(read(folder).dependencies ?? {}))
		add([`${folder}/node_modules/${name}`, `node_modules/${name}`].find(place => fs.existsSync(path.join(__dirname, place))));
}
for (const input of Object.keys(result.metafile.inputs)) {
	const found = /^.*node_modules\/(?:@[^/]+\/)?[^/]+/.exec(input);
	if (found)
		add(found[0]);
}

const parts = [...folders].sort().map(folder => {
	const { name, version } = read(folder);
	const license = fs.readdirSync(path.join(__dirname, folder)).find(file => /^licen[sc]e(\.|$)/i.test(file));
	if (!license)
		throw new Error(`${name} ${version} is in the bundle, and has no license file to go along with it.`);
	return `${name} ${version}\n\n${fs.readFileSync(path.join(__dirname, folder, license), 'utf8').replaceAll('\r\n', '\n').trim()}\n`;
});
const line = '\n' + '='.repeat(80) + '\n\n';
fs.writeFileSync(path.join(__dirname, 'dist', 'THIRD-PARTY-NOTICES.txt'),
	'extension.js has these libraries by others in it, each under a license of its own.\n' + line + parts.join(line));
