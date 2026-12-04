<p align="center">
  <img src="assets/icon-256.png" width="112" alt="SmoothVNC icon">
</p>

<h1 align="center">SmoothVNC</h1>

<p align="center">
  A small, fast Windows VNC viewer made for <b>controlling a Mac from Windows</b>.<br>
  Works with macOS's built-in Screen Sharing. Nothing to install on the Mac.
</p>

<p align="center">
  <a href="https://github.com/pradyumna-dp/smoothvnc/releases/latest"><img src="https://img.shields.io/github/v/release/pradyumna-dp/smoothvnc?label=download" alt="Latest release"></a>
  <a href="https://github.com/pradyumna-dp/smoothvnc/actions/workflows/build.yml"><img src="https://github.com/pradyumna-dp/smoothvnc/actions/workflows/build.yml/badge.svg" alt="Build"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-blue.svg" alt="MIT License"></a>
  <img src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078D6" alt="Windows 10 | 11">
</p>

---

Generic VNC viewers work with a Mac, but they feel clumsy: scrollbars instead of scaling, Ctrl shortcuts that do nothing, a wheel that barely scrolls, and no way to paste text in. SmoothVNC fixes those things for the common case of a Windows PC talking to a Mac, such as a cloud Mac mini (Scaleway, MacStadium, AWS EC2 Mac) or a Mac on your desk.

## Features

- **Fit to window.** The Mac screen scales smoothly to any window size. Switch to 1:1 pixels when you want them.
- **Windows shortcuts just work.** With **Ctrl = ⌘** on, Ctrl+C, Ctrl+V, Ctrl+Z and Ctrl+Tab act as ⌘C, ⌘V, ⌘Z and ⌘Tab.
- **Paste to Mac (F9).** Types your Windows clipboard text into the Mac. This works even though macOS's server doesn't share its clipboard with other apps.
- **Full screen (F11).** The Windows key, Alt+Tab and Ctrl+Esc go to the Mac instead of Windows.
- **Mac keys menu.** One click for Spotlight, the app switcher, Mission Control, area screenshot, Force Quit and lock screen.
- **Fast on slow connections.** Tight + JPEG and ZRLE compression, with a quality picker: Auto, Low, High or Lossless.
- **Mac login built in.** Sign in with your macOS username and password (Apple Remote Desktop authentication), or with a VNC password.
- **Small touches.** The Mac's own cursor shape, smooth scrolling, auto-reconnect, and a remembered connection. The password is encrypted for your Windows account.
- **Tiny.** One ~100 KB exe that uses the .NET Framework 4.8 built into Windows 10 and 11.

## Download & install

