// Makes the site's pages from docs/, which stays as it is and readable on GitHub: takes each page's title from its heading, turns links to
// files into links to pages, and makes the sidebar and the index from docs/toc.json. What it writes is not in Git.
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { base } from '../src/address.mjs';

const site = fileURLToPath(new URL('..', import.meta.url));
const docs = path.join(site, '../docs');
const pages = path.join(site, 'src/content/docs');
const generated = path.join(site, 'src/generated');
const repository = 'https://github.com/MadQ/Reqq/blob/dev/';

const toc = JSON.parse(fs.readFileSync(path.join(docs, 'toc.json'), 'utf8'));
const read = page => fs.readFileSync(path.join(docs, page), 'utf8').replaceAll('\r\n', '\n');
const titleOf = page => read(page).match(/^# (.+)$/m)[1];
const plain = title => title.replaceAll('`', '');

/** The page's address on the site: language/do.md is language/do, and a folder's README.md is the folder. */
const slug = page => page.replace(/(^|\/)README\.md$/, '').replace(/\.md$/, '').toLowerCase();

fs.rmSync(pages, { recursive: true, force: true });
fs.mkdirSync(pages, { recursive: true });
fs.mkdirSync(generated, { recursive: true });

const listed = new Set();
const index = [];
const sidebar = toc.map(entry => build(entry, {}));

function build(entry, inherited) {
	const settings = { notes: entry.notes ?? inherited.notes, minor: entry.minor ?? inherited.minor };
	if (entry.items)
		return { label: entry.title, collapsed: entry.closed ?? false, items: entry.items.map(item => build(item, settings)) };
	if (entry.folder) {
		const files = fs.readdirSync(path.join(docs, entry.folder)).filter(file => file.endsWith('.md')).sort((a, b) => (b === 'README.md') - (a === 'README.md') || a.localeCompare(b));
		return { label: entry.title, collapsed: entry.closed ?? false, items: files.map(file => build({ page: `${entry.folder}/${file}` }, settings)) };
	}

	const { page, words = {} } = entry;
	listed.add(page);
	for (const [word, anchor] of Object.entries(words))
		index.push({ word, title: plain(titleOf(page)), href: `${base}/${slug(page)}/${anchor ? '#' + anchor : ''}` });
	const title = plain(titleOf(page));
	return { label: entry.title ?? title, slug: slug(page), words: Object.keys(words), page, ...settings };
}

/** Writes the pages of the sidebar, and leaves in it what Starlight knows. */
function write(items) {
	return items.map(item => {
		if (item.items)
			return { ...item, items: write(item.items) };
		const { label, slug: address, words, page, notes, minor } = item;
		const front = { title: plain(titleOf(page)), slug: address, editUrl: `https://github.com/MadQ/Reqq/edit/dev/docs/${page}`, words, minor };
		// Design notes say why, and what was never built: a search for how something works must not end there.
		if (notes)
			front.pagefind = false;
		const file = path.join(pages, slug(page) + '.md');
		fs.mkdirSync(path.dirname(file), { recursive: true });
		const text = convert(read(page), page);
		fs.writeFileSync(file, `---\n${JSON.stringify(front)}\n---\n${minor ? `<div data-pagefind-weight="0.2">\n\n${text}\n\n</div>\n` : text}`);
		return { label, slug: address };
	});
}

function convert(text, page) {
	text = text.replace(/^# .+\n/m, '');
	// Code is left alone, but for the names of its languages.
	return text.split(/(^[ \t]*```[^]*?^[ \t]*```[ \t]*$)/m).map((part, i) =>
		i % 2 === 1
			? part.replace(/^([ \t]*)```rexx/, '$1```reqq').replace(/^([ \t]*)```output/, '$1```text title="Output"')
			: part.replace(/\]\((?![a-z]+:)([^)#\s]*)(#[^)\s]*)?\)/g, (all, file, anchor = '') => {
				if (!file)
					return all;
				const target = path.posix.normalize(path.posix.join('docs', path.posix.dirname(page), file));
				const inDocs = target.startsWith('docs/') ? target.slice(5) : null;
				if (inDocs && listed.has(inDocs))
					return `](${base}/${slug(inDocs)}/${anchor})`;
				if (inDocs && listed.has(path.posix.join(inDocs, 'README.md')))
					return `](${base}/${slug(path.posix.join(inDocs, 'README.md'))}/${anchor})`;
				return `](${repository}${target}${anchor})`;
			}).replace(/^> \[!(\w+)\]\n((?:>.*\n?)+)/gm, callOut)).join('');
}

/** GitHub's call-out, "> [!TIP]" with a bold line for its title, as Starlight's. */
function callOut(all, kind, quoted) {
	const type = { NOTE: 'note', TIP: 'tip', IMPORTANT: 'note', WARNING: 'caution', CAUTION: 'danger' }[kind];
	if (!type)
		throw new Error(`No such call-out: ${kind}`);
	const text = quoted.replace(/^> ?/gm, '');
	const [title, name] = text.match(/^\*\*(.+)\*\*\n/) ?? ['', ''];
	return `:::${type}${name && `[${name}]`}\n${text.slice(title.length).trim()}\n:::\n`;
}

function indexPage() {
	index.sort((a, b) => a.word.localeCompare(b.word, 'en', { sensitivity: 'base' }));
	const letters = Map.groupBy(index, ({ word }) => /^[a-z]/i.test(word) ? word[0].toUpperCase() : 'Symbols');
	const escape = text => text.replaceAll('&', '&amp;').replaceAll('<', '&lt;').replaceAll('|', '&#124;').replaceAll('*', '&#42;').replaceAll('_', '&#95;');
	let text = 'Keywords, symbols and tasks, and what other languages call them.\n';
	for (const [letter, entries] of [...letters].sort(([a], [b]) => (b === 'Symbols') - (a === 'Symbols') || a.localeCompare(b))) {
		text += `\n## ${letter}\n\n`;
		for (const [word, places] of Map.groupBy(entries, ({ word }) => word))
			text += `- <strong>${escape(word)}</strong>: ${places.map(({ title, href }) => `[${title}](${href})`).join(', ')}\n`;
	}
	fs.writeFileSync(path.join(pages, 'word-index.md'), `---\n${JSON.stringify({ title: 'Index', slug: 'word-index', editUrl: false, pagefind: false })}\n---\n${text}`);
}

const items = write(sidebar);
if (index.length > 0) {
	indexPage();
	items.push({ label: 'Index', slug: 'word-index' });
}
fs.writeFileSync(path.join(pages, 'index.md'), fs.readFileSync(path.join(site, 'src/home.md'), 'utf8').replaceAll('](/', `](${base}/`));
fs.writeFileSync(path.join(generated, 'sidebar.json'), JSON.stringify(items, null, '\t'));
console.log(`${listed.size} pages from docs/, ${index.length} index entries`);
