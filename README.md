# Typefix

Fixes your Polish and English while you type, in any Windows app: typos, missing accents, commas, capitals, full stops.

![Typefix](screenshot.png)

## Install

Run `TypefixSetup.exe`. It installs for your account only, no admin rights. Remove it in Windows Settings > Apps.
The files are not signed, so Windows may show a warning.

## How it works

- Common words are fixed the moment you press space, without the network.
- After a short pause the sentence goes to [LanguageTool](https://languagetool.org) for grammar and the rest.
- In chat apps such as Discord, Enter waits up to 1.5 s for the fix, then sends.
- `Ctrl+Alt+P` turns it on and off. Undo a fix by retyping the word and it stays your way.

## Privacy

Typefix watches the keyboard and sends the text you type to the LanguageTool server set in Settings, once you agree.
It skips password fields it recognises, browser address bars, terminals and code editors, and stores none of your text.

The public server allows 20 requests a minute per IP address and does not allow automated requests. To hand Typefix out widely, run your own
[LanguageTool server](https://dev.languagetool.org/http-server) and set its address in Settings.

## Build

`build.cmd`. It needs nothing beyond Windows (it uses the .NET Framework compiler), runs the self-test and puts both files in `dist`.