Get the latest version from **[Releases](https://github.com/pradyumna-dp/smoothvnc/releases/latest)**:

| File | What it is |
|---|---|
| `SmoothVNC-x.y.z-Setup.exe` | Installer. Adds a Start menu shortcut (desktop shortcut optional) and an uninstaller. |
| `SmoothVNC-x.y.z-portable.zip` | Just the app. Unzip and run `SmoothVNC.exe`. |
| `SHA256SUMS.txt` | Checksums to verify the downloads. |

The app isn't code-signed yet, so Windows SmartScreen may say *"Windows protected your PC"*. Click **More info → Run anyway**.

**Requirements:** Windows 10 (version 1903 or later) or Windows 11. If .NET Framework 4.8 is missing, the installer tells you and links to it.

## Connect to a Mac

1. **On the Mac:** open **System Settings → General → Sharing** and turn on **Screen Sharing**. Cloud Macs from Scaleway and similar providers usually have it on already.
2. **In SmoothVNC:** enter the Mac's IP address, port `5900`, and your **macOS username and password**.
   - If the Mac uses a separate VNC password ("VNC viewers may control screen with password"), leave the username empty.
   - You can type `host:port` in the address box.

> **Security tip:** VNC traffic is not fully encrypted. Your login is protected, but the screen and keystrokes are not. Over the internet, connect through an SSH tunnel or a VPN when you can:
> `ssh -L 5901:localhost:5900 user@your-mac`, then connect SmoothVNC to `localhost:5901`.

## Keyboard

| On your PC | With **Ctrl = ⌘** on (default) | With it off |
|---|---|---|
| Ctrl | ⌘ Command | ⌃ Control |
| Windows key | ⌃ Control | ⌥ Option |
| Alt | ⌥ Option | ⌘ Command |

| Shortcut | Action |
|---|---|
| **F9** | Paste to Mac: types your Windows clipboard |
| **F11** | Full screen on/off |

## Clipboard

macOS's built-in Screen Sharing server doesn't exchange clipboards with other VNC apps, so:

- **Windows → Mac:** copy text on Windows, click into the Mac, press **F9**. SmoothVNC types it for you.
- **Mac → Windows:** not possible without installing something on the Mac. With other VNC servers (TigerVNC, x11vnc…) the clipboard syncs both ways automatically.

## Settings

Settings are saved in `%APPDATA%\SmoothVNC\settings.ini`. Most can be changed in the app. Two are only in the file:

| Key | Default | Meaning |
|---|---|---|
| `scrollLines` | `3` | Scroll steps per mouse-wheel notch (also in *Mac keys → Scroll speed*) |
| `typingDelayMs` | `4` | Pause between characters when pasting. Raise it if characters go missing. |

## Troubleshooting

| Problem | Try |
|---|---|
| "Authentication failed" | Check your macOS username (the short name, e.g. `m1`) and password. For a VNC-only password, leave the username empty. |
| "This Mac needs your macOS username and password" | The Mac only accepts macOS logins. Fill in the username. |
| Slow or laggy | Set **Quality → Low (fast)**, or lower the Mac's screen resolution in System Settings → Displays. |
| Pasted text has missing characters | Raise `typingDelayMs` in settings.ini (e.g. 15). |
| Black screen after login | Some cloud Macs need a moment after boot; SmoothVNC reconnects by itself. |

## Build from source

The official build uses Mono's C# compiler and NSIS, so it runs on Linux or in GitHub Actions:

```bash
sudo apt install mono-devel nsis zip
./scripts/build.sh          # → dist/SmoothVNC.exe, dist/SmoothVNC-x.y.z-Setup.exe, portable zip
```

On Windows with the .NET 8 SDK (the resulting exe needs the .NET 8 Desktop Runtime):

```powershell
./scripts/build.ps1
```

### Tests

```bash
sudo apt install mono-devel tigervnc-standalone-server tigervnc-tools x11-xserver-utils xterm imagemagick python3-cryptography
./tests/run-tests.sh
```

The tests start a real VNC server and decode the same desktop with every encoding. Each result must match the Raw encoding pixel for pixel. They also check the Apple (ARD) login against a small fake macOS server.

## Project layout

```
src/SmoothVNC/
  RfbClient.cs     VNC (RFB) protocol: handshake, VNC + Apple auth, all encodings
  Inflater.cs      zlib decoder used by ZRLE and Tight
  VncView.cs       draws the Mac screen, sends mouse and keyboard
  KeyMap.cs        Windows keys → Mac keys
  MainForm.cs      window, toolbar, reconnect, full screen, clipboard
  ConnectForm.cs   connection dialog
  Settings.cs      settings.ini + encrypted password
installer/         NSIS installer script
scripts/           build scripts
tests/             protocol tests
```

## Roadmap

- Code signing so SmartScreen stops warning
- Mac → Windows clipboard over SSH (opt-in)
- File transfer over SFTP (opt-in)
- Multiple saved connections

Ideas and pull requests are welcome. See [CONTRIBUTING.md](CONTRIBUTING.md).

## License

[MIT](LICENSE) © 2026 Pradyumna DP

SmoothVNC is an independent project and is not affiliated with or endorsed by Apple Inc. Mac and macOS are trademarks of Apple Inc.
