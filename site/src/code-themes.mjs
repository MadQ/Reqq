// The colors of code, by theme. Light and dark have those of Visual Studio Code, which Explorer's preview pane has too; Parchment's
// are darker, so that each is at least 6.4:1 on its tan, and has colors for operators and brackets besides.
const colors = {
	light: { type: 'light', back: '#f8f8f8', bar: '#ececec', text: '#000000', keyword: '#0000ff', type_: '#267f99', number: '#098658', string: '#a31515', comment: '#008000', directive: '#af00db' },
	dark: { type: 'dark', back: '#1e1e1e', bar: '#2a2a2c', text: '#d4d4d4', keyword: '#569cd6', type_: '#4ec9b0', number: '#b5cea8', string: '#ce9178', comment: '#6a9955', directive: '#c586c0' },
	parchment: {
		type: 'light', back: '#dedbb8', bar: '#ccc99f', text: '#1e190a', keyword: '#0028be', type_: '#005062', number: '#624200', string: '#910a16', comment: '#005410', directive: '#760091',
		operator: '#582d46', bracket: '#760091',
	},
};

export const keywordColors = Object.values(colors).map(color => color.keyword);

export const codeThemes = Object.entries(colors).map(([name, color]) => {
	const rule = (foreground, ...scope) => ({ scope, settings: { foreground } });
	return {
		name, type: color.type,
		colors: {
			'editor.background': color.back, 'editor.foreground': color.text,
			// The bar above a block with a title ('Output'), and above a shell's.
			'editorGroupHeader.tabsBackground': color.bar, 'titleBar.activeBackground': color.bar,
			'tab.activeBackground': color.back, 'tab.activeForeground': color.text,
		},
		settings: [
			{ settings: { foreground: color.text, background: color.back } },
			rule(color.comment, 'comment'),
			rule(color.string, 'string', 'constant.character.escape'),
			rule(color.number, 'constant.numeric'),
			rule(color.keyword, 'keyword', 'storage', 'constant.language', 'support.function.builtin.shell'),
			rule(color.operator ?? color.text, 'keyword.operator'),
			rule(color.keyword, 'keyword.operator.word'),
			rule(color.type_, 'entity.name.type', 'support.type', 'support.class', 'storage.type.cs'),
			rule(color.directive, 'keyword.control.directive', 'meta.preprocessor'),
			rule(color.bracket ?? color.text, 'punctuation.section', 'punctuation.definition.group', 'meta.brace'),
			// Inside a string's hole is code again.
			rule(color.text, 'meta.interpolation'),
			rule(color.text, 'variable', 'entity.name.function', 'support.function'),
		],
	};
});
