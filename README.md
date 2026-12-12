# TabPanel

**English** | [Italiano](README.it.md)

Turn an Android tablet (including older Android 4.4 devices) or an Android TV into a control panel for your Windows PC. Monitor system performance in real time, use your tablet as a remote touchpad and keyboard, control media playback, and launch installed games — all over your local network.

[**Download the latest release**](https://github.com/feed-88/TabPanel/releases/latest) · [Report a bug](https://github.com/feed-88/TabPanel/issues) · [MIT License](LICENSE)

## Features

- **Live system monitoring** — CPU (including individual cores), GPU, RAM, network, disk activity and disk space. View current, average and maximum values, plus charts covering the last five minutes.
- **Remote input** — multitouch touchpad, Italian keyboard layout, media keys, pointer and scrolling options, and shortcuts.
- **Game launcher** — discover installed games from Steam, Epic Games and GOG, browse a visual library with game covers and search, and launch games on the PC with one tap.
- **Connection status** — a shared top bar shows whether the Android device is connected to the PC and displays the PC name when available.
- **Customizable navigation** — collapse the sidebar to an icon-only layout or hide it on small screens. Your sidebar preference is remembered.
- **Settings and information** — choose a light or dark theme (saved on the device), and view app information, developer details, GitHub repository and installed version.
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

The version number is included in the Git tag and release title, not in the downloaded file names.

### Windows PC

1. Download and run `TabPanel.exe` from the release.
2. When Windows Firewall prompts you, allow access on **private networks**.
3. TabPanel appears in the system tray, near the clock. Open its menu to launch the panel, view the pairing PIN and network addresses, or enable startup with Windows.

### Android tablet or TV

1. Download and install `TabPanel.apk` from the release. You may need to allow installation from unknown sources.
2. Launch TabPanel. It automatically searches for PCs running the agent.
3. Select your PC. If it is not listed, choose **Manual address** and enter `IP:8765`.
4. To use the touchpad, keyboard or game launcher, open **Control** and enter the six-digit PIN displayed on the PC.

## Updates and new versions

Windows and Android installation files are generated automatically whenever a new version of TabPanel is released. Both files are published on the [GitHub Releases page](https://github.com/feed-88/TabPanel/releases/latest).

You do not need to build the application manually or configure development tools on your computer. Simply download the two files from the release:

- **Windows:** `TabPanel.exe`
- **Android:** `TabPanel.apk`

The version is identified by the GitHub release tag (for example, `v1.2.0-rc.2`).

## Pairing and PIN

The six-digit PIN shown by the Windows agent is used to pair Android devices for remote control and game launching. From the PC's PIN page, use **Regenerate PIN** to create a new PIN. This revokes all previously paired device tokens, resets the paired-device count and requires each device to pair again using the new PIN.

## Network and security

- TabPanel uses **unencrypted HTTP** on the local network. Use it only on a trusted network.
- Remote control and game launching require pairing with a **six-digit PIN** displayed on the PC.
- After five incorrect PIN attempts within one minute, pairing is temporarily blocked for one minute.
- The web pages and system statistics endpoint are accessible to anyone on the same network; they do not require the pairing PIN.
- Regenerating the PIN revokes existing device tokens. Pair trusted devices again using the new PIN.
- The Android app can launch only games discovered by the installed-game scan; it does not accept arbitrary commands or paths.

**Important:** do not expose TabPanel directly to the internet or use it on an untrusted network.

## Known limitations

- Windows does not allow remote control of elevated (administrator) windows, the lock screen or UAC prompts.
- Games launch in the currently logged-in Windows session; they cannot be started while the PC is locked.
- Epic Games detection may stop working after changes to the Epic Games launcher.
- TabPanel is not a desktop or game streaming solution. For streaming, consider tools such as Sunshine and Moonlight.

## License

TabPanel is released under the [MIT License](LICENSE).
