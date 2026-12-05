@echo off
setlocal
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
pushd "%~dp0"
if not exist "%CSC%" goto missing
"%CSC%" /nologo /target:winexe /out:"..\NovaDesk-Setup.exe" /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /resource:NovaDesk-Commands.exe,NovaDesk-Commands.exe NovaDeskInstaller.cs
if errorlevel 1 goto failed
echo Nova Desk installer was built successfully.
popd
exit /b 0

:missing
echo The Windows C# compiler was not found.
popd
exit /b 1

:failed
echo The installer build did not complete.
popd
exit /b 1
