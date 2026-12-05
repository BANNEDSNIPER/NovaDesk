@echo off
setlocal
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
set "WPF=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\WPF"
set "WEB=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\System.Web.Extensions.dll"
set "XAML=%WINDIR%\Microsoft.NET\assembly\GAC_MSIL\System.Xaml\v4.0_4.0.0.0__b77a5c561934e089\System.Xaml.dll"
pushd "%~dp0"
if not exist "%CSC%" goto missing
if not exist "%WEB%" goto missing
"%CSC%" /nologo /target:winexe /out:NovaDesk-Commands.exe /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:"%WEB%" /reference:"%XAML%" /reference:"%WPF%\PresentationCore.dll" /reference:"%WPF%\PresentationFramework.dll" /reference:"%WPF%\WindowsBase.dll" /resource:NovaDesk.xaml,NovaDesk.xaml /resource:NovaWidget.xaml,NovaWidget.xaml NovaDeskApp.cs
if errorlevel 1 goto failed
copy /Y NovaDesk-Commands.exe NovaDeskApp.exe >nul
echo Nova Desk was built successfully.
popd
exit /b 0

:missing
echo The Windows C# compiler was not found.
popd
exit /b 1

:failed
echo The build did not complete.
popd
exit /b 1
