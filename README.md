# Nova Desk

Nova Desk is a translucent Windows desktop companion with twinkling stars and an occasional shooting star.

## Start

Double-click **NovaDesk-Commands.exe**. The C# and XAML files in this folder are the editable project source.

To build a single-file installer to share, double-click **Build Nova Desk Installer.cmd**. It creates `NovaDesk-Setup.exe` beside this folder. The installer sets up Nova Desk for the current Windows account, adds Start menu and optional desktop shortcuts, and registers an uninstaller without requiring administrator access.

## Updates

Nova Desk checks the latest public GitHub release from **Settings → Updates**. Each release must include the asset `NovaDesk-Setup.exe`; the updater downloads it, closes Nova Desk, installs the new version, then reopens the app.

The GitHub Actions workflow builds and attaches that installer when a `vX.Y.Z` tag is pushed. Before each release, update `AppVersion` in `NovaDeskApp.cs` to the new version, then push a matching tag such as `v1.0.1`. The repository must be public so other computers can check and download releases without signing in.

## Features

- A translucent, always-on-top window and a movable desktop widget that can show or hide its clock, date and quick links
- Search for and open installed Windows apps
- Recent text clipboard history, kept in memory while Nova Desk is running
- PNG, JPG, BMP and GIF image conversion
- Aurora, Moonlight, Ember and custom accent themes
- Three configurable global hotkeys for the window, launcher and clipboard
- An optional setting to start Nova Desk when you sign in to Windows
- A single-instance guard so later launches bring the open Nova Desk window forward
- A live seconds clock, a Discord launcher and quick links to Jarvis, Notepad, Calculator and File Explorer
- A Jarvis launcher that checks each PC's Documents, Desktop and OneDrive folders, with a saved file picker for other install locations
- A Commands page with a Spicetify installer that opens in PowerShell and selects Yes for Marketplace after confirmation
- A temp folder cleaner that moves the contents of the signed-in user's `%TEMP%` and `C:\Windows\Temp` to the Recycle Bin while leaving both folders in place

Click a hotkey field in **Settings** and press a combination that includes Ctrl, Alt, Shift or the Windows key. Settings are saved under `%APPDATA%\NovaDesk`.

The clipboard history is not written to disk and is cleared when the app closes. Image conversion uses the first frame of animated images.

The temp cleanup button moves each temp folder's contents to the Recycle Bin. Items that Windows is using or that the current account cannot access may remain in place.

The **Start Jarvis** button looks for `Start-Jarvis.vbs` in the signed-in user's Documents, Desktop and OneDrive folders. If it is installed elsewhere, choose the script once in Settings on that PC. This path is saved in that PC's local app data, so a path from one computer will not block discovery on another. Nova Desk starts VBScript files through Windows Script Host.

## Design credit

Interface refinement guidance by Damir Sokolovsky, [unslop](https://github.com/heydamir/unslop), licensed under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/).
