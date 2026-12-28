@echo off
cd /d "%~dp0"
set F=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
set C="%F%\csc.exe" /nologo /codepage:65001 /target:winexe /optimize /win32icon:icon.ico
if not exist dist mkdir dist
%C% /out:dist\Typefix.exe /lib:"%F%\WPF" /r:UIAutomationClient.dll /r:UIAutomationTypes.dll /r:WindowsBase.dll /r:System.Web.Extensions.dll App.cs Fixer.cs Speller.cs Ui.cs Version.cs || exit /b 1
start /wait "" dist\Typefix.exe --selftest || exit /b 1
%C% /out:dist\TypefixSetup.exe /r:Microsoft.CSharp.dll /resource:dist\Typefix.exe,Typefix.exe Setup.cs Version.cs || exit /b 1
echo OK
