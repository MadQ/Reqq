# The documentation site

Reads [docs/](../docs/README.md) and makes a site of it, with [Starlight](https://starlight.astro.build). The pages themselves are in
`docs/`; nothing here is written twice. The reasons are in the [documentation plan](../docs/design/documentation-plan.md).

With [Node.js](https://nodejs.org) 22.23.4 or later, in this folder:

```
npm ci --ignore-scripts
npm run build
npm run preview
```

`build` makes the site in `dist/`, from nothing each time (Astro's cache keeps the old colors when a theme changes), and checks its links, and `preview` shows it at <http://localhost:4321>. `npm run dev` shows a page again as the
site's own files change, but not as `docs/` does (run it again for that), and has no search.

| File | What it is |
|---|---|
| `../docs/toc.json` | The tree: the order of the pages, a short `title` where the page's own is long, and `words` for the index and the search, each with the heading it is at, or `""` |
| `scripts/pages.mjs` | Copies the pages in, with their links changed, and makes the sidebar and the index |
| `scripts/check.mjs` | Checks every link in the built site |
| `src/keywords.json` | What a keyword in a sample says in its tooltip, and where it leads |
| `src/code-themes.mjs` | The colors of code in the three themes |
| `src/styles/parchment.css` | The Parchment theme |
| `src/address.mjs` | Where the site will be, from the environment variable `SITE_ADDRESS`, such as `https://madq.github.io/Reqq`: every link has to start with its folder |

A workflow on GitHub, [`site.yml`](../.github/workflows/site.yml), builds the site and publishes it on GitHub Pages. It is started by hand, right after a release, so that the site
shows what the published version has.

The grammar that colors Reqq is the editors' own, [`editors/vscode/syntaxes/reqq.tmLanguage.json`](../editors/vscode/syntaxes/reqq.tmLanguage.json).

Set `ASTRO_TELEMETRY_DISABLED=1` to keep Astro from reporting its use.

`overrides` in `package.json` gives `svgo`, which Astro uses, newer versions of `css-select`, `css-what` and `domutils` than it asks for, as the old ones have
known vulnerabilities. Remove it once `svgo` asks for them itself.
