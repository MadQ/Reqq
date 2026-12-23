// Every link inside the built site leads to a page and a heading it has. The suite checks the links of docs/ (DocumentationTests); this one
// checks what pages.mjs and the site's own parts made of them.
import fs from 'node:fs';
import { fileURLToPath } from 'node:url';

const dist = fileURLToPath(new URL('../dist/', import.meta.url));
const files = fs.readdirSync(dist, { recursive: true }).map(file => file.replaceAll('\\', '/')).filter(file => file.endsWith('.html'));
const text = new Map(files.map(file => ['/' + file.replace(/index\.html$/, ''), fs.readFileSync(dist + file, 'utf8')]));
const ids = new Map([...text].map(([address, html]) => [address, new Set([...html.matchAll(/ id="([^"]+)"/g)].map(id => id[1]))]));

const broken = new Set();
let count = 0;
for (const [address, html] of text) {
	// A page Astro took from its cache names the stylesheet of the build that made it.
	for (const [, file] of html.matchAll(/<(?:link|script)[^>]* (?:href|src)="(\/_[^"]*)"/g))
		if (!fs.existsSync(dist + file))
			broken.add(`${address} -> ${file}`);
	for (const [, target, anchor] of html.matchAll(/<a [^>]*href="(\/[^"#]*)(?:#([^"]*))?"/g)) {
		count++;
		if (!target.startsWith('/_') && (!ids.has(target) || (anchor && !ids.get(target).has(decodeURIComponent(anchor)))))
			broken.add(`${address} -> ${target}${anchor ? '#' + anchor : ''}`);
	}
}

console.log(`${count} links on ${files.length} pages, ${broken.size} broken`);
if (broken.size > 0) {
	console.error([...broken].join('\n'));
	process.exit(1);
}
