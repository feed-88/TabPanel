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
| `TabPanel-<version>-win-x64.exe` | Windows PC | Windows 64-bit |
| `TabPanel-<version>.apk` | Android tablet or Android TV | Android 4.4 or later |

### Windows PC

1. Download and run `TabPanel-<version>-win-x64.exe` from the release.
2. When Windows Firewall prompts you, allow access on **private networks**.
3. TabPanel appears in the system tray, near the clock. Open its menu to launch the panel, view the pairing PIN and network addresses, or enable startup with Windows.

### Android tablet or TV

1. Download and install `TabPanel-<version>.apk` from the release. You may need to allow installation from unknown sources.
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

The build produces `out\TabPanel.exe`, a self-contained single-file application.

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
.\build.ps1
```

The script produces `TabPanel.apk`. If `debug.keystore` does not exist, it creates one. This debug key is intended for personal/testing use, not store distribution.

## Automated releases

The GitHub Actions workflow at `.github/workflows/release.yml` automatically builds the Windows executable and Android APK when a tag in the `vMAJOR.MINOR.PATCH` format is pushed (for example, `v1.2.0`). It then creates a GitHub Release and attaches:

- `TabPanel-1.2.0-win-x64.exe`
- `TabPanel-1.2.0.apk`

### One-time Android signing setup

To install future APKs as updates, every release must be signed with the same private key. Create a dedicated key once and keep it in a safe place:

```powershell
keytool -genkeypair -v -keystore tabpanel-release.keystore -alias tabpanel -keyalg RSA -keysize 4096 -validity 10000
```

Choose a strong password when prompted and keep both the `tabpanel-release.keystore` file and its password safe. If the key is lost, you will no longer be able to sign compatible updates. **To preserve direct upgrades from APK v1.1.0**, if you still have the exact `android/debug.keystore` used to sign that APK, you can use it as the keystore with alias `key` and password `android` (for both the keystore and key). Reuse it only if you are certain it is the key used for the installed release; it is a debug key with a known password and is less suitable for public distribution.

Copy the key as Base64 to the clipboard:

```powershell
[Convert]::ToBase64String([IO.File]::ReadAllBytes("tabpanel-release.keystore")) | Set-Clipboard
```

In the GitHub repository, open **Settings → Secrets and variables → Actions** and add these four *repository secrets*:

| Secret | Value |
|---|---|
| `ANDROID_KEYSTORE_BASE64` | Base64 content copied to the clipboard |
| `ANDROID_KEYSTORE_PASSWORD` | Keystore password |
| `ANDROID_KEY_ALIAS` | `tabpanel` |
| `ANDROID_KEY_PASSWORD` | Key password |

Never commit the keystore to the repository. The `.gitignore` file excludes keystore files.

### Publish a new version

After pushing your changes to the `main` branch, create and push a tag:

```powershell
git tag v1.2.0
git push origin v1.2.0
```

Replace `1.2.0` with the new version. The workflow reads the tag, updates Android and Windows version metadata, builds both packages and publishes the release. The Android version code is derived from the tag.

**Note:** if a device already has an APK signed with the old debug key, the first installation of a release signed with the new dedicated key requires uninstalling the old app. Later releases can be installed as regular updates. Local app data may be lost when uninstalling.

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
- Paired-device information and the PIN are stored in `%APPDATA%\TabPanel\config.json`. To reset the PIN and remove paired devices, close TabPanel, delete this file and restart the agent.
- The Android app can launch only games discovered by the installed-game scan; it does not accept arbitrary commands or paths.

**Important:** do not expose TabPanel directly to the internet or use it on an untrusted network.

## Known limitations

- Windows does not allow remote control of elevated (administrator) windows, the lock screen or UAC prompts.
- Games launch in the currently logged-in Windows session; they cannot be started while the PC is locked.
- Local Android builds use a debug key; GitHub releases use the persistent signing key configured in repository secrets.
- Epic Games detection may stop working after changes to the Epic Games launcher.
- TabPanel is not a desktop or game streaming solution. For streaming, consider tools such as Sunshine and Moonlight.

## License

TabPanel is released under the [MIT License](LICENSE).
