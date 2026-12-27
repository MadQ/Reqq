import fs from 'node:fs';
import starlight from '@astrojs/starlight';
import { defineConfig } from 'astro/config';
import { base, origin } from './src/address.mjs';
import { codeThemes } from './src/code-themes.mjs';
import { keywordLinks } from './src/keyword-links.mjs';

const read = file => JSON.parse(fs.readFileSync(new URL(file, import.meta.url), 'utf8'));

export default defineConfig({
	site: origin,
	base: base || '/',
	// As GitHub shows them: '--allow' keeps its two hyphens.
	markdown: { smartypants: false },
	integrations: [
		starlight({
			title: 'Reqq',
			logo: { src: '../resources/icons/reqq-64.png', alt: '' },
			favicon: '/favicon.png',
			sidebar: read('./src/generated/sidebar.json'),
			tableOfContents: { minHeadingLevel: 2, maxHeadingLevel: 4 },
			// A long page is not a worse answer: 'throw' is explained on the longest one, and named in the titles of short ones, the diagnostics'.
			pagefind: { ranking: { pageLength: 0, termFrequency: 0.1, metaWeights: { title: 1 } } },
			customCss: ['./src/styles/site.css', './src/styles/parchment.css'],
			components: {
				PageTitle: './src/components/PageTitle.astro',
				ThemeProvider: './src/components/ThemeProvider.astro',
				ThemeSelect: './src/components/ThemeSelect.astro',
			},
			expressiveCode: {
				themes: codeThemes,
				themeCssSelector: theme => `[data-theme='${theme.name}']`,
				// The themes' colors are chosen for contrast already, and keyword-links.mjs knows keywords by them.
				minSyntaxHighlightingColorContrast: 0,
				plugins: [keywordLinks()],
				// The editors' own grammar.
				shiki: { langs: [{ ...read('../editors/vscode/syntaxes/reqq.tmLanguage.json'), name: 'reqq' }] },
				tabWidth: 4,
				styleOverrides: { borderRadius: '3px', codeFontSize: '0.875rem' },
			},
		}),
	],
});
