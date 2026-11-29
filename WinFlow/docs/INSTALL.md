# Installing WinFlow

## Requirements

- Windows 11 or Windows 10 (version 2004, build 19041, or later), 64-bit.
- No administrator rights, no .NET installation, no other programs: WinFlow brings everything it needs (FFmpeg, 7-Zip and qpdf are included).

## Installer (recommended)

1. Download `WinFlow-Setup-<version>.exe` and `SHA256SUMS.txt` from the release.
2. Optional: check the download in PowerShell — the value must match the line in `SHA256SUMS.txt`:
   ```powershell
   (Get-FileHash .\WinFlow-Setup-<version>.exe -Algorithm SHA256).Hash
   ```
3. Run the installer. It installs for your account only (`%LOCALAPPDATA%\Programs\WinFlow`). Because WinFlow is not code-signed, SmartScreen may show "Windows protected your PC": choose **More info → Run anyway**.
4. WinFlow starts and shows its settings once. From then on it runs in the background (icon in the notification area) and starts when you sign in.

## Portable

Unzip `WinFlow-<version>-portable-x64.zip` anywhere and run `WinFlow.exe`. Settings are stored in `%LOCALAPPDATA%\WinFlow`.

## Using WinFlow

Start dragging one or more files in File Explorer, then hold:

| Key | Menu |
|---|---|
| **Shift** | Convert — target formats for the files |
| **Ctrl** | Tools — compress, crop, rotate, enhance, metadata, trim, PDF tools, … |
| **Alt** | Actions — Share, Float, Copy to, Move to, Copy Path, Explorer, Terminal, Shortcut |

Move onto a segment and let go. Hold still on **MORE** to see more options. Letting go anywhere else, or pressing Esc, does nothing. Results are new files next to the original ("Photo.jpg", "Photo (2).jpg", …); originals are never changed.

Start WinFlow again (Start menu) or double-click the tray icon to open the settings.

## Uninstalling

Settings → Apps → Installed apps → WinFlow → Uninstall. This removes the program, its autostart entry and its settings folder. Your files are not touched.
