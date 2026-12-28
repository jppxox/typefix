# Typefix

Fixes your Polish and English while you type, in almost any Windows app: typos, missing accents, commas, capitals and end marks.

### [Download the installer](https://github.com/jppxox/typefix/releases/download/v1.1.0-beta/TypefixSetup.exe)

![Typefix](docs/screenshot.png)

| You type | You get |
|---|---|
| `siema co dzisiaj robisz` | Siema, co dzisiaj robisz? |
| `nei wiem moze jutro` | Nie wiem, może jutro. |
| `ill do it cuz i can` | I'll do it because I can. |
| `hello ALEX how are u` | Hello ALEX, how are you? |
| `np tyfa` | No problem thank you for asking. |

## Install

Run `TypefixSetup.exe`, then click **I agree** in the Typefix window. It installs for your account only, no admin rights.
The files are not signed, so Windows may show a warning. Remove it in Windows Settings > Apps.

## Use

- Just type. English is checked offline by [Harper](https://github.com/Automattic/harper). Polish words are fixed offline by the spell checker built into Windows; Polish grammar follows after a short pause, from [LanguageTool](https://languagetool.org).
- Quotes, `code`, links, e-mail addresses, @names, #channels and file names are never touched.
- **Settings > Never change these words** protects names and slang. **Your own fixes** adds shortcuts, such as `brb=be right back, addr=12 Main Street`.
- Enter adds `.`, `?` or `!` and then goes through, after 0.7 s at most.
- `Ctrl+Alt+P` turns Typefix on and off.
- Retype a word it changed and it stays your way.
- Languages, speed, shortcut, skipped apps and more are in **Settings**.

## Privacy

Typefix watches the keyboard, once you agree. English stays on your computer. Other text goes to the LanguageTool server set in Settings; turn off **Online check for Polish** to send nothing.
It skips password fields it recognises, browser address bars, search fields, terminals and code editors, and stores none of your text.

The public server allows 20 requests a minute per IP address and does not allow automated requests. To hand Typefix out widely, run your own
[LanguageTool server](https://dev.languagetool.org/http-server) and set its address in Settings.

## Files

| File | What it does |
|---|---|
| `src/App.cs` | Keyboard, tray icon, putting the fix into other apps |
| `src/Fixer.cs` | Correction rules, end marks, LanguageTool, self-test |
| `src/Speller.cs` | Offline Polish dictionary |
| `src/Harper.cs` | Connection to Harper, the offline English checker |
| `src/Ui.cs` | Window, settings, notification |
| `src/Setup.cs` | Installer and uninstaller |
| `build.cmd` | Builds and tests everything into `dist` |

To build, run `build.cmd`. It needs nothing beyond Windows and downloads Harper once.

Harper is included under the Apache License 2.0, see [docs/HARPER-LICENSE.txt](docs/HARPER-LICENSE.txt).
