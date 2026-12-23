# Reqq in editors

`vscode/` is an extension for Visual Studio Code that colours `.reqq` files. Its grammar,
[`vscode/syntaxes/reqq.tmLanguage.json`](vscode/syntaxes/reqq.tmLanguage.json), is in TextMate's format, which many editors read.

## Visual Studio Code

It isn't in the marketplace. Make the package and install it, in `editors/vscode`, with Node.js on the machine:

```
npx --yes @vscode/vsce package --skip-license --out reqq.vsix
code --install-extension reqq.vsix
```

`code --uninstall-extension madq.reqq` takes it away again.

## Visual Studio

Visual Studio reads TextMate grammars from a folder of the user's. In `editors/vscode`, in PowerShell:

```powershell
$to = "$env:USERPROFILE\.vs\Extensions\reqq\Syntaxes"
New-Item -ItemType Directory -Force $to
Copy-Item syntaxes\reqq.tmLanguage.json $to
```

Then start Visual Studio again.

## What it can't do

A grammar goes by patterns, one line at a time, while Reqq's keywords aren't reserved: only the parser knows whether `catch` is
a keyword or somebody's variable. So a word is coloured wrongly now and then. The kinds of it found in the samples and
the conformance cases are listed in
[`grammar-differences.txt`](../tests/Reqq.Hosting.Tests/grammar-differences.txt), and a test fails when there is a new one.
