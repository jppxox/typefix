@echo off
cd /d "%~dp0"
set F=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
set C="%F%\csc.exe" /nologo /codepage:65001 /target:winexe /optimize /win32icon:src\icon.ico
set HARPER=v3.4.0
set SUM=07b1eed553827cc98483b7fc15da018ee76bd357b977ab04f3c07d9de820ede9
if not exist dist mkdir dist
if not exist dist\harper-ls.zip curl.exe -sSfL -o dist\harper-ls.zip https://github.com/Automattic/harper/releases/download/%HARPER%/harper-ls-x86_64-pc-windows-msvc.zip || exit /b 1
%WINDIR%\System32\certutil.exe -hashfile dist\harper-ls.zip SHA256 | %WINDIR%\System32\findstr.exe /i %SUM% >nul || (echo harper-ls.zip has the wrong checksum & exit /b 1)
if not exist dist\harper-ls.exe %WINDIR%\System32\tar.exe -xf dist\harper-ls.zip -C dist || exit /b 1
%C% /out:dist\Typefix.exe /lib:"%F%\WPF" /r:UIAutomationClient.dll /r:UIAutomationTypes.dll /r:WindowsBase.dll /r:System.Web.Extensions.dll src\App.cs src\Fixer.cs src\Harper.cs src\Speller.cs src\Ui.cs src\Version.cs || exit /b 1
start /wait "" dist\Typefix.exe --selftest || (echo self-test failed & exit /b 1)
%C% /out:dist\TypefixSetup.exe /r:Microsoft.CSharp.dll /r:System.IO.Compression.dll /resource:dist\Typefix.exe,Typefix.exe /resource:dist\harper-ls.zip,harper-ls.zip /resource:docs\HARPER-LICENSE.txt,HARPER-LICENSE.txt src\Setup.cs src\Version.cs || exit /b 1
echo OK
