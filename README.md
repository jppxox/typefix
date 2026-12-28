# Typefix

Fixes your Polish and English while you type, in almost any Windows app: typos, missing accents, commas, capitals and end marks.

### [Download the installer](https://github.com/jppxox/typefix/releases/download/v1.0.2-beta/TypefixSetup.exe)

![Typefix](docs/screenshot.png)

| You type | You get |
|---|---|
| `siema co dzisiaj robisz` | Siema, co dzisiaj robisz? |
| `nei wiem moze jutro` | Nie wiem, może jutro. |
| `ill do it cuz i can` | I'll do it because I can. |

## Install

Run `TypefixSetup.exe`, then click **I agree** in the Typefix window. It installs for your account only, no admin rights.
The files are not signed, so Windows may show a warning. Remove it in Windows Settings > Apps.

## Use

- Just type. Polish words are fixed when you press space, with the spell checker built into Windows. Grammar follows after a short pause, from [LanguageTool](https://languagetool.org).
- Enter adds `.`, `?` or `!` and then goes through, after 0.7 s at most.
- `Ctrl+Alt+P` turns Typefix on and off.
- Retype a word it changed and it stays your way.
- Languages, speed, shortcut, skipped apps and more are in **Settings**.

## Privacy

Typefix watches the keyboard and sends the text you type to the LanguageTool server set in Settings, once you agree.
It skips password fields it recognises, browser address bars, search fields, terminals and code editors, and stores none of your text.

The public server allows 20 requests a minute per IP address and does not allow automated requests. To hand Typefix out widely, run your own
[LanguageTool server](https://dev.languagetool.org/http-server) and set its address in Settings.

## Files

| File | What it does |
|---|---|
| `src/App.cs` | Keyboard, tray icon, putting the fix into other apps |
| `src/Fixer.cs` | Correction rules, end marks, LanguageTool, self-test |
| `src/Speller.cs` | Offline Polish dictionary |
| `src/Ui.cs` | Window, settings, notification |
| `src/Setup.cs` | Installer and uninstaller |
| `build.cmd` | Builds and tests everything into `dist` |

To build, run `build.cmd`. It needs nothing beyond Windows.
