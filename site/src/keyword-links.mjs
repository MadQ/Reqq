// In a Reqq sample, the first of each keyword links to its page and says in a tooltip what it does. Only the first, so that a reader who
// goes from link to link with the keyboard isn't held up by each 'say'.
import fs from 'node:fs';
import { base } from './address.mjs';
import { keywordColors } from './code-themes.mjs';

const keywords = JSON.parse(fs.readFileSync(new URL('./keywords.json', import.meta.url), 'utf8'));

export function keywordLinks() {
	return {
		name: 'reqq-keyword-links',
		hooks: {
			postprocessRenderedBlock({ codeBlock, renderData }) {
				if (codeBlock.language !== 'reqq')
					return;
				const seen = new Set();
				visit(renderData.blockAst);

				function visit(node) {
					if (!node.children)
						return;
					// The word alone doesn't tell: 'do' in a string or a comment is text. The highlighter's color for it does.
					const only = node.children.length === 1 ? node.children[0] : null;
					if (node.tagName === 'span' && only?.type === 'text' && isKeyword(node)) {
						const [, before, word, after] = only.value.match(/^(\s*)(.*?)(\s*)$/s);
						const entry = Object.hasOwn(keywords, word) ? keywords[word] : null;
						if (entry && !seen.has(word)) {
							seen.add(word);
							const text = value => ({ type: 'text', value });
							node.children = [text(before), {
								type: 'element', tagName: 'a', children: [text(word)],
								properties: { className: ['keyword'], href: base + entry.href, title: entry.text },
							}, text(after)].filter(child => child.value !== '');
						}
						return;
					}
					node.children.forEach(visit);
				}
			},
		},
	};
}

const isKeyword = node => {
	const style = JSON.stringify(node.properties?.style ?? '').toLowerCase();
	return keywordColors.some(color => style.includes(color));
};
