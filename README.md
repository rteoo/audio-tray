# AudioTray

<p align="center">
  <img src="icon.png" width="128" height="128" alt="AudioTray icon">
</p>

A native Windows 11 system-tray app that switches your audio setup by profile. Speakers, Headphones
and Manual each remember their own output and microphone; the app keeps the active profile's
devices as the Windows defaults, and switches profile when headphones come and go.

This started as a Windows rebuild of [AudioPriorityBar](https://github.com/tobi/AudioPriorityBar),
a macOS menu bar app with a priority model.

![Windows 11](https://img.shields.io/badge/Windows-11-blue)
![.NET](https://img.shields.io/badge/.NET-10-purple)
![License](https://img.shields.io/badge/license-MIT-green)

<p align="center"><img src="screenshot-windows.png" width="360" alt="AudioTray flyout"></p>

## Features

- **Profiles**: Speakers, Headphones and Manual each keep a preset output and microphone. Pick a
  profile and its devices become the Windows default for all roles (console, multimedia, and
  communications).
- **Device dropdowns**: one for output, one for input. A pick becomes the Windows default and the
  active profile's preset.
- **Fallback to your last picks**: each profile remembers what you picked, newest first. While the
  preset is unplugged, the most recent pick that's still connected stands in, and the preset comes
  back as soon as it reconnects.
- **Automatic Speakers/Headphones switching**: connecting a headphone switches to the Headphones
  profile; unplugging the last one switches back to Speakers. Manual never switches on its own.
- **Follows Windows**: a default you pick in Windows Settings or the volume flyout becomes the
  active profile's new preset, and volume and mute changes made anywhere show up live.
- **Volume and mute for both**: a slider (or the mouse wheel, 2% per notch) and a mute switch for the
  default output and the default microphone. Mute output and Mute microphone are also one click away
  in the tray menu.
- **Headphone detection that works in any language**: devices are classified by the form factor the
  driver reports (headphones or headset), with a name-keyword fallback. Localized names like
  "Fones de ouvido" still classify correctly, and where you've picked a device overrides it.
- **Windows 11 design**: Acrylic flyout, Fluent controls, light/dark and highlights that follow the
  Windows accent color, full keyboard operation, and a monochrome tray glyph that reflects profile,
  volume, and mute. See [DESIGN.md](DESIGN.md).
- **Start with Windows**: per-user, and respects the toggle in Task Manager's startup apps.

## Install

Requires Windows 11 (Windows 10 is untested; it would lack the Acrylic backdrop).

### Installer (recommended)

Download `AudioTraySetup-<version>-x64.exe` (or `-arm64.exe`) from
[Releases](https://github.com/rteoo/audio-tray/releases) and run it. It installs per user (no admin
prompt) into `%LOCALAPPDATA%\Programs\AudioTray`, includes .NET, adds a Start menu entry, and
can start the app with Windows. Uninstall from **Settings → Apps**; your settings in
`%LOCALAPPDATA%\AudioPriorityTray` are kept. Builds are unsigned, so SmartScreen may warn on first
run.

The portable `AudioTray-win-*.exe` on the same page needs the
[.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).

Windows 11 puts new tray icons in the overflow (^) menu; drag it onto the taskbar, or enable it under
**Settings → Personalization → Taskbar → Other system tray icons**.

### Build from source

Requires the .NET 10 SDK; the installer also needs [Inno Setup 6](https://jrsoftware.org/isinfo.php),
and the Store package the Windows SDK (`makeappx`).

```bash
git clone https://github.com/rteoo/audio-tray.git
cd audio-tray
pwsh packaging/build.ps1 -Runtime win-x64
```

This publishes a self-contained build and writes `artifacts\installer\AudioTraySetup-<version>-x64.exe`.

### Microsoft Store package

`pwsh packaging/build.ps1 -Msix -IdentityName <name> -Publisher "CN=<id>" -PublisherDisplayName <publisher>`
writes an unsigned `artifacts\msix\AudioTray-<version>.0-<arch>.msix`, using the identity values
from Partner Center → Product identity; Partner Center signs it on upload. CI builds it too when the
`AUDIOPRIORITY_MSIX_IDENTITY_NAME`, `AUDIOPRIORITY_MSIX_PUBLISHER` and
`AUDIOPRIORITY_MSIX_PUBLISHER_DISPLAY_NAME` repository variables are set (optionally
`AUDIOPRIORITY_MSIX_DISPLAY_NAME` if the reserved name isn't "AudioTray").

## Usage

| Profile | Switches in | Switches out |
|---------|-------------|--------------|
| **Speakers** | When the last headphone disconnects | When a headphone connects |
| **Headphones** | When a headphone connects | When the last headphone disconnects |
| **Manual** | Only when you pick it | Only when you pick another |

- **Left-click the tray icon** to open the flyout. **Right-click** for Open AudioTray, profiles, Mute
  output, Mute microphone, Sound settings, Start with Windows, and Quit.
- **Hover the tray icon** for the output volume, the microphone level or mute state, and the active
  profile.
- **Pick a device** from the Output or Input dropdown to use it now and make it the profile's preset.
- **Click the speaker or microphone glyph** next to a slider to mute or unmute that device.
- **Keyboard**: Tab through the profiles, dropdowns, mute switches and sliders; Alt+Down opens a
  dropdown; Escape closes the flyout.

Updating from a version with ranked lists keeps your setup: each mode's ranking (minus ignored and
never-use devices) becomes that profile's pick history, so the old top device is the preset and
the rest are its fallbacks in the same order.

## How it works

1. **Device discovery**: Windows Core Audio (`IMMDeviceEnumerator`) enumerates endpoints and
   notifies on connects, disconnects, and default changes.
2. **Switching**: the default endpoint is set through `IPolicyConfig`, the long-stable interface every
   Windows audio switcher uses (Windows has no public API for it).
3. **Volume and mute**: read and set on the default endpoints through `IAudioEndpointVolume`, with a
   change subscription on every active endpoint so outside changes show up immediately.
4. **Storage**: the active profile, each profile's picks, and device memory live in
   `%LOCALAPPDATA%\AudioPriorityTray\settings.json`, keyed by endpoint ID, which is stable across
   reconnects. Logs go to `app.log` in the same folder.

## Development

```bash
dotnet build AudioPriorityTray.slnx
dotnet test --project tests/AudioPriorityTray.Core.Tests
dotnet run --project src/AudioPriorityTray
```

```
src/AudioPriorityTray.Core/     UI-free logic: AudioManager, SettingsStore, Core Audio interop
src/AudioPriorityTray/          WPF app: tray icon, flyout, view models
tests/AudioPriorityTray.Core.Tests/
```

## Windows release preparation

See [RELEASE-WINDOWS.md](RELEASE-WINDOWS.md) for the clean-checkout dry run,
native Windows artifact preparation, hash verification, and required follow-up
release gates.

## License

MIT. See [LICENSE](LICENSE).
