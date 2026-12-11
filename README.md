# TabPanel

**English** | [Italiano](README.it.md)

Turn an Android tablet (including older Android 4.4 devices) or an Android TV into a control panel for your Windows PC. Monitor system performance in real time, use your tablet as a remote touchpad and keyboard, control media playback, and launch installed games — all over your local network.

[**Download the latest release**](https://github.com/feed-88/TabPanel/releases/latest) · [Report a bug](https://github.com/feed-88/TabPanel/issues) · [MIT License](LICENSE)

## Features

- **Live system monitoring** — CPU (including individual cores), GPU, RAM, network, disk activity and disk space. View current, average and maximum values, plus charts covering the last five minutes.
- **Remote input** — multitouch touchpad, Italian keyboard layout, media keys, pointer and scrolling options, and shortcuts.
- **Game launcher** — discover installed games from Steam, Epic Games and GOG, then launch them on the PC with one tap.
- **Android TV support** — navigate the interface and control the PC using a TV remote.
- **Automatic PC discovery** — the Android app finds the PC on the local network and can rediscover it if its IP address changes.
- **Hardware sensors** — temperature, power and voltage readings through LibreHardwareMonitor or a supported NVIDIA GPU.
- **Lightweight Android client** — a full-screen WebView that displays the PC-hosted interface.

## How it works

TabPanel has two components:

1. **Windows agent** — a self-contained Windows application that hosts the local HTTP server, collects system statistics, handles remote input and scans supported game launchers.
2. **Android app** — connects to the PC over the local network and displays the monitoring, control and game-launching pages in a WebView.

The PC and Android device must be connected to the same local network. No cloud service is required.

## Download and install

Get the latest version from the [GitHub Releases page](https://github.com/feed-88/TabPanel/releases/latest).

| File | Install on | Requirements |
|---|---|---|
| `TabPanel.exe` | Windows PC | Windows 64-bit |
| `TabPanel.apk` | Android tablet or Android TV | Android 4.4 or later |

### Windows PC

1. Download and run `TabPanel.exe`.
2. When Windows Firewall prompts you, allow access on **private networks**.
3. TabPanel appears in the system tray, near the clock. Open its menu to launch the panel, view the pairing PIN and network addresses, or enable startup with Windows.

### Android tablet or TV

1. Download and install `TabPanel.apk`. You may need to allow installation from unknown sources.
2. Launch TabPanel. It automatically searches for PCs running the agent.
3. Select your PC. If it is not listed, choose **Manual address** and enter `IP:8765`.
4. To use the touchpad, keyboard or game launcher, open **Control** and enter the six-digit PIN displayed on the PC.

For detailed instructions, see the [PC guide](RELEASE/PC/LEGGIMI.txt) and the [Android guide](RELEASE/TABLET/LEGGIMI.txt).

## Build from source

### Windows agent

Requirements: Windows and the .NET 10 SDK.

```powershell
cd pc
dotnet publish -c Release -o out
```

The build produces `out\\TabPanel.exe`, a self-contained single-file application.

### Android app

The Android build script uses JDK 17 and the Android SDK (platform `android-19` and build-tools). It expects the tools in a `tabpanel-tools` directory alongside the project:

```text
tabpanel-tools/
  jdk/<jdk-17...>/
  sdk/platforms/android-19/android.jar
  sdk/build-tools/<version>/
```

Then run:

```powershell
cd android
.\\build.ps1
```

The script produces `TabPanel.apk`. If `debug.keystore` does not exist, it creates one. This debug key is intended for personal/testing use, not store distribution.

## Repository layout

| Path | Description |
|---|---|
| `pc/` | Windows agent written in C# / .NET 10 (WinForms) |
| `android/` | Android application source, resources and build script |
| `panel.html`, `control.html`, `games.html` | Web interface embedded in the Windows executable |
| `RELEASE/PC/` | Windows installation and usage guide |
| `RELEASE/TABLET/` | Android installation and usage guide |
| `agent.py`, `remote.py` | Legacy Python agent files; superseded by the C# agent |

## Network and security

- TabPanel uses **unencrypted HTTP** on the local network. Use it only on a trusted network.
- Remote control and game launching require pairing with a **six-digit PIN** displayed on the PC.
- After five incorrect PIN attempts within one minute, pairing is temporarily blocked for one minute.
- The web pages and system statistics endpoint are accessible to anyone on the same network; they do not require the pairing PIN.
- Paired-device information and the PIN are stored in `%APPDATA%\\TabPanel\\config.json`. To reset the PIN and remove paired devices, close TabPanel, delete this file and restart the agent.
- The Android app can launch only games discovered by the installed-game scan; it does not accept arbitrary commands or paths.

**Important:** do not expose TabPanel directly to the internet or use it on an untrusted network.

## Known limitations

- Windows does not allow remote control of elevated (administrator) windows, the lock screen or UAC prompts.
- Games launch in the currently logged-in Windows session; they cannot be started while the PC is locked.
- The Android APK is currently signed with a debug key and is intended for personal installation.
- Epic Games detection may stop working after changes to the Epic Games launcher.
- TabPanel is not a desktop or game streaming solution. For streaming, consider tools such as Sunshine and Moonlight.

## License

TabPanel is released under the [MIT License](LICENSE).
