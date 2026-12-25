# Reqq's icons

Made from [`reqq_icon.png`](../reqq_icon.png) by [`make-icons.py`](../make-icons.py), which says how to run it. Don't edit them by hand.
Up to 32 pixels they show the crown alone: the pieces that fly off would be specks.

| File | For |
|---|---|
| `reqq.ico` | Windows: built into `reqq.exe`, 16 to 256 pixels |
| `reqq-32.png`, `reqq-128.png` | The site's header, the NuGet packages and the extension for Visual Studio |
| `reqq-16.png` to `reqq-512.png` | Linux. A program there has no icon in it: a package installs these as `/usr/share/icons/hicolor/<size>x<size>/apps/reqq.png`, and a `.desktop` file names it, `Icon=reqq` |
| `reqq.icns` | macOS. Only an app bundle has an icon, as `Contents/Resources/reqq.icns`, named in its `Info.plist` (`CFBundleIconFile`) |

The one for Visual Studio Code and the site's favicon are copies in their own folders, `editors/vscode/icon.png` and `site/public/favicon.png`.

There is no Linux package and no app bundle yet. A command run in a terminal shows no icon on either.
